#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using DungeonStory.Foundation;
using Newtonsoft.Json.Linq;
using Unity.Collections.LowLevel.Unsafe;
using UnityEngine;

// Explicit QA snapshots only. Reflection reads retained arrays without copying
// them, advancing a search, renewing cache age, or returning a consumer's lease.
public static class GridPathCacheAccountingVerifier
{
    private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private const BindingFlags Static = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

    private static object Read(object owner, string name)
    {
        FieldInfo field = owner.GetType().GetField(name, Instance);
        if (field == null) throw new MissingFieldException(owner.GetType().FullName, name);
        return field.GetValue(owner);
    }

    private static int Count(object collection) => collection is ICollection values
        ? values.Count : throw new InvalidOperationException("Expected a countable QA collection.");

    private static long? ElementBytes(Type type)
    {
        if (!type.IsValueType) return IntPtr.Size;
        if (type.IsEnum) return ElementBytes(Enum.GetUnderlyingType(type));
        if (type == typeof(byte) || type == typeof(sbyte) || type == typeof(bool)) return 1;
        if (type == typeof(char) || type == typeof(short) || type == typeof(ushort)) return 2;
        if (type == typeof(int) || type == typeof(uint) || type == typeof(float)) return 4;
        if (type == typeof(long) || type == typeof(ulong) || type == typeof(double)) return 8;
        int size = UnsafeUtility.SizeOf(type);
        Require(size > 0, "Unknown retained value-array element size: " + type.FullName);
        return size;
    }

    private sealed class Arrays
    {
        private readonly HashSet<Array> unique = new();
        public long KnownPayloadBytes { get; private set; }
        public int UnknownValueArrays { get; private set; }

        public JObject Describe(string name, Array value)
        {
            Require(value != null, "Missing retained array: " + name);
            bool first = unique.Add(value);
            Type element = value.GetType().GetElementType();
            long? bytes = ElementBytes(element);
            if (first)
            {
                if (bytes.HasValue) KnownPayloadBytes += checked(bytes.Value * value.LongLength);
                else if (value.LongLength > 0) UnknownValueArrays++;
            }
            return new JObject { ["field"] = name, ["element_type"] = element.FullName,
                ["length"] = value.LongLength, ["first_reference_in_domain"] = first,
                ["element_bytes"] = bytes.HasValue ? new JValue(bytes.Value) : JValue.CreateNull() };
        }

        public JObject Direct(object owner)
        {
            var fields = new JArray();
            if (owner != null)
                foreach (FieldInfo field in owner.GetType().GetFields(Instance))
                    if (field.FieldType.IsArray && field.GetValue(owner) is Array value)
                        fields.Add(Describe(field.Name, value));
            return new JObject { ["type"] = owner?.GetType().FullName, ["arrays"] = fields };
        }
    }

    private static Grid storageSparse, storageDense;
    private static readonly Unity.Profiling.ProfilerMarker StorageSparseMarker = new("Audit.GridStorage.Sparse");
    private static readonly Unity.Profiling.ProfilerMarker StorageDenseMarker = new("Audit.GridStorage.Dense");
    private static int storageSparseChecksum, storageDenseChecksum;

    public static JObject PrepareStorageProbe()
    {
        Grid Create(int width, int height, int[] rows, int columns)
        {
            var grid = new Grid(width, height);
            for (int row = 0; row < rows.Length; row++)
            {
                for (int x = 0; x < columns; x++) grid.SetAreaType(new Vector2Int(x, rows[row]), GridCellAreaType.ExteriorPath);
                var links = new List<GridTraversalLink>();
                if (row > 0) links.Add(new GridTraversalLink(new Vector2Int(0, rows[row - 1]), null, GridMoveType.Stair));
                if (row + 1 < rows.Length) links.Add(new GridTraversalLink(new Vector2Int(0, rows[row + 1]), null, GridMoveType.Stair));
                grid.GetGridCell(new Vector2Int(0, rows[row])).SetTraversalLinks(links);
            }
            return grid;
        }
        int[] sparseRows = { 0, 3, 6, 9 };
        storageSparse = Create(256, 32, sparseRows, 24);
        storageDense = Create(64, 32, Enumerable.Range(0, 32).ToArray(), 64);
        var sparse = storageSparse.SearchPath(Vector2Int.zero);
        var order = sparse.GetReachablePositions();
        Require(order.Count == 96, "Multi-row sparse search count changed.");
        int comparisons = 0;
        for (int row = 0; row < sparseRows.Length; row++)
        for (int x = 0; x < 24; x++)
        {
            var at = new Vector2Int(x, sparseRows[row]);
            var exact = storageSparse.SearchPathTo(Vector2Int.zero, at);
            int expected = row * 800 + x * 100;
            Require(sparse.GetMoveCostTo(at) == expected && exact.GetMoveCostTo(at) == expected
                && sparse.GetMovePathTo(at).Count == row + x && sparse.GetMoveDistanceTo(at) == row + x,
                "Multi-row sparse full/exact cost or path changed.");
            comparisons++;
        }
        var absent = new Vector2Int(200, 31);
        Require(!sparse.ContainsPosition(absent) && sparse.GetMoveCostTo(absent) == int.MaxValue
            && sparse.GetMoveDistanceTo(absent) == int.MaxValue && sparse.GetMovePathTo(absent).Count == 0,
            "Sparse missing-position result changed.");
        var partialMethod = typeof(Grid).GetMethods(Instance).Single(m => m.Name == "SearchPath" && m.GetParameters().Length == 6);
        Func<Vector2Int, bool> stop = p => p == new Vector2Int(2, 0);
        var partial = (GridPathSearchResult)partialMethod.Invoke(storageSparse, new object[] {
            Vector2Int.zero, stop, null, DefaultGridTraversalCostPolicy.Instance, default(GridTraversalContext), null });
        var frontier = new Vector2Int(0, 3);
        Require(partial.ExpandedNodeCount == 3 && !partial.GetReachablePositions().Contains(frontier)
            && partial.ContainsPosition(frontier) && partial.GetMoveCostTo(frontier) == 800
            && partial.GetMovePathTo(frontier).Count == 1, "Early-stop frontier cost/path was lost.");
        var dense = storageDense.SearchPath(Vector2Int.zero);
        Require(dense.GetReachablePositions().Count == 2048 && dense.GetMoveCostTo(new Vector2Int(63, 31)) == 31100
            && dense.GetMovePathTo(new Vector2Int(63, 31)).Count == 94, "Dense path/cost changed.");
        storageDense.SearchPath(new Vector2Int(63, 31));
        Require(sparse.GetReachablePositions().SequenceEqual(order) && sparse.GetMoveCostTo(new Vector2Int(23, 9)) == 4700
            && dense.GetMoveCostTo(new Vector2Int(63, 31)) == 31100, "Later searches changed an owned result.");
        Require(partial.GetMoveCostTo(frontier) == 800 && partial.GetMovePathTo(frontier).Count == 1,
            "Scratch reuse changed an early-stop result.");
        SampleStorageProbe(); SampleStorageProbe();
        return new JObject { ["status"] = "PASS_STORAGE_INPUTS", ["sparse_nodes"] = 96, ["sparse_grid_cells"] = 8192,
            ["sparse_rows"] = new JArray(sparseRows), ["full_exact_comparisons"] = comparisons, ["dense_nodes"] = 2048,
            ["sparse_order"] = string.Join(";", order.Select(p => p.x + "," + p.y)),
            ["sparse_checksum"] = storageSparseChecksum, ["dense_checksum"] = storageDenseChecksum,
            ["owned_results_stable"] = true, ["early_stop_frontier_preserved"] = true, ["probe_scope"] = "Search plus endpoint cost/distance/path queries; warmed reuse. Separate from normal distributions." };
    }

    public static void SampleStorageProbe()
    {
        using (StorageSparseMarker.Auto())
        {
            var result = storageSparse.SearchPath(Vector2Int.zero); var at = new Vector2Int(23, 9);
            storageSparseChecksum = result.GetMoveCostTo(at) + result.GetMoveDistanceTo(at) + result.GetMovePathTo(at).Count;
        }
        using (StorageDenseMarker.Auto())
        {
            var result = storageDense.SearchPath(Vector2Int.zero); var at = new Vector2Int(63, 31);
            storageDenseChecksum = result.GetMoveCostTo(at) + result.GetMoveDistanceTo(at) + result.GetMovePathTo(at).Count;
        }
    }

    public static void ReleaseStorageProbe() { storageSparse = null; storageDense = null; }

    public static JObject VerifyDoorPolicyQueries(IBuildingWorldQuery world)
    {
        DoorAccessGroup[] groups = { DoorAccessGroup.None, DoorAccessGroup.Staff,
            DoorAccessGroup.Staff | DoorAccessGroup.Customer, DoorAccessGroup.All };
        string[] ids = { "qa:allow", " qa:allow ", "qa:deny", null };
        int doors = 0, actualComparisons = 0;
        foreach (Door door in world.Buildings.OfType<Door>().Where(value => value != null && !value.isDestroy))
        {
            var snapshot = door.AccessPolicy;
            var port = DoorAccessPolicyPortAdapter.Wrap(door);
            foreach (var group in groups)
            {
                Require(port.IsGroupAllowed((int)group) == (snapshot?.IsGroupAllowed(group) == true), "Actual door group query changed.");
                actualComparisons++;
            }
            foreach (string id in ids)
            {
                Require(port.GetIndividualRule(id) == (int)(snapshot?.GetIndividualRule(id) ?? DoorAccessIndividualRule.GroupDefault),
                    "Actual door individual query changed.");
                actualComparisons++;
            }
            doors++;
        }
        Require(doors > 0, "Door query regression had no actual doors.");
        int notifications = 0, controlled = 0, stages = 0;
        var module = new DoorAccessStateModule(() => notifications++);
        void Compare()
        {
            long revision = module.Revision; int before = notifications;
            var snapshot = module.State;
            foreach (var group in groups)
            { Require(module.IsGroupAllowed(group) == snapshot.IsGroupAllowed(group), "Controlled door group query changed."); controlled++; }
            foreach (string id in ids)
            { Require(module.GetIndividualRule(id) == snapshot.GetIndividualRule(id), "Controlled door individual query changed."); controlled++; }
            Require(module.Revision == revision && notifications == before, "Door read changed policy authority.");
            stages++;
        }
        Compare();
        module.SetGroupAllowed(DoorAccessGroup.Staff, false); Compare();
        module.SetIndividualRule(" qa:allow ", DoorAccessIndividualRule.Allow);
        module.SetIndividualRule("qa:deny", DoorAccessIndividualRule.Deny); Compare();
        module.SetIndividualRule("qa:allow", DoorAccessIndividualRule.GroupDefault); Compare();
        string payload = module.CaptureState();
        module.ApplyPreset(DoorAccessPreset.Cell); Compare();
        module.CopyFrom(new DoorAccessPolicyState { AllowedGroups = DoorAccessGroup.Customer | DoorAccessGroup.Owner }); Compare();
        Require(module.TryRestoreState(module.CurrentVersion, payload, out var restoreError), "Door policy restore failed: " + restoreError); Compare();
        long beforeRevision = module.Revision; int beforeNotifications = notifications;
        Require(!module.TryRestoreState(module.CurrentVersion + 1, payload, out _)
            && module.Revision == beforeRevision && notifications == beforeNotifications, "Rejected door restore changed authority."); Compare();
        return new JObject { ["status"] = "PASS_DOOR_POLICY_QUERIES", ["actual_doors"] = doors,
            ["actual_comparisons"] = actualComparisons, ["controlled_stages"] = stages,
            ["controlled_comparisons"] = controlled, ["query_revision_and_notifications_unchanged"] = true };
    }

    public static void RunSearchAllocationForBatch()
    {
        Debug.Log("GRID_SEARCH_REGRESSION=" + VerifySearchAllocationChanges().ToString(Newtonsoft.Json.Formatting.None));
        Debug.Log("GRID_LIVE_VISITABILITY=" + VerifyLiveVisitabilityQueries().ToString(Newtonsoft.Json.Formatting.None));
    }

    private static JObject VerifyLiveVisitabilityQueries()
    {
        var grid = new Grid(64, 1);
        for (int x = 0; x < 64; x++) grid.SetAreaType(new Vector2Int(x, 0), GridCellAreaType.ExteriorPath);
        var probes = new[] { new VisitabilityProbe(93101), new VisitabilityProbe(93102),
            new VisitabilityProbe(93103) { Available = false }, new VisitabilityProbe(93104) { Available = false } };
        for (int i = 0; i < probes.Length; i++)
            Require(grid.RegisterOccupant(probes[i], GridLayer.Utility,
                Enumerable.Range(4 + i * 8, 4).Select(x => new Vector2Int(x, 0)).ToArray(), false), "Live probe occupancy failed.");
        var clock = new Clock();
        var broker = new GridPathSearchBroker(clock, null, null, null);
        broker.BeginFrame(16, false);
        Require(broker.TryGetSearch(grid, Vector2Int.zero, out var captured), "Captured search failed.");
        int capturedReads = probes.Sum(p => p.Reads);
        foreach (var probe in probes) probe.Reads = 0;
        Require(broker.TryGetSearchWithLiveVisitability(grid, Vector2Int.zero, out var live), "Live search failed.");
        Require(probes.All(p => p.Reads == 0) && !ReferenceEquals(live, captured),
            "Live geometry evaluated unrelated eligibility or reused a captured-mode result.");
        var endpoint = new Vector2Int(63, 0);
        Require(live.GetMoveCostTo(endpoint) == captured.GetMoveCostTo(endpoint)
            && live.GetMovePathTo(endpoint).Select(p => p.To).SequenceEqual(captured.GetMovePathTo(endpoint).Select(p => p.To))
            && live.GetReachablePositions().SequenceEqual(captured.GetReachablePositions()), "Live geometry changed paths/costs/order.");
        Require(live.ContainsVisitableOccupant(probes[0]) && !live.ContainsVisitableOccupant(probes[2])
            && probes[0].Reads == 1 && probes[2].Reads == 1 && probes[1].Reads == 0 && probes[3].Reads == 0,
            "Live membership did not query only the requested occupants.");
        Require(live.GetMoveCostTo(probes[0]) == captured.GetMoveCostTo(probes[0])
            && live.GetMoveDistanceTo(probes[0]) == captured.GetMoveDistanceTo(probes[0]), "Live occupant access changed.");
        probes[0].Available = false; probes[2].Available = true;
        Require(captured.ContainsVisitableOccupant(probes[0]) && !captured.ContainsVisitableOccupant(probes[2]),
            "Default captured visitability lost its snapshot semantics.");
        Require(!live.ContainsVisitableOccupant(probes[0]) && live.GetMoveCostTo(probes[0]) == int.MaxValue
            && live.ContainsVisitableOccupant(probes[2]) && live.GetMoveCostTo(probes[2]) == 2000,
            "Current AI eligibility did not observe availability changes against the owned geometry.");
        probes[0].Available = true; probes[2].Available = false;
        var list = live.GetAllVisitableOccupants();
        Require(list.SequenceEqual(captured.GetAllVisitableOccupants()), "Live full-list values/order changed under the same availability.");
        list.Clear();
        Require(live.GetAllVisitableOccupants().Count == 2, "Caller mutated the owned occupant collection.");
        Require(broker.TryGetSearch(grid, Vector2Int.zero, out var capturedAgain) && ReferenceEquals(captured, capturedAgain)
            && broker.TryGetSearchWithLiveVisitability(grid, Vector2Int.zero, out var liveAgain) && ReferenceEquals(live, liveAgain),
            "Captured and live cache keys were mixed.");
        probes[3].ThrowOnRead = true;
        bool faultObserved = false;
        try { live.ContainsVisitableOccupant(probes[3]); }
        catch (InvalidOperationException error) when (error.Message == "QA visitability fault") { faultObserved = true; }
        finally { probes[3].ThrowOnRead = false; }
        Require(faultObserved, "Requested eligibility failure was hidden.");
        clock.Frame++;
        broker.BeginFrame(0, true);
        Require(!GridPathSearchBroker.TryGetSearchWithLiveVisitability(broker, grid, Vector2Int.right, out _)
            && broker.BudgetDeferralsThisFrame == 1, "Live search bypassed the existing search budget.");
        return new JObject { ["status"] = "PASS_LIVE_VISITABILITY", ["eagerInitialReads"] = capturedReads,
            ["liveInitialReads"] = 0, ["requestedOnly"] = true, ["capturedSnapshotPreserved"] = true,
            ["geometryAndAccessEqual"] = true, ["liveChangesObserved"] = true, ["cacheModesSeparate"] = true,
            ["requestedFailureObserved"] = faultObserved, ["budgetDeferralPreserved"] = true };
    }

    public static JObject VerifySearchAllocationChanges()
    {
        var sparse = new Grid(256, 32);
        for (int x = 0; x < 64; x++) sparse.SetAreaType(new Vector2Int(x, 0), GridCellAreaType.ExteriorPath);
        var probe = new VisitabilityProbe();
        var cells = Enumerable.Range(0, 8).Select(x => new Vector2Int(x, 0)).ToArray();
        Require(sparse.RegisterOccupant(probe, GridLayer.Utility, cells, false), "Probe occupancy failed.");
        probe.Reads = 0;
        var first = sparse.SearchPath(Vector2Int.zero);
        Require(first.GetReachablePositions().Count == 64 && first.GetMoveCostTo(new Vector2Int(63, 0)) == 6300
            && first.GetMovePathTo(new Vector2Int(63, 0)).Count == 63, "Sparse search values changed.");
        Require(first.GetAllVisitableOccupants().Count == 1 && first.GetAllVisitableOccupants()[0] == probe
            && probe.Reads == 1, "Accepted multi-cell occupant was repeated or reordered.");
        int sparseOrderCapacity = ((int[])Read(first, "searchOrder")).Length;
        Require(sparseOrderCapacity == 64, "Owned sparse search order did not retain only expanded nodes.");
        var dense = new Grid(32, 16);
        for (int y = 0; y < 16; y++)
        for (int x = 0; x < 32; x++) dense.SetAreaType(new Vector2Int(x, y), GridCellAreaType.ExteriorPath);
        for (int y = 0; y < 16; y++)
        {
            var links = new List<GridTraversalLink>();
            if (y > 0) links.Add(new GridTraversalLink(new Vector2Int(0, y - 1), null, GridMoveType.Stair));
            if (y < 15) links.Add(new GridTraversalLink(new Vector2Int(0, y + 1), null, GridMoveType.Stair));
            dense.GetGridCell(new Vector2Int(0, y)).SetTraversalLinks(links);
        }
        var grown = dense.SearchPath(Vector2Int.zero);
        Require(grown.GetReachablePositions().Count == 512 && grown.GetMoveCostTo(new Vector2Int(31, 15)) == 15100
            && grown.GetMovePathTo(new Vector2Int(31, 15)).Count == 46
            && ((int[])Read(grown, "searchOrder")).Length == 512, "Grown search order changed paths/costs.");
        dense.SearchPath(new Vector2Int(31, 15));
        Require(first.GetMovePathTo(new Vector2Int(63, 0)).Count == 63 && grown.GetMoveCostTo(new Vector2Int(31, 15)) == 15100,
            "Later searches changed an owned result.");
        string[] scenarios = { "VerifyWalkPath", "VerifyWeightedPathPrefersLowerTravelCost", "VerifyStairPath", "VerifyEntryExitPath",
            "VerifyUnreachableMovementIsExcluded", "VerifyDynamicOccupantsPreserveTraversalVersion", "VerifyTerrainChangesInvalidateNavigationOnly", "VerifyStaleWalkPathBlockedByWall" };
        foreach (string name in scenarios)
        {
            var method = typeof(GridFoundationDebugScenarios).GetMethod(name, Static);
            Require(method != null && (bool)method.Invoke(null, null), "Grid regression failed: " + name);
        }
        var roots = new DungeonRuntimeAggregateRootStore();
        var state = roots.GetOrCreate(() => new WorldFilthAggregateState());
        var query = new ChildSafetyFilthProjection(roots);
        var position = new Vector2Int(2, 3);
        int filthComparisons = 0;
        void Compare(Vector2Int at)
        {
            var expected = state.Filth.Where(entry => entry != null && entry.amount > 0f && entry.gridX == at.x && entry.gridY == at.y)
                .Select(entry => new WorldFilthSnapshot(entry.filthId, entry.type, entry.amount, new Vector2Int(entry.gridX, entry.gridY),
                    entry.sourceCharacterId, entry.infectionRisk, entry.wallStain)).ToArray();
            Require(JToken.DeepEquals(JArray.FromObject(expected), JArray.FromObject(query.GetAt(at))), "Filth selection/order/value changed.");
            filthComparisons++;
        }
        Compare(position);
        state.Filth.AddRange(new WorldFilthSaveData[] { null,
            new() { filthId = "qa:first", amount = 1f, gridX = 2, gridY = 3, infectionRisk = .65f },
            new() { amount = 0f, gridX = 2, gridY = 3 }, new() { amount = -1f, gridX = 2, gridY = 3 },
            new() { amount = float.NaN, gridX = 2, gridY = 3 }, new() { filthId = "qa:other", amount = 2f, gridX = 99, gridY = 99 },
            new() { filthId = "qa:second", amount = 6f, gridX = 2, gridY = 3, infectionRisk = 3f, wallStain = true } });
        Compare(position); Compare(Vector2Int.zero); Compare(new Vector2Int(99, 99));
        var result = (WorldFilthSnapshot[])query.GetAt(position); result[0] = default;
        Compare(position);
        state.Filth[1].amount = 2f; state.StateVersion++;
        Compare(position);
        return new JObject { ["status"] = "PASS_SEARCH_ALLOCATION_CONTRACTS", ["sparseNodes"] = 64, ["sparseOrderCapacity"] = sparseOrderCapacity,
            ["denseNodes"] = 512, ["visitableReads"] = probe.Reads, ["gridScenarios"] = scenarios.Length,
            ["filthComparisons"] = filthComparisons, ["ownedResultsStable"] = true };
    }

    private sealed class VisitabilityProbe : IGridOccupant
    {
        internal int Reads;
        internal bool Available = true;
        internal bool ThrowOnRead;
        public VisitabilityProbe(int id = 93001) { GridId = id; }
        public int GridId { get; }
        public bool IsGridDestroyed => false;
        public bool IsGridMovement => false;
        public bool IsGridVisitable { get { Reads++; if (ThrowOnRead) throw new InvalidOperationException("QA visitability fault"); return Available; } }
    }

    public static JObject Capture(IGridPathSearchBroker service, Grid grid, string phase)
    {
        Require(service is GridPathSearchBroker && grid != null, "Actual grid and concrete broker required.");
        var broker = (GridPathSearchBroker)service;
        var completed = (IDictionary)Read(broker, "pathCache");
        var completedArrays = new Arrays();
        var results = new JArray();
        foreach (DictionaryEntry entry in completed)
        {
            object cache = entry.Value;
            var result = (GridPathSearchResult)Read(cache, "Result");
            Require(result != null && result.sourceGrid != null, "Invalid completed cache result.");
            var arrays = new JArray();
            foreach (string name in new[] { "parentIndex", "parentMovementOccupant", "parentMoveType", "searchOrder", "moveCost" })
                arrays.Add(completedArrays.Describe(name, (Array)Read(result, name)));
            if (Read(result, "cellIndices") is Array compactCells)
                arrays.Add(completedArrays.Describe("cellIndices", compactCells));
            object occupants = Read(result, "visitableOccupants");
            results.Add(new JObject { ["start_x"] = result.start.x, ["start_y"] = result.start.y,
                ["grid_width"] = result.sourceGrid.width, ["grid_height"] = result.sourceGrid.height,
                ["result_traversal_version"] = result.traversalVersion,
                ["current_traversal_version"] = result.sourceGrid.TraversalVersion,
                ["last_access_frame"] = (int)Read(cache, "LastAccessFrame"), ["arrays"] = arrays,
                ["expanded_node_count"] = result.ExpandedNodeCount, ["search_order_count"] = (int)Read(result, "searchOrderCount"),
                ["visitable_occupant_count"] = Count(occupants),
                ["visitable_occupant_capacity"] = (int)occupants.GetType().GetProperty("Capacity").GetValue(occupants),
                ["visitable_access_count"] = Count(Read(result, "visitableOccupantAccess")) });
        }
        Require(completedArrays.UnknownValueArrays == 0, "Unknown completed-result element size.");
        var active = (IDictionary)Read(broker, "incrementalExactSearches");
        var activeArrays = new Arrays();
        var activeRows = new JArray();
        foreach (DictionaryEntry entry in active)
            activeRows.Add(new JObject { ["workspace"] = activeArrays.Direct(Read(entry.Value, "workspace")),
                ["queue"] = activeArrays.Direct(Read(entry.Value, "queue")) });
        var scratchArrays = new Arrays();
        var scratch = new JArray();
        Type scratchType = typeof(Grid).Assembly.GetType("GridSearchScratch", throwOnError: true);
        foreach (FieldInfo field in scratchType.GetFields(Static))
        {
            if (!field.FieldType.IsGenericType || field.FieldType.GetGenericTypeDefinition() != typeof(Stack<>)) continue;
            object pool = field.GetValue(null);
            var items = new JArray();
            foreach (object item in (IEnumerable)pool) items.Add(scratchArrays.Direct(item));
            scratch.Add(new JObject { ["pool"] = field.Name, ["count"] = Count(pool), ["items"] = items });
        }
        var clock = (IGameClock)Read(broker, "gameClock");
        return new JObject {
            ["schema"] = 1, ["phase"] = phase, ["clock_frame"] = clock.FrameCount,
            ["cache_frame"] = broker.CacheFrameForDiagnostics, ["grid_width"] = grid.width, ["grid_height"] = grid.height,
            ["grid_traversal_version"] = grid.TraversalVersion, ["reference_bytes"] = IntPtr.Size,
            ["scope"] = "Point-in-time QA observation. Array element payload only; no array/object headers, container overhead, referenced managed/native graphs, thread-local scratch or total heap estimate. Domains must not be summed as total memory.",
            ["counter_scope"] = "Broker cache_frame window only; may lag clock_frame while paused/after restore. Not a whole-run hit rate or miss-latency estimate.",
            ["searches_current_frame"] = broker.SearchesThisFrame, ["hits_current_frame"] = broker.CacheHitsThisFrame,
            ["unbounded_searches_current_frame"] = broker.UnboundedSearchesThisFrame,
            ["deferrals_current_frame"] = broker.BudgetDeferralsThisFrame,
            ["urgent_overdraft_current_frame"] = broker.UrgentOverdraftSearchesThisFrame,
            ["search_milliseconds_current_frame"] = broker.SearchMillisecondsThisFrame,
            ["completed_count"] = completed.Count, ["completed_unique_array_payload_bytes"] = completedArrays.KnownPayloadBytes,
            ["completed_results"] = results, ["active_count"] = active.Count, ["active_searches"] = activeRows,
            ["active_known_unique_direct_array_payload_bytes"] = activeArrays.KnownPayloadBytes,
            ["active_unknown_value_arrays"] = activeArrays.UnknownValueArrays,
            ["scratch_pools"] = scratch, ["scratch_known_unique_direct_array_payload_bytes"] = scratchArrays.KnownPayloadBytes,
            ["scratch_unknown_value_arrays"] = scratchArrays.UnknownValueArrays };
    }

    public static JObject Verify()
    {
        var grid = new Grid(4, 1);
        for (int x = 0; x < 4; x++)
            grid.RegisterOccupant(new Hallway(x), GridLayer.Hallway, new List<Vector2Int> { new(x, 0) }, false);
        var clock = new Clock();
        var broker = new GridPathSearchBroker(clock, null, null, null);
        var observations = new JArray();
        JObject Observe(string phase) { JObject value = Capture(broker, grid, phase); observations.Add(value); return value; }
        Require((int)Observe("empty")["completed_count"] == 0, "Fresh broker retained a result.");
        broker.BeginFrame(8, true);
        Require(broker.TryGetSearch(grid, Vector2Int.zero, out var held), "Controlled path search failed.");
        int cost = held.GetMoveCostTo(new Vector2Int(3, 0));
        Require(cost != int.MaxValue, "Controlled destination is unreachable.");
        var before = Observe("first-miss");
        Require((int)before["completed_count"] == 1 && (int)before["searches_current_frame"] == 1
            && (long)before["completed_unique_array_payload_bytes"] == 4 * (16 + IntPtr.Size),
            "Completed array accounting differs from the five four-cell result arrays.");
        Require(JToken.DeepEquals(before, Capture(broker, grid, "first-miss")), "Observation changed broker state.");
        Require(broker.TryGetSearch(grid, Vector2Int.zero, out var hit) && ReferenceEquals(held, hit)
            && broker.SearchesThisFrame == 1 && broker.CacheHitsThisFrame == 1, "Observation changed cache reuse.");
        Observe("hit");
        clock.Frame = 121;
        Require((int)Observe("aged-before-begin")["completed_count"] == 1, "Observation pruned or renewed a result.");
        broker.BeginFrame(8, true);
        Require((int)Observe("age-pruned")["completed_count"] == 0
            && held.GetMoveCostTo(new Vector2Int(3, 0)) == cost, "Prune invalidated a consumer-held result.");
        Require(broker.TryGetSearch(grid, Vector2Int.zero, out var fresh) && !ReferenceEquals(held, fresh), "Pruned query did not search again.");
        grid.SetTerrainType(new Vector2Int(1, 0), GridCellTerrainType.ShallowWater);
        var stale = Observe("revision-before-query");
        Require((int)stale["completed_results"][0]["result_traversal_version"] != grid.TraversalVersion,
            "Diagnostic did not distinguish retained stale results.");
        Require(broker.TryGetSearch(grid, Vector2Int.zero, out var revised) && !ReferenceEquals(fresh, revised)
            && revised.GetMoveCostTo(new Vector2Int(3, 0)) > cost, "Revision invalidation changed path cost.");
        Observe("revision-after-query");
        broker.ConfigureDeterministicSearchForDiagnostics(true);
        broker.BeginFrame(8, true);
        Require(broker.RequestMovePathTo(grid, Vector2Int.zero, new Vector2Int(3, 0), out var path)
            == GridPathRequestStatus.Reachable && path.Count > 0, "Exact destination path failed.");
        Require((int)Observe("exact-destination")["completed_count"] == 0, "Exact result was charged to no-destination cache.");
        broker.Clear();
        Require((int)Observe("cleared")["completed_count"] == 0 && broker.IncrementalExactSearchCountForDiagnostics == 0
            && held.GetMoveCostTo(new Vector2Int(3, 0)) == cost, "Clear invalidated a consumer-held result.");
        return new JObject { ["status"] = "PASS_GRID_CACHE_READ_ONLY_ACCOUNTING",
            ["gameplay_policy_changed"] = false, ["observations"] = observations };
    }

    private static void Require(bool value, string message)
    { if (!value) throw new InvalidOperationException(message); }

    private sealed class Clock : IGameClock
    {
        public int Frame;
        public float DeltaTime => 1f / 60;
        public float Time => Frame * DeltaTime;
        public int FrameCount => Frame;
        public bool IsPaused => false;
    }

    private sealed class Hallway : IGridOccupant, IGridMovementOccupant
    {
        public Hallway(int id) { GridId = id; }
        public int GridId { get; }
        public bool IsGridDestroyed => false;
        public bool IsGridVisitable => false;
        public bool IsGridMovement => true;
        public GridMoveType GridMoveType => GridMoveType.Instant;
    }
}
#endif
