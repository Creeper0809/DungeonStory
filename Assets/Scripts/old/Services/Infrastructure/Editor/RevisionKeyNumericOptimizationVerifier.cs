#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text;
using Newtonsoft.Json;
using Unity.Profiling;
using UnityEngine;

internal static class RevisionKeyNumericOptimizationVerifier
{
    internal const string BeforeName = "Audit.RevisionKey.Numeric.Before";
    internal const string AfterName = "Audit.RevisionKey.Numeric.After";
    private static readonly ProfilerMarker BeforeMarker = new(BeforeName);
    private static readonly ProfilerMarker AfterMarker = new(AfterName);
    private delegate string Key(CharacterActor actor, IReadOnlyList<IGameplayEffectSource> sources,
        IReadOnlyDictionary<string, float> values, GameplayEffectContext context);
    private delegate void AppendNumber(StringBuilder target, float value);
    private static long consumed;

    private static Key Bind(CharacterDerivedStatsSnapshotProjector owner) => (Key)
        typeof(CharacterDerivedStatsSnapshotProjector).GetMethod("BuildRevisionKey",
            BindingFlags.Instance | BindingFlags.NonPublic).CreateDelegate(typeof(Key), owner);

    internal static string Verify()
    {
        var host = new GameObject("QA revision key numeric");
        host.SetActive(false);
        var definition = ScriptableObject.CreateInstance<GameplayEffectDefinitionSO>();
        var condition = ScriptableObject.CreateInstance<GameplayEffectConditionDefinitionSO>();
        CultureInfo originalCulture = CultureInfo.CurrentCulture;
        try
        {
            var actor = host.AddComponent<CharacterActor>();
            var owner = (CharacterDerivedStatsSnapshotProjector)System.Runtime.Serialization.FormatterServices
                .GetUninitializedObject(typeof(CharacterDerivedStatsSnapshotProjector));
            Key current = Bind(owner), reference = new RevisionKeyNumericReference().BuildRevisionKey;
            var append = (AppendNumber)typeof(CharacterDerivedStatsSnapshotProjector)
                .GetMethod("AppendRoundTrip", BindingFlags.Static | BindingFlags.NonPublic)
                .CreateDelegate(typeof(AppendNumber));
            definition.Configure(1, "effect:numeric|:😀", "target:numeric", default, default,
                GameplayEffectSourceKind.All, default, float.MinValue, float.MaxValue);
            condition.Configure(1, "condition:numeric|:😀", "QA");
            var customCulture = (CultureInfo)CultureInfo.GetCultureInfo("en-US").Clone();
            customCulture.NumberFormat.NegativeSign = "negative:|😀";
            customCulture.NumberFormat.NumberDecimalSeparator = "decimal:|";
            var cultures = new[] { CultureInfo.GetCultureInfo("en-US"), CultureInfo.GetCultureInfo("ko-KR"),
                CultureInfo.GetCultureInfo("fr-FR"), CultureInfo.GetCultureInfo("ar-SA"), customCulture };
            var numericBuffer = new StringBuilder(64);
            int numericComparisons = 0, keyComparisons = 0, failures = 0, maxNumericCharacters = 0;
            var cornerBits = new[] { 0, int.MinValue, 1, -1, 0x007fffff, 0x00800000,
                0x3f800000, 0x3f7fffff, 0x3f800001, 0x7f7fffff, 0x7f800000, 0x7fc00000,
                unchecked((int)0x80000001), unchecked((int)0x80800000), unchecked((int)0xff7fffff),
                unchecked((int)0xff800000), unchecked((int)0xffc12345), 0x7fffffff };
            foreach (CultureInfo culture in cultures)
            {
                CultureInfo.CurrentCulture = culture;
                foreach (int bits in cornerBits) CompareNumber(BitConverter.Int32BitsToSingle(bits));
                var context = new GameplayEffectContext(new[] { "a", " z ", "한글|:", "a", null });
                var values = new Dictionary<string, float>(StringComparer.Ordinal) {
                    ["z|:"] = BitConverter.Int32BitsToSingle(int.MinValue),
                    ["a"] = float.Epsilon, ["한글😀"] = float.MaxValue };
                foreach (int count in new[] { 0, 1, 8, 40, 256 })
                {
                    Source source = MakeSource(count, definition, condition);
                    IGameplayEffectSource[] sources = { source, new Source(default, null) };
                    CompareKey(actor, sources, values, context);
                    CompareKey(actor, sources.Reverse().ToArray(), values.Reverse().ToDictionary(x => x.Key, x => x.Value), context);
                    if (count > 0)
                    {
                        foreach (int bits in cornerBits)
                        {
                            source.Rows[0].value = BitConverter.Int32BitsToSingle(bits);
                            CompareKey(actor, sources, values, context);
                        }
                        source.Rows[0].bindingId = null;
                        CompareKey(actor, sources, values, context);
                        source.Rows[0].definition = null;
                        CompareKey(actor, sources, values, context);
                        source.Rows[0].condition = null;
                        CompareKey(actor, sources, values, context);
                    }
                    CompareKey(null, sources, values, context);
                    CompareKey(actor, null, values, context);
                    CompareKey(actor, new IGameplayEffectSource[] { null }, values, context);
                    CompareKey(actor, sources, null, context);
                    CompareKey(actor, sources, values, null);
                }
            }
            CultureInfo.CurrentCulture = originalCulture;
            uint state = 0x6e756d39;
            for (int i = 0; i < 32768; i++)
            {
                state ^= state << 13; state ^= state >> 17; state ^= state << 5;
                CompareNumber(BitConverter.Int32BitsToSingle(unchecked((int)state)));
            }

            var events = new List<string>();
            Source observed = MakeSource(8, definition, condition);
            observed.OnRead = events.Add;
            var observedValues = new Dictionary<string, float> { ["target:numeric"] = 1f };
            var observedContext = new GameplayEffectContext();
            string expectedKey = reference(actor, new[] { observed }, observedValues, observedContext);
            string[] expectedEvents = events.ToArray(); events.Clear();
            Require(current(actor, new[] { observed }, observedValues, observedContext) == expectedKey
                && events.SequenceEqual(expectedEvents), "Numeric key changed observable source getters.");
            observed.OnRead = null;

            var timings = new List<object>();
            foreach (int count in new[] { 0, 8, 40, 256 })
            {
                IGameplayEffectSource[] sources = { MakeSource(count, definition, condition) };
                Action before = () => consumed += reference(actor, sources, observedValues, observedContext).Length;
                Action after = () => consumed += current(actor, sources, observedValues, observedContext).Length;
                for (int i = 0; i < 32; i++) { before(); after(); }
                var beforeMs = new double[8]; var afterMs = new double[8];
                for (int pair = 0; pair < 8; pair++)
                {
                    if ((pair & 1) == 0) { beforeMs[pair] = Time(before); afterMs[pair] = Time(after); }
                    else { afterMs[pair] = Time(after); beforeMs[pair] = Time(before); }
                }
                timings.Add(new { bindings = count, callsPerSample = 100,
                    keyCharacters = current(actor, sources, observedValues, observedContext).Length, beforeMs, afterMs });
            }
            return JsonConvert.SerializeObject(new { status = "PASS_REVISION_KEY_NUMERIC",
                numeric_format_comparisons = numericComparisons, full_key_comparisons = keyComparisons,
                matched_failures = failures, maximum_invariant_numeric_characters = maxNumericCharacters,
                observed_source_getters_equal = true, timings, checksum = consumed, allocationMeasured = false,
                baseline = "Frozen B38 bounded scratch buffer; numeric-only comparison, not original unbuffered B9.",
                scope = "Exact Single invariant R ToString oracle and full B38 key. Existing B10 verifier separately covers nested/exception/oversized scratch and original key semantics. Raw actual-source allocation is separate." }, Formatting.Indented);

            void CompareNumber(float number)
            {
                string formatted = number.ToString("R", CultureInfo.InvariantCulture);
                string expected = new StringBuilder().Append(formatted.Length).Append(':').Append(formatted).Append('|').ToString();
                numericBuffer.Clear(); append(numericBuffer, number);
                Require(numericBuffer.ToString() == expected, "Invariant R numeric framing changed for bits " + BitConverter.SingleToInt32Bits(number));
                maxNumericCharacters = Math.Max(maxNumericCharacters, formatted.Length); numericComparisons++;
            }
            void CompareKey(CharacterActor a, IReadOnlyList<IGameplayEffectSource> s,
                IReadOnlyDictionary<string, float> v, GameplayEffectContext c)
            {
                string expected = Capture(() => reference(a, s, v, c));
                string actual = Capture(() => current(a, s, v, c));
                Require(actual == expected, "Numeric key/full error differs from frozen B38.");
                keyComparisons++; if (expected.StartsWith("error:", StringComparison.Ordinal)) failures++;
            }
        }
        finally
        {
            CultureInfo.CurrentCulture = originalCulture;
            UnityEngine.Object.DestroyImmediate(host);
            UnityEngine.Object.DestroyImmediate(definition);
            UnityEngine.Object.DestroyImmediate(condition);
        }
    }

    internal static Action CreateRawProbe(CharacterActor actor, CharacterDerivedStatsSnapshotProjector owner)
    {
        Key current = Bind(owner), reference = new RevisionKeyNumericReference().BuildRevisionKey;
        var sources = owner.CollectSources(actor).ToArray();
        var values = new Dictionary<string, float> { [GameplayEffectTargetIds.MoveSpeed] = 1f };
        var context = new GameplayEffectContext();
        Require(current(actor, sources, values, context) == reference(actor, sources, values, context), "Numeric raw paired actual inputs differ.");
        for (int i = 0; i < 32; i++) { Before(false); After(false); }
        bool reverse = false;
        return () => {
            for (int i = 0; i < 5; i++)
                if (reverse) { After(true); Before(true); } else { Before(true); After(true); }
            reverse = !reverse;
        };
        void Before(bool record)
        {
            if (record) { using (BeforeMarker.Auto()) consumed += reference(actor, sources, values, context).Length; }
            else consumed += reference(actor, sources, values, context).Length;
        }
        void After(bool record)
        {
            if (record) { using (AfterMarker.Auto()) consumed += current(actor, sources, values, context).Length; }
            else consumed += current(actor, sources, values, context).Length;
        }
    }

    private static Source MakeSource(int count, GameplayEffectDefinitionSO definition, GameplayEffectConditionDefinitionSO condition)
    {
        var rows = Enumerable.Range(0, count).Select(i => new GameplayEffectBinding {
            bindingId = "binding:" + (i % 3), definition = definition, condition = condition,
            value = i % 2 == 0 ? 1.1234567f : -.07f }).Reverse().ToList();
        if (count > 0) rows.Add(null);
        return new Source(new GameplayEffectSourceRef(GameplayEffectSourceKind.Equipment, "source:numeric|:😀"), rows);
    }

    private sealed class Source : IGameplayEffectSource
    {
        private readonly GameplayEffectSourceRef source;
        internal Source(GameplayEffectSourceRef source, List<GameplayEffectBinding> rows) { this.source = source; Rows = rows; }
        internal List<GameplayEffectBinding> Rows { get; }
        internal Action<string> OnRead;
        public GameplayEffectSourceRef SourceRef { get { OnRead?.Invoke("SourceRef"); return source; } }
        public IReadOnlyList<GameplayEffectBinding> Effects { get { OnRead?.Invoke("Effects"); return Rows; } }
    }

    private static double Time(Action read)
    { var watch = Stopwatch.StartNew(); for (int i = 0; i < 100; i++) read(); watch.Stop(); return watch.Elapsed.TotalMilliseconds; }
    private static string Capture(Func<string> read)
    { try { return "value:" + read(); } catch (Exception error) { return "error:" + error.GetType().FullName + ":" + (error as ArgumentException)?.ParamName + ":" + error.Message; } }
    private static void Require(bool value, string message) { if (!value) throw new InvalidOperationException(message); }
}
#endif
