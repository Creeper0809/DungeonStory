#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using System.Text;
using DungeonStory.Foundation;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Unity.Profiling;
using UnityEngine;

internal static class BindingOrderReadOptimizationVerifier
{
    internal const string Prefix = "Audit.BindingOrderRead.";
    internal static readonly string[] Names = { Prefix + "Once.Before", Prefix + "Once.After", Prefix + "Triple.Before", Prefix + "Triple.After", Prefix + "Miss.Before", Prefix + "Miss.After", Prefix + "Actual.Before", Prefix + "Actual.After", Prefix + "Two.Before", Prefix + "Two.After", Prefix + "Quad.Before", Prefix + "Quad.After" };
    private static readonly ProfilerMarker[] Markers = Names.Select(n => new ProfilerMarker(n)).ToArray();
    private static readonly ProfilerMarker Setup = new(Prefix + "Setup");
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private static long consumed;
    private delegate string OldKey(CharacterActor actor, IReadOnlyList<IGameplayEffectSource> sources, IReadOnlyDictionary<string, float> values, GameplayEffectContext context);
    private delegate string NewKey(CharacterActor actor, IReadOnlyList<IGameplayEffectSource> sources, IReadOnlyDictionary<string, float> values, GameplayEffectContext context, bool cache, GameplayEffectBindingOrderRead order, out CharacterDerivedStatsSnapshot cached);
    private static readonly FieldInfo NewSources = typeof(CharacterDerivedStatsSnapshotProjector.ReadProjection).GetField("sources", Private);
    private static readonly FieldInfo OldSources = typeof(BindingOrderProjectorB60Reference.ReadProjection).GetField("sources", Private);

    internal static JObject VerifyControlled()
    {
        var host = new GameObject("QA Binding Order Keys"); host.SetActive(false); var actor = host.AddComponent<CharacterActor>();
        CultureInfo culture = CultureInfo.CurrentCulture; int comparisons = 0, failures = 0; var labels = new List<string>();
        try
        {
            foreach (string shape in new[] { "array", "list", "readonly", "custom", "subclass" }) foreach (int count in new[] { 0, 1, 2, 8, 32 })
            {
                using var a = new Fixture(actor, count, shape); using var b = new Fixture(actor, count, shape);
                Check(a, b); Check(a, b); Check(a, b);
                if (count > 0)
                {
                    foreach (float value in new[] { -0f, 0f, float.Epsilon, float.MaxValue, float.MinValue, float.NaN, float.PositiveInfinity, float.NegativeInfinity })
                    { a.Input[0].value = b.Input[0].value = value; Check(a, b); }
                    a.Input[0].value = b.Input[0].value = .75f;
                    a.Definition.Configure(2, " changed|:😀 ", GameplayEffectTargetIds.MoveSpeed, default, default, GameplayEffectSourceKind.All, default, float.MinValue, float.MaxValue);
                    b.Definition.Configure(2, " changed|:😀 ", GameplayEffectTargetIds.MoveSpeed, default, default, GameplayEffectSourceKind.All, default, float.MinValue, float.MaxValue);
                    a.Condition.Configure(2, " changed:condition ", ""); b.Condition.Configure(2, " changed:condition ", ""); Check(a, b);
                    a.Input[0].condition = a.Condition; b.Input[0].condition = b.Condition; Check(a, b);
                    a.Condition.Configure(3, "live:condition", ""); b.Condition.Configure(3, "live:condition", ""); Check(a, b);
                    a.Input[0].bindingId = b.Input[0].bindingId = "z:changed"; Check(a, b);
                    a.Input[0] = a.Binding("replacement", .5f); b.Input[0] = b.Binding("replacement", .5f); Check(a, b);
                    if (count > 1)
                    { Swap(a.Input); Swap(b.Input); Check(a, b); a.Input[0].bindingId = b.Input[0].bindingId = a.Input[1]?.bindingId; Check(a, b); }
                }
                if (shape == "list")
                {
                    a.Input.Add(a.Binding("grown", .25f)); b.Input.Add(b.Binding("grown", .25f)); Check(a, b);
                    a.Input.RemoveAt(a.Input.Count - 1); b.Input.RemoveAt(b.Input.Count - 1); Check(a, b);
                }
                a.Replace(); b.Replace(); Check(a, b);
                a.Source.Raw = b.Source.Raw = null; Check(a, b);
                a.Source.Raw = a.Input as IReadOnlyList<GameplayEffectBinding>; b.Source.Raw = b.Input as IReadOnlyList<GameplayEffectBinding>; Check(a, b);
                a.Source.Error = b.Source.Error = new InvalidOperationException("qa:binding-effects"); Check(a, b); a.Source.Error = b.Source.Error = null; Check(a, b);
                labels.Add(shape + ":" + count);
            }
            foreach (string locale in new[] { "ko-KR", "tr-TR", "fa-IR" })
            {
                CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(locale);
                using var a = new Fixture(actor, 8, "array"); using var b = new Fixture(actor, 8, "array");
                foreach (string id in new[] { null, "", "\0:|한글😀", "\ud800", new string('x', 20000) })
                { a.Input[0].bindingId = b.Input[0].bindingId = id; Check(a, b); Check(a, b); }
            }
            CultureInfo.CurrentCulture = culture;
            using (var a = new Fixture(actor, 8, "custom")) using (var b = new Fixture(actor, 8, "custom"))
            {
                ((LoggedCollection)a.Source.Raw).Fail = ((LoggedCollection)b.Source.Raw).Fail = true; Check(a, b);
                ((LoggedCollection)a.Source.Raw).Fail = ((LoggedCollection)b.Source.Raw).Fail = false; Check(a, b);
            }
            using (var a = new Fixture(actor, 8, "array")) using (var b = new Fixture(actor, 8, "array"))
            {
                a.Source.OnEffects = () => { a.Source.OnEffects = null; consumed += a.Key(false).Length; a.Input[0].bindingId = "nested:changed"; };
                b.Source.OnEffects = () => { b.Source.OnEffects = null; consumed += b.Key(true).Length; b.Input[0].bindingId = "nested:changed"; };
                Check(a, b); Check(a, b);
                a.Source.OnReference = () => { a.Source.OnReference = null; a.Input[1].bindingId = "header:changed"; };
                b.Source.OnReference = () => { b.Source.OnReference = null; b.Input[1].bindingId = "header:changed"; }; Check(a, b);
                a.Sources = new IGameplayEffectSource[] { a.Source, a.Source }; b.Sources = new IGameplayEffectSource[] { b.Source, b.Source };
                a.Order = new(2); b.Order = new(2); Check(a, b); Check(a, b);
                a.Sources[1] = b.Sources[1] = null; Check(a, b);
            }
            using (var f = new Fixture(actor, 8, "list"))
            {
                var sequence = f.Order.GetOrderedBindings(0, f.Source.Raw); var rows = sequence.ToArray(); bool rejected = false;
                try { ((IList<GameplayEffectBinding>)sequence)[0] = f.Binding("bad", 10); } catch (NotSupportedException) { rejected = true; }
                Require(rejected && rows.SequenceEqual(sequence), "Cached sorted sequence exposes structural writes.");
            }
            return new JObject { ["status"] = "PASS_BINDING_ORDER_READ_CONTROLLED", ["comparisons"] = comparisons, ["matched_errors"] = failures,
                ["collection_shapes"] = new JArray(labels), ["exact_key_bytes_float_culture_stable_ties"] = true,
                ["getters_custom_enumeration_and_failure_order_equal"] = true, ["live_values_definitions_conditions_visible"] = true,
                ["input_identity_order_count_and_id_mutations_detected"] = true, ["nested_builder_and_read_reentry_equal"] = true,
                ["sorted_sequence_structure_readonly"] = true, ["tail_cpu"] = KeyTail(actor), ["allocationMeasured"] = false };
        }
        finally { CultureInfo.CurrentCulture = culture; UnityEngine.Object.DestroyImmediate(host); }
        void Check(Fixture a, Fixture b)
        {
            a.Calls.Clear(); string before = Capture(() => a.Key(false)); string trace = string.Join("|", a.Calls);
            b.Calls.Clear(); string after = Capture(() => b.Key(true));
            Require(before == after && trace == string.Join("|", b.Calls) && a.InputView() == b.InputView(), "Guarded key/order/input trace differed.\n" + before + "\n" + after + "\n" + trace + "\n" + string.Join("|", b.Calls));
            comparisons++; if (before.StartsWith("error:")) failures++;
            foreach (object owner in new object[] { a.Before, b.After })
            { var buffer = (StringBuilder)Field(owner, "revisionKeyBuffer"); Require(buffer == null || buffer.Length == 0, "Exceptional or completed key retained logical buffer contents."); }
        }
        static void Swap(IList<GameplayEffectBinding> rows) { var first = rows[0]; rows[0] = rows[rows.Count - 1]; rows[rows.Count - 1] = first; }
    }

    internal static JObject VerifyActual(IReadOnlyList<CharacterActor> actors, CharacterDerivedStatsSnapshotProjector original)
    {
        int comparisons = 0; var inventories = new JArray(); var actor = actors[0];
        string owner = Owner(actor);
        using (var f = new Fixture(actor, 8, "list"))
        {
            var pair = new Pair(original, actor, f.Sources); var before = pair.Old.CreateReadProjection(actor); var after = pair.Current.CreateReadProjection(actor);
            OldSources.SetValue(before, f.Sources); NewSources.SetValue(after, f.Sources);
            CharacterDerivedStatsSnapshot oldFirst = null, newFirst = null;
            for (int i = 0; i < 3; i++) { var a = before.Project(Values(1)); var b = after.Project(Values(1)); Same(a, b); if (i == 0) { oldFirst = a; newFirst = b; } else Require(ReferenceEquals(oldFirst, a) && ReferenceEquals(newFirst, b), "Warm captured result identity changed."); comparisons++; }
            f.Input[0].value = .875f; Compare(); f.Input[0].bindingId = "z:moved"; Compare();
            var row = f.Input[0]; f.Input[0] = f.Input[7]; f.Input[7] = row; Compare();
            f.Source.Error = new InvalidOperationException("qa:actual-read-getter");
            Require(ReferenceEquals(Catch(() => before.Project(Values(2))), f.Source.Error) && ReferenceEquals(Catch(() => after.Project(Values(2))), f.Source.Error), "Read getter failure identity changed."); f.Source.Error = null; Compare();
            // Re-enter the same read, including its local order proof and leased key builder.
            f.Source.OnEffects = () => { f.Source.OnEffects = null; consumed += before.Project(Values(9)).RevisionKey.Length; }; var oldNested = before.Project(Values(3));
            f.Source.OnEffects = () => { f.Source.OnEffects = null; consumed += after.Project(Values(9)).RevisionKey.Length; }; var newNested = after.Project(Values(3)); Same(oldNested, newNested); comparisons++;
            pair = new Pair(original, actor, f.Sources); before = pair.Old.CreateReadProjection(actor); after = pair.Current.CreateReadProjection(actor); OldSources.SetValue(before, f.Sources); NewSources.SetValue(after, f.Sources);
            for (int i = 0; i < 513; i++) { Same(before.Project(Values(i + 1)), after.Project(Values(i + 1))); Require(Cache(pair.Current).Count == Cache(pair.Old).Count && Cache(pair.Current).Count == (i < 512 ? i + 1 : 1), "512-entry clear policy changed."); comparisons++; }
            Require(Cache(pair.Current).Keys.Cast<object>().All(key => key is string), "Borrowed proof/builder escaped into stored cache keys.");
            void Compare() { Same(before.Project(Values(2)), after.Project(Values(2))); comparisons++; }
        }
        foreach (var currentActor in actors.Take(2))
        {
            var sources = original.CollectSources(currentActor).ToArray(); var inventory = new JArray();
            foreach (var source in sources)
            { var effects = source.Effects; inventory.Add(new JObject { ["source_type"] = source.GetType().FullName, ["collection_type"] = effects?.GetType().FullName, ["count"] = effects?.Count ?? 0 }); }
            inventories.Add(inventory); var pair = new Pair(original, currentActor, sources);
            for (int round = 0; round < 2; round++) foreach (var input in Inputs(3)) { Same(pair.BeforeRead.Project(input), pair.AfterRead.Project(input)); comparisons++; }
        }
        Require(owner == Owner(actor), "Captured key/projection read changed an actual owner.");
        var result = VerifyControlled(); result["status"] = "PASS_BINDING_ORDER_READ_ACTUAL"; result["actual_comparisons"] = comparisons;
        result["actual_captured_source_inventory"] = inventories; result["actual_owner_unchanged"] = true; result["cache_hit_miss_clear_and_reentrant_public_read"] = true;
        result["actual_tail_cpu"] = ActualTail(actor, original);
        return result;
    }

    internal static Action CreateRawProbe(CharacterActor actor, CharacterDerivedStatsSnapshotProjector original)
    {
        bool reverse = false;
        return () => {
            using var fixture = new Fixture(actor, 16, "array", 2); fixture.Logging = false;
            for (int shape = 0; shape < 6; shape++)
            {
                int count = shape == 0 ? 1 : shape == 4 ? 2 : shape == 5 ? 4 : 3;
                Pair pair; Dictionary<string, float>[] inputs = Inputs(shape == 2 ? 15 : count);
                using (Setup.Auto())
                {
                    pair = new Pair(original, actor, shape == 3 ? null : fixture.Sources);
                    pair.Run(false, inputs, count, 1); pair.Run(true, inputs, count, 1);
                    if (shape == 2) { Cache(pair.Old).Clear(); Cache(pair.Current).Clear(); }
                }
                if (reverse) { Run(true); Run(false); } else { Run(false); Run(true); }
                void Run(bool current) { using (Markers[shape * 2 + (current ? 1 : 0)].Auto()) pair.Run(current, inputs, count, 5, shape == 2); }
            }
            reverse = !reverse;
        };
    }

    private static JObject KeyTail(CharacterActor actor)
    {
        using var f = new Fixture(actor, 16, "array", 2); f.Logging = false;
        var result = new JObject();
        foreach (int calls in new[] { 1, 2, 3, 4 })
        {
            var rows = new JArray(); for (int i = 0; i < 64; i++) { Group(false); Group(true); }
            for (int pair = 0; pair < 512; pair++) for (int turn = 0; turn < 2; turn++)
            {
                bool current = (turn == 0) == ((pair & 1) == 0); int gc = GC.CollectionCount(0); long start = Stopwatch.GetTimestamp(); Group(current); long elapsed = Stopwatch.GetTimestamp() - start;
                rows.Add(new JObject { ["pair"] = pair, ["variant"] = current ? "order" : "b60", ["calls"] = calls, ["ms"] = elapsed * 1000d / Stopwatch.Frequency, ["gen0"] = GC.CollectionCount(0) - gc });
            }
            result[calls == 1 ? "Once" : calls == 2 ? "Two" : calls == 3 ? "Triple" : "Quad"] = rows;
            void Group(bool current)
            {
                GameplayEffectBindingOrderRead order = null;
                for (int call = 0; call < calls; call++) consumed += current
                    ? f.Write(actor, f.Sources, f.Values, f.Context, false, call == 0 ? null : order ??= new(f.Sources.Length), out _).Length
                    : f.Read(actor, f.Sources, f.Values, f.Context).Length;
            }
        }
        return result;
    }
    private static JObject ActualTail(CharacterActor actor, CharacterDerivedStatsSnapshotProjector original)
    {
        var sources = original.CollectSources(actor).ToArray(); var pair = new Pair(original, actor, sources); var inputs = Inputs(4); var result = new JObject();
        foreach (int calls in new[] { 1, 2, 3, 4 })
        {
            for (int i = 0; i < 64; i++) { pair.Run(false, inputs, calls, 1); pair.Run(true, inputs, calls, 1); }
            var rows = new JArray();
            for (int sample = 0; sample < 512; sample++) for (int turn = 0; turn < 2; turn++)
            {
                bool current = (turn == 0) == ((sample & 1) == 0); int gc = GC.CollectionCount(0); long start = Stopwatch.GetTimestamp(); pair.Run(current, inputs, calls, 1); long elapsed = Stopwatch.GetTimestamp() - start;
                rows.Add(new JObject { ["pair"] = sample, ["variant"] = current ? "order" : "b60", ["calls"] = calls, ["ms"] = elapsed * 1000d / Stopwatch.Frequency, ["gen0"] = GC.CollectionCount(0) - gc });
            }
            result[calls == 1 ? "Once" : calls == 2 ? "Two" : calls == 3 ? "Triple" : "Quad"] = rows;
        }
        return result;
    }

    private sealed class Pair
    {
        internal readonly BindingOrderProjectorB60Reference Old; internal readonly CharacterDerivedStatsSnapshotProjector Current;
        internal readonly BindingOrderProjectorB60Reference.ReadProjection BeforeRead; internal readonly CharacterDerivedStatsSnapshotProjector.ReadProjection AfterRead;
        private readonly CharacterActor actor; private readonly IGameplayEffectSource[] sources;
        internal Pair(CharacterDerivedStatsSnapshotProjector original, CharacterActor actor, IGameplayEffectSource[] sources)
        {
            this.actor = actor; this.sources = sources; Old = OldClone(original); Current = Clone(original); BeforeRead = Old.CreateReadProjection(actor); AfterRead = Current.CreateReadProjection(actor);
            if (sources != null) { OldSources.SetValue(BeforeRead, sources); NewSources.SetValue(AfterRead, sources); }
        }
        internal void Run(bool current, Dictionary<string, float>[] inputs, int calls, int groups, bool distinct = false)
        {
            for (int group = 0; group < groups; group++)
            {
                if (current)
                {
                    var read = Current.CreateReadProjection(actor); if (sources != null) NewSources.SetValue(read, sources);
                    for (int i = 0; i < calls; i++) consumed += read.Project(inputs[distinct ? group * calls + i : i]).RevisionKey.Length;
                }
                else
                {
                    var read = Old.CreateReadProjection(actor); if (sources != null) OldSources.SetValue(read, sources);
                    for (int i = 0; i < calls; i++) consumed += read.Project(inputs[distinct ? group * calls + i : i]).RevisionKey.Length;
                }
            }
        }
    }

    private sealed class Fixture : IDisposable
    {
        internal readonly CharacterActor Actor; internal readonly GameplayEffectDefinitionSO Definition = ScriptableObject.CreateInstance<GameplayEffectDefinitionSO>();
        internal readonly GameplayEffectConditionDefinitionSO Condition = ScriptableObject.CreateInstance<GameplayEffectConditionDefinitionSO>();
        internal readonly BindingOrderProjectorB60Reference Before; internal readonly CharacterDerivedStatsSnapshotProjector After;
        internal readonly OldKey Read; internal readonly NewKey Write; internal readonly List<string> Calls = new();
        internal IGameplayEffectSource[] Sources; internal readonly Source Source; internal IList<GameplayEffectBinding> Input;
        internal GameplayEffectBindingOrderRead Order; internal bool Logging = true;
        internal readonly Dictionary<string, float> Values = BindingOrderReadOptimizationVerifier.Values(1); internal readonly GameplayEffectContext Context = new();
        internal Fixture(CharacterActor actor, int count, string shape, int sourceCount = 1)
        {
            Actor = actor; Definition.Configure(1, "effect:qa:binding-order", GameplayEffectTargetIds.MoveSpeed, default, default, GameplayEffectSourceKind.All, default, float.MinValue, float.MaxValue); Condition.Configure(1, "condition:qa:binding-order", "");
            var rows = Enumerable.Range(0, count).Select(i => i % 7 == 6 ? null : Binding(i % 3 == 0 ? "same" : "row:" + (count - i), .125f)).ToList();
            if (shape == "array") Input = rows.ToArray(); else if (shape == "subclass") Input = new LoggedSubclass(rows, this); else Input = rows;
            IReadOnlyList<GameplayEffectBinding> effects = shape == "readonly" ? rows.AsReadOnly() : shape == "custom" ? new LoggedCollection(rows, this) : (IReadOnlyList<GameplayEffectBinding>)Input;
            Source = new Source(this, "a", effects); Sources = Enumerable.Range(0, sourceCount).Select(i => i == 0 ? Source : new Source(this, "b", rows)).Cast<IGameplayEffectSource>().ToArray(); Order = new(sourceCount);
            Before = (BindingOrderProjectorB60Reference)FormatterServices.GetUninitializedObject(typeof(BindingOrderProjectorB60Reference)); After = (CharacterDerivedStatsSnapshotProjector)FormatterServices.GetUninitializedObject(typeof(CharacterDerivedStatsSnapshotProjector));
            Read = (OldKey)typeof(BindingOrderProjectorB60Reference).GetMethod("BuildRevisionKey", Private).CreateDelegate(typeof(OldKey), Before);
            Write = (NewKey)typeof(CharacterDerivedStatsSnapshotProjector).GetMethod("WriteRevisionKey", Private).CreateDelegate(typeof(NewKey), After);
        }
        internal GameplayEffectBinding Binding(string id, float value) => new() { bindingId = id, value = value, definition = Definition };
        internal string Key(bool current) => current ? Write(Actor, Sources, Values, Context, false, Order, out _) : Read(Actor, Sources, Values, Context);
        internal void Replace() { Input = Input.Concat(new[] { Binding("added", .125f) }).ToArray(); Source.Raw = (IReadOnlyList<GameplayEffectBinding>)Input; }
        internal string InputView() => JsonConvert.SerializeObject(Input.Select(row => row == null ? null : new { row.bindingId, bits = BitConverter.SingleToInt32Bits(row.value), id = row.definition?.EffectId, target = row.definition?.TargetId, condition = row.condition?.ConditionId }));
        internal void Log(string value) { if (Logging) Calls.Add(value); }
        public void Dispose() { UnityEngine.Object.DestroyImmediate(Definition); UnityEngine.Object.DestroyImmediate(Condition); }
    }
    private sealed class Source : IGameplayEffectSource
    {
        private readonly Fixture f; private readonly string name; internal IReadOnlyList<GameplayEffectBinding> Raw; internal Exception Error; internal Action OnEffects, OnReference;
        internal Source(Fixture f, string name, IReadOnlyList<GameplayEffectBinding> rows) { this.f = f; this.name = name; Raw = rows; }
        public GameplayEffectSourceRef SourceRef { get { if (f.Logging) f.Log(name + ":ref"); OnReference?.Invoke(); return new(GameplayEffectSourceKind.Trait, "qa:order:" + name); } }
        public IReadOnlyList<GameplayEffectBinding> Effects { get { if (f.Logging) f.Log(name + ":effects"); if (Error != null) throw Error; OnEffects?.Invoke(); return Raw; } }
    }
    private sealed class LoggedCollection : IReadOnlyList<GameplayEffectBinding>
    {
        private readonly List<GameplayEffectBinding> rows; private readonly Fixture f; internal bool Fail;
        internal LoggedCollection(List<GameplayEffectBinding> rows, Fixture f) { this.rows = rows; this.f = f; }
        public int Count { get { f.Log("unexpected:Count"); throw new InvalidOperationException("qa:custom-count"); } }
        public GameplayEffectBinding this[int index] { get { f.Log("unexpected:indexer"); throw new InvalidOperationException("qa:custom-indexer"); } }
        public IEnumerator<GameplayEffectBinding> GetEnumerator() { f.Log("enumerator"); try { for (int i = 0; i < rows.Count; i++) { f.Log("move:" + i); if (Fail && i == 2) throw new InvalidOperationException("qa:enumeration"); yield return rows[i]; } f.Log("end"); } finally { f.Log("dispose"); } }
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
    private sealed class LoggedSubclass : List<GameplayEffectBinding>, IEnumerable<GameplayEffectBinding>
    {
        private readonly Fixture f; internal LoggedSubclass(IEnumerable<GameplayEffectBinding> rows, Fixture f) : base(rows) { this.f = f; }
        IEnumerator<GameplayEffectBinding> IEnumerable<GameplayEffectBinding>.GetEnumerator() { f.Log("subclass-enumerator"); return base.GetEnumerator(); }
    }
    private static Dictionary<string, float> Values(float value) => new(StringComparer.Ordinal) { [GameplayEffectTargetIds.MoveSpeed] = value };
    private static Dictionary<string, float>[] Inputs(int count) => Enumerable.Range(1, count).Select(i => Values(i)).ToArray();
    private static object Field(object owner, string name) => owner.GetType().GetField(name, Private).GetValue(owner);
    private static IDictionary Cache(object owner) => (IDictionary)Field(owner, "cache");
    private static CharacterDerivedStatsSnapshotProjector Clone(CharacterDerivedStatsSnapshotProjector o) => new((IGameContentDefinitionSource)Field(o, "content"), (ICharacterEquipmentGameplayEffectSourceQuery)Field(o, "equipment"), (ICharacterTransientGameplayEffectSourceQuery)Field(o, "transient"), (ExtremeTraitRuntime)Field(o, "extremeTraits"), (IGameClock)Field(o, "gameClock"), (ICharacterSurgicalPartGameplayEffectSourceQuery)Field(o, "surgicalParts"));
    private static BindingOrderProjectorB60Reference OldClone(CharacterDerivedStatsSnapshotProjector o) => new((IGameContentDefinitionSource)Field(o, "content"), (ICharacterEquipmentGameplayEffectSourceQuery)Field(o, "equipment"), (ICharacterTransientGameplayEffectSourceQuery)Field(o, "transient"), (ExtremeTraitRuntime)Field(o, "extremeTraits"), (IGameClock)Field(o, "gameClock"), (ICharacterSurgicalPartGameplayEffectSourceQuery)Field(o, "surgicalParts"));
    private static string Owner(CharacterActor actor) => JsonConvert.SerializeObject(new { actor.Progression.GrowthState, acquired = actor.Progression.CaptureAcquiredTraitState(), mood = actor.Stats.CaptureMoodDeliveryTransactionState() });
    private static string View(CharacterDerivedStatsSnapshot value) => JsonConvert.SerializeObject(new { value.RevisionKey, values = value.Values.OrderBy(v => v.Key, StringComparer.Ordinal).Select(v => new { v.Key, bits = BitConverter.SingleToInt32Bits(v.Value) }), trace = value.Contributions.Select(v => new { v.EffectId, v.Source, v.BindingId, authored = BitConverter.SingleToInt32Bits(v.AuthoredValue), applied = BitConverter.SingleToInt32Bits(v.AppliedValue), v.Suppressed, v.SuppressionReason, definition = v.Definition?.EffectId, target = v.Definition?.TargetId }) });
    private static void Same(CharacterDerivedStatsSnapshot a, CharacterDerivedStatsSnapshot b)
    {
        Require(View(a) == View(b), "Full captured projection key/value bits/trace changed.");
        Require(a.Contributions.Zip(b.Contributions, (left, right) => ReferenceEquals(left.Definition, right.Definition)).All(same => same), "Contribution definition identity changed.");
    }
    private static Exception Catch(Action action) { try { action(); return null; } catch (Exception e) { return e; } }
    private static string Capture(Func<string> action) { try { return "value:" + action(); } catch (Exception e) { return "error:" + e.GetType().FullName + "|" + e.Message; } }
    private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
}
#endif
