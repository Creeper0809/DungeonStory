#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Newtonsoft.Json.Linq;
using Unity.Profiling;
using VContainer;

public static class PerformanceValueQueryOptimizationVerifier
{
    internal const string BeforeName = "Audit.PerformanceValues.Before";
    internal const string AfterName = "Audit.PerformanceValues.After";
    private static readonly ProfilerMarker Before = new(BeforeName);
    private static readonly ProfilerMarker After = new(AfterName);
    private static readonly string[] ExposureIds = {
        "performance:survival:cold-exposure", "performance:survival:heat-exposure" };

    private static int[] Bits(IReadOnlyList<CharacterPerformanceSnapshot> values) => values.Select(value => BitConverter.SingleToInt32Bits(value.Value)).ToArray();
    private static IReadOnlyList<CharacterPerformanceSnapshot> Full(ICharacterPerformanceQuery query, CharacterActor actor,
        IReadOnlyList<string> ids, CharacterPerformanceEvaluationContext context = null) =>
        query.EvaluateMany(actor, ids, context);

    private static string Outcome(Func<IReadOnlyList<CharacterPerformanceSnapshot>> query, bool requireNoTrace = false)
    {
        try
        {
            var values = query();
            if (requireNoTrace) Require(values.All(value => value.Contributions.Count == 0), "Value-only production query generated display traces.");
            var metadata = new JArray(values.Select(value => JObject.FromObject(new {
                value.FormulaId, value.DisplayName, value.ResultChannel, value.BaseValue, value.FunctionalCapacityFactor,
                value.ProficiencyFactor, value.GameplayEffectFactor, value.ContextFactor, value.Value,
                value.WeightedCapacityValue, value.BottleneckCap, value.IsApplicable, value.Failure })));
            var bits = values.SelectMany(value => new[] { value.BaseValue, value.FunctionalCapacityFactor,
                value.ProficiencyFactor, value.GameplayEffectFactor, value.ContextFactor, value.Value,
                value.WeightedCapacityValue, value.BottleneckCap,
                value.Failure?.CurrentValue ?? 0f, value.Failure?.RequiredValue ?? 0f }).Select(BitConverter.SingleToInt32Bits);
            return "value:" + metadata.ToString(Newtonsoft.Json.Formatting.None) + "|" + string.Join(",", bits);
        }
        catch (Exception error)
        { return "error:" + error.GetType().FullName + "|" + (error as ArgumentException)?.ParamName + "|" + error.Message; }
    }

    private static CharacterPerformanceQuery Create(IObjectResolver container,
        ICharacterProficiencyQuery proficiencies, IAnatomyProfileCatalog profiles = null) => new(
            container.Resolve<IAnatomyHealthRuntime>(), profiles ?? container.Resolve<IAnatomyProfileCatalog>(),
            proficiencies, container.Resolve<IGameCalendar>(),
            container.Resolve<CharacterDerivedStatsSnapshotProjector>(), container.Resolve<CharacterPerformanceFormulaCatalog>(),
            container.Resolve<IHeritableTraitEffectQuery>());

    public static JObject VerifySingleValues(IObjectResolver container, IReadOnlyList<CharacterActor> actors)
    {
        Require(actors.Count >= 2, "Two actual actors are required for single-value comparison.");
        var query = Create(container, container.Resolve<ICharacterProficiencyQuery>());
        var numeric = (ICharacterPerformanceValueQuery)query;
        var formulas = container.Resolve<CharacterPerformanceFormulaCatalog>().All;
        int comparisons = 0;
        foreach (CharacterActor actor in actors.Take(2))
        foreach (var formula in formulas)
        {
            string expected = Outcome(() => new[] { query.Evaluate(actor, formula.FormulaId) });
            string actual = Outcome(() => new[] { numeric.EvaluateValue(actor, formula.FormulaId, null) }, requireNoTrace: true);
            Require(expected == actual, "Selected numeric formula differs: " + formula.FormulaId);
            comparisons++;
        }
        CharacterActor first = actors[0];
        var anatomy = container.Resolve<IAnatomyHealthRuntime>().GetAnatomySnapshot(first);
        Require(container.Resolve<IAnatomyProfileCatalog>().TryGet(anatomy.ProfileId, out var profile), "Actual anatomy profile missing.");
        var nodes = profile.Nodes.Select(node => new AnatomyNodeDefinition(node.NodeId, node.DisplayName,
            node.ParentNodeId, node.Kind, node.Functions & ~AnatomyFunction.PhysicalPower,
            node.MaxHealth, node.CapacityWeight, node.Vital, node.Removable, node.PairedGroupId,
            node.LegacyBodyPart, node.MapsToLegacyBodyPart)).ToArray();
        var incomplete = new AnatomyProfileDefinition(profile.ProfileId, profile.DisplayName,
            profile.AnatomyFamily, profile.SpeciesIds, nodes);
        var broken = Create(container, container.Resolve<ICharacterProficiencyQuery>(), new FixedProfiles(incomplete));
        var brokenNumeric = (ICharacterPerformanceValueQuery)broken;
        string unaffected = ExposureIds[0];
        Require(!formulas.First(value => value.FormulaId == unaffected).CapacityInputs
            .Any(input => input.CapacityId == CharacterFunctionalCapacityId.PhysicalPower), "Unrelated-capacity fixture is not independent.");
        Require(Outcome(() => new[] { query.Evaluate(first, unaffected) })
            == Outcome(() => new[] { brokenNumeric.EvaluateValue(first, unaffected, null) }, requireNoTrace: true),
            "Single numeric formula evaluated an undeclared capacity.");
        string required = formulas.First(value => value.CapacityInputs
            .Any(input => input.CapacityId == CharacterFunctionalCapacityId.PhysicalPower)).FormulaId;
        string failure = Outcome(() => new[] { broken.Evaluate(first, required) });
        Require(failure.StartsWith("error:", StringComparison.Ordinal)
            && failure == Outcome(() => new[] { brokenNumeric.EvaluateValue(first, required, null) }),
            "Declared missing capacity lost its failure.");
        return new JObject { ["status"] = "PASS_SELECTED_SINGLE_CAPACITIES", ["actors"] = 2,
            ["formula_comparisons"] = comparisons, ["declared_capacity_failure"] = true,
            ["undeclared_capacity_skipped"] = true, ["full_query_still_rejects"] = true };
    }

    public static JObject Verify(IObjectResolver container, IReadOnlyList<CharacterActor> actors)
    {
        Require(actors.Count >= 2, "Two real actors are required for performance value regression.");
        var spy = new ProficiencySpy(container.Resolve<ICharacterProficiencyQuery>());
        var query = Create(container, spy);
        var formulas = container.Resolve<CharacterPerformanceFormulaCatalog>().All;
        int compared = 0, proficiencyCases = 0, rejected = 0;
        foreach (CharacterActor actor in actors.Take(2))
            foreach (var formula in formulas)
                foreach (float factor in new[] { 0f, 0.5f, 1f, 2f })
                {
                    var context = new CharacterPerformanceEvaluationContext { ContextFactor = factor };
                    string[] ids = { formula.FormulaId, formula.FormulaId };
                    spy.Calls.Clear();
                    string expected = Outcome(() => Full(query, actor, ids, context));
                    string[] expectedCalls = spy.Calls.ToArray();
                    spy.Calls.Clear();
                    string actual = Outcome(() => query.EvaluateManyValues(actor, ids, context), requireNoTrace: true);
                    Require(expected == actual && expectedCalls.SequenceEqual(spy.Calls),
                        "Value/float bits/exception/proficiency query order differs for " + formula.FormulaId);
                    if (expectedCalls.Length > 0) proficiencyCases++;
                    if (expected.StartsWith("error:", StringComparison.Ordinal)) rejected++;
                    compared++;
                }
        Require(proficiencyCases > 0, "No production proficiency reads were covered.");
        foreach (CharacterActor actor in new[] { actors[0], null })
            foreach (string[] ids in new[] { null, Array.Empty<string>(), ExposureIds,
                new[] { "qa:unknown-value-formula" }, new[] { ExposureIds[0], "qa:unknown-later-value-formula" } })
                foreach (float factor in new[] { -1f, float.NaN, float.PositiveInfinity, 0f, 1f })
                {
                    var context = new CharacterPerformanceEvaluationContext { ContextFactor = factor };
                    spy.Calls.Clear();
                    string expected = Outcome(() => Full(query, actor, ids, context));
                    string[] expectedCalls = spy.Calls.ToArray();
                    spy.Calls.Clear();
                    string actual = Outcome(() => query.EvaluateManyValues(actor, ids, context), requireNoTrace: true);
                    Require(expected == actual && expectedCalls.SequenceEqual(spy.Calls),
                        "Value query changed input rejection order or read side effects.");
                    if (expected.StartsWith("error:", StringComparison.Ordinal)) rejected++;
                    compared++;
                }

        CharacterActor first = actors[0];
        var anatomy = container.Resolve<IAnatomyHealthRuntime>().GetAnatomySnapshot(first);
        Require(container.Resolve<IAnatomyProfileCatalog>().TryGet(anatomy.ProfileId, out var profile), "Actual anatomy profile missing.");
        // PhysicalPower is unused by the cold/heat formulas. All numerical
        // capacity validation must still reject its deliberately absent producer.
        var nodes = profile.Nodes.Select(node => new AnatomyNodeDefinition(node.NodeId, node.DisplayName,
            node.ParentNodeId, node.Kind, node.Functions & ~AnatomyFunction.PhysicalPower,
            node.MaxHealth, node.CapacityWeight, node.Vital, node.Removable, node.PairedGroupId,
            node.LegacyBodyPart, node.MapsToLegacyBodyPart)).ToArray();
        var invalidProfile = new AnatomyProfileDefinition(profile.ProfileId, profile.DisplayName,
            profile.AnatomyFamily, profile.SpeciesIds, nodes);
        var broken = Create(container, spy, new FixedProfiles(invalidProfile));
        string[] lateUnknown = { ExposureIds[0], "qa:unknown-after-unused-capacity" };
        string oldFailure = Outcome(() => Full(broken, first, lateUnknown));
        string newFailure = Outcome(() => broken.EvaluateManyValues(first, lateUnknown), requireNoTrace: true);
        Require(oldFailure == newFailure && oldFailure.StartsWith("error:", StringComparison.Ordinal)
            && oldFailure.Contains(CharacterFunctionalCapacityIds.GetStableId(CharacterFunctionalCapacityId.PhysicalPower)),
            "Value query skipped unused capacity validation or prefetched the later formula.");

        var performance = container.Resolve<ICharacterPerformanceQuery>();
        int[] frozen = Bits(Full(performance, first, ExposureIds));
        var result = performance.EvaluateManyValues(first, ExposureIds);
        Require(Bits(result).SequenceEqual(frozen), "Real cold/heat value identity changed.");
        Require(result is CharacterPerformanceSnapshot[], "Value result must own its detached result array.");
        ((CharacterPerformanceSnapshot[])result)[0].Value = -157f;
        Require(Bits(performance.EvaluateManyValues(first, ExposureIds)).SequenceEqual(frozen)
            && Bits(Full(performance, first, ExposureIds)).SequenceEqual(frozen), "Value result leaked mutation into another query.");
        var full = performance.EvaluateMany(first, ExposureIds);
        Require(full.Any(value => value.Contributions.Count > 0), "Full public performance traces disappeared.");
        string publicTrace = JObject.FromObject(new { values = full }).ToString(Newtonsoft.Json.Formatting.None);
        _ = performance.EvaluateManyValues(first, ExposureIds);
        Require(JObject.FromObject(new { values = full }).ToString(Newtonsoft.Json.Formatting.None) == publicTrace,
            "Value query mutated an earlier full trace result.");
        return new JObject { ["status"] = "PASS_PERFORMANCE_VALUE_QUERY",
            ["formula_actor_context_comparisons"] = compared, ["exception_comparisons"] = rejected,
            ["proficiency_read_cases"] = proficiencyCases, ["unused_capacity_and_late_formula_rejections"] = 1,
            ["float_bits_equal"] = true, ["all_result_and_failure_metadata_equal"] = true, ["production_value_traces_empty"] = true, ["proficiency_calls_arguments_order_equal"] = true,
            ["public_full_traces_preserved"] = true, ["detached_result_and_recovery"] = true,
            ["cpu"] = MeasureCpu(performance, first) };
    }

    public static Action CreateRawProbe(CharacterActor actor, ICharacterPerformanceQuery query)
    {
        bool reverse = false;
        return () =>
        {
            IReadOnlyList<CharacterPerformanceSnapshot> before = null;
            IReadOnlyList<CharacterPerformanceSnapshot> after = null;
            for (int turn = 0; turn < 2; turn++)
                if ((turn == 0) == reverse)
                { using (After.Auto()) after = query.EvaluateManyValues(actor, ExposureIds); }
                else
                { using (Before.Auto()) before = query.EvaluateMany(actor, ExposureIds); }
            reverse = !reverse;
            Require(Bits(before).SequenceEqual(Bits(after)),
                "Paired full/value cold/heat result changed.");
        };
    }

    private static JArray MeasureCpu(ICharacterPerformanceQuery query, CharacterActor actor)
    {
        const int calls = 16;
        int expected = Bits(Full(query, actor, ExposureIds)).Aggregate(0, (sum, value) => unchecked(sum + value));
        int Run(bool numeric)
        {
            int sum = 0;
            for (int i = 0; i < calls; i++)
            {
                if (numeric)
                {
                    var values = query.EvaluateManyValues(actor, ExposureIds);
                    sum = unchecked(sum + BitConverter.SingleToInt32Bits(values[0].Value) + BitConverter.SingleToInt32Bits(values[1].Value));
                }
                else
                {
                    var snapshots = query.EvaluateMany(actor, ExposureIds);
                    sum = unchecked(sum + BitConverter.SingleToInt32Bits(snapshots[0].Value) + BitConverter.SingleToInt32Bits(snapshots[1].Value));
                }
            }
            return sum;
        }
        for (int warmup = 0; warmup < 4; warmup++)
        {
            Require(Run(false) == unchecked(expected * calls), "Full performance warmup checksum changed.");
            Require(Run(true) == unchecked(expected * calls), "Value performance warmup checksum changed.");
        }
        var rows = new JArray();
        for (int pair = 0; pair < 16; pair++)
            for (int turn = 0; turn < 2; turn++)
            {
                bool numeric = (turn == 0) == ((pair & 1) == 0);
                int gen0 = GC.CollectionCount(0), gen1 = GC.CollectionCount(1), gen2 = GC.CollectionCount(2);
                long started = System.Diagnostics.Stopwatch.GetTimestamp();
                int checksum = Run(numeric);
                long elapsed = System.Diagnostics.Stopwatch.GetTimestamp() - started;
                Require(checksum == unchecked(expected * calls), "Performance CPU checksum changed.");
                rows.Add(new JObject { ["pair"] = pair, ["variant"] = numeric ? "value" : "full",
                    ["calls"] = calls, ["total_ms"] = elapsed * 1000.0 / System.Diagnostics.Stopwatch.Frequency,
                    ["gen0"] = GC.CollectionCount(0) - gen0, ["gen1"] = GC.CollectionCount(1) - gen1,
                    ["gen2"] = GC.CollectionCount(2) - gen2,
                    ["scope"] = "Same real actor/cold-heat formulas; alternating; original snapshot.Value accesses versus trace-free snapshot.Value accesses; shared desktop Mono Editor, no affinity/frequency control; includes identical bit checksum work; not FPS." });
            }
        return rows;
    }

    private sealed class ProficiencySpy : ICharacterProficiencyQuery
    {
        private readonly ICharacterProficiencyQuery inner;
        internal readonly List<string> Calls = new();
        internal ProficiencySpy(ICharacterProficiencyQuery inner) { this.inner = inner; }
        public bool TryGetProficiency(CharacterId characterId, CharacterProficiencyId proficiencyId,
            long absoluteHour, out CharacterProficiencySnapshot snapshot)
        {
            Calls.Add("try|" + characterId.Value + "|" + proficiencyId.Value + "|" + absoluteHour.ToString(CultureInfo.InvariantCulture));
            return inner.TryGetProficiency(characterId, proficiencyId, absoluteHour, out snapshot);
        }
        public IReadOnlyList<CharacterProficiencySnapshot> GetAllProficiencies(CharacterId characterId, long absoluteHour)
        {
            Calls.Add("all|" + characterId.Value + "|" + absoluteHour.ToString(CultureInfo.InvariantCulture));
            return inner.GetAllProficiencies(characterId, absoluteHour);
        }
    }

    private sealed class FixedProfiles : IAnatomyProfileCatalog
    {
        private readonly AnatomyProfileDefinition profile;
        internal FixedProfiles(AnatomyProfileDefinition profile) { this.profile = profile; }
        public IReadOnlyList<AnatomyProfileDefinition> Profiles => new[] { profile };
        public AnatomyProfileDefinition GetDefaultHumanoid() => profile;
        public AnatomyProfileDefinition GetForSpecies(string speciesId) => profile;
        public bool TryGet(string profileId, out AnatomyProfileDefinition result)
        { result = profile; return profile.ProfileId == profileId; }
        public IReadOnlyList<string> Validate() => Array.Empty<string>();
    }

    private static void Require(bool value, string message)
    { if (!value) throw new InvalidOperationException(message); }
}
#endif
