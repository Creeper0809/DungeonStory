#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using DungeonStory.Foundation;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Unity.Profiling;
using UnityEngine;

internal static class SourceArrayOwnershipVerifier
{
    internal const string Prefix = "Audit.SourceArrayOwnership.";
    internal static readonly string[] Names = { Prefix + "Once.Before", Prefix + "Once.After", Prefix + "Two.Before", Prefix + "Two.After", Prefix + "Triple.Before", Prefix + "Triple.After", Prefix + "Quad.Before", Prefix + "Quad.After", Prefix + "Direct.Before", Prefix + "Direct.After", Prefix + "Incremental.Before", Prefix + "Incremental.After" };
    private static readonly ProfilerMarker[] Markers = Names.Select(n => new ProfilerMarker(n)).ToArray();
    private static readonly ProfilerMarker Setup = new(Prefix + "Setup");
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private static long consumed;

    internal static Action CreateSmallSortProbe(IReadOnlyList<CharacterActor> actors,
        CharacterDerivedStatsSnapshotProjector projector, out string report)
    {
        JObject verification = VerifySourceSortKeyForBatch(actors, projector);
        var inputs = actors.Where(actor => actor != null && actor.Stats != null && !actor.IsDead)
            .Select(actor => new List<IGameplayEffectSource>(projector.CollectSources(actor))).ToArray();
        verification["actualLists"] = inputs.Length;
        verification["sourceCounts"] = JObject.FromObject(inputs.GroupBy(rows => rows.Count)
            .ToDictionary(group => group.Key.ToString(), group => group.Count()));
        foreach (var input in inputs)
        {
            var expected = input.Where(source => source != null).OrderBy(source => (int)source.SourceRef.Kind)
                .ThenBy(source => source.SourceRef.SourceId, StringComparer.Ordinal).ToArray();
            Require(expected.SequenceEqual(CharacterDerivedStatsSnapshotProjector.SortSourcesForRead(input)),
                "Actual small-source sorting changed membership or stable order.");
        }
        report = verification.ToString();
        var before = new ProfilerMarker("Audit.SourceSort.Linq");
        var after = new ProfilerMarker("Audit.SourceSort.Small");
        return () => {
            int oldCount = 0, currentCount = 0;
            using (before.Auto())
                foreach (var input in inputs)
                    oldCount += input.Where(source => source != null).OrderBy(source => (int)source.SourceRef.Kind)
                        .ThenBy(source => source.SourceRef.SourceId, StringComparer.Ordinal).ToArray().Length;
            using (after.Auto())
                foreach (var input in inputs) currentCount += CharacterDerivedStatsSnapshotProjector.SortSourcesForRead(input).Length;
            Require(oldCount == currentCount, "Paired source sorting changed cardinality.");
        };
    }

    internal static JObject VerifySourceSortKeyForBatch(
        IReadOnlyList<CharacterActor> actors, CharacterDerivedStatsSnapshotProjector original)
    {
        Require(Enum.GetUnderlyingType(typeof(GameplayEffectSourceKind)) == typeof(int), "Source kind underlying type changed.");
        var host = new GameObject("QA Source Sort Key");
        host.SetActive(false);
        int controlled = 0, actual = 0;
        try
        {
            var actor = (CharacterActor)typeof(PhysicalItemDebugScenarios).GetMethod("InitializeFixtureActor", BindingFlags.Static | BindingFlags.NonPublic)
                .Invoke(null, new object[] { host });
            var kinds = new[] { GameplayEffectSourceKind.Trait, GameplayEffectSourceKind.Species,
                GameplayEffectSourceKind.Equipment, GameplayEffectSourceKind.EquipmentModule,
                GameplayEffectSourceKind.Status, GameplayEffectSourceKind.Research,
                GameplayEffectSourceKind.SurgicalPart, GameplayEffectSourceKind.AcquiredTrait };
            foreach (int count in new[] { 0, 1, 2, 5, 17 })
            {
                using var fixture = new Fixture(actor, 0);
                var rows = new List<IGameplayEffectSource>();
                for (int i = 0; i < count; i++)
                    rows.Add(new Fixture.Source(fixture, i % 8 == 0 ? "tie" : (count - i).ToString(), kinds[i % kinds.Length]));
                rows.Insert(count / 2, null);
                fixture.EquipmentRows = rows.ToArray();
                var expected = fixture.Old.CollectSources(actor);
                var current = fixture.Current.CollectSources(actor);
                Require(expected.Count == count && expected.SequenceEqual(current),
                    "Source sort changed membership, enum/ordinal order or duplicate-key stability.");
                controlled++;
            }
            using (var fixture = new Fixture(actor, 0))
            {
                fixture.EquipmentRows = new IGameplayEffectSource[] {
                    new Fixture.Source(fixture, "same"), new Fixture.Source(fixture, "same") };
                Require(fixture.Old.CollectSources(actor).SequenceEqual(fixture.Current.CollectSources(actor)),
                    "Two equal-key sources lost their original stable order.");
                controlled++;
            }
        }
        finally { UnityEngine.Object.DestroyImmediate(host); }
        foreach (var actor in actors.Take(2))
        {
            var pair = new Pair(actor, original);
            Require(SourceView(pair.Old.CollectSources(actor)) == SourceView(pair.Current.CollectSources(actor)),
                "Actual source order or binding fields changed.");
            actual++;
        }
        Require(actual == 2, "Source sort comparison requires two actual actors.");
        return new JObject { ["status"] = "PASS_SOURCE_SORT_INT_KEY", ["controlled_shapes"] = controlled,
            ["actual_actors"] = actual, ["coverage"] = "eight kinds/ordinal IDs/null/duplicate stable ties/empty/single",
            ["tail_benchmarks_run"] = false };
    }

    internal static JObject VerifyControlled()
    {
        var host = new GameObject("QA Source Array Ownership"); host.SetActive(false);
        var actor = (CharacterActor)typeof(PhysicalItemDebugScenarios).GetMethod("InitializeFixtureActor", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, new object[] { host });
        int comparisons = 0, errors = 0; var labels = new JArray();
        try
        {
            foreach (int count in new[] { 0, 1, 4, 32, 128 }) foreach (int mode in Enumerable.Range(0, 7))
            {
                using var a = new Fixture(actor, count); using var b = new Fixture(actor, count);
                Check(a, b, mode); Check(a, b, mode); labels.Add(count + ":" + mode);
            }
            foreach (string stage in new[] { "content:CharacterSpeciesSO", "equipment", "surgical", "status", "research", "ref:0", "effects:0" }) foreach (int mode in new[] { 0, 1, 2, 6 })
            {
                using var a = new Fixture(actor, 4); using var b = new Fixture(actor, 4);
                a.FailAt = b.FailAt = stage; Check(a, b, mode); a.FailAt = b.FailAt = null; Check(a, b, mode);
            }
            foreach (int mode in Enumerable.Range(0, 7))
            {
                using var a = new Fixture(actor, 4); using var b = new Fixture(actor, 4);
                a.OnStatus = () => a.EquipmentRows[0] = a.Replacement; b.OnStatus = () => b.EquipmentRows[0] = b.Replacement;
                Check(a, b, mode);
            }
            // The second capture of Incremental sees the mutation; the first array keeps its membership.
            using (var a = new Fixture(actor, 4)) using (var b = new Fixture(actor, 4))
            {
                a.OnEquipment = () => { if (a.EquipmentCalls == 2) a.EquipmentRows[0] = a.Replacement; };
                b.OnEquipment = () => { if (b.EquipmentCalls == 2) b.EquipmentRows[0] = b.Replacement; };
                Check(a, b, 6); Require(a.EquipmentCalls == b.EquipmentCalls && a.EquipmentCalls == 2, "Incremental lost its second capture.");
            }
            using (var f = new Fixture(actor, 4))
            {
                var first = (IGameplayEffectSource[])f.Current.CollectSources(actor); var second = (IGameplayEffectSource[])f.Current.CollectSources(actor);
                string expected = SourceView(second); Require(!ReferenceEquals(first, second) && !ReferenceEquals(first, f.EquipmentRows), "Public source membership aliases another capture/provider array.");
                first[0] = null; Require(expected == SourceView(second) && expected == SourceView(f.Current.CollectSources(actor)), "Public membership edit escaped its result.");
                var read = f.Current.CreateReadProjection(actor); var before = read.Project(Values(1));
                var held = (IGameplayEffectSource[])typeof(CharacterDerivedStatsSnapshotProjector.ReadProjection).GetField("sources", Private).GetValue(read);
                Require(!ReferenceEquals(held, first) && !ReferenceEquals(held, second) && !ReferenceEquals(held, f.EquipmentRows), "Private captured membership aliases a public/provider array.");
                f.EquipmentRows[0] = f.Replacement; Require(View(before) == View(read.Project(Values(1))), "Provider membership edit changed a held captured read.");
            }
            return new JObject { ["status"] = "PASS_SOURCE_ARRAY_OWNERSHIP_CONTROLLED", ["comparisons"] = comparisons, ["matched_errors"] = errors,
                ["count_mode_matrix"] = labels, ["all_provider_getter_clock_and_failure_traces_equal"] = true,
                ["public_and_private_membership_independent"] = true, ["binding_references_remain_live"] = true,
                ["incremental_two_captures_preserved"] = true, ["no_state_or_limit_change"] = true, ["allocationMeasured"] = false };
        }
        finally { UnityEngine.Object.DestroyImmediate(host); }
        void Check(Fixture a, Fixture b, int mode)
        {
            a.Calls.Clear(); string expected = Capture(() => a.Run(false, mode)); string trace = string.Join("|", a.Calls);
            b.Calls.Clear(); string actual = Capture(() => b.Run(true, mode));
            Require(expected == actual && trace == string.Join("|", b.Calls), "Source array result/provider/getter/clock/failure order differed.\n" + expected + "\n" + actual + "\n" + trace + "\n" + string.Join("|", b.Calls)); comparisons++; if (expected.StartsWith("error:")) errors++;
        }
    }

    internal static JObject VerifyIncrementalValues(IReadOnlyList<CharacterActor> actors,
        CharacterDerivedStatsSnapshotProjector original)
    {
        int comparisons = 0, matchedFailures = 0, actualComparisons = 0;
        var host = new GameObject("QA Incremental Numeric"); host.SetActive(false);
        var actor = (CharacterActor)typeof(PhysicalItemDebugScenarios).GetMethod("InitializeFixtureActor",
            BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, new object[] { host });
        try
        {
            foreach (int count in new[] { 0, 1, 4, 32, 128 })
            {
                using var old = new Fixture(actor, count); using var current = new Fixture(actor, count);
                Check(old, current);
                Require(current.EquipmentCalls == 1, "Incremental numeric read recollected equipment.");
                // A later public query must observe changed input, without a retained read.
                old.EquipmentRows = current.EquipmentRows = Array.Empty<IGameplayEffectSource>();
                Check(old, current);
                Require(current.EquipmentCalls == 2, "Later incremental query did not take a fresh source read.");
            }
            foreach (string stage in new[] { "content:CharacterSpeciesSO", "equipment", "surgical", "status", "research", "ref:0", "effects:0" })
            {
                using var old = new Fixture(actor, 4); using var current = new Fixture(actor, 4);
                old.FailAt = current.FailAt = stage; Check(old, current);
                old.FailAt = current.FailAt = null; Check(old, current);
            }
        }
        finally { UnityEngine.Object.DestroyImmediate(host); }
        foreach (CharacterActor actual in actors.Where(value => value != null && value.CanRunAi).Take(8))
        {
            string before = Owner(actual); var pair = new Pair(actual, original);
            foreach (string target in new[] { GameplayEffectTargetIds.MoveSpeed, GameplayEffectTargetIds.HaulCapacity,
                         GameplayEffectTargetIds.ResearchSpeed })
                for (int repeat = 0; repeat < 2; repeat++)
                {
                    int expected = BitConverter.SingleToInt32Bits(pair.Old.ProjectIncrementalMultiplier(actual, target));
                    int result = BitConverter.SingleToInt32Bits(pair.Current.ProjectIncrementalMultiplier(actual, target));
                    Require(expected == result, "Actual incremental value changed: " + target); actualComparisons++;
                }
            Require(before == Owner(actual), "Incremental numeric read changed authoritative character state.");
        }
        Require(actualComparisons >= 12, "Incremental numeric check requires actual live residents.");
        return new JObject { ["status"] = "PASS_INCREMENTAL_NUMERIC_VALUES", ["controlledComparisons"] = comparisons,
            ["matchedFailures"] = matchedFailures, ["actualComparisons"] = actualComparisons,
            ["sourceReadsPerQuery"] = 1, ["laterQueryObservesChangedInput"] = true,
            ["scope"] = "Numeric values, provider failures/retry and fresh reads; legacy getter-count/order fixture remains separate." };
        void Check(Fixture old, Fixture current)
        {
            string expected = Capture(() => old.Run(false, 6));
            string result = Capture(() => current.Run(true, 6));
            Require(expected == result, "Incremental numeric value/failure changed: " + expected + " / " + result);
            comparisons++; if (expected.StartsWith("error:")) matchedFailures++;
        }
    }

    internal static JObject VerifyActual(IReadOnlyList<CharacterActor> actors, CharacterDerivedStatsSnapshotProjector original)
    {
        int comparisons = 0; var counts = new JArray();
        foreach (CharacterActor actor in actors.Take(2))
        {
            string owner = Owner(actor); var pair = new Pair(actor, original);
            var oldSources = pair.Old.CollectSources(actor); var newSources = pair.Current.CollectSources(actor);
            Require(SourceView(oldSources) == SourceView(newSources), "Actual public source order/fields differed."); counts.Add(newSources.Count); comparisons++;
            foreach (int mode in Enumerable.Range(0, 7)) for (int repeat = 0; repeat < 2; repeat++)
            { Require(Capture(() => pair.Run(false, mode)) == Capture(() => pair.Run(true, mode)), "Actual source/project/read/incremental output differed."); comparisons++; }
            Require(owner == Owner(actor), "Actual source read changed owner.");
        }
        var result = VerifyControlled(); result["status"] = "PASS_SOURCE_ARRAY_OWNERSHIP_ACTUAL"; result["actual_comparisons"] = comparisons;
        result["actual_source_counts"] = counts; result["actual_owners_unchanged"] = true; result["tail_cpu"] = Tail(actors[0], original);
        return result;
    }

    internal static Action CreateRawProbe(CharacterActor actor, CharacterDerivedStatsSnapshotProjector original)
    {
        bool reverse = false;
        return () => {
            for (int shape = 0; shape < 6; shape++)
            {
                Pair pair;
                using (Setup.Auto()) { pair = new Pair(actor, original); pair.Measure(false, shape, 1); pair.Measure(true, shape, 1); }
                if (reverse) { Run(true); Run(false); } else { Run(false); Run(true); }
                void Run(bool current) { using (Markers[shape * 2 + (current ? 1 : 0)].Auto()) pair.Measure(current, shape, 5); }
            }
            reverse = !reverse;
        };
    }
    private static JObject Tail(CharacterActor actor, CharacterDerivedStatsSnapshotProjector original)
    {
        var result = new JObject(); var pair = new Pair(actor, original);
        for (int shape = 0; shape < 6; shape++)
        {
            for (int warm = 0; warm < 64; warm++) { pair.Measure(false, shape, 1); pair.Measure(true, shape, 1); }
            var rows = new JArray();
            for (int sample = 0; sample < 512; sample++) for (int turn = 0; turn < 2; turn++)
            {
                bool current = (turn == 0) == ((sample & 1) == 0); int gc = GC.CollectionCount(0); long start = Stopwatch.GetTimestamp(); pair.Measure(current, shape, 1); long elapsed = Stopwatch.GetTimestamp() - start;
                rows.Add(new JObject { ["pair"] = sample, ["variant"] = current ? "owned" : "b61", ["groups"] = 1, ["ms"] = elapsed * 1000d / Stopwatch.Frequency, ["gen0"] = GC.CollectionCount(0) - gc });
            }
            result[new[] { "Once", "Two", "Triple", "Quad", "Direct", "Incremental" }[shape]] = rows;
        }
        return result;
    }

    private sealed class Pair
    {
        internal readonly SourceArrayProjectorB61Reference Old; internal readonly CharacterDerivedStatsSnapshotProjector Current;
        private readonly CharacterActor actor; private readonly Dictionary<string, float>[] inputs = Enumerable.Range(1, 4).Select(Values).ToArray();
        internal Pair(CharacterActor actor, CharacterDerivedStatsSnapshotProjector original)
        {
            this.actor = actor;
            Old = new(Read<IGameContentDefinitionSource>(original, "content"), Read<ICharacterEquipmentGameplayEffectSourceQuery>(original, "equipment"), Read<ICharacterTransientGameplayEffectSourceQuery>(original, "transient"), Read<ExtremeTraitRuntime>(original, "extremeTraits"), Read<IGameClock>(original, "gameClock"), Read<ICharacterSurgicalPartGameplayEffectSourceQuery>(original, "surgicalParts"));
            Current = new(Read<IGameContentDefinitionSource>(original, "content"), Read<ICharacterEquipmentGameplayEffectSourceQuery>(original, "equipment"), Read<ICharacterTransientGameplayEffectSourceQuery>(original, "transient"), Read<ExtremeTraitRuntime>(original, "extremeTraits"), Read<IGameClock>(original, "gameClock"), Read<ICharacterSurgicalPartGameplayEffectSourceQuery>(original, "surgicalParts"));
        }
        internal string Run(bool current, int mode)
        {
            if (mode == 0) return SourceView(current ? Current.CollectSources(actor) : Old.CollectSources(actor));
            if (mode == 1) return View(current ? Current.Project(actor, inputs[0]) : Old.Project(actor, inputs[0]));
            if (mode == 6) return BitConverter.SingleToInt32Bits(current ? Current.ProjectIncrementalMultiplier(actor, GameplayEffectTargetIds.MoveSpeed) : Old.ProjectIncrementalMultiplier(actor, GameplayEffectTargetIds.MoveSpeed)).ToString();
            string result = "";
            if (current) { var read = Current.CreateReadProjection(actor); for (int i = 0; i < mode - 1; i++) result += View(read.Project(inputs[i])); }
            else { var read = Old.CreateReadProjection(actor); for (int i = 0; i < mode - 1; i++) result += View(read.Project(inputs[i])); }
            return result;
        }
        internal void Measure(bool current, int shape, int groups)
        {
            for (int group = 0; group < groups; group++)
            {
                if (shape == 4) { consumed += (current ? Current.Project(actor, inputs[0]) : Old.Project(actor, inputs[0])).RevisionKey.Length; continue; }
                if (shape == 5) { consumed += BitConverter.SingleToInt32Bits(current ? Current.ProjectIncrementalMultiplier(actor, GameplayEffectTargetIds.MoveSpeed) : Old.ProjectIncrementalMultiplier(actor, GameplayEffectTargetIds.MoveSpeed)); continue; }
                if (current) { var read = Current.CreateReadProjection(actor); for (int i = 0; i <= shape; i++) consumed += read.Project(inputs[i]).RevisionKey.Length; }
                else { var read = Old.CreateReadProjection(actor); for (int i = 0; i <= shape; i++) consumed += read.Project(inputs[i]).RevisionKey.Length; }
            }
        }
    }

    private sealed class Fixture : IDisposable, IGameContentDefinitionSource, ICharacterEquipmentGameplayEffectSourceQuery, ICharacterSurgicalPartGameplayEffectSourceQuery, ICharacterTransientGameplayEffectSourceQuery, IGameClock
    {
        internal readonly CharacterActor Actor; internal readonly SourceArrayProjectorB61Reference Old; internal readonly CharacterDerivedStatsSnapshotProjector Current;
        internal readonly List<string> Calls = new(); internal IGameplayEffectSource[] EquipmentRows; internal readonly Source Replacement;
        internal string FailAt; internal Action OnStatus, OnEquipment; internal int EquipmentCalls;
        private readonly GameplayEffectDefinitionSO definition = ScriptableObject.CreateInstance<GameplayEffectDefinitionSO>();
        private readonly Dictionary<string, float>[] inputs = Enumerable.Range(1, 4).Select(Values).ToArray();
        internal Fixture(CharacterActor actor, int count)
        {
            Actor = actor; definition.Configure(1, "effect:qa:source-array", GameplayEffectTargetIds.MoveSpeed, default, default, GameplayEffectSourceKind.All, default, float.MinValue, float.MaxValue);
            EquipmentRows = Enumerable.Range(0, count).Select(i => (IGameplayEffectSource)new Source(this, i.ToString())).ToArray(); Replacement = new(this, "replacement");
            var traits = new ExtremeTraitRuntime(new CharacterIdentityStateStore()); Old = new(this, this, this, traits, this, this); Current = new(this, this, this, traits, this, this);
        }
        internal string Run(bool current, int mode)
        {
            if (mode == 0) return SourceView(current ? Current.CollectSources(Actor) : Old.CollectSources(Actor));
            if (mode == 1) return View(current ? Current.Project(Actor, inputs[0]) : Old.Project(Actor, inputs[0]));
            if (mode == 6) return BitConverter.SingleToInt32Bits(current ? Current.ProjectIncrementalMultiplier(Actor, GameplayEffectTargetIds.MoveSpeed) : Old.ProjectIncrementalMultiplier(Actor, GameplayEffectTargetIds.MoveSpeed)).ToString();
            string result = "";
            if (current) { var read = Current.CreateReadProjection(Actor); for (int i = 0; i < mode - 1; i++) result += View(read.Project(inputs[i])); }
            else { var read = Old.CreateReadProjection(Actor); for (int i = 0; i < mode - 1; i++) result += View(read.Project(inputs[i])); }
            return result;
        }
        internal void Event(string stage) { Calls.Add(stage); if (stage == FailAt) throw new InvalidOperationException("qa:source-array:" + stage); }
        public IReadOnlyList<T> GetAll<T>() where T : ScriptableObject { Event("content:" + typeof(T).Name); return Array.Empty<T>(); }
        public T RequireSingle<T>() where T : ScriptableObject => throw new NotSupportedException();
        public IReadOnlyList<IGameplayEffectSource> GetEquipmentSources(CharacterActor actor) { EquipmentCalls++; Event("equipment"); OnEquipment?.Invoke(); return EquipmentRows; }
        public IReadOnlyList<IGameplayEffectSource> GetInstalledPartSources(CharacterActor actor) { Event("surgical"); return new IGameplayEffectSource[] { null }; }
        public IReadOnlyList<IGameplayEffectSource> GetStatusSources(CharacterActor actor) { Event("status"); OnStatus?.Invoke(); return null; }
        public IReadOnlyList<IGameplayEffectSource> GetCompletedResearchSources(CharacterActor actor) { Event("research"); return Array.Empty<IGameplayEffectSource>(); }
        public float DeltaTime => 0f; public float Time { get { Event("clock"); return 0; } } public int FrameCount => 0; public bool IsPaused => false;
        public void Dispose() => UnityEngine.Object.DestroyImmediate(definition);
        internal sealed class Source : IGameplayEffectSource
        {
            private readonly Fixture f; private readonly string id; private readonly GameplayEffectBinding[] effects; private readonly GameplayEffectSourceKind kind;
            internal Source(Fixture f, string id, GameplayEffectSourceKind kind = GameplayEffectSourceKind.Equipment) { this.f = f; this.id = id; this.kind = kind; effects = new[] { new GameplayEffectBinding { bindingId = "source:" + id, definition = f.definition, value = .01f } }; }
            public GameplayEffectSourceRef SourceRef { get { f.Event("ref:" + id); return new(kind, "qa:source-array:" + id); } }
            public IReadOnlyList<GameplayEffectBinding> Effects { get { f.Event("effects:" + id); return effects; } }
        }
    }
    private static Dictionary<string, float> Values(int value) => new(StringComparer.Ordinal) { [GameplayEffectTargetIds.MoveSpeed] = value };
    private static T Read<T>(object owner, string name) => (T)owner.GetType().GetField(name, Private).GetValue(owner);
    private static string SourceView(IReadOnlyList<IGameplayEffectSource> rows) => JsonConvert.SerializeObject(rows.Select(s => s == null ? null : new { s.SourceRef, effects = s.Effects?.Select(b => b == null ? null : new { b.bindingId, bits = BitConverter.SingleToInt32Bits(b.value), id = b.definition?.EffectId, target = b.definition?.TargetId, condition = b.condition?.ConditionId }) }));
    private static string View(CharacterDerivedStatsSnapshot result) => JsonConvert.SerializeObject(new { result.RevisionKey, values = result.Values.OrderBy(v => v.Key, StringComparer.Ordinal).Select(v => new { v.Key, bits = BitConverter.SingleToInt32Bits(v.Value) }), trace = result.Contributions.Select(c => new { c.EffectId, c.Source, c.BindingId, authored = BitConverter.SingleToInt32Bits(c.AuthoredValue), applied = BitConverter.SingleToInt32Bits(c.AppliedValue), c.Suppressed, c.SuppressionReason, definition = c.Definition?.EffectId }) });
    private static string Owner(CharacterActor actor) => JsonConvert.SerializeObject(new { actor.Progression.GrowthState, acquired = actor.Progression.CaptureAcquiredTraitState(), mood = actor.Stats.CaptureMoodDeliveryTransactionState() });
    private static string Capture(Func<string> work) { try { return "value:" + work(); } catch (Exception e) { return "error:" + e.GetType().FullName + "|" + e.Message; } }
    private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
}
#endif
