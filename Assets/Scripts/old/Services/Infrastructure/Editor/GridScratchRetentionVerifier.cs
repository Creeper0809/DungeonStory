#if UNITY_EDITOR
using System;
using System.Linq;
using System.Reflection;
using DungeonStory.Foundation;
using Newtonsoft.Json.Linq;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Profiling;
using UnityEngine;
using VContainer;

internal static class GridScratchRetentionVerifier
{
    internal static bool IsFocused => Environment.GetEnvironmentVariable("DUNGEONSTORY_GRID_SCRATCH_RETENTION_QA") == "1";
    internal static readonly string[] MarkerNames = new[] { "Dense", "Sparse", "Queue" }
        .SelectMany(name => new[] { "Audit.GridScratch." + name + ".Reuse", "Audit.GridScratch." + name + ".Reallocate" }).ToArray();
    private const int DenseCells = 262144, SparseEntries = 100000, QueueNodes = 131072, SmallCells = 256;
    private static GridSearchWorkspace dense;
    private static SparseGridSearchWorkspace sparse;
    private static GridSearchPriorityQueue queue;
    private static readonly Occupant Sentinel = new();

    internal static JObject Observe(IObjectResolver container)
    {
        var phases = new JArray { Capture(container, "actual-before") };
        Check(UnsafeUtility.SizeOf<GridSearchQueueNode>() == 16 && UnsafeUtility.SizeOf<Vector2Int>() == 8,
            "Known scalar-struct sizes differ.");
        var accountingCheck = GridPathCacheAccountingVerifier.Verify();
        dense = GridSearchScratch.RentWorkspace(DenseCells);
        sparse = GridSearchScratch.RentSparseWorkspace();
        queue = GridSearchScratch.RentPriorityQueue();
        Dense(dense); Sparse(sparse); Queue(queue);
        var denseIdentity = new WeakReference(dense); var sparseIdentity = new WeakReference(sparse); var queueIdentity = new WeakReference(queue);
        Cleanup();
        phases.Add(Capture(container, "after-large-return"));
        dense = GridSearchScratch.RentWorkspace(SmallCells);
        sparse = GridSearchScratch.RentSparseWorkspace();
        queue = GridSearchScratch.RentPriorityQueue();
        Check(ReferenceEquals(denseIdentity.Target, dense) && ReferenceEquals(sparseIdentity.Target, sparse)
            && ReferenceEquals(queueIdentity.Target, queue), "Returned large scratch was not reused by the next small rent.");
        Check(dense.ParentIndex.Length == DenseCells && dense.GetMoveCost(DenseCells - 1) == int.MaxValue
            && dense.ParentMovementOccupant.All(value => value == null), "Dense scratch retained references or visible nodes.");
        var refs = (IGridOccupant[])typeof(SparseGridSearchWorkspace).GetField("parentMovementOccupants", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(sparse);
        Check(sparse.GetMoveCost(SparseEntries - 1) == int.MaxValue && refs.All(value => value == null)
            && queue.Count == 0, "Sparse scratch/queue retained visible state or references.");
        dense.SetStart(0); sparse.SetStart(0);
        Check(dense.GetMoveCost(0) == 0 && sparse.GetMoveCost(0) == 0, "Small scratch could not start a search.");
        Cleanup();
        phases.Add(Capture(container, "after-small-return"));
        // Hold only our scratch while raw comparison runs; native gameplay can
        // borrow different entries and never observes these in-flight buffers.
        dense = GridSearchScratch.RentWorkspace(DenseCells);
        sparse = GridSearchScratch.RentSparseWorkspace();
        queue = GridSearchScratch.RentPriorityQueue();
        Dense(dense); Sparse(sparse); Queue(queue);
        return new JObject { ["status"] = "PASS_GRID_SCRATCH_RETENTION_OBSERVATION",
            ["phases"] = phases, ["dense_cells"] = DenseCells, ["sparse_visited_entries"] = SparseEntries,
            ["queue_nodes"] = QueueNodes, ["small_cells"] = SmallCells,
            ["large_to_small_reuses_capacity"] = true, ["references_and_generations_cleared"] = true,
            ["accounting_regression"] = accountingCheck["status"],
            ["sizes"] = new JObject { ["queue_node"] = UnsafeUtility.SizeOf<GridSearchQueueNode>(),
                ["traversal_step"] = UnsafeUtility.SizeOf<GridTraversalStepData>(), ["move_step"] = UnsafeUtility.SizeOf<GridMoveStep>() },
            ["scope"] = "Idle pool direct-array element payload; excludes headers, containers, referenced graphs and total heap. Large capacities are controlled scratch growth, not a large live world." };
    }

    internal static JObject Capture(IObjectResolver container, string phase)
    {
        var report = GridPathCacheAccountingVerifier.Capture(container.Resolve<IGridPathSearchBroker>(),
            container.Resolve<IGridSystemProvider>().Grid, phase);
        Check((int)report["scratch_unknown_value_arrays"] == 0, "Scratch value arrays remain unmeasured.");
        return new JObject { ["phase"] = phase,
            ["idle_array_payload_bytes"] = report["scratch_known_unique_direct_array_payload_bytes"],
            ["unknown_value_arrays"] = report["scratch_unknown_value_arrays"], ["pools"] = report["scratch_pools"],
            ["active_broker_searches"] = report["active_count"] };
    }

    internal static Action CreateRawProbe()
    {
        Check(dense != null && sparse != null && queue != null, "Scratch benchmark was not prepared.");
        var markers = MarkerNames.Select(name => new ProfilerMarker(name)).ToArray(); bool reverse = false;
        // One operation per marker. Reallocate measures the cost of discarding
        // an oversized return; the production return policy is unchanged.
        return () => {
            for (int group = 0; group < 3; group++)
                if (reverse) { Run(group, true); Run(group, false); } else { Run(group, false); Run(group, true); }
            reverse = !reverse;
        };
        void Run(int group, bool allocate)
        {
            using (markers[group * 2 + (allocate ? 1 : 0)].Auto())
            {
                if (group == 0) { var value = allocate ? new GridSearchWorkspace() : dense; Dense(value); GC.KeepAlive(value); }
                else if (group == 1) { var value = allocate ? new SparseGridSearchWorkspace() : sparse; Sparse(value); GC.KeepAlive(value); }
                else { var value = allocate ? new GridSearchPriorityQueue() : queue; Queue(value); GC.KeepAlive(value); }
            }
        }
    }

    private static void Dense(GridSearchWorkspace value)
    {
        value.Prepare(DenseCells); value.SetStart(0);
        value.SetNode(DenseCells - 1, 7, 0, Sentinel, GridMoveType.Instant);
        Check(value.GetMoveCost(DenseCells - 1) == 7, "Dense state differs."); value.ReleaseReferences();
    }
    private static void Sparse(SparseGridSearchWorkspace value)
    {
        value.Prepare(); value.SetStart(0);
        for (int index = 1; index < SparseEntries; index++)
            value.SetNode(index, index, index - 1, index == SparseEntries - 1 ? Sentinel : null, GridMoveType.Instant);
        Check(value.GetMoveCost(SparseEntries - 1) == SparseEntries - 1, "Sparse state differs."); value.ReleaseReferences();
    }
    private static void Queue(GridSearchPriorityQueue value)
    {
        value.Clear();
        for (int index = 0; index < QueueNodes; index++) value.Enqueue(new GridSearchQueueNode(index, index, index, index));
        Check(value.Dequeue().CellIndex == 0, "Priority ordering differs."); value.Clear();
    }
    internal static void Cleanup()
    {
        if (dense != null) { GridSearchScratch.Return(dense); dense = null; }
        if (sparse != null) { GridSearchScratch.Return(sparse); sparse = null; }
        if (queue != null) { GridSearchScratch.Return(queue); queue = null; }
    }
    private sealed class Occupant : IGridOccupant
    { public int GridId => 76; public bool IsGridDestroyed => false; public bool IsGridVisitable => false; public bool IsGridMovement => true; }
    private static void Check(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
}
#endif
