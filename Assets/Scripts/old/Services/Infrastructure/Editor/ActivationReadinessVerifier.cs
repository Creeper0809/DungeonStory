#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.Foundation;
using Newtonsoft.Json.Linq;
using Unity.Profiling;
using UnityEngine;
using VContainer;

internal static class ActivationReadinessVerifier
{
    internal static bool IsDirtyFocused => Environment.GetEnvironmentVariable("DUNGEONSTORY_DIRTY_ACTIVATION_QA") == "1";
    internal static bool IsFocused => Environment.GetEnvironmentVariable("DUNGEONSTORY_ROOM_ACTIVATION_QA") == "1" || IsDirtyFocused;
    internal static readonly string[] DirtyMarkerNames = { "Audit.DirtyActivation.Actual", "Audit.DirtyActivation.History128",
        "Audit.DirtyActivation.Prepared90", "Audit.DirtyActivation.ReadyPending", "Audit.DirtyActivation.RoleTags" };
    internal static readonly string[] MarkerNames = { "Audit.ActivationReadiness.Actual", "Audit.ActivationReadiness.Empty",
        "Audit.ActivationReadiness.History128", "Audit.ActivationReadiness.Prepared90", "Audit.ActivationReadiness.ReadyPending" };
    private static readonly List<GameObject> Hosts = new();
    private static readonly List<ScriptableObject> Definitions = new();
    private static FacilityInstanceEvolutionRuntime roleRuntime;
    private static BuildableObject roleFacility;
    private static BuildableObject[] actual;
    private static BuildableObject[] fixtures;
    private static IFacilityEvolutionRuntime real;
    private static FacilityInstanceEvolutionRuntime controlled;
    private static int actualCalls, actualChanged, actualSkipped;
    private static IFacilityCandidateCache dirtyCache;

    internal static JObject VerifyActual(IObjectResolver container)
    {
        if (IsDirtyFocused) return VerifyDirtyActual(container);
        return VerifyPreparedActual(container);
    }

    private static JObject VerifyDirtyActual(IObjectResolver container)
    {
        var result = VerifyPreparedActual(container);
        dirtyCache = container.Resolve<IFacilityCandidateCache>();
        controlled = Runtime(container, container.Resolve<IUsageLedgerCompactor>(), dirtyCache);
        var state = History(); state.evolutionNodes.Add(new EvolutionNode { nodeId = " node:b ", activationRule = new() });
        state.evolutionNodes.Add(new EvolutionNode { nodeId = "node:b", activationRule = new() });
        state.evolutionNodes.Add(new EvolutionNode { nodeId = "node:a", activationRule = new() {
            kind = EvolutionModuleActivationKind.RoomConditional, minimumCleanliness = 10f } });
        var facility = Facility(state, "dirty-normalize"); var component = facility.GetComponent<FacilityEvolutionStateComponent>();
        dirtyCache.MarkDynamicStateDirty();
        Check(controlled.RefreshRoomActivation(facility), "Changed facility version did not refresh.");
        var after = component.InstanceEvolution;
        Check(after.activeNodeIds.SequenceEqual(new[] { "node:b" }) && after.dormantNodeIds.SequenceEqual(new[] { "node:a" }),
            "Active/dormant ordering or ID normalization changed.");
        var failure = History(); failure.roomStructureVersion = 123;
        var failing = Facility(failure, "room-failure"); var owner = failing.GetComponent<FacilityEvolutionStateComponent>();
        string before = JsonUtility.ToJson(owner.InstanceEvolution); bool rejected = false;
        try { Runtime(container, container.Resolve<IUsageLedgerCompactor>(), null, new FailRoom()).RefreshRoomActivation(failing); }
        catch (InvalidOperationException error) { rejected = error.Message == "qa:room-query-failed"; }
        Check(rejected && before == JsonUtility.ToJson(owner.InstanceEvolution), "Room-query failure changed owner state.");
        result["roomRoleCases"] = VerifyRoomRoles(container);
        fixtures = new[] { Facility(History(), "dirty-history"), Facility(Prepared(0.9f, false), "dirty-prepared90"),
            Facility(Prepared(1f, true), "dirty-ready-pending") };
        foreach (var target in actual) if (target != null && !target.isDestroy) real.RefreshRoomActivation(target);
        foreach (var target in fixtures) controlled.RefreshRoomActivation(target);
        roleRuntime.RefreshRoomActivation(roleFacility);
        result["status"] = "PASS_DIRTY_ACTIVATION";
        result["dirtyIdNormalization"] = true; result["roomFailureOwnerUnchanged"] = true;
        result["dirtyStateAfter"] = JObject.Parse(JsonUtility.ToJson(after));
        result["scope"] = "Actual cache-version changes and controlled dirty refreshes; same preparation boundaries, normalized IDs and room failure. No whole-world restore/completed generation claim.";
        return result;
    }

    private static JObject VerifyPreparedActual(IObjectResolver container)
    {
        container.Resolve<IGameSpeedController>().SetPaused(true);
        real = container.Resolve<IFacilityEvolutionRuntime>();
        controlled = Runtime(container, container.Resolve<IUsageLedgerCompactor>());
        actual = container.Resolve<IBuildingWorldQuery>().Buildings.Where(value => value != null && !value.isDestroy
            && value.TryGetComponent<FacilityEvolutionStateComponent>(out _)).ToArray();
        Check(actual.Length > 0, "Actual evolution components missing.");
        for (int warm = 0; warm < 3; warm++) foreach (var facility in actual) real.RefreshRoomActivation(facility);
        var cases = new JArray();
        var empty = State(); Case("PreparedEmpty", empty, false);
        var dirty = State(); dirty.roomStructureVersion = 123;
        dirty.evolutionNodes.Add(new EvolutionNode { nodeId = "qa:active", activationRule = new EvolutionModuleActivationRule() });
        var dirtyResult = Case("DirtyRoom", dirty, true);
        Check(dirtyResult.roomStructureVersion == -1 && dirtyResult.activeNodeIds.Contains("qa:active"), "Room activation result changed.");
        var dirtyFacility = State(); dirtyFacility.facilityStateVersion = 123; Case("DirtyFacility", dirtyFacility, true);
        var narrative = State(); narrative.mastery = narrative.RequiredMastery * 0.9f;
        var narrated = Case("NarrativeMissing90", narrative, true);
        Check(narrated.narrativeRequests.Count == 1 && narrated.evolutionNodes.Any(value => value.historical), "Narrative preparation was skipped.");
        Case("NarrativePrepared90", Prepared(0.9f, false), false);
        Case("CandidatesPrepared100", Prepared(1f, true), false);
        var missing = Prepared(1f, false); var failed = Facility(missing, "missing-candidate");
        var nullCandidate = Prepared(1f, false); nullCandidate.pendingCandidates.Add(null);
        Check(nullCandidate.RequiresCandidatePreparation() && nullCandidate.Clone().pendingCandidates.Count == 0,
            "Readiness did not follow the existing null-candidate normalization.");
        nullCandidate.pendingCandidates.Add(new FacilityGenerationCandidate());
        Check(!nullCandidate.RequiresCandidatePreparation(), "A real pending candidate was ignored.");
        string beforeFailure = JsonUtility.ToJson(failed.GetComponent<FacilityEvolutionStateComponent>().InstanceEvolution);
        bool entered = false;
        try { Runtime(container, new FailGeneration()).RefreshRoomActivation(failed); }
        catch (InvalidOperationException e) { entered = e.Message == "qa:candidate-generation-entered"; }
        Check(entered && beforeFailure == JsonUtility.ToJson(failed.GetComponent<FacilityEvolutionStateComponent>().InstanceEvolution),
            "Candidate preparation was skipped or its failure changed owner state.");
        cases.Add(new JObject { ["case"] = "CandidateMissingFailure100", ["generationEntered"] = entered, ["ownerUnchanged"] = true });

        fixtures = new[] { Facility(State(), "empty"), Facility(History(), "history"),
            Facility(Prepared(0.9f, false), "prepared90"), Facility(Prepared(1f, true), "ready-pending") };
        foreach (var facility in fixtures) for (int warm = 0; warm < 3; warm++) Check(!controlled.RefreshRoomActivation(facility), "Prepared fixture changed.");
        var inputs = new JArray();
        foreach (var facility in actual)
        {
            var row = JObject.Parse(JsonUtility.ToJson(facility.GetComponent<FacilityEvolutionStateComponent>().InstanceEvolution));
            row.Remove("roomStructureVersion"); row.Remove("facilityStateVersion"); inputs.Add(row);
        }
        return new JObject { ["status"] = "PASS_ACTIVATION_READINESS", ["actualComponents"] = actual.Length,
            ["actualClockPaused"] = true,
            ["candidateNullNormalization"] = true,
            ["cases"] = cases, ["actualStateInputsWithoutVersions"] = inputs,
            ["fixtureScope"] = "Inactive local components, real RefreshRoomActivation with controlled state factory/null room/cache; actual scene uses its injected runtime.",
            ["scope"] = "Activation/narrative preparation and generation-failure boundary; no whole-world save/restore or completed generation certification." };

        FacilityEvolutionState Case(string name, FacilityEvolutionState state, bool expectedChanged)
        {
            var facility = Facility(state, name); var component = facility.GetComponent<FacilityEvolutionStateComponent>();
            string before = JsonUtility.ToJson(component.InstanceEvolution);
            bool changed = controlled.RefreshRoomActivation(facility);
            var after = component.InstanceEvolution;
            Check(changed == expectedChanged && (changed || before == JsonUtility.ToJson(after)), name + ": activation or owner state changed.");
            Check(!controlled.RefreshRoomActivation(facility), name + ": repeated prepared refresh changed state.");
            cases.Add(new JObject { ["case"] = name, ["changed"] = changed, ["repeatChanged"] = false });
            return after;
        }
    }

    internal static Action CreateRawProbe()
    {
        actualCalls = actualChanged = actualSkipped = 0;
        if (IsDirtyFocused) return CreateDirtyRawProbe();
        var markers = MarkerNames.Select(name => new ProfilerMarker(name)).ToArray();
        return () =>
        {
            using (markers[0].Auto()) foreach (var facility in actual)
            {
                if (facility == null || facility.isDestroy) { actualSkipped++; continue; }
                actualCalls++; if (real.RefreshRoomActivation(facility)) actualChanged++;
            }
            for (int group = 0; group < fixtures.Length; group++)
                using (markers[group + 1].Auto()) for (int call = 0; call < 5; call++)
                    Check(!controlled.RefreshRoomActivation(fixtures[group]), "Measured prepared fixture changed.");
        };
    }
    private static Action CreateDirtyRawProbe()
    {
        var markers = DirtyMarkerNames.Select(name => new ProfilerMarker(name)).ToArray();
        return () =>
        {
            dirtyCache.MarkDynamicStateDirty();
            using (markers[0].Auto()) foreach (var facility in actual)
            {
                if (facility == null || facility.isDestroy) { actualSkipped++; continue; }
                actualCalls++; if (real.RefreshRoomActivation(facility)) actualChanged++;
            }
            for (int group = 0; group < fixtures.Length; group++)
                using (markers[group + 1].Auto()) Check(controlled.RefreshRoomActivation(fixtures[group]), "Dirty fixture did not refresh.");
            using (markers[4].Auto()) Check(roleRuntime.RefreshRoomActivation(roleFacility), "Role fixture did not refresh.");
        };
    }
    internal static JObject Counters() => new() { ["actualCalls"] = actualCalls, ["actualChanged"] = actualChanged,
        ["actualSkippedDestroyed"] = actualSkipped, ["fixtureCallsPerMarker"] = IsDirtyFocused ? 1 : 5 };
    internal static void Cleanup() { foreach (var host in Hosts) if (host != null) UnityEngine.Object.DestroyImmediate(host); Hosts.Clear(); foreach (var definition in Definitions) if (definition != null) UnityEngine.Object.DestroyImmediate(definition); Definitions.Clear(); actual = null; fixtures = null; roleFacility = null; roleRuntime = null; }

    private static FacilityInstanceEvolutionRuntime Runtime(IObjectResolver container, IUsageLedgerCompactor compactor,
        IFacilityCandidateCache cache = null, IRoomEnvironmentQuery room = null) => new(
        new Factory(), compactor, container.Resolve<IEvolutionModuleRegistry>(), room, cache, null,
        container.Resolve<IFacilityRelocationWorldService>(), container.Resolve<IRunSeedProvider>());
    private static FacilityEvolutionState State() => new() { facilityPersistentId = "facility:qa:activation", roomStructureVersion = -1, facilityStateVersion = -1 };
    private static FacilityEvolutionState History()
    {
        var state = State();
        for (int i = 0; i < 128; i++) state.evolutionNodes.Add(new EvolutionNode {
            nodeId = "history:qa:" + i, historical = true, generation = i, activationRule = new EvolutionModuleActivationRule() });
        return state;
    }
    private static FacilityEvolutionState Prepared(float ratio, bool candidates)
    {
        var state = History(); state.mastery = state.RequiredMastery * ratio;
        state.narrativeRequests.Add(new EvolutionNarrativeRequestSnapshot { targetKind = EvolutionNarrativeTargetKind.Facility, generation = state.generation + 1 });
        if (candidates) state.pendingCandidates.Add(new FacilityGenerationCandidate());
        return state;
    }
    private static BuildableObject Facility(FacilityEvolutionState state, string name)
    {
        var host = new GameObject("QA activation " + name); host.SetActive(false); Hosts.Add(host);
        var facility = host.AddComponent<BuildableObject>(); host.AddComponent<FacilityEvolutionStateComponent>().ReplaceInstanceEvolution(state);
        return facility;
    }
    private sealed class Factory : IFacilityEvolutionStateComponentFactory
    {
        public FacilityEvolutionStateComponent GetOrAdd(BuildableObject facility) => facility.GetComponent<FacilityEvolutionStateComponent>();
        void IBuildingEvolutionStatePort.EnsureInitialized(IBuildingWorldEntryPort facility) => throw new NotSupportedException();
    }
    private sealed class FailGeneration : IUsageLedgerCompactor
    {
        public UsageLedgerEvent Record(UsageLedger ledger, string eventId, float amount = 1f, string actorId = "", string targetId = "",
            IEnumerable<string> sourceTags = null, string evidenceId = "", HistoricalEvidenceKind historicalEvidenceKind = HistoricalEvidenceKind.None,
            string outcomeId = "", int generation = 0, int repeatCount = 1, GameplayNarrativeEventContext narrativeContext = null) => throw new NotSupportedException();
        public CompactedHistorySegment CloseGeneration(UsageLedger ledger, int generation) => throw new InvalidOperationException("qa:candidate-generation-entered");
        public string ComputeHistoryHash(UsageLedger ledger) => throw new NotSupportedException();
    }
    private static JArray VerifyRoomRoles(IObjectResolver container)
    {
        FacilityRole[] knownRoles = Enum.GetValues(typeof(FacilityRole)).Cast<FacilityRole>().Where(role => role != FacilityRole.None).ToArray();
        Check(FacilityRoleCatalog.All.Select(value => value.SemanticTag).SequenceEqual(knownRoles.Select(role => role.ToString())),
            "Room role catalog tags differ from the existing enum-name protocol.");
        var state = History();
        foreach (FacilityRole role in knownRoles)
            state.evolutionNodes.Add(new EvolutionNode { nodeId = "qa:role:" + role, activationRule = new() {
                kind = EvolutionModuleActivationKind.RoomConditional, requiredRoomTags = new() { role.ToString() } } });
        roleFacility = Facility(state, "room-roles");
        var fixture = Facility(State(), "room-furniture");
        var definition = ScriptableObject.CreateInstance<BuildingSO>(); Definitions.Add(definition);
        typeof(BuildableObject).GetProperty(nameof(BuildableObject.BuildingData)).SetValue(fixture, definition);
        var query = new FixedRoom();
        roleRuntime = Runtime(container, container.Resolve<IUsageLedgerCompactor>(), dirtyCache, query);
        FacilityRole all = knownRoles.Aggregate(FacilityRole.None, (value, role) => value | role);
        var cases = new JArray();
        foreach (FacilityRole mask in new[] { FacilityRole.None, FacilityRole.Meal | FacilityRole.Medical, all })
        {
            definition.Facility = new FacilityData { roles = mask };
            var room = new RoomInstance(1, new[] { Vector2Int.zero }, new[] { fixture }, null, null, 4, 0);
            query.Snapshot = new RoomEnvironmentSnapshot(null, room, RoomEnvironmentStatus.Usable,
                null, null, FacilityRole.None, false, 1, 0f, 0f, 0, 0, 70f, 50f, 60f, 50f, temperature: 40f);
            dirtyCache.MarkDynamicStateDirty();
            Check(roleRuntime.RefreshRoomActivation(roleFacility), "Role-mask change was not refreshed.");
            var after = roleFacility.GetComponent<FacilityEvolutionStateComponent>().InstanceEvolution;
            string[] expected = knownRoles.Where(role => mask.HasFlag(role)).Select(role => "qa:role:" + role).OrderBy(value => value, StringComparer.Ordinal).ToArray();
            Check(after.activeNodeIds.SequenceEqual(expected) && after.dormantNodeIds.Count == knownRoles.Length - expected.Length,
                "Room role tags changed activation results.");
            cases.Add(new JObject { ["mask"] = (int)mask, ["active"] = new JArray(after.activeNodeIds), ["dormant"] = new JArray(after.dormantNodeIds) });
        }
        return cases;
    }
    private sealed class FixedRoom : IRoomEnvironmentQuery
    {
        internal RoomEnvironmentSnapshot Snapshot;
        public bool TryGetSnapshot(BuildableObject facility, out RoomEnvironmentSnapshot snapshot) { snapshot = Snapshot; return snapshot != null; }
        public float GetWorkEnvironmentScore(BuildableObject facility) => throw new NotSupportedException();
        public float GetWorkDurationMultiplier(BuildableObject facility, WorkTypeId type) => throw new NotSupportedException();
        public float GetFacilityPreferenceScore(BuildableObject facility) => throw new NotSupportedException();
    }
    private sealed class FailRoom : IRoomEnvironmentQuery
    {
        public bool TryGetSnapshot(BuildableObject facility, out RoomEnvironmentSnapshot snapshot) => throw new InvalidOperationException("qa:room-query-failed");
        public float GetWorkEnvironmentScore(BuildableObject facility) => throw new NotSupportedException();
        public float GetWorkDurationMultiplier(BuildableObject facility, WorkTypeId type) => throw new NotSupportedException();
        public float GetFacilityPreferenceScore(BuildableObject facility) => throw new NotSupportedException();
    }
    private static void Check(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
}
#endif
