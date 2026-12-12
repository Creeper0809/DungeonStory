#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text;
using DungeonStory.Foundation;
using Newtonsoft.Json;
using Unity.Profiling;
using UnityEngine;

public static class RevisionKeyBufferOptimizationVerifier
{
    internal const string BeforeName = "Audit.RevisionKey.Before";
    internal const string AfterName = "Audit.RevisionKey.After";
    private static readonly ProfilerMarker BeforeMarker = new(ProfilerCategory.Scripts, BeforeName);
    private static readonly ProfilerMarker AfterMarker = new(ProfilerCategory.Scripts, AfterName);
    private delegate string Key(CharacterActor actor, IReadOnlyList<IGameplayEffectSource> sources,
        IReadOnlyDictionary<string, float> values, GameplayEffectContext context);
    private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
    private static readonly FieldInfo BufferField = typeof(CharacterDerivedStatsSnapshotProjector)
        .GetField("revisionKeyBuffer", PrivateInstance);
    private static long consumed;

    private static Key Bind(CharacterDerivedStatsSnapshotProjector owner) => (Key)
        typeof(CharacterDerivedStatsSnapshotProjector).GetMethod("BuildRevisionKey", PrivateInstance)
            .CreateDelegate(typeof(Key), owner);

    public static string Verify()
    {
        var host = new GameObject("QA revision key buffer");
        host.SetActive(false);
        var definition = ScriptableObject.CreateInstance<GameplayEffectDefinitionSO>();
        var condition = ScriptableObject.CreateInstance<GameplayEffectConditionDefinitionSO>();
        CultureInfo original = CultureInfo.CurrentCulture;
        try
        {
            var actor = host.AddComponent<CharacterActor>();
            // Detached key-only host: no game owner, restore root or public state is replaced.
            var owner = (CharacterDerivedStatsSnapshotProjector)System.Runtime.Serialization.FormatterServices
                .GetUninitializedObject(typeof(CharacterDerivedStatsSnapshotProjector));
            Key current = Bind(owner), reference = RevisionKeyBufferReference.BuildRevisionKey;
            definition.Configure(1, "effect:문자|:😀", "target:key", default, default,
                GameplayEffectSourceKind.All, default, float.MinValue, float.MaxValue);
            condition.Configure(1, "condition:key|:😀", "QA");
            int comparisons = 0, failures = 0;
            var context = new GameplayEffectContext(new[] { " z ", "a", "a", "한글|:", null });
            var values = new Dictionary<string, float>(StringComparer.Ordinal) {
                ["z|:"] = -0f, ["a"] = float.Epsilon, ["한글😀"] = float.MaxValue };
            foreach (string culture in new[] { "en-US", "ko-KR", "fr-FR", "ar-SA" })
            {
                CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(culture);
                foreach (int count in new[] { 0, 1, 8, 40, 256 })
                {
                    var source = Source(count, definition, condition);
                    IGameplayEffectSource[] sources = { source, new ControlledSource(default, null) };
                    Check(actor, sources, values, context);
                    Check(actor, sources.Reverse().ToArray(), values.Reverse().ToDictionary(x => x.Key, x => x.Value), context);
                    if (count > 0)
                    {
                        foreach (float value in new[] { -0f, float.Epsilon, -float.MaxValue, float.NaN, float.PositiveInfinity })
                        { source.Bindings[0].value = value; Check(actor, sources, values, context); }
                        source.Bindings[0].bindingId = null; Check(actor, sources, values, context);
                        source.Bindings[0].definition = null; Check(actor, sources, values, context);
                        source.Bindings[0].condition = null; Check(actor, sources, values, context);
                    }
                    Check(null, sources, values, context);
                    Check(actor, null, values, context);
                    Check(actor, new IGameplayEffectSource[] { null }, values, context);
                    Check(actor, sources, null, context);
                    Check(actor, sources, values, null);
                    Check(actor, Array.Empty<IGameplayEffectSource>(), values, context);
                }
            }
            CultureInfo.CurrentCulture = original;
            string inner = null;
            var nested = new ControlledSource(default, Array.Empty<GameplayEffectBinding>());
            nested.OnEffects = () => inner = current(actor, Array.Empty<IGameplayEffectSource>(), values, context);
            string outer = current(actor, new[] { nested }, values, context);
            Require(inner == reference(actor, Array.Empty<IGameplayEffectSource>(), values, context)
                && outer == reference(actor, new[] { new ControlledSource(default, Array.Empty<GameplayEffectBinding>()) }, values, context),
                "Nested key computation shared an in-use buffer.");
            var throwing = new ControlledSource(default, null) { OnEffects = () => throw new InvalidOperationException("controlled source failure") };
            Check(actor, new[] { throwing }, values, context);
            Require(((StringBuilder)BufferField.GetValue(owner)).Length == 0, "Exceptional key retained partial logical contents.");
            Check(actor, Array.Empty<IGameplayEffectSource>(), values, context);
            var cleanOwner = (CharacterDerivedStatsSnapshotProjector)System.Runtime.Serialization.FormatterServices
                .GetUninitializedObject(typeof(CharacterDerivedStatsSnapshotProjector));
            Key bounded = Bind(cleanOwner);
            var huge = new ControlledSource(new GameplayEffectSourceRef(GameplayEffectSourceKind.Equipment, new string('x', 20000)), null);
            Require(bounded(actor, new[] { huge }, values, context) == reference(actor, new[] { huge }, values, context), "Large key changed.");
            Require(BufferField.GetValue(cleanOwner) == null, "Oversized key buffer was retained.");
            bounded(actor, Array.Empty<IGameplayEffectSource>(), values, context);
            Require(((StringBuilder)BufferField.GetValue(cleanOwner)).Capacity <= 8192, "Retained key buffer exceeded bound.");
            var timings = new List<object>();
            foreach (int count in new[] { 0, 8, 40, 256 })
            {
                IGameplayEffectSource[] sources = { Source(count, definition, condition) };
                Action before = () => consumed += reference(actor, sources, values, context).Length;
                Action after = () => consumed += current(actor, sources, values, context).Length;
                for (int i = 0; i < 32; i++) { before(); after(); }
                double[] oldMs = new double[8], newMs = new double[8];
                for (int i = 0; i < 8; i++)
                    if ((i & 1) == 0) { oldMs[i] = Time(before); newMs[i] = Time(after); }
                    else { newMs[i] = Time(after); oldMs[i] = Time(before); }
                timings.Add(new { bindings = count, callsPerSample = 100, keyCharacters = current(actor, sources, values, context).Length,
                    beforeMs = oldMs, afterMs = newMs, retainedCapacity = ((StringBuilder)BufferField.GetValue(owner))?.Capacity ?? 0 });
            }
            return JsonConvert.SerializeObject(new { result = "PASS", comparisons, matchedFailures = failures,
                nestedCall = true, exceptionalReuse = true, oversizedDiscard = true, timings, checksum = consumed,
                allocationMeasured = false, scope = "Exact original key oracle; detached key-only owners. Raw paired actual-source allocation is separate." }, Formatting.Indented);

            void Check(CharacterActor a, IReadOnlyList<IGameplayEffectSource> s, IReadOnlyDictionary<string, float> v, GameplayEffectContext c)
            {
                string expected = Capture(() => reference(a, s, v, c));
                string actual = Capture(() => current(a, s, v, c));
                Require(actual == expected, "Revision key/error differs from original implementation.");
                comparisons++; if (expected.StartsWith("error:", StringComparison.Ordinal)) failures++;
            }
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
            UnityEngine.Object.DestroyImmediate(host);
            UnityEngine.Object.DestroyImmediate(definition);
            UnityEngine.Object.DestroyImmediate(condition);
        }
    }

    public static string VerifyActual(CharacterActor actor, CharacterDerivedStatsSnapshotProjector owner,
        ExtremeTraitRuntime extreme, IGameClock clock)
    {
        var values = new Dictionary<string, float> { [GameplayEffectTargetIds.MoveSpeed] = 1f };
        var context = new GameplayEffectContext();
        var sources = owner.CollectSources(actor);
        float now = clock.Time;
        var originalConditions = new List<string>();
        foreach (string field in new[] { "lastStand", "researchLeap", "miracleSurgery", "production", "arcaneOvercharge" })
        {
            object traitOwner = typeof(ExtremeTraitRuntime).GetField(field, PrivateInstance).GetValue(extreme);
            traitOwner.GetType().GetMethod("AddConditions", PrivateInstance).Invoke(traitOwner,
                new object[] { actor, Mathf.Max(0f, now), originalConditions });
        }
        var actualConditions = extreme.GetActiveConditionIds(actor, now);
        Require(originalConditions.Distinct(StringComparer.Ordinal).OrderBy(value => value, StringComparer.Ordinal)
            .SequenceEqual(actualConditions), "Selected trait dispatch changed active conditions.");
        var effective = context.WithConditions(actualConditions);
        string expected = RevisionKeyBufferReference.BuildRevisionKey(actor, sources, values, effective);
        var first = owner.Project(actor, values, context);
        var second = owner.Project(actor, values, context);
        Require(first.RevisionKey == expected && second.RevisionKey == expected && ReferenceEquals(first, second),
            "Actual key text or existing snapshot cache hit changed.");
        return JsonConvert.SerializeObject(new { result = "PASS", keyCharacters = expected.Length,
            sameSnapshotCacheHit = true, activeConditionsEqual = true, activeConditionCount = actualConditions.Count,
            sourceCount = sources.Count, retainedCapacity = ((StringBuilder)BufferField.GetValue(owner))?.Capacity ?? 0 });
    }

    // Runs only in the owned raw attribution interval under distinct parent paths.
    // Before/after consume exactly the same captured actual source/context/value inputs.
    internal static Action CreateRawProbe(CharacterActor actor, CharacterDerivedStatsSnapshotProjector owner)
    {
        Key current = Bind(owner), reference = RevisionKeyBufferReference.BuildRevisionKey;
        var sources = owner.CollectSources(actor).ToArray();
        var values = new Dictionary<string, float> { [GameplayEffectTargetIds.MoveSpeed] = 1f };
        var context = new GameplayEffectContext();
        Require(current(actor, sources, values, context) == reference(actor, sources, values, context), "Raw paired key input differs.");
        for (int i = 0; i < 32; i++) { consumed += current(actor, sources, values, context).Length; consumed += reference(actor, sources, values, context).Length; }
        bool reverse = false;
        return () => {
            for (int i = 0; i < 5; i++)
                if (reverse) { After(); Before(); } else { Before(); After(); }
            reverse = !reverse;
        };
        void Before() { using (BeforeMarker.Auto()) consumed += reference(actor, sources, values, context).Length; }
        void After() { using (AfterMarker.Auto()) consumed += current(actor, sources, values, context).Length; }
    }

    private static ControlledSource Source(int count, GameplayEffectDefinitionSO definition, GameplayEffectConditionDefinitionSO condition)
    {
        var rows = Enumerable.Range(0, count).Select(i => new GameplayEffectBinding { bindingId = "binding:" + (i % 3),
            definition = definition, condition = condition, value = i % 2 == 0 ? 1.1234567f : -.07f }).Reverse().ToList();
        if (count > 0) rows.Add(null);
        return new ControlledSource(new GameplayEffectSourceRef(GameplayEffectSourceKind.Equipment, "source:QA|:😀"), rows);
    }
    private sealed class ControlledSource : IGameplayEffectSource
    {
        internal ControlledSource(GameplayEffectSourceRef id, IReadOnlyList<GameplayEffectBinding> rows) { SourceRef = id; Bindings = rows; }
        public GameplayEffectSourceRef SourceRef { get; }
        internal IReadOnlyList<GameplayEffectBinding> Bindings { get; }
        internal Action OnEffects;
        public IReadOnlyList<GameplayEffectBinding> Effects { get { OnEffects?.Invoke(); return Bindings; } }
    }
    private static double Time(Action read)
    { var watch = Stopwatch.StartNew(); for (int i = 0; i < 100; i++) read(); watch.Stop(); return watch.Elapsed.TotalMilliseconds; }
    private static string Capture(Func<string> read)
    { try { return "value:" + read(); } catch (Exception e) { return "error:" + e.GetType().FullName + ":" + (e as ArgumentException)?.ParamName + ":" + e.Message; } }
    private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
}
#endif
