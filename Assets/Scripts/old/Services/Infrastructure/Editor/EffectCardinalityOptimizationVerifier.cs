#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using DungeonStory.Foundation;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Unity.Profiling;
using UnityEngine;
using VContainer;

internal static class EffectCardinalityOptimizationVerifier
{
    internal const string Prefix = "Audit.EffectCardinality.";
    internal static readonly string[] Names = { Prefix + "Empty.Before", Prefix + "Empty.After", Prefix + "Suppressed.Before", Prefix + "Suppressed.After",
        Prefix + "Single.Before", Prefix + "Single.After", Prefix + "Multi.Before", Prefix + "Multi.After", Prefix + "Actual.Before", Prefix + "Actual.After" };
    private static readonly ProfilerMarker[] Markers = Names.Select(name => new ProfilerMarker(name)).ToArray();
    private static readonly ProfilerMarker Setup = new(Prefix + "Setup");
    private const string Target = GameplayEffectTargetIds.MoveSpeed;
    private static long consumed;

    internal static JObject VerifyControlled()
    {
        var definition = ScriptableObject.CreateInstance<GameplayEffectDefinitionSO>();
        var unrelated = ScriptableObject.CreateInstance<GameplayEffectDefinitionSO>();
        var condition = ScriptableObject.CreateInstance<GameplayEffectConditionDefinitionSO>();
        int comparisons = 0, exceptions = 0;
        float[] numbers = { 0f, BitConverter.Int32BitsToSingle(int.MinValue), float.Epsilon, -float.Epsilon,
            BitConverter.Int32BitsToSingle(0x00800000), BitConverter.Int32BitsToSingle(unchecked((int)0x80800000)), 1f, -1f, float.MaxValue, float.MinValue, 1e30f, -1e-30f };
        float[] authored = { -1f, -0f, 0f, float.Epsilon, .25f, 1f, float.MaxValue, float.NaN };
        try
        {
            condition.Configure(1, "condition:qa-cardinality", "QA"); Configure(unrelated, GameplayEffectTargetIds.MaximumMana, default, default);
            foreach (GameplayEffectOperation operation in Enum.GetValues(typeof(GameplayEffectOperation)))
                foreach (GameplayEffectStackingPolicy policy in Enum.GetValues(typeof(GameplayEffectStackingPolicy)))
                {
                    Configure(definition, Target, operation, policy);
                    foreach (float number in numbers) foreach (float magnitude in authored)
                    {
                        Check(Target, number, (log, _) => new[] { new Source(log, "one", new[] { Binding(definition, magnitude, "one") }) });
                        Check(Target, number, (log, _) => new[] { new Source(log, "inactive", new[] { Binding(definition, magnitude, "one", condition) }) });
                        Check(Target, number, (log, _) => new[] { new Source(log, "duplicate", new[] { Binding(definition, magnitude, "one"), Binding(definition, .5f, "one") }) });
                        Check(Target, number, (log, _) => new[] { new Source(log, "invalid-extra", new[] { Binding(definition, magnitude, "one"), Binding(definition, 1f, "") }) });
                        Check(Target, number, (log, _) => new[] { new Source(log, "two", new[] { Binding(definition, magnitude, "one"), Binding(definition, .5f, "two") }) });
                    }
                }
            Configure(definition, Target, GameplayEffectOperation.AddFlat, GameplayEffectStackingPolicy.StackAll);
            var sanity = CharacterGameplayEffectProjector.Resolve(Target, 2.5f, new[] { new Source(null, "sanity", new[] { Binding(definition, .75f, "one") }) });
            Require(sanity.Value == 3.25f && sanity.Contributions.Count == 1 && !sanity.Contributions[0].Suppressed, "Single effect sanity did not apply.");
            foreach (float number in numbers)
            {
                Check(Target, number, (log, _) => null);
                Check(" " + Target + " ", number, (log, _) => new IGameplayEffectSource[] { null, new Source(log, "unrelated", new[] { Binding(unrelated, 1f, "other") }) });
                Check(Target, number, (log, _) => new[] { new Source(log, "mixed", new[] { null, new GameplayEffectBinding(), Binding(definition, 1f, ""), Binding(definition, .75f, "active") }) });
                Check(Target, number, (log, current) => new[] { new Source(log, "nested", new[] { Binding(definition, .75f, "active") }) {
                    OnEffects = () => log.Add("nested:" + BitConverter.SingleToInt32Bits(Resolve(current, Target, number, null, null).Value)) } });
            }
            foreach (bool reverse in new[] { false, true })
                Check(Target, 1f, (log, _) => {
                    IGameplayEffectSource[] list = { new Source(log, "a:b", new[] { Binding(definition, .25f, "c") }), new Source(log, "a", new[] { Binding(definition, .75f, "b:c") }) };
                    return reverse ? list.Reverse() : list;
                });
            foreach (GameplayEffectOperation operation in Enum.GetValues(typeof(GameplayEffectOperation)))
                foreach (GameplayEffectStackingPolicy policy in Enum.GetValues(typeof(GameplayEffectStackingPolicy)))
                    Check(Target, 1f, (log, _) => new[] {
                        new Source(log, "before-mutation", new[] { Binding(definition, .75f, "active") }),
                        new Source(log, "late-mutation", Array.Empty<GameplayEffectBinding>()) { OnEffects = () => Configure(definition, Target, operation, policy) } },
                        () => Configure(definition, Target, GameplayEffectOperation.AddFlat, GameplayEffectStackingPolicy.StackAll));
            foreach (float bound in new[] { -0f, 0f, -100f, 100f, float.NaN, float.PositiveInfinity })
                Check(Target, -0f, (log, _) => new[] {
                    new Source(log, "bounds", new[] { Binding(definition, .75f, "active") }),
                    new Source(log, "late-bounds", Array.Empty<GameplayEffectBinding>()) { OnEffects = () => definition.Configure(1, "qa:cardinality", Target,
                        GameplayEffectOperation.AddFlat, default, GameplayEffectSourceKind.All, GameplayEffectStackingPolicy.StackAll, bound, bound) } },
                    () => Configure(definition, Target, GameplayEffectOperation.AddFlat, GameplayEffectStackingPolicy.StackAll));
            Configure(definition, Target, default, default);
            var error = new InvalidOperationException("qa:cardinality-getter");
            Check(Target, 1f, (log, _) => new[] { new Source(log, "ref-error", null) { RefError = error } });
            Check(Target, 1f, (log, _) => new[] { new Source(log, "effects-error", null) { EffectsError = error } });
            Check(Target, 1f, (log, _) => ThrowAfter(log, new Source(log, "then-throw", new[] { Binding(definition, .75f, "active") }), error));
            foreach (string target in new[] { (string)null, "", " " })
                Check(target, 1f, (log, _) => new[] { new Source(log, "must-not-read", null) { RefError = error } });
            foreach (float number in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity })
                Check(Target, number, (log, _) => new[] { new Source(log, "must-not-read", null) { EffectsError = error } });
            foreach (int activeCount in new[] { 0, 1, 2 }) foreach (bool reverse in new[] { false, true })
                Check(Target, 1f, (log, _) => {
                    var bindings = Enumerable.Range(0, 63).Select(i => Binding(definition, .25f, "suppressed-" + i, condition))
                        .Concat(new[] { Binding(definition, .5f, "active-first", activeCount >= 1 ? null : condition),
                            Binding(definition, .75f, "active-last", activeCount >= 2 ? null : condition) }).ToArray();
                    return new[] { new Source(log, "late-active", reverse ? bindings.Reverse().ToArray() : bindings) };
                });
            Configure(definition, Target, GameplayEffectOperation.AddFlat, GameplayEffectStackingPolicy.StackAll);
            foreach (GameplayEffectStackingPolicy policy in new[] { GameplayEffectStackingPolicy.StackAll,
                GameplayEffectStackingPolicy.HighestMagnitude, GameplayEffectStackingPolicy.UniquePerSource })
                foreach (bool sameEffectId in new[] { false, true }) foreach (bool reverse in new[] { false, true })
                {
                    unrelated.Configure(1, sameEffectId ? definition.EffectId : "effect:qa-other", Target, GameplayEffectOperation.Multiply,
                        default, GameplayEffectSourceKind.All, policy, -100f, 100f);
                    Check(Target, 2f, (log, _) => {
                        IGameplayEffectSource[] list = { new Source(log, "b", new[] { Binding(definition, .25f, "same") }),
                            new Source(log, "a", new[] { Binding(unrelated, .5f, "same") }) };
                        return reverse ? list.Reverse() : list;
                    });
                }
            var cpu = new JObject();
            foreach (string shape in new[] { "Empty", "Suppressed", "Single", "Multi" })
            {
                using var fixture = new QuietFixture(shape);
                cpu[shape] = Measure(() => Consume(false, Target, 1f, fixture.Sources, fixture.Context), () => Consume(true, Target, 1f, fixture.Sources, fixture.Context), 64);
            }
            return new JObject { ["status"] = "PASS_EFFECT_CARDINALITY_CONTROLLED", ["comparisons"] = comparisons, ["matched_errors"] = exceptions,
                ["single_sanity_applied"] = true, ["all_operation_stacking_float_trace_source_boundaries"] = true,
                ["source_getter_enumeration_order_preserved"] = true, ["legacy_delimiter_duplicate_semantics"] = true,
                ["late_definition_mutations"] = true, ["fixture_cpu"] = cpu, ["allocationMeasured"] = false,
                ["b56_full_reference_compared"] = true, ["late_active_boundaries"] = 6, ["scan_cpu"] = MeasureScan(),
                ["mixed_definition_policy_boundaries"] = 12,
                ["scope"] = "Frozen complete B55 and B56 resolvers. Original source enumeration/getters/validation/conditions/duplicates retained; active count capped at2during collection, no separate contribution scan. All-active-StackAll skips only no-op selection grouping/sorting; any other active policy uses the original body. Original ordered operations and singleton calculation retained." };
        }
        finally { UnityEngine.Object.DestroyImmediate(definition); UnityEngine.Object.DestroyImmediate(unrelated); UnityEngine.Object.DestroyImmediate(condition); }

        void Check(string target, float value, Func<List<string>, bool, IEnumerable<IGameplayEffectSource>> factory, Action prepare = null)
        {
            var firstLog = new List<string>(); var secondLog = new List<string>(); var thirdLog = new List<string>();
            prepare?.Invoke(); string before = Capture(() => View(Resolve(false, target, value, factory(firstLog, false), null)));
            prepare?.Invoke(); string after = Capture(() => View(Resolve(true, target, value, factory(secondLog, true), null)));
            prepare?.Invoke(); string scan = Capture(() => View(EffectCardinalityB56Reference.Resolve(target, value, factory(thirdLog, false), null)));
            Require(before == after && before == scan && firstLog.SequenceEqual(secondLog) && firstLog.SequenceEqual(thirdLog), "Cardinality changed value/bits/trace/error/getter order.");
            comparisons++; if (before.StartsWith("error:")) exceptions++;
        }
    }

    internal static JObject VerifyActual(IObjectResolver services, IReadOnlyList<CharacterActor> actors)
    {
        var projector = services.Resolve<CharacterDerivedStatsSnapshotProjector>(); int comparisons = 0, single = 0, inactive = 0, multi = 0;
        foreach (var actor in actors.Take(2))
        {
            var sources = projector.CollectSources(actor).ToArray(); var targets = Targets(sources);
            string owner = JsonConvert.SerializeObject(new { actor.Progression.GrowthState, acquired = actor.Progression.CaptureAcquiredTraitState(), mood = actor.Stats.CaptureMoodDeliveryTransactionState() });
            var active = new GameplayEffectContext(sources.SelectMany(s => s.Effects ?? Array.Empty<GameplayEffectBinding>()).Where(b => b?.condition != null).Select(b => b.condition.ConditionId));
            foreach (var list in new[] { sources, sources.Reverse().ToArray() })
                foreach (var context in new[] { new GameplayEffectContext(), active })
                    foreach (string target in targets) foreach (float value in new[] { -0f, 0f, 1f, 10f })
                    {
                        var before = Resolve(false, target, value, list, context); var after = Resolve(true, target, value, list, context);
                        var scan = EffectCardinalityB56Reference.Resolve(target, value, list, context);
                        Require(View(before) == View(after) && View(before) == View(scan), "Actual source contribution changed."); comparisons++;
                        int count = before.Contributions.Count(c => !c.Suppressed); if (count == 0) inactive++; else if (count == 1) single++; else multi++;
                    }
            Require(owner == JsonConvert.SerializeObject(new { actor.Progression.GrowthState, acquired = actor.Progression.CaptureAcquiredTraitState(), mood = actor.Stats.CaptureMoodDeliveryTransactionState() }), "Actual effect read changed owner.");
        }
        var sampled = services.Resolve<CharacterDerivedStatsSnapshotProjector>().CollectSources(actors[0]).ToArray(); var candidate = FindSingle(sampled); var actualContext = candidate.Context;
        var result = VerifyControlled(); result["status"] = "PASS_EFFECT_CARDINALITY_ACTUAL"; result["actual_comparisons"] = comparisons;
        result["actual_active_counts"] = new JObject { ["zero"] = inactive, ["single"] = single, ["multiple"] = multi };
        result["actual_owners_unchanged"] = true; result["actual_single_target"] = candidate.Target;
        result["actual_cpu"] = Measure(() => Consume(false, candidate.Target, 1f, sampled, actualContext), () => Consume(true, candidate.Target, 1f, sampled, actualContext), 64);
        return result;
    }

    internal static Action CreateRawProbe(CharacterActor actor, CharacterDerivedStatsSnapshotProjector projector)
    {
        var sources = projector.CollectSources(actor).ToArray(); var actual = FindSingle(sources); bool reverse = false;
        return () => {
            QuietFixture[] fixtures;
            using (Setup.Auto())
            {
                fixtures = new[] { new QuietFixture("Empty"), new QuietFixture("Suppressed"), new QuietFixture("Single"), new QuietFixture("Multi") };
                foreach (var fixture in fixtures)
                { Consume(false, Target, 1f, fixture.Sources, fixture.Context); Consume(true, Target, 1f, fixture.Sources, fixture.Context); }
                Consume(false, actual.Target, 1f, sources, actual.Context); Consume(true, actual.Target, 1f, sources, actual.Context);
            }
            try
            {
            for (int shape = 0; shape < 5; shape++)
            {
                int index = shape;
                if (reverse) { Run(true); Run(false); } else { Run(false); Run(true); }
                void Run(bool current)
                { using (Markers[index * 2 + (current ? 1 : 0)].Auto())
                    for (int i = 0; i < 5; i++)
                        if (index == 4) Consume(current, actual.Target, 1f, sources, actual.Context);
                        else Consume(current, Target, 1f, fixtures[index].Sources, fixtures[index].Context); }
            }
            }
            finally { using (Setup.Auto()) foreach (var fixture in fixtures) fixture.Dispose(); }
            reverse = !reverse;
        };
    }

    private static (string Target, GameplayEffectContext Context) FindSingle(IGameplayEffectSource[] sources)
    {
        var context = new GameplayEffectContext(sources.SelectMany(s => s.Effects ?? Array.Empty<GameplayEffectBinding>()).Where(b => b?.condition != null).Select(b => b.condition.ConditionId));
        foreach (string target in Targets(sources))
            if (Resolve(false, target, 1f, sources, context).Contributions.Count(c => !c.Suppressed) == 1) return (target, context);
        throw new InvalidOperationException("Actual source set has no single-active target for this measured scope.");
    }
    private static string[] Targets(IEnumerable<IGameplayEffectSource> sources) => sources.SelectMany(s => s.Effects ?? Array.Empty<GameplayEffectBinding>())
        .Where(b => b?.definition != null && !string.IsNullOrWhiteSpace(b.definition.TargetId)).Select(b => b.definition.TargetId).Distinct(StringComparer.Ordinal).OrderBy(s => s, StringComparer.Ordinal).ToArray();
    private static GameplayEffectProjectionResult Resolve(bool current, string target, float value, IEnumerable<IGameplayEffectSource> sources, GameplayEffectContext context)
        => current ? CharacterGameplayEffectProjector.Resolve(target, value, sources, context) : EffectCardinalityB55Reference.Resolve(target, value, sources, context);
    private static void Consume(bool current, string target, float value, IEnumerable<IGameplayEffectSource> sources, GameplayEffectContext context)
    { var result = Resolve(current, target, value, sources, context); consumed = unchecked(consumed + BitConverter.SingleToInt32Bits(result.Value) + result.Contributions.Count); }
    private static string View(GameplayEffectProjectionResult result) => JsonConvert.SerializeObject(new { bits = BitConverter.SingleToInt32Bits(result.Value),
        trace = result.Contributions.Select(c => new { c.EffectId, kind = (int)c.Source.Kind, source = c.Source.SourceId, c.BindingId,
            authored = BitConverter.SingleToInt32Bits(c.AuthoredValue), applied = BitConverter.SingleToInt32Bits(c.AppliedValue), c.Suppressed, c.SuppressionReason,
            operation = c.Definition.Operation, phase = c.Definition.ProjectionPhase, policy = c.Definition.StackingPolicy,
            minimum = BitConverter.SingleToInt32Bits(c.Definition.MinimumResult), maximum = BitConverter.SingleToInt32Bits(c.Definition.MaximumResult) }) });
    private static string Capture(Func<string> action)
    { try { return "value:" + action(); } catch (Exception error) { return "error:" + error.GetType().FullName + "|" + (error as ArgumentException)?.ParamName + "|" + error.Message; } }
    private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
    private static void Configure(GameplayEffectDefinitionSO definition, string target, GameplayEffectOperation operation, GameplayEffectStackingPolicy policy) =>
        definition.Configure(1, "effect:qa-cardinality", target, operation, default, GameplayEffectSourceKind.All, policy, -100f, 100f);
    private static GameplayEffectBinding Binding(GameplayEffectDefinitionSO definition, float value, string id, GameplayEffectConditionDefinitionSO condition = null)
        => new() { definition = definition, value = value, bindingId = id, condition = condition };
    private static IEnumerable<IGameplayEffectSource> ThrowAfter(List<string> log, IGameplayEffectSource source, Exception error)
    { log.Add("begin"); yield return source; log.Add("throw-after-source"); throw error; }
    private static JObject MeasureScan()
    {
        var result = new JObject();
        foreach (int count in new[] { 1, 2, 8, 32 })
        {
            using var fixture = new QuietFixture(count == 1 ? "Single" : "Multi", count);
            result[count.ToString()] = Measure(() => ConsumeScan(false), () => ConsumeScan(true), 1024, "b56", 16, 128);
            void ConsumeScan(bool current)
            {
                var projection = current
                    ? CharacterGameplayEffectProjector.Resolve(Target, 1f, fixture.Sources, fixture.Context)
                    : EffectCardinalityB56Reference.Resolve(Target, 1f, fixture.Sources, fixture.Context);
                consumed = unchecked(consumed + BitConverter.SingleToInt32Bits(projection.Value) + projection.Contributions.Count);
            }
        }
        return result;
    }
    private static JArray Measure(Action before, Action after, int calls, string beforeVariant = "b55", int pairs = 8, int warmup = 16)
    {
        for (int i = 0; i < warmup; i++) { before(); after(); }
        var rows = new JArray();
        for (int pair = 0; pair < pairs; pair++)
        {
            if ((pair & 1) == 0) { Run(false); Run(true); } else { Run(true); Run(false); }
            void Run(bool current)
            { int gc = GC.CollectionCount(0); var watch = Stopwatch.StartNew(); for (int i = 0; i < calls; i++) { if (current) after(); else before(); }
                watch.Stop(); rows.Add(new JObject { ["pair"] = pair, ["variant"] = current ? "reuse" : beforeVariant, ["calls"] = calls, ["ms"] = watch.Elapsed.TotalMilliseconds, ["gen0"] = GC.CollectionCount(0) - gc }); }
        }
        return rows;
    }
    private sealed class Source : IGameplayEffectSource
    {
        private readonly List<string> log; private readonly string id; private readonly IReadOnlyList<GameplayEffectBinding> effects;
        internal Exception RefError, EffectsError; internal Action OnEffects;
        internal Source(List<string> log, string id, IReadOnlyList<GameplayEffectBinding> effects) { this.log = log; this.id = id; this.effects = effects; }
        public GameplayEffectSourceRef SourceRef { get { log?.Add("ref:" + id); if (RefError != null) throw RefError; return new(GameplayEffectSourceKind.Equipment, id); } }
        public IReadOnlyList<GameplayEffectBinding> Effects { get { log?.Add("effects:" + id); if (EffectsError != null) throw EffectsError; OnEffects?.Invoke(); return effects; } }
    }
    private sealed class QuietFixture : IDisposable
    {
        private readonly GameplayEffectDefinitionSO definition; private readonly GameplayEffectConditionDefinitionSO condition;
        internal readonly IGameplayEffectSource[] Sources; internal readonly GameplayEffectContext Context = new();
        internal QuietFixture(string shape, int multiCount = 2)
        {
            definition = ScriptableObject.CreateInstance<GameplayEffectDefinitionSO>(); Configure(definition, shape == "Empty" ? GameplayEffectTargetIds.MaximumMana : Target, GameplayEffectOperation.AddFlat, GameplayEffectStackingPolicy.StackAll);
            condition = ScriptableObject.CreateInstance<GameplayEffectConditionDefinitionSO>(); condition.Configure(1, "condition:qa-cardinality", "QA");
            var binding = Binding(definition, .25f, "first", shape == "Suppressed" ? condition : null);
            Sources = new IGameplayEffectSource[] { new Source(null, "quiet", shape == "Multi"
                ? (multiCount == 2 ? new[] { binding, Binding(definition, .5f, "second") }
                    : Enumerable.Range(0, multiCount).Select(i => Binding(definition, .25f * (i + 1), "multi-" + i)).ToArray())
                : new[] { binding }) };
        }
        public void Dispose() { UnityEngine.Object.DestroyImmediate(definition); UnityEngine.Object.DestroyImmediate(condition); }
    }
}
#endif
