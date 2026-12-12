#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using Unity.Profiling;
using UnityEngine;

public static class GameplayEffectEmptyProjectionVerifier
{
    internal const string BeforeName = "Audit.EmptyEffect.Before";
    internal const string AfterName = "Audit.EmptyEffect.After";
    private static readonly ProfilerMarker Before = new(BeforeName), After = new(AfterName);
    private const string Target = "target:qa-empty-effect";

    public static JObject Verify(bool measureBenchmarks = true)
    {
        var definition = ScriptableObject.CreateInstance<GameplayEffectDefinitionSO>();
        var unrelated = ScriptableObject.CreateInstance<GameplayEffectDefinitionSO>();
        var condition = ScriptableObject.CreateInstance<GameplayEffectConditionDefinitionSO>();
        int comparisons = 0, exceptions = 0;
        float[] numbers = { 0f, BitConverter.Int32BitsToSingle(int.MinValue), float.Epsilon, -float.Epsilon,
            BitConverter.Int32BitsToSingle(0x00800000), BitConverter.Int32BitsToSingle(unchecked((int)0x80800000)),
            1f, -1f, float.MaxValue, float.MinValue, 1e30f, -1e-30f };
        try
        {
            condition.Configure(1, "condition:qa-empty-effect", "QA");
            Configure(unrelated, "target:unrelated", default, default);
            Configure(definition, Target, default, default);
            foreach (float number in numbers)
            {
                Check(Target, number, _ => null);
                Check(" " + Target + " ", number, _ => Array.Empty<IGameplayEffectSource>());
                Check(Target, number, log => new IGameplayEffectSource[] { null, new Source(log, "null-effects", null) });
                Check(Target, number, log => new[] { new Source(log, "unrelated", new[] {
                    null, new GameplayEffectBinding(), Binding(unrelated, float.NaN, "") }) });
                Check(Target, number, log => Enumerate(log, new Source(log, "empty", Array.Empty<GameplayEffectBinding>()), false));
                Check(Target, number, log => new[] { new Source(log, "nested", Array.Empty<GameplayEffectBinding>()) {
                    OnEffects = () => log.Add("nested:" + BitConverter.SingleToInt32Bits(
                        CharacterGameplayEffectProjector.Resolve(Target, number, null).Value)) } });
            }
            foreach (GameplayEffectOperation operation in Enum.GetValues(typeof(GameplayEffectOperation)))
                foreach (GameplayEffectStackingPolicy policy in Enum.GetValues(typeof(GameplayEffectStackingPolicy)))
            {
                Configure(definition, Target, operation, policy);
                foreach (float number in numbers)
                {
                    Check(Target, number, log => new IGameplayEffectSource[] {
                        new Source(log, "z", new[] { Binding(definition, 1.25f, "a"), Binding(definition, .5f, "b"),
                            Binding(definition, .75f, "b"), Binding(definition, float.NaN, "bad"), Binding(definition, 1f, " ") }),
                        new Source(log, "a", new[] { Binding(definition, .25f, "a", condition) }) });
                    Check(Target, number, log => new[] { new Source(log, "condition", new[] {
                        Binding(definition, .5f, "c", condition) }) }, new GameplayEffectContext(new[] { condition.ConditionId }));
                }
            }
            // Suppressed-only matches must retain their diagnostic row and original calculation.
            definition.Configure(1, "effect:qa", Target, default, default,
                GameplayEffectSourceKind.None, default, float.MinValue, float.MaxValue);
            var suppressed = CharacterGameplayEffectProjector.Resolve(Target, -0f,
                new[] { new Source(null, "denied", new[] { Binding(definition, 1f, "d") }) });
            Require(suppressed.Contributions.Count == 1 && suppressed.Contributions[0].Suppressed,
                "Suppressed-only contribution disappeared.");
            foreach (float number in numbers)
                Check(Target, number, log => new[] { new Source(log, "denied", new[] { Binding(definition, 1f, "d") }) });
            foreach (string target in new[] { null, "", " \t" })
                Check(target, 1f, log => new[] { new Source(log, "never", null) { ThrowOnRef = true } });
            foreach (float number in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity })
                Check(Target, number, log => new[] { new Source(log, "never", null) { ThrowOnRef = true } });
            Check(Target, 1f, log => new[] { new Source(log, "ref-failure", null) { ThrowOnRef = true } });
            Check(Target, 1f, log => new[] { new Source(log, "effects-failure", null) {
                OnEffects = () => throw new InvalidOperationException("controlled effects failure") } });
            Check(Target, 1f, log => Enumerate(log, new Source(log, "unrelated", new[] { Binding(unrelated, 1f, "a") }), true));
            // A public empty list can be mutated by its caller; it must not be retained or shared.
            var held = CharacterGameplayEffectProjector.Resolve(Target, 1f, null);
            ((IList<GameplayEffectContribution>)held.Contributions).Add(new GameplayEffectContribution());
            Require(CharacterGameplayEffectProjector.Resolve(Target, 1f, null).Contributions.Count == 0,
                "A mutated empty result escaped into another query.");
            Check(Target, 1f, _ => null);
            return new JObject { ["status"] = "PASS_EMPTY_EFFECT_PROJECTION", ["comparisons"] = comparisons,
                ["exceptions"] = exceptions, ["float_boundary_inputs"] = numbers.Length,
                ["float_bits_and_all_contribution_fields_equal"] = true, ["source_and_enumerator_events_equal"] = true,
                ["suppressed_only_preserved"] = true, ["public_result_mutation_isolated"] = true,
                ["numeric_value_bits_equal"] = true,
                ["cpu"] = measureBenchmarks ? MeasureCpu() : null };
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(definition);
            UnityEngine.Object.DestroyImmediate(unrelated);
            UnityEngine.Object.DestroyImmediate(condition);
        }

        void Check(string target, float number, Func<List<string>, IEnumerable<IGameplayEffectSource>> factory,
            GameplayEffectContext context = null)
        {
            var leftLog = new List<string>(); var rightLog = new List<string>();
            GameplayEffectProjectionResult left = null, right = null; Exception leftError = null, rightError = null;
            try { left = GameplayEffectEmptyProjectionReference.Resolve(target, number, factory(leftLog), context); }
            catch (Exception error) { leftError = error; }
            try { right = CharacterGameplayEffectProjector.Resolve(target, number, factory(rightLog), context); }
            catch (Exception error) { rightError = error; }
            float numeric = 0f; Exception numericError = null;
            try { numeric = CharacterGameplayEffectProjector.ResolveValue(target, number, factory(new List<string>()), context); }
            catch (Exception error) { numericError = error; }
            Require(leftError?.GetType() == numericError?.GetType()
                && leftError?.Message == numericError?.Message,
                "Numeric resolver failure differs from the established projection.");
            Require(leftLog.SequenceEqual(rightLog), "Source/getter/enumerator order changed.");
            Require(leftError?.GetType() == rightError?.GetType() && leftError?.Message == rightError?.Message,
                "Resolver failure changed.");
            if (leftError != null) exceptions++;
            else
            {
                Require(Bits(left.Value) == Bits(right.Value) && left.Contributions.Count == right.Contributions.Count,
                    "Result bits or contribution count changed.");
                Require(Bits(left.Value) == Bits(numeric), "Numeric resolver value bits changed.");
                for (int i = 0; i < left.Contributions.Count; i++)
                {
                    var a = left.Contributions[i]; var b = right.Contributions[i];
                    Require(a.EffectId == b.EffectId && a.Source.Equals(b.Source) && a.BindingId == b.BindingId
                        && Bits(a.AuthoredValue) == Bits(b.AuthoredValue) && Bits(a.AppliedValue) == Bits(b.AppliedValue)
                        && a.Suppressed == b.Suppressed && a.SuppressionReason == b.SuppressionReason
                        && ReferenceEquals(a.Definition, b.Definition), "Contribution field/order/reference changed.");
                }
            }
            comparisons++;
        }
    }

    internal static Action CreateRawProbe()
    {
        bool reverse = false;
        return () =>
        {
            int left = 0, right = 0;
            if (reverse)
            {
                using (After.Auto()) right = Run(true, 14);
                using (Before.Auto()) left = Run(false, 14);
            }
            else
            {
                using (Before.Auto()) left = Run(false, 14);
                using (After.Auto()) right = Run(true, 14);
            }
            Require(left == right, "Empty resolver probe bits changed."); reverse = !reverse;
        };
    }

    private static JArray MeasureCpu()
    {
        const int calls = 128; var rows = new JArray();
        int expected = Run(false, calls); Require(Run(true, calls) == expected, "Warmup checksum changed.");
        for (int i = 0; i < 4; i++) { Run(false, calls); Run(true, calls); }
        for (int pair = 0; pair < 16; pair++) for (int turn = 0; turn < 2; turn++)
        {
            bool current = (turn == 0) == ((pair & 1) == 0);
            int gen0 = GC.CollectionCount(0), gen1 = GC.CollectionCount(1), gen2 = GC.CollectionCount(2);
            long started = System.Diagnostics.Stopwatch.GetTimestamp(); int checksum = Run(current, calls);
            long elapsed = System.Diagnostics.Stopwatch.GetTimestamp() - started;
            Require(checksum == expected, "CPU checksum changed.");
            rows.Add(new JObject { ["pair"] = pair, ["variant"] = current ? "after" : "before", ["calls"] = calls,
                ["total_ms"] = elapsed * 1000.0 / System.Diagnostics.Stopwatch.Frequency,
                ["gen0"] = GC.CollectionCount(0) - gen0, ["gen1"] = GC.CollectionCount(1) - gen1,
                ["gen2"] = GC.CollectionCount(2) - gen2,
                ["scope"] = "Same empty-source Resolve input; alternating128-call batches, shared Mono Editor; includes checksum, excludes source collection/key, not FPS." });
        }
        return rows;
    }

    private static int Run(bool current, int calls)
    {
        int sum = 0;
        for (int i = 0; i < calls; i++) sum = unchecked(sum + Bits((current
            ? CharacterGameplayEffectProjector.Resolve(Target, 1f, null)
            : GameplayEffectEmptyProjectionReference.Resolve(Target, 1f, null)).Value));
        return sum;
    }

    private static int Bits(float value) => BitConverter.SingleToInt32Bits(value);
    private static void Configure(GameplayEffectDefinitionSO definition, string target,
        GameplayEffectOperation operation, GameplayEffectStackingPolicy policy) => definition.Configure(
            1, "effect:qa-empty", target, operation, GameplayEffectProjectionPhase.BaseAdd,
            GameplayEffectSourceKind.All, policy, float.MinValue, float.MaxValue);
    private static GameplayEffectBinding Binding(GameplayEffectDefinitionSO definition, float value,
        string id, GameplayEffectConditionDefinitionSO condition = null) => new() {
            definition = definition, value = value, bindingId = id, condition = condition };
    private static IEnumerable<IGameplayEffectSource> Enumerate(List<string> log, IGameplayEffectSource source, bool fail)
    {
        log.Add("enumerator:start"); yield return source; log.Add("enumerator:after-source");
        if (fail) throw new InvalidOperationException("controlled source enumeration failure");
        yield return null; log.Add("enumerator:end");
    }

    private sealed class Source : IGameplayEffectSource
    {
        private readonly List<string> log; private readonly string id;
        private readonly IReadOnlyList<GameplayEffectBinding> bindings;
        internal Action OnEffects; internal bool ThrowOnRef;
        internal Source(List<string> log, string id, IReadOnlyList<GameplayEffectBinding> bindings)
        { this.log = log; this.id = id; this.bindings = bindings; }
        public GameplayEffectSourceRef SourceRef
        {
            get
            {
                log?.Add(id + ":ref"); if (ThrowOnRef) throw new InvalidOperationException("controlled source ref failure");
                return new GameplayEffectSourceRef(GameplayEffectSourceKind.Equipment, id);
            }
        }
        public IReadOnlyList<GameplayEffectBinding> Effects
        { get { log?.Add(id + ":effects"); OnEffects?.Invoke(); return bindings; } }
    }
    private static void Require(bool value, string message) { if (!value) throw new InvalidOperationException(message); }
}
#endif
