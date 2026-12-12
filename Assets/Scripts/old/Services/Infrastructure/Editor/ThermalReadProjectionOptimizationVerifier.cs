#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using DungeonStory.Foundation;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Unity.Profiling;
using UnityEngine;
using VContainer;

internal static class ThermalReadProjectionOptimizationVerifier
{
    internal const string BeforeName = "Audit.ThermalRead.Before";
    internal const string AfterName = "Audit.ThermalRead.After";
    private static readonly ProfilerMarker Before = new(BeforeName);
    private static readonly ProfilerMarker After = new(AfterName);
    private static readonly string[] Formulas = { "performance:survival:cold-exposure", "performance:survival:heat-exposure" };
    private static long consumed;

    internal static JObject VerifyConditionalContextBatch()
    {
        var host = new GameObject("QA conditional numeric context"); host.SetActive(false);
        var otherHost = new GameObject("QA foreign numeric context"); otherHost.SetActive(false);
        var condition = ScriptableObject.CreateInstance<GameplayEffectConditionDefinitionSO>();
        var comfort = ScriptableObject.CreateInstance<GameplayEffectDefinitionSO>();
        var safe = ScriptableObject.CreateInstance<GameplayEffectDefinitionSO>();
        try
        {
            CharacterActor actor = host.AddComponent<CharacterActor>();
            CharacterActor other = otherHost.AddComponent<CharacterActor>();
            foreach (CharacterActor detached in new[] { actor, other })
            {
                typeof(CharacterActor).GetField("runtimeStateInitialized", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(detached, true);
                typeof(CharacterActor).GetField("abilityCache", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(detached, detached.GetComponent<CharacterAbilityCache>());
            }
            condition.Configure(1, "temperature:cold", "QA");
            comfort.Configure(1, "qa:context:comfort", CharacterThermalGameplayEffectProjection.ComfortMinimumOffsetTarget,
                GameplayEffectOperation.AddFlat, default, GameplayEffectSourceKind.Equipment, GameplayEffectStackingPolicy.StackAll, -100f, 100f);
            safe.Configure(1, "qa:context:safe", CharacterThermalGameplayEffectProjection.SafeMinimumOffsetTarget,
                GameplayEffectOperation.AddFlat, default, GameplayEffectSourceKind.Equipment, GameplayEffectStackingPolicy.StackAll, -100f, 100f);
            var bindings = new List<GameplayEffectBinding>();
            var equipment = new Equipment(bindings); var projector = Projector(equipment);
            var gate = new EnvironmentGate { FixedCold = false }; var service = Service(projector, gate);
            var context = new CharacterStatsProjectionContext(actor, null, 100f, 0f);
            string[] targets = { comfort.TargetId, safe.TargetId };
            var cases = new JArray();
            void Check(string name, int contextReads)
            {
                foreach (float basis in new[] { 0f, 1f })
                {
                    gate.Calls = 0;
                    float[] expected = targets.Select(target => service.ProjectDetailedStat(context, target, basis).Value).ToArray();
                    gate.Calls = 0;
                    float[] actual = service.ProjectDetailedStatValuesForRead(context, targets, basis, projector.CreateReadProjection(actor));
                    Require(actual.SequenceEqual(expected), "Numeric context batch changed scalar values: " + name);
                    Require(gate.Calls == contextReads, "Numeric context was not created only when required: " + name);
                    cases.Add(new JObject { ["case"] = name, ["baseValue"] = basis, ["contextReads"] = gate.Calls, ["values"] = new JArray(actual) });
                }
            }
            Check("empty bindings", 0);
            bindings.Add(new GameplayEffectBinding { bindingId = "comfort", definition = comfort, value = 2f });
            bindings.Add(new GameplayEffectBinding { bindingId = "safe", definition = safe, value = 3f });
            Check("unconditional", 0);
            bindings[1].condition = condition;
            Check("inactive condition", 1);
            gate.FixedCold = true;
            Check("active condition", 1);
            gate.Calls = 0; gate.RejectOn = 1;
            bool requiredContextRejected = false;
            try { service.ProjectDetailedStatValuesForRead(context, targets, 0f, projector.CreateReadProjection(actor)); }
            catch (InvalidOperationException error) when (error.Message == "controlled-thermal-context-rejected") { requiredContextRejected = true; }
            Require(requiredContextRejected, "Required context failure was hidden.");
            bindings[1].condition = null; gate.Calls = 0;
            Require(service.ProjectDetailedStatValuesForRead(context, targets, 0f, projector.CreateReadProjection(actor)).SequenceEqual(new[] { 2f, 3f })
                && gate.Calls == 0, "Unconditional projection read an unused rejected context.");
            gate.RejectOn = 0; equipment.Reject = true;
            bool sourceRejected = false;
            try { service.ProjectDetailedStatValuesForRead(context, targets, 0f, projector.CreateReadProjection(actor)); }
            catch (InvalidOperationException error) when (error.Message == "controlled-thermal-source-rejected") { sourceRejected = true; }
            Require(sourceRejected, "Source collection failure was hidden.");
            equipment.Reject = false;
            bool foreignReadRejected = false;
            try { service.ProjectDetailedStatValuesForRead(context, targets, 0f, projector.CreateReadProjection(other)); }
            catch (ArgumentException) { foreignReadRejected = true; }
            Require(foreignReadRejected, "Foreign actor read was accepted.");
            Require(service.ProjectDetailedStatValuesForRead(context, Array.Empty<string>(), 0f, projector.CreateReadProjection(actor)).Length == 0,
                "Empty targets changed.");
            return new JObject { ["passed"] = true, ["cases"] = cases, ["requiredContextRejected"] = requiredContextRejected,
                ["sourceRejected"] = sourceRejected, ["foreignReadRejected"] = foreignReadRejected, ["unusedContextSkipped"] = true };
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(host); UnityEngine.Object.DestroyImmediate(otherHost);
            UnityEngine.Object.DestroyImmediate(condition); UnityEngine.Object.DestroyImmediate(comfort); UnityEngine.Object.DestroyImmediate(safe);
        }
    }

    internal static JObject VerifyControlled()
    {
        var host = new GameObject("QA thermal explicit read"); host.SetActive(false);
        var otherHost = new GameObject("QA thermal foreign actor"); otherHost.SetActive(false);
        var cold = ScriptableObject.CreateInstance<GameplayEffectConditionDefinitionSO>();
        var comfortDefinition = ScriptableObject.CreateInstance<GameplayEffectDefinitionSO>();
        var safeDefinition = ScriptableObject.CreateInstance<GameplayEffectDefinitionSO>();
        try
        {
            CharacterActor actor = host.AddComponent<CharacterActor>(), other = otherHost.AddComponent<CharacterActor>();
            // Detached effect-only hosts: skip gameplay bootstrap while keeping
            // the real ability query's empty component cache available.
            foreach (CharacterActor detached in new[] { actor, other })
            {
                typeof(CharacterActor).GetField("runtimeStateInitialized", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(detached, true);
                typeof(CharacterActor).GetField("abilityCache", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(detached, detached.GetComponent<CharacterAbilityCache>());
            }
            cold.Configure(1, "temperature:cold", "QA");
            comfortDefinition.Configure(1, "qa:thermal:comfort", CharacterThermalGameplayEffectProjection.ComfortMinimumOffsetTarget,
                GameplayEffectOperation.AddFlat, default, GameplayEffectSourceKind.Equipment, GameplayEffectStackingPolicy.StackAll, -100f, 100f);
            safeDefinition.Configure(1, "qa:thermal:safe", CharacterThermalGameplayEffectProjection.SafeMinimumOffsetTarget,
                GameplayEffectOperation.AddFlat, default, GameplayEffectSourceKind.Equipment, GameplayEffectStackingPolicy.StackAll, -100f, 100f);
            var bindings = new[] {
                new GameplayEffectBinding { bindingId = "comfort", definition = comfortDefinition, value = 2f },
                new GameplayEffectBinding { bindingId = "safe", definition = safeDefinition, condition = cold, value = 3f } };
            var equipment = new Equipment(bindings);
            var projector = Projector(equipment); var gate = new EnvironmentGate();
            var service = Service(projector, gate); var context = new CharacterStatsProjectionContext(actor, null, 100f, 0f);
            int checks = 0;
            string Run(bool shared, int rejectOnContext = 0)
            {
                gate.Calls = 0; gate.RejectOn = rejectOnContext;
                var profile = new ThermalProtectionProfile { comfortMinimumOffset = 7f, safeMinimumOffset = 11f };
                var read = shared ? projector.CreateReadProjection(actor) : null;
                return CaptureProfile(profile, () => {
                    profile.comfortMinimumOffset += shared
                        ? service.ProjectDetailedStatForRead(context, CharacterThermalGameplayEffectProjection.ComfortMinimumOffsetTarget, 0f, read).Value
                        : service.ProjectDetailedStat(context, CharacterThermalGameplayEffectProjection.ComfortMinimumOffsetTarget, 0f).Value;
                    profile.safeMinimumOffset += shared
                        ? service.ProjectDetailedStatForRead(context, CharacterThermalGameplayEffectProjection.SafeMinimumOffsetTarget, 0f, read).Value
                        : service.ProjectDetailedStat(context, CharacterThermalGameplayEffectProjection.SafeMinimumOffsetTarget, 0f).Value;
                });
            }
            equipment.Calls = 0; string expected = Run(false); Require(equipment.Calls == 2 && gate.Calls == 2, "Original fixture did not observe two contexts/sources.");
            equipment.Calls = 0; string actual = Run(true); Require(actual == expected && equipment.Calls == 1 && gate.Calls == 2, "Shared source changed independent conditions or source bound."); checks++;
            Require(expected.EndsWith("|" + string.Join(",", Bits(new ThermalProtectionProfile { comfortMinimumOffset = 9f, safeMinimumOffset = 14f })), StringComparison.Ordinal), "Controlled thermal condition values were not exercised."); checks++;
            Require(Run(false, 2) == Run(true, 2), "Safe-context error changed the already-applied comfort profile."); checks++;
            Require(Run(false, 1) == Run(true, 1), "First-context rejection changed profile/error."); checks++;
            gate.RejectOn = 0;
            bindings[0].value = 5f;
            Require(Run(false) == Run(true), "A new read retained old binding values."); checks++;
            equipment.Reject = true;
            Require(Run(false) == Run(true), "A warm cache hid newly rejected source input."); checks++;
            equipment.Reject = false;

            var readForActor = projector.CreateReadProjection(actor);
            string wrongActor = Capture(() => service.ProjectDetailedStatForRead(new CharacterStatsProjectionContext(other, null, 100f, 0f),
                CharacterThermalGameplayEffectProjection.ComfortMinimumOffsetTarget, 0f, readForActor).Value);
            Require(wrongActor.StartsWith("error:System.ArgumentException|read|", StringComparison.Ordinal), "Foreign actor read was accepted."); checks++;
            Require(Capture(() => service.ProjectDetailedStatForRead(context,
                CharacterThermalGameplayEffectProjection.ComfortMinimumOffsetTarget, 0f, null).Value)
                .StartsWith("error:System.ArgumentNullException|read|", StringComparison.Ordinal), "Missing detailed-stat read was accepted."); checks++;
            var alternateEquipment = new Equipment(bindings); var alternateGate = new EnvironmentGate();
            var alternateService = Service(Projector(alternateEquipment), alternateGate);
            equipment.Calls = 0; alternateGate.Calls = 0;
            var untouchedRead = projector.CreateReadProjection(actor);
            alternateService.ProjectDetailedStatForRead(context, CharacterThermalGameplayEffectProjection.ComfortMinimumOffsetTarget, 0f, untouchedRead);
            alternateService.ProjectDetailedStatForRead(context, CharacterThermalGameplayEffectProjection.SafeMinimumOffsetTarget, 0f, untouchedRead);
            Require(equipment.Calls == 0 && alternateEquipment.Calls == 2 && alternateGate.Calls == 2, "Alternate projector consumed the wrong source owner."); checks++;

            bool inside = false; int nested = 0;
            gate.OnRead = () => {
                if (inside) return;
                inside = true;
                try
                {
                    var inner = projector.CreateReadProjection(other);
                    service.ProjectDetailedStatForRead(new CharacterStatsProjectionContext(other, null, 100f, 0f),
                        CharacterThermalGameplayEffectProjection.ComfortMinimumOffsetTarget, 1f, inner); nested++;
                }
                finally { inside = false; }
            };
            Require(Run(false) == Run(true) && nested == 4, "Nested detailed read changed outer values or shared active storage."); checks++;
            gate.OnRead = null;
            var missingFactory = new MissingReadPerformance(); var unchanged = new ThermalProtectionProfile();
            string missingRead = CaptureProfile(unchanged, () => CharacterThermalGameplayEffectProjection.Apply(actor, unchanged, missingFactory));
            Require(missingRead.StartsWith("error:System.InvalidOperationException||Thermal performance read factory returned no read.", StringComparison.Ordinal)
                && Bits(unchanged).SequenceEqual(Bits(new ThermalProtectionProfile())) && missingFactory.BatchCalls == 0,
                "Broken explicit-read factory was hidden or partially changed profile."); checks++;
            foreach (CharacterActor guardedActor in new[] { actor, null })
                foreach (ThermalProtectionProfile guardedProfile in new[] { new ThermalProtectionProfile(), null })
                {
                    string a = CaptureProfile(guardedProfile, () => ThermalReadProjectionReference.Apply(guardedActor, guardedProfile, null));
                    string b = CaptureProfile(guardedProfile, () => CharacterThermalGameplayEffectProjection.Apply(guardedActor, guardedProfile, null));
                    Require(a == b, "Thermal guards changed null/error order."); checks++;
                }
            PerformanceReadBatchDebugScenarios.VerifyForBatch();
            return new JObject { ["status"] = "PASS_THERMAL_READ_CONTROLLED", ["boundaries"] = checks,
                ["old_detailed_source_collections"] = 2, ["new_detailed_source_collections"] = 1,
                ["conditions_still_per_call"] = true, ["safe_failure_partial_profile_preserved"] = true,
                ["foreign_actor_rejected"] = true, ["foreign_projector_original_owner_preserved"] = true,
                ["nested_and_next_read_isolation"] = true, ["existing_read_lifetime_passed"] = true,
                ["full_actual_apply_and_allocation_pending"] = true };
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(cold); UnityEngine.Object.DestroyImmediate(comfortDefinition);
            UnityEngine.Object.DestroyImmediate(safeDefinition); UnityEngine.Object.DestroyImmediate(host); UnityEngine.Object.DestroyImmediate(otherHost);
        }
    }

    internal static JObject VerifyActual(IObjectResolver container, IReadOnlyList<CharacterActor> actors)
    {
        var query = container.Resolve<ICharacterPerformanceQuery>();
        Require(query is ICharacterPerformanceReadProjectionQuery, "Production performance query has no explicit source read.");
        var shared = (ICharacterPerformanceReadProjectionQuery)query;
        int compared = 0, failures = 0;
        foreach (CharacterActor actor in actors.Take(2))
        {
            // Normalize existing query preparation equally before owner-state checks.
            ThermalReadProjectionReference.Apply(actor, new ThermalProtectionProfile(), query);
            CharacterThermalGameplayEffectProjection.Apply(actor, new ThermalProtectionProfile(), query);
            foreach (float initial in new[] { 0f, BitConverter.Int32BitsToSingle(int.MinValue), float.Epsilon, 1f, -5f, float.NaN, float.PositiveInfinity, float.NegativeInfinity })
            {
                var template = new ThermalProtectionProfile { comfortMinimumOffset = initial, comfortMaximumOffset = -initial,
                    safeMinimumOffset = initial, safeMaximumOffset = -initial, coldExposureMultiplier = initial, heatExposureMultiplier = -initial };
                CompareApply(actor, template, query); compared++;
            }
            var legacy = new LegacyPerformance(query);
            CompareApply(actor, new ThermalProtectionProfile(), legacy); Require(legacy.BatchCalls == 2, "Legacy query compatibility did not use original public batch."); compared++;
            legacy.Reject = true; CompareApply(actor, new ThermalProtectionProfile(), legacy); compared++; failures++;
            legacy.Reject = false; legacy.ShortResult = true;
            CompareApply(actor, new ThermalProtectionProfile(), legacy); compared++; failures++;

            foreach (string[] ids in new[] { (string[])null, Array.Empty<string>(), Formulas, new[] { Formulas[0], "qa:missing-thermal-later" } })
                foreach (float factor in new[] { -1f, float.NaN, 0f, 1f, 2f })
                {
                    var context = new CharacterPerformanceEvaluationContext { ContextFactor = factor,
                        GameplayEffectContext = new GameplayEffectContext(new[] { "temperature:cold", "qa:thermal-read" }) };
                    string expected = Capture(() => Fingerprint(query.EvaluateManyValues(actor, ids, context)));
                    string actual = Capture(() => Fingerprint(shared.EvaluateManyValuesForRead(actor, ids, shared.CreateReadProjection(actor), context)));
                    Require(actual == expected, "Explicit performance read changed full value/error metadata."); compared++;
                    if (expected.StartsWith("error:", StringComparison.Ordinal)) failures++;
                }
            var foreign = Projector(new Equipment(Array.Empty<GameplayEffectBinding>())).CreateReadProjection(actor);
            Require(Capture(() => Fingerprint(shared.EvaluateManyValuesForRead(actor, Formulas, foreign))).StartsWith("error:System.ArgumentException|sharedRead|", StringComparison.Ordinal), "Performance accepted foreign projector token."); compared++;
            Require(Capture(() => Fingerprint(shared.EvaluateManyValuesForRead(actor, Formulas, null))).StartsWith("error:System.ArgumentNullException|read|", StringComparison.Ordinal), "Performance accepted missing explicit read."); compared++;
            string ownerBefore = JsonConvert.SerializeObject(actor.Stats.CaptureMoodDeliveryTransactionState());
            var profile = new ThermalProtectionProfile(); CharacterThermalGameplayEffectProjection.Apply(actor, profile, query);
            Require(JsonConvert.SerializeObject(actor.Stats.CaptureMoodDeliveryTransactionState()) == ownerBefore,
                "Thermal read changed normalized stats/mood/rest owner state."); compared++;
        }
        var sampleActor = actors[0];
        Action before = () => Consume(sampleActor, query, false);
        Action after = () => Consume(sampleActor, query, true);
        for (int warm = 0; warm < 16; warm++) { before(); after(); }
        var timings = new JArray();
        for (int pair = 0; pair < 8; pair++)
            for (int turn = 0; turn < 2; turn++)
            {
                bool current = (turn == 0) == ((pair & 1) == 0); int gc = GC.CollectionCount(0);
                long started = System.Diagnostics.Stopwatch.GetTimestamp();
                for (int call = 0; call < 16; call++) if (current) after(); else before();
                double ms = (System.Diagnostics.Stopwatch.GetTimestamp() - started) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                timings.Add(new JObject { ["pair"] = pair, ["variant"] = current ? "shared" : "b39-original", ["calls"] = 16, ["ms"] = ms, ["gen0"] = GC.CollectionCount(0) - gc });
            }
        return new JObject { ["status"] = "PASS_THERMAL_READ_ACTUAL", ["comparisons"] = compared, ["matched_failures"] = failures,
            ["actors"] = Math.Min(2, actors.Count), ["all_profile_fields_and_float_bits"] = true,
            ["legacy_and_partial_failure_checked"] = true, ["normalized_stats_mood_rest_owner_unchanged"] = true,
            ["cpu_timings"] = timings, ["allocationMeasured"] = false,
            ["scope"] = "Frozen B39 full Apply reference, real actor/context/query. No global FPS claim. Raw paired allocation separate; original120frame gate remains required." };
    }

    internal static Action CreateRawProbe(CharacterActor actor, ICharacterPerformanceQuery query)
    {
        CompareApply(actor, new ThermalProtectionProfile(), query);
        for (int i = 0; i < 16; i++) { Consume(actor, query, false); Consume(actor, query, true); }
        bool reverse = false;
        return () => {
            for (int i = 0; i < 5; i++) if (reverse) { Run(true); Run(false); } else { Run(false); Run(true); }
            reverse = !reverse;
        };
        void Run(bool current)
        {
            if (current) { using (After.Auto()) Consume(actor, query, true); }
            else { using (Before.Auto()) Consume(actor, query, false); }
        }
    }

    private static void Consume(CharacterActor actor, ICharacterPerformanceQuery query, bool current)
    {
        var profile = new ThermalProtectionProfile();
        if (current) CharacterThermalGameplayEffectProjection.Apply(actor, profile, query);
        else ThermalReadProjectionReference.Apply(actor, profile, query);
        consumed = unchecked(consumed + BitConverter.SingleToInt32Bits(profile.comfortMinimumOffset)
            + BitConverter.SingleToInt32Bits(profile.safeMinimumOffset) + BitConverter.SingleToInt32Bits(profile.coldExposureMultiplier)
            + BitConverter.SingleToInt32Bits(profile.heatExposureMultiplier));
    }
    private static void CompareApply(CharacterActor actor, ThermalProtectionProfile template, ICharacterPerformanceQuery query)
    {
        var first = template.Clone(); var second = template.Clone();
        string expected = CaptureProfile(first, () => ThermalReadProjectionReference.Apply(actor, first, query));
        string actual = CaptureProfile(second, () => CharacterThermalGameplayEffectProjection.Apply(actor, second, query));
        Require(actual == expected, "Thermal Apply value/float bits/partial profile/error differs from B39.");
    }
    private static int[] Bits(ThermalProtectionProfile profile) => profile == null ? Array.Empty<int>() : new[] {
        profile.comfortMinimumOffset, profile.comfortMaximumOffset, profile.safeMinimumOffset, profile.safeMaximumOffset,
        profile.coldExposureMultiplier, profile.heatExposureMultiplier }.Select(BitConverter.SingleToInt32Bits).ToArray();
    private static string CaptureProfile(ThermalProtectionProfile profile, Action run) => Capture(() => { run(); return "ok"; }) + "|" + string.Join(",", Bits(profile));
    private static string Capture(Func<object> read)
    { try { return "value:" + read(); } catch (Exception error) { return "error:" + error.GetType().FullName + "|" + (error as ArgumentException)?.ParamName + "|" + error.Message; } }
    private static string Fingerprint(IReadOnlyList<CharacterPerformanceSnapshot> values) => JsonConvert.SerializeObject(values.Select(value => new {
        value.FormulaId, value.DisplayName, value.ResultChannel, value.IsApplicable, value.Failure,
        bits = new[] { value.BaseValue, value.FunctionalCapacityFactor, value.ProficiencyFactor, value.GameplayEffectFactor,
            value.ContextFactor, value.Value, value.WeightedCapacityValue, value.BottleneckCap }.Select(BitConverter.SingleToInt32Bits),
        value.Contributions }));
    private static CharacterDerivedStatsSnapshotProjector Projector(Equipment equipment) => new(new Content(), equipment,
        new Transient(), new ExtremeTraitRuntime(new CharacterIdentityStateStore()), new Clock());
    private static CharacterStatsProjectionService Service(CharacterDerivedStatsSnapshotProjector projector, EnvironmentGate gate)
    {
        var service = (CharacterStatsProjectionService)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(CharacterStatsProjectionService));
        typeof(CharacterStatsProjectionService).GetField("sharedEffects", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(service, projector);
        typeof(CharacterStatsProjectionService).GetField("environmentStatus", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(service, gate);
        return service;
    }
    private sealed class Equipment : ICharacterEquipmentGameplayEffectSourceQuery, IGameplayEffectSource
    {
        internal int Calls; internal bool Reject;
        internal Equipment(IReadOnlyList<GameplayEffectBinding> effects) { Effects = effects; }
        public GameplayEffectSourceRef SourceRef => new(GameplayEffectSourceKind.Equipment, "qa:thermal-equipment");
        public IReadOnlyList<GameplayEffectBinding> Effects { get; }
        public IReadOnlyList<IGameplayEffectSource> GetEquipmentSources(CharacterActor actor)
        { Calls++; if (Reject) throw new InvalidOperationException("controlled-thermal-source-rejected"); return new IGameplayEffectSource[] { this }; }
    }
    private sealed class EnvironmentGate : ICharacterEnvironmentStatusQuery
    {
        internal int Calls, RejectOn; internal Action OnRead; internal bool? FixedCold;
        public CharacterEnvironmentExposure GetExposure(CharacterId id)
        { Calls++; if (Calls == RejectOn) throw new InvalidOperationException("controlled-thermal-context-rejected"); OnRead?.Invoke(); return new CharacterEnvironmentExposure { coldExposure = (FixedCold ?? (Calls >= 2)) ? 1f : 0f }; }
        public bool TryGetLightAdaptation(CharacterId id, out CharacterLightAdaptationSnapshot snapshot) { snapshot = default; return false; }
        public EnvironmentalExposureBand GetPhysiologicalBand(CharacterId id) => default;
        public EnvironmentalExposureBand GetVisualBand(CharacterId id) => default;
        public float GetWorkSpeedMultiplier(CharacterId id) => 1f;
        public float GetPrecisionWorkSpeedMultiplier(CharacterId id) => 1f;
        public float GetMoveSpeedMultiplier(CharacterId id) => 1f;
        public float GetAccuracyPenaltyPoints(CharacterId id) => 0f;
    }
    private sealed class Content : IGameContentDefinitionSource
    { public IReadOnlyList<T> GetAll<T>() where T : ScriptableObject => Array.Empty<T>(); public T RequireSingle<T>() where T : ScriptableObject => throw new InvalidOperationException("No controlled authored singleton."); }
    private sealed class Transient : ICharacterTransientGameplayEffectSourceQuery
    { public IReadOnlyList<IGameplayEffectSource> GetStatusSources(CharacterActor actor) => Array.Empty<IGameplayEffectSource>(); public IReadOnlyList<IGameplayEffectSource> GetCompletedResearchSources(CharacterActor actor) => Array.Empty<IGameplayEffectSource>(); }
    private sealed class Clock : IGameClock
    { public float DeltaTime => 0f; public float Time => 0f; public int FrameCount => 0; public bool IsPaused => false; }
    private class LegacyPerformance : ICharacterPerformanceQuery
    {
        private readonly ICharacterPerformanceQuery inner;
        internal int BatchCalls; internal bool Reject, ShortResult;
        internal LegacyPerformance(ICharacterPerformanceQuery inner) { this.inner = inner; }
        public IReadOnlyList<CharacterPerformanceSnapshot> EvaluateManyValues(CharacterActor actor, IReadOnlyList<string> ids, CharacterPerformanceEvaluationContext context = null)
        { BatchCalls++; if (Reject) throw new InvalidOperationException("controlled-legacy-thermal-batch"); if (ShortResult) return new[] { new CharacterPerformanceSnapshot { Value = 2f } }; return inner.EvaluateManyValues(actor, ids, context); }
        public CharacterFunctionalCapacitySnapshot GetFunctionalCapacities(CharacterActor actor) => inner.GetFunctionalCapacities(actor);
        public CharacterPerformanceSnapshot Evaluate(CharacterActor actor, string id, float factor = 1f, GameplayEffectContext context = null) => inner.Evaluate(actor, id, factor, context);
        public CharacterPerformanceSnapshot Evaluate(CharacterActor actor, string id, CharacterPerformanceEvaluationContext context) => inner.Evaluate(actor, id, context);
        public CharacterPerformanceSnapshot EvaluateWork(CharacterActor actor, WorkTypeId id, CharacterPerformanceResultChannel channel, CharacterPerformanceEvaluationContext context) => inner.EvaluateWork(actor, id, channel, context);
        public IReadOnlyList<CharacterPerformanceSnapshot> EvaluateDomain(CharacterActor actor, CharacterPerformanceFormulaDomain domain) => inner.EvaluateDomain(actor, domain);
        public IReadOnlyList<CharacterPerformanceSnapshot> EvaluateMany(CharacterActor actor, IReadOnlyList<string> ids, CharacterPerformanceEvaluationContext context = null) => inner.EvaluateMany(actor, ids, context);
    }
    private sealed class MissingReadPerformance : LegacyPerformance, ICharacterPerformanceReadProjectionQuery
    {
        internal MissingReadPerformance() : base(null) { }
        CharacterDerivedStatsSnapshotProjector.ReadProjection ICharacterPerformanceReadProjectionQuery.CreateReadProjection(CharacterActor actor) => null;
        public bool OwnsReadProjection(CharacterDerivedStatsSnapshotProjector.ReadProjection read) => false;
        public CharacterFunctionalCapacitySnapshot GetFunctionalCapacitiesValuesForRead(CharacterActor actor,
            CharacterDerivedStatsSnapshotProjector.ReadProjection read) => throw new NotSupportedException();
        public CharacterPerformanceSnapshot EvaluateValueForRead(CharacterActor actor, string id,
            CharacterPerformanceEvaluationContext context, CharacterFunctionalCapacitySnapshot capacities,
            CharacterDerivedStatsSnapshotProjector.ReadProjection read) => throw new NotSupportedException();
        public CharacterPerformanceSnapshot EvaluateWorkValueForRead(CharacterActor actor, WorkTypeId id,
            CharacterPerformanceResultChannel channel, CharacterPerformanceEvaluationContext context,
            CharacterFunctionalCapacitySnapshot capacities,
            CharacterDerivedStatsSnapshotProjector.ReadProjection read) => throw new NotSupportedException();
        IReadOnlyList<CharacterPerformanceSnapshot> ICharacterPerformanceReadProjectionQuery.EvaluateManyValuesForRead(CharacterActor actor,
            IReadOnlyList<string> ids, CharacterDerivedStatsSnapshotProjector.ReadProjection read, CharacterPerformanceEvaluationContext context) =>
            throw new InvalidOperationException("Broken factory must be rejected before evaluation.");
        GameplayEffectProjectionResult ICharacterPerformanceReadProjectionQuery.ProjectGameplayEffectValueForRead(CharacterActor actor,
            string targetId, float baseValue, CharacterDerivedStatsSnapshotProjector.ReadProjection read, GameplayEffectContext context, bool includeTrace) =>
            throw new InvalidOperationException("Broken factory must be rejected before evaluation.");
    }
    private static void Require(bool value, string message) { if (!value) throw new InvalidOperationException(message); }
}
#endif
