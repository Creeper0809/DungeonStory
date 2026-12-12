using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

public static class FacilityEvolutionActivationProjectionDebugScenarios
{
    public static object VerifyEmptyRoomReadsForBatch()
    {
        var state = new FacilityEvolutionState { evolutionNodes = null, activeNodeIds = null, dormantNodeIds = null };
        state.RebuildRoomActivation(default, 1, 2);
        if (state.activeNodeIds.Count != 0 || state.dormantNodeIds.Count != 0
            || state.roomStructureVersion != 1 || state.facilityStateVersion != 2)
            throw new InvalidOperationException("Null room state was not initialized.");
        state.activeNodeIds.Add("node:previous-active"); state.dormantNodeIds.Add("node:previous-dormant");
        FacilityEvolutionState captured = state.Clone();
        state.evolutionNodes = new List<EvolutionNode>();
        state.RebuildRoomActivation(default, 3, 4);
        if (state.activeNodeIds.Count != 0 || state.dormantNodeIds.Count != 0
            || state.roomStructureVersion != 3 || state.facilityStateVersion != 4
            || captured.activeNodeIds.Count != 1 || captured.dormantNodeIds.Count != 1)
            throw new InvalidOperationException("Empty room activation retained old IDs or changed an earlier snapshot.");
        state.evolutionNodes.Add(new EvolutionNode { nodeId = "node:after-empty", activationRule = new() });
        state.RebuildRoomActivation(default, 5, 6);
        if (!state.activeNodeIds.SequenceEqual(new[] { "node:after-empty" }) || state.dormantNodeIds.Count != 0)
            throw new InvalidOperationException("Room activation did not resume after nodes were added.");

        // The official start save contains 430 facility evolution states with no nodes.
        var states = Enumerable.Range(0, 430).Select(_ => new FacilityEvolutionState()).ToArray();
        const int passes = 16;
        void Before()
        {
            foreach (var value in states)
            {
                var active = new List<string>(); var dormant = new List<string>();
                value.activeNodeIds = active.Count == 0 ? new List<string>() : active;
                value.dormantNodeIds = dormant.Count == 0 ? new List<string>() : dormant;
                value.roomStructureVersion = 1; value.facilityStateVersion = 1;
            }
        }
        void Current()
        {
            foreach (var value in states) value.RebuildRoomActivation(default, 1, 1);
        }
        double Measure(Action action)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            for (int i = 0; i < passes; i++) action();
            return watch.Elapsed.TotalMilliseconds;
        }
        for (int i = 0; i < 3; i++) { Measure(Before); Measure(Current); }
        var pairs = new List<object>();
        for (int i = 0; i < 6; i++)
        {
            double before, current;
            if (i % 2 == 0) { before = Measure(Before); current = Measure(Current); }
            else { current = Measure(Current); before = Measure(Before); }
            pairs.Add(new { beforeMs = before, currentMs = current });
        }
        return new { passed = true, states = states.Length, passesPerSample = passes, pairs,
            scope = "Empty room activation CPU only; null initialization, stale ID removal, snapshot independence, version update and new-node transition; allocation not measured." };
    }

    public static string VerifyRoomReadsForBatch()
    {
        var conditional = new EvolutionModuleActivationRule
        {
            kind = EvolutionModuleActivationKind.RoomConditional,
            requiredRoomTags = new List<string> { " hall ", "hall" },
            forbiddenRoomTags = new List<string> { " smoke " },
            minimumCleanliness = 150f
        };
        var state = new FacilityEvolutionState
        {
            evolutionNodes = new List<EvolutionNode>
            {
                null,
                new() { nodeId = " null ", activationRule = null },
                new() { nodeId = "always", activationRule = new() },
                new() { nodeId = " always ", activationRule = new() },
                new() { nodeId = "conditional", activationRule = conditional },
                new() { nodeId = "historical", historical = true, activationRule = new() },
                new() { nodeId = " ", activationRule = null }
            }
        };
        string originalRule = JsonUtility.ToJson(conditional);
        var rooms = new[]
        {
            new EvolutionRoomConditionSnapshot(new[] { "hall" }, 100f, 0f, 20f, 50f),
            new EvolutionRoomConditionSnapshot(new[] { "hall" }, 99f, 0f, 20f, 50f),
            new EvolutionRoomConditionSnapshot(new[] { "hall", "smoke" }, 100f, 0f, 20f, 50f)
        };
        for (int i = 0; i < rooms.Length; i++)
        {
            state.RebuildRoomActivation(rooms[i], 31 + i, 41 + i);
            string[] active = i == 0 ? new[] { "always", "conditional", "null" } : new[] { "always", "null" };
            string[] dormant = i == 0 ? Array.Empty<string>() : new[] { "conditional" };
            if (!state.activeNodeIds.SequenceEqual(active) || !state.dormantNodeIds.SequenceEqual(dormant)
                || state.roomStructureVersion != 31 + i || state.facilityStateVersion != 41 + i
                || JsonUtility.ToJson(conditional) != originalRule)
                throw new InvalidOperationException("Room activation changed normalization, condition, version or source rule.");
        }

        var measured = new FacilityEvolutionState
        {
            evolutionNodes = Enumerable.Range(0, 48).Select(i => new EvolutionNode
                { nodeId = "node:" + i, activationRule = new EvolutionModuleActivationRule() }).ToList()
        };
        // Cost control for the previous room-rebuild algorithm, not a second runtime authority.
        void PreviousRebuild()
        {
            var active = new List<string>(); var dormant = new List<string>();
            foreach (EvolutionNode node in measured.evolutionNodes)
            {
                var rule = node.activationRule?.Clone() ?? new EvolutionModuleActivationRule();
                if (EvolutionModuleActivation.IsBenefitActive(rule, default)) active.Add(node.nodeId ?? string.Empty);
                else dormant.Add(node.nodeId ?? string.Empty);
            }
            List<string> Normalize(List<string> values) => values.Count == 0 ? new List<string>()
                : values.Where(v => !string.IsNullOrWhiteSpace(v)).Select(v => v.Trim())
                    .Distinct(StringComparer.Ordinal).OrderBy(v => v, StringComparer.Ordinal).ToList();
            measured.activeNodeIds = Normalize(active); measured.dormantNodeIds = Normalize(dormant);
            measured.roomStructureVersion = 1; measured.facilityStateVersion = 1;
        }
        void CurrentRebuild() => measured.RebuildRoomActivation(default, 1, 1);
        const int reads = 16;
        double Measure(Action action)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            for (int i = 0; i < reads; i++) action();
            return watch.Elapsed.TotalMilliseconds;
        }
        for (int i = 0; i < 3; i++) { Measure(PreviousRebuild); Measure(CurrentRebuild); }
        var pairs = new List<object>();
        for (int i = 0; i < 6; i++)
        {
            double before, current;
            if (i % 2 == 0) { before = Measure(PreviousRebuild); current = Measure(CurrentRebuild); }
            else { current = Measure(CurrentRebuild); before = Measure(PreviousRebuild); }
            pairs.Add(new { beforeMs = before, currentMs = current });
        }
        if (measured.activeNodeIds.Count != 48 || measured.dormantNodeIds.Count != 0)
            throw new InvalidOperationException("Measured Always activation lost nodes.");
        string output = Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_REMEDIATION_OUTPUT");
        using (var stream = new FileStream(Path.Combine(output, "facility-room-read.json"), FileMode.CreateNew))
        using (var writer = new StreamWriter(stream))
            writer.Write(Newtonsoft.Json.JsonConvert.SerializeObject(new
            {
                passed = true, rooms = rooms.Length, nodes = 48, readsPerSample = reads, pairs,
                scope = "Room rebuild CPU only; null/Always/conditional/trim/clamp/duplicate/history/version/source checks; allocation not measured."
            }));
        return "ROOM_READ_PASS; 3 rooms; null/Always/conditional; normalization; source unchanged; version updated";
    }

    [MenuItem("DungeonStory/Debug/Facility Evolution/Run Activation Projection Scenarios")]
    public static void RunFromMenu()
    {
        RunAll(log: true);
    }

    public static bool RunAll(bool log = false)
    {
        bool mutationPass = VerifyMutationUsesSnapshotAndReplaysNextTick();
        bool reentrancyPass = VerifyReentrancyDefersToNextTick();
        bool exceptionPass = VerifyFailedPassRetriesWithoutCommittingVersions();
        bool passed = mutationPass && reentrancyPass && exceptionPass;
        if (!passed)
        {
            Debug.LogError(
                "FacilityEvolutionActivationProjectionDebugScenarios failed: "
                + $"mutation={mutationPass}; reentrancy={reentrancyPass}; "
                + $"exceptionRetry={exceptionPass}");
            return false;
        }

        if (log)
        {
            Debug.Log(
                "FacilityEvolutionActivationProjectionDebugScenarios passed: "
                + "snapshot mutation replay and failed-pass retry are deterministic.");
        }

        return true;
    }

    private static bool VerifyReentrancyDefersToNextTick()
    {
        GameObject firstObject = CreateFacility("activation-reentrant-a");
        GameObject secondObject = CreateFacility("activation-reentrant-b");
        try
        {
            BuildableObject first = firstObject.GetComponent<BuildableObject>();
            BuildableObject second = secondObject.GetComponent<BuildableObject>();
            MutableBuildingWorldQuery buildings = new MutableBuildingWorldQuery();
            buildings.Register(first);
            buildings.Register(second);
            RecordingEvolutionRuntime evolution = new RecordingEvolutionRuntime();
            FacilityEvolutionActivationProjection projection = null;
            bool requested = false;
            evolution.OnRefresh = _ =>
            {
                if (requested)
                {
                    return;
                }

                requested = true;
                projection.Tick();
            };
            projection = new FacilityEvolutionActivationProjection(
                buildings,
                new MutableFacilityCandidateCache(),
                evolution);

            projection.Initialize();
            bool initialSnapshot = Matches(
                evolution.Refreshes,
                first,
                second);

            projection.Tick();
            bool deferredReplay = Matches(
                evolution.Refreshes,
                first,
                second,
                first,
                second);

            projection.Tick();
            return initialSnapshot
                && deferredReplay
                && evolution.Refreshes.Count == 4;
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(firstObject);
            UnityEngine.Object.DestroyImmediate(secondObject);
        }
    }

    private static bool VerifyMutationUsesSnapshotAndReplaysNextTick()
    {
        GameObject firstObject = CreateFacility("activation-a");
        GameObject secondObject = CreateFacility("activation-b");
        GameObject replacementObject = CreateFacility("activation-c");
        try
        {
            BuildableObject first = firstObject.GetComponent<BuildableObject>();
            BuildableObject second = secondObject.GetComponent<BuildableObject>();
            BuildableObject replacement = replacementObject.GetComponent<BuildableObject>();
            MutableBuildingWorldQuery buildings = new MutableBuildingWorldQuery();
            buildings.Register(first);
            buildings.Register(second);
            MutableFacilityCandidateCache facilityStates =
                new MutableFacilityCandidateCache();
            RecordingEvolutionRuntime evolution = new RecordingEvolutionRuntime();
            evolution.OnRefresh = building =>
            {
                if (!ReferenceEquals(building, first) || evolution.MutationApplied)
                {
                    return;
                }

                evolution.MutationApplied = true;
                buildings.Unregister(first);
                buildings.Register(replacement);
                facilityStates.MarkDynamicStateDirty();
            };
            FacilityEvolutionActivationProjection projection =
                new FacilityEvolutionActivationProjection(
                    buildings,
                    facilityStates,
                    evolution);

            projection.Initialize();
            bool initialSnapshot = Matches(
                evolution.Refreshes,
                first,
                second);

            projection.Tick();
            bool replayedChangedAuthority = Matches(
                evolution.Refreshes,
                first,
                second,
                second,
                replacement);

            projection.Tick();
            return initialSnapshot
                && replayedChangedAuthority
                && evolution.Refreshes.Count == 4;
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(firstObject);
            UnityEngine.Object.DestroyImmediate(secondObject);
            UnityEngine.Object.DestroyImmediate(replacementObject);
        }
    }

    private static bool VerifyFailedPassRetriesWithoutCommittingVersions()
    {
        GameObject firstObject = CreateFacility("activation-retry-a");
        GameObject secondObject = CreateFacility("activation-retry-b");
        try
        {
            BuildableObject first = firstObject.GetComponent<BuildableObject>();
            BuildableObject second = secondObject.GetComponent<BuildableObject>();
            MutableBuildingWorldQuery buildings = new MutableBuildingWorldQuery();
            buildings.Register(first);
            buildings.Register(second);
            RecordingEvolutionRuntime evolution = new RecordingEvolutionRuntime
            {
                ThrowOnFirstRefresh = true
            };
            FacilityEvolutionActivationProjection projection =
                new FacilityEvolutionActivationProjection(
                    buildings,
                    new MutableFacilityCandidateCache(),
                    evolution);

            bool failedLoudly = false;
            try
            {
                projection.Initialize();
            }
            catch (InvalidOperationException exception)
            {
                failedLoudly = string.Equals(
                    exception.Message,
                    RecordingEvolutionRuntime.InjectedFailure,
                    StringComparison.Ordinal);
            }

            projection.Tick();
            bool retriedWholePass = Matches(
                evolution.Refreshes,
                first,
                first,
                second);

            projection.Tick();
            return failedLoudly
                && retriedWholePass
                && evolution.Refreshes.Count == 3;
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(firstObject);
            UnityEngine.Object.DestroyImmediate(secondObject);
        }
    }

    private static GameObject CreateFacility(string name)
    {
        GameObject result = new GameObject(name);
        result.AddComponent<BuildableObject>();
        result.AddComponent<FacilityEvolutionStateComponent>();
        return result;
    }

    private static bool Matches(
        IReadOnlyList<BuildableObject> actual,
        params BuildableObject[] expected)
    {
        if (actual == null || actual.Count != expected.Length)
        {
            return false;
        }

        for (int index = 0; index < expected.Length; index++)
        {
            if (!ReferenceEquals(actual[index], expected[index]))
            {
                return false;
            }
        }

        return true;
    }

    private sealed class MutableBuildingWorldQuery : IBuildingWorldQuery
    {
        private readonly List<BuildableObject> entries = new List<BuildableObject>();
        private readonly ReadOnlyCollection<BuildableObject> view;

        public MutableBuildingWorldQuery()
        {
            view = entries.AsReadOnly();
        }

        public int BuildingVersion { get; private set; }
        public IReadOnlyList<BuildableObject> Buildings => view;

        public void Register(BuildableObject building)
        {
            entries.Add(building);
            BuildingVersion++;
        }

        public void Unregister(BuildableObject building)
        {
            entries.Remove(building);
            BuildingVersion++;
        }
    }

    private sealed class MutableFacilityCandidateCache : IFacilityCandidateCache
    {
        public int DynamicStateVersion { get; private set; }
        public bool HasPendingIndexBuild => false;
        public int CandidateIndexVersion => 0;

        public IReadOnlyList<BuildableObject> GetCandidates(
            Grid grid,
            FacilityRole role) => Array.Empty<BuildableObject>();

        public bool TryGetNearestCandidates(
            Grid grid,
            FacilityRole role,
            Vector2Int origin,
            int maximumCount,
            double budgetMilliseconds,
            out IReadOnlyList<BuildableObject> candidates)
        {
            candidates = Array.Empty<BuildableObject>();
            return true;
        }

        public IReadOnlyList<BuildableObject> GetWorkCandidates(
            Grid grid,
            FacilityWorkType workType) => Array.Empty<BuildableObject>();

        public FacilityRole GetAvailableRoles(Grid grid) => FacilityRole.None;
        public int AdvanceIndex(double budgetMilliseconds) => 0;
        public void Clear() => MarkDynamicStateDirty();

        public void MarkDynamicStateDirty()
        {
            DynamicStateVersion++;
        }
    }

    private sealed class RecordingEvolutionRuntime : IFacilityEvolutionRuntime
    {
        public const string InjectedFailure = "injected activation refresh failure";

        public readonly List<BuildableObject> Refreshes =
            new List<BuildableObject>();

        public Action<BuildableObject> OnRefresh { get; set; }
        public bool MutationApplied { get; set; }
        public bool ThrowOnFirstRefresh { get; set; }

        public bool RefreshRoomActivation(BuildableObject facility)
        {
            Refreshes.Add(facility);
            if (ThrowOnFirstRefresh)
            {
                ThrowOnFirstRefresh = false;
                throw new InvalidOperationException(InjectedFailure);
            }

            OnRefresh?.Invoke(facility);
            return true;
        }

        public FacilityEvolutionState GetState(BuildableObject facility) =>
            throw Unexpected();

        public FacilityEvolutionState RecordUsage(
            BuildableObject facility,
            string eventId,
            float mastery,
            float amount = 1f,
            string actorId = "",
            IEnumerable<string> sourceTags = null,
            GameplayNarrativeEventContext narrativeContext = null) => throw Unexpected();

        public IReadOnlyList<FacilityGenerationCandidate> GetGenerationCandidates(
            BuildableObject facility) => throw Unexpected();

        public bool TryQueueCandidate(
            BuildableObject facility,
            string candidateId,
            out FacilityModificationOrder order,
            out string failureReason) => throw Unexpected();

        public bool TryQueueCandidate(
            BuildableObject facility,
            string candidateId,
            string catalystItemId,
            out FacilityModificationOrder order,
            out string failureReason) => throw Unexpected();

        public bool TryQueueRecalibration(
            BuildableObject facility,
            string nodeId,
            EvolutionModuleActivationRule targetRule,
            string catalystItemId,
            out FacilityRecalibrationOrder order,
            out string failureReason) => throw Unexpected();

        public bool TryQueueRecalibrationToCurrentRoom(
            BuildableObject facility,
            string nodeId,
            string catalystItemId,
            out FacilityRecalibrationOrder order,
            out string failureReason) => throw Unexpected();

        public bool TryQueueRelocation(
            BuildableObject facility,
            Vector2Int destination,
            out FacilityRelocationOrder order,
            out string failureReason) => throw Unexpected();

        public bool TryGetPendingWork(
            BuildableObject facility,
            out FacilityModificationOrder modification,
            out FacilityRecalibrationOrder recalibration) => throw Unexpected();

        public bool TryGetPendingRelocation(
            BuildableObject facility,
            out FacilityRelocationOrder relocation) => throw Unexpected();

        public bool ApplyPendingWork(
            BuildableObject facility,
            float workUnits,
            out EvolutionNode completedNode,
            out bool completed,
            out string failureReason) => throw Unexpected();

        public bool ApplyRelocationWork(
            BuildableObject facility,
            float workUnits,
            out BuildableObject relocatedFacility,
            out bool completed,
            out string failureReason) => throw Unexpected();

        public bool CancelPendingWork(
            BuildableObject facility,
            out string failureReason) => throw Unexpected();

        private static InvalidOperationException Unexpected() =>
            new InvalidOperationException(
                "Activation projection invoked an unrelated evolution command.");
    }
}
