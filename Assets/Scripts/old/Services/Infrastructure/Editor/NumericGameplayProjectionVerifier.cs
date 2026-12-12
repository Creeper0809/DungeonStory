#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using DungeonStory.Foundation;
using Newtonsoft.Json.Linq;
using Unity.Profiling;
using UnityEngine;
using VContainer;

internal static class NumericGameplayProjectionVerifier
{
    internal static bool IsFocused => Environment.GetEnvironmentVariable("DUNGEONSTORY_NUMERIC_PROJECTION_QA") == "1" || MovementCapacityReuseVerifier.IsFocused || GameplayOutcomeLedgerDebugScenarios.IsIdleEvidenceCaptureFocused || VisitorBasicQueryVerifier.IsFocused || PublicationIdleRetryVerifier.IsFocused || CapacityMaterializationVerifier.IsFocused || EmptyAcquiredProjectionVerifier.IsFocused || MeaningfulFactIdVerifier.IsFocused || PerformanceCounterAvailabilityVerifier.IsFocused || StaffWorkPriorityReuseVerifier.IsFocused || LeaseTraitLookupVerifier.IsFocused || GridScratchRetentionVerifier.IsFocused || OffenseMemberCountVerifier.IsFocused || IncidentPendingQueryVerifier.IsFocused || ManaLightningBuildingReadVerifier.IsFocused || IncidentPendingQueryVerifier.IsLookupFocused || IncidentPendingQueryVerifier.IsFactionFocused || IncidentPendingQueryVerifier.IsListsFocused || ActivationReadinessVerifier.IsFocused || DurableLifecycleQueryVerifier.IsFocused || FacilityPresentationIdleVerifier.IsFocused || InputOwnerQueryCostVerifier.IsFocused;
    internal const string WarmBefore = "Audit.NumericProjection.Warm.Before", WarmAfter = "Audit.NumericProjection.Warm.After";
    internal const string MissBefore = "Audit.NumericProjection.Miss.Before", MissAfter = "Audit.NumericProjection.Miss.After";
    private static readonly ProfilerMarker[] Markers = { new(WarmBefore), new(WarmAfter), new(MissBefore), new(MissAfter) };
    private static long consumed; private static int serial;
    private static readonly string[] Offsets = { CharacterThermalGameplayEffectProjection.ComfortMinimumOffsetTarget, CharacterThermalGameplayEffectProjection.SafeMinimumOffsetTarget };

    public static void RunForBatch()
    {
        string output = Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_REMEDIATION_OUTPUT");
        Directory.CreateDirectory(output);
        File.WriteAllText(Path.Combine(output, "numeric-source.txt"), V27CurrentSourceEvidenceDigest.ComputeAllScriptsDigest());
        if (PerformanceCounterAvailabilityVerifier.IsFocused)
        {
            File.WriteAllText(Path.Combine(output, "counter-availability-controlled.json"), PerformanceCounterAvailabilityVerifier.Controlled().ToString());
            File.WriteAllText(Path.Combine(output, "numeric-result.txt"), "COUNTER_AVAILABILITY=PASS\n");
            return;
        }
        if (MeaningfulFactIdVerifier.IsFocused)
        {
            File.WriteAllText(Path.Combine(output, "meaningful-ids-controlled.json"), MeaningfulFactIdVerifier.Controlled().ToString());
            File.WriteAllText(Path.Combine(output, "numeric-result.txt"), "MEANINGFUL_IDS=PASS\n");
            return;
        }
        if (EmptyAcquiredProjectionVerifier.IsFocused)
        {
            File.WriteAllText(Path.Combine(output, "empty-acquired-controlled.json"), EmptyAcquiredProjectionVerifier.Controlled().ToString());
            File.WriteAllText(Path.Combine(output, "numeric-result.txt"), "EMPTY_ACQUIRED=PASS\n");
            return;
        }
        if (CapacityMaterializationVerifier.IsFocused)
        {
            File.WriteAllText(Path.Combine(output, "capacity-materialization-controlled.json"), CapacityMaterializationVerifier.Controlled().ToString());
            File.WriteAllText(Path.Combine(output, "numeric-result.txt"), "CAPACITY_MATERIALIZATION=PASS\n");
            return;
        }
        if (PublicationIdleRetryVerifier.IsFocused)
        {
            File.WriteAllText(Path.Combine(output, "publication-idle-controlled.json"), PublicationIdleRetryVerifier.Controlled().ToString());
            File.WriteAllText(Path.Combine(output, "numeric-result.txt"), "PUBLICATION_IDLE=PASS\n");
            return;
        }
        if (VisitorBasicQueryVerifier.IsFocused)
        {
            File.WriteAllText(Path.Combine(output, "numeric-result.txt"), "VISITOR_BASIC_QUERY=COMPILE_READY\nworker regression runs after actual GameplayScene localization/bootstrap\n");
            return;
        }
        if (GameplayOutcomeLedgerDebugScenarios.IsIdleEvidenceCaptureFocused)
        {
            File.WriteAllText(Path.Combine(output, "idle-evidence-controlled.json"), GameplayOutcomeLedgerDebugScenarios.VerifyIdleEvidenceCaptureOptimization());
            File.WriteAllText(Path.Combine(output, "numeric-result.txt"), "IDLE_EVIDENCE_CAPTURE=PASS\n");
            return;
        }
        File.WriteAllText(Path.Combine(output, "numeric-controlled.json"), Controlled().ToString());
        if (MovementCapacityReuseVerifier.IsFocused)
            File.WriteAllText(Path.Combine(output, "movement-routes.json"), WorkMoveNumericRouteDebugScenarios.VerifyForBatch().ToString());
        File.WriteAllText(Path.Combine(output, "numeric-result.txt"), "NUMERIC_PROJECTION=PASS\nscope=controlled-values-and-input-failures\n");
    }
    internal static JObject Controlled()
    {
        var host = new GameObject("QA numeric projection"); host.SetActive(false);
        var actor = (CharacterActor)typeof(PhysicalItemDebugScenarios).GetMethod("InitializeFixtureActor", BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, new object[] { host });
        var definition = ScriptableObject.CreateInstance<GameplayEffectDefinitionSO>();
        definition.Configure(1, "effect:qa:numeric", Offsets[0], default, default, GameplayEffectSourceKind.All, default, 0f, 10f);
        var fixture = new Sources(); var projector = new CharacterDerivedStatsSnapshotProjector(fixture, fixture, fixture, new ExtremeTraitRuntime(new CharacterIdentityStateStore()), fixture);
        int comparisons = 0;
        try
        {
            var binding = new GameplayEffectBinding { bindingId = "qa:numeric", definition = definition, value = 5f };
            foreach (int count in new[] { 0, 1, 2 }) foreach (float value in new[] { 0f, 1f, -1f, 20f })
            {
                fixture.Rows = count == 0 ? Array.Empty<IGameplayEffectSource>() : new IGameplayEffectSource[] { new Source(Enumerable.Repeat(binding, count).ToArray()) };
                Require(Bits(projector.CreateReadProjection(actor).ProjectValue(Offsets[0], value).Value) == Bits(projector.CreateReadProjection(actor).ProjectNumericValue(Offsets[0], value)), "Numeric scalar differs."); comparisons++;
            }
            Expect<ArgumentException>(() => projector.CreateReadProjection(actor).ProjectNumericValue(" ", 1));
            Expect<ArgumentOutOfRangeException>(() => projector.CreateReadProjection(actor).ProjectNumericValue(Offsets[0], float.NaN));
            Expect<ArgumentNullException>(() => projector.CreateReadProjection(null));
            return new JObject { ["status"] = "PASS_NUMERIC_PROJECTION_CONTROLLED", ["value_cases"] = comparisons, ["input_failure_cases"] = 3, ["public_explanations_separate"] = true };
        }
        finally { UnityEngine.Object.DestroyImmediate(definition); UnityEngine.Object.DestroyImmediate(host); }
    }
    internal static JObject Actual(IObjectResolver container, IReadOnlyList<CharacterActor> actors)
    {
        if (MeaningfulFactIdVerifier.IsFocused) return MeaningfulFactIdVerifier.Actual(container, actors);
        if (EmptyAcquiredProjectionVerifier.IsFocused) return EmptyAcquiredProjectionVerifier.Actual(container, actors);
        if (CapacityMaterializationVerifier.IsFocused) return CapacityMaterializationVerifier.Actual(container, actors);
        if (PublicationIdleRetryVerifier.IsFocused) return PublicationIdleRetryVerifier.Actual(container);
        if (VisitorBasicQueryVerifier.IsFocused) return VisitorBasicQueryVerifier.Actual(actors);
        if (GameplayOutcomeLedgerDebugScenarios.IsIdleEvidenceCaptureFocused)
            return JObject.Parse(GameplayOutcomeLedgerDebugScenarios.VerifyIdleEvidenceCaptureActual(container.Resolve<GameplayOutcomeLedger>()));
        // Reuse the existing numeric-vs-detailed result/failure comparison suite.
        var result = PerformanceValueQueryOptimizationVerifier.Verify(container, actors);
        var query = container.Resolve<ICharacterPerformanceQuery>();
        int thermalCases = 0;
        foreach (var actor in actors.Take(2))
        {
            var expected = new ThermalProtectionProfile(); var actual = new ThermalProtectionProfile();
            expected.comfortMinimumOffset += actor.ProjectDetailedStat(Offsets[0], 0f).Value;
            expected.safeMinimumOffset += actor.ProjectDetailedStat(Offsets[1], 0f).Value;
            var full = query.EvaluateMany(actor, new[] { "performance:survival:cold-exposure", "performance:survival:heat-exposure" });
            expected.coldExposureMultiplier *= Mathf.Max(0.05f, full[0].Value);
            expected.heatExposureMultiplier *= Mathf.Max(0.05f, full[1].Value);
            CharacterThermalGameplayEffectProjection.Apply(actor, actual, query);
            Require(Bits(expected.comfortMinimumOffset) == Bits(actual.comfortMinimumOffset)
                && Bits(expected.safeMinimumOffset) == Bits(actual.safeMinimumOffset)
                && Bits(expected.coldExposureMultiplier) == Bits(actual.coldExposureMultiplier)
                && Bits(expected.heatExposureMultiplier) == Bits(actual.heatExposureMultiplier), "Actual thermal values differ.");
            thermalCases++;
        }
        result["numeric_projection_status"] = "PASS_NUMERIC_PROJECTION_ACTUAL";
        result["thermal_value_cases"] = thermalCases;
        if (MovementCapacityReuseVerifier.IsFocused)
            result["movement_capacity_reuse"] = MovementCapacityReuseVerifier.Verify(container, actors);
        result["core_timing"] = Timing(actors[0], container.Resolve<CharacterDerivedStatsSnapshotProjector>(), Targets(container));
        return result;
    }
    private static string[] Targets(IObjectResolver container) => Offsets.Concat(new[] { "performance:survival:cold-exposure", "performance:survival:heat-exposure" }
        .Select(id => container.Resolve<CharacterPerformanceFormulaCatalog>().Require(id).GameplayEffectTargetId).Where(id => !string.IsNullOrWhiteSpace(id))).ToArray();
    private static Dictionary<string, float> Capacities() => Enum.GetValues(typeof(CharacterFunctionalCapacityId)).Cast<CharacterFunctionalCapacityId>()
        .ToDictionary(CharacterFunctionalCapacityIds.GetStableId, _ => 1f, StringComparer.Ordinal);
    private static void Sequence(bool numeric, CharacterActor actor, CharacterDerivedStatsSnapshotProjector projector,
        string[] targets, Dictionary<string, float> capacities, GameplayEffectContext context)
    {
        var read = projector.CreateReadProjection(actor);
        for (int i = 0; i < targets.Length; i++)
        {
            if (i == 2)
            {
                var values = read.Project(capacities, context).Values;
                consumed += Bits(values.First().Value);
            }
            float input = i < 2 ? 0f : 1f;
            consumed += Bits(numeric ? read.ProjectNumericValue(targets[i], input, context) : read.ProjectValue(targets[i], input, context).Value);
        }
    }
    internal static Action CreateRawProbe(IObjectResolver container, CharacterActor actor)
    {
        if (InputOwnerQueryCostVerifier.IsFocused) return InputOwnerQueryCostVerifier.CreateRawProbe();
        if (FacilityPresentationIdleVerifier.IsFocused) return FacilityPresentationIdleVerifier.CreateRawProbe();
        if (DurableLifecycleQueryVerifier.IsFocused) return DurableLifecycleQueryVerifier.CreateRawProbe();
        if (ActivationReadinessVerifier.IsFocused) return ActivationReadinessVerifier.CreateRawProbe();
        if (IncidentPendingQueryVerifier.IsListsFocused) return IncidentPendingQueryVerifier.CreateListRawProbe(container);
        if (IncidentPendingQueryVerifier.IsFactionFocused) return IncidentPendingQueryVerifier.CreateFactionRawProbe(container);
        if (IncidentPendingQueryVerifier.IsLookupFocused) return IncidentPendingQueryVerifier.CreateLookupRawProbe(container);
        if (ManaLightningBuildingReadVerifier.IsFocused) return ManaLightningBuildingReadVerifier.CreateRawProbe(container);
        if (IncidentPendingQueryVerifier.IsFocused) return IncidentPendingQueryVerifier.CreateRawProbe(container);
        if (OffenseMemberCountVerifier.IsFocused) return OffenseMemberCountVerifier.CreateRawProbe(container);
        if (GridScratchRetentionVerifier.IsFocused) return GridScratchRetentionVerifier.CreateRawProbe();
        if (LeaseTraitLookupVerifier.IsFocused) return LeaseTraitLookupVerifier.CreateRawProbe();
        if (StaffWorkPriorityReuseVerifier.IsFocused) return StaffWorkPriorityReuseVerifier.CreateRawProbe(container, actor);
        if (MeaningfulFactIdVerifier.IsFocused) return MeaningfulFactIdVerifier.CreateRawProbe(container, actor);
        if (EmptyAcquiredProjectionVerifier.IsFocused) return EmptyAcquiredProjectionVerifier.CreateRawProbe(container, actor);
        if (CapacityMaterializationVerifier.IsFocused) return CapacityMaterializationVerifier.CreateRawProbe(container, actor);
        if (PublicationIdleRetryVerifier.IsFocused) return PublicationIdleRetryVerifier.CreateRawProbe();
        if (VisitorBasicQueryVerifier.IsFocused) return VisitorBasicQueryVerifier.CreateRawProbe(actor);
        if (GameplayOutcomeLedgerDebugScenarios.IsIdleEvidenceCaptureFocused) return GameplayOutcomeLedgerDebugScenarios.CreateIdleEvidenceCaptureProbeForBatch();
        if (MovementCapacityReuseVerifier.IsFocused) return MovementCapacityReuseVerifier.CreateRawProbe(container, actor);
        var projector = container.Resolve<CharacterDerivedStatsSnapshotProjector>(); var targets = Targets(container); var capacities = Capacities(); var warm = new GameplayEffectContext(); bool reverse = false;
        return () => {
            Sequence(false, actor, projector, targets, capacities, warm); Sequence(true, actor, projector, targets, capacities, warm);
            for (int mode = 0; mode < 2; mode++)
            {
                var contexts = Enumerable.Range(0, 5).Select(_ => mode == 0 ? warm : new GameplayEffectContext(new[] { "qa:numeric:" + serial++ })).ToArray();
                if (reverse) { Run(true); Run(false); } else { Run(false); Run(true); }
                void Run(bool numeric) { using (Markers[mode * 2 + (numeric ? 1 : 0)].Auto()) foreach (var context in contexts) Sequence(numeric, actor, projector, targets, capacities, context); }
            }
            reverse = !reverse;
        };
    }
    private static JArray Timing(CharacterActor actor, CharacterDerivedStatsSnapshotProjector projector, string[] targets)
    {
        var result = new JArray(); var capacities = Capacities(); var warm = new GameplayEffectContext();
        for (int i = 0; i < 8; i++) { Sequence(false, actor, projector, targets, capacities, warm); Sequence(true, actor, projector, targets, capacities, warm); }
        for (int mode = 0; mode < 2; mode++) for (int pair = 0; pair < 32; pair++)
        {
            var context = mode == 0 ? warm : new GameplayEffectContext(new[] { "qa:numeric:" + serial++ });
            for (int turn = 0; turn < 2; turn++)
            {
                bool numeric = (turn == 0) == ((pair & 1) == 0); int gc = GC.CollectionCount(0); long start = Stopwatch.GetTimestamp();
                Sequence(numeric, actor, projector, targets, capacities, context); long elapsed = Stopwatch.GetTimestamp() - start;
                result.Add(new JObject { ["mode"] = mode == 0 ? "Warm" : "Miss", ["pair"] = pair, ["variant"] = numeric ? "numeric" : "snapshot", ["ms"] = elapsed * 1000d / Stopwatch.Frequency, ["gen0"] = GC.CollectionCount(0) - gc });
            }
        }
        return result;
    }
    private static int Bits(float value) => BitConverter.SingleToInt32Bits(value);
    private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
    private static void Expect<T>(Action work) where T : Exception { try { work(); } catch (T) { return; } throw new InvalidOperationException("Expected " + typeof(T).Name); }
    private sealed class Source : IGameplayEffectSource
    {
        private readonly GameplayEffectBinding[] bindings;
        internal Source(GameplayEffectBinding[] bindings) => this.bindings = bindings;
        public GameplayEffectSourceRef SourceRef => new(GameplayEffectSourceKind.Equipment, "qa:numeric");
        public IReadOnlyList<GameplayEffectBinding> Effects => bindings;
    }
    private sealed class Sources : IGameContentDefinitionSource, ICharacterEquipmentGameplayEffectSourceQuery, ICharacterTransientGameplayEffectSourceQuery, IGameClock
    {
        internal IGameplayEffectSource[] Rows = Array.Empty<IGameplayEffectSource>();
        public IReadOnlyList<T> GetAll<T>() where T : ScriptableObject => Array.Empty<T>();
        public T RequireSingle<T>() where T : ScriptableObject => throw new NotSupportedException();
        public IReadOnlyList<IGameplayEffectSource> GetEquipmentSources(CharacterActor actor) => Rows;
        public IReadOnlyList<IGameplayEffectSource> GetStatusSources(CharacterActor actor) => Array.Empty<IGameplayEffectSource>();
        public IReadOnlyList<IGameplayEffectSource> GetCompletedResearchSources(CharacterActor actor) => Array.Empty<IGameplayEffectSource>();
        public float DeltaTime => 0f; public float Time => 0f; public int FrameCount => 0; public bool IsPaused => false;
    }
}
#endif
