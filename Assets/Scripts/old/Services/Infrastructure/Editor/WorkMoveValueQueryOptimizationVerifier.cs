#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using DungeonStory.Foundation;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Unity.Profiling;
using VContainer;

internal static class WorkMoveValueQueryOptimizationVerifier
{
    internal const string WorkBeforeName = "Audit.WorkValue.Before", WorkAfterName = "Audit.WorkValue.After";
    internal const string MoveBeforeName = "Audit.MoveValue.Before", MoveAfterName = "Audit.MoveValue.After";
    internal const string CapacityBeforeName = "Audit.CapacityValue.Before", CapacityAfterName = "Audit.CapacityValue.After";
    private static readonly ProfilerMarker WorkBefore = new(WorkBeforeName), WorkAfter = new(WorkAfterName);
    private static readonly ProfilerMarker MoveBefore = new(MoveBeforeName), MoveAfter = new(MoveAfterName);
    private static readonly ProfilerMarker CapBefore = new(CapacityBeforeName), CapAfter = new(CapacityAfterName);
    private const string MoveId = "performance:survival:movement-speed";
    private const string FatigueId = "performance:survival:fatigue-rate";
    private static long consumed;

    internal static JObject VerifyActual(IObjectResolver container, IReadOnlyList<CharacterActor> actors)
    {
        Require(actors.Count >= 2, "Work/move values require two real actors.");
        var spy = new ProficiencySpy(container.Resolve<ICharacterProficiencyQuery>());
        CharacterPerformanceQuery query = Create(container, spy);
        var numeric = (ICharacterPerformanceValueQuery)query;
        var reference = new WorkMoveValueQueryReference(query);
        var catalog = container.Resolve<CharacterPerformanceFormulaCatalog>();
        var all = catalog.All;
        int single = 0, work = 0, capacity = 0, failures = 0, publicTrace = 0, proficiency = 0;
        foreach (CharacterActor actor in actors.Take(2))
        {
            CompareCapacity(actor); capacity++;
            foreach (var formula in all)
                foreach (float factor in new[] { 0f, float.Epsilon, 0.5f, 1f, 2f, float.MaxValue })
                {
                    var context = new CharacterPerformanceEvaluationContext { ContextFactor = factor,
                        GameplayEffectContext = new GameplayEffectContext(new[] { "temperature:cold", "qa:value-query" }) };
                    Compare(() => reference.Evaluate(actor, formula.FormulaId, context),
                        () => numeric.EvaluateValue(actor, formula.FormulaId, context)); single++;
                    if (factor == 1f)
                    {
                        Require(Capture(() => Full(reference.Evaluate(actor, formula.FormulaId, context)))
                            == Capture(() => Full(query.Evaluate(actor, formula.FormulaId, context))), "Public full query/trace changed from B40."); publicTrace++;
                    }
                    if (formula.ExecutionWorkTypeId.Length != 0)
                    {
                        WorkTypeId id = new(formula.ExecutionWorkTypeId);
                        Compare(() => reference.EvaluateWork(actor, id, formula.ResultChannel, context),
                            () => numeric.EvaluateWorkValue(actor, id, formula.ResultChannel, context)); work++;
                        if (factor == 1f)
                        {
                            Require(Capture(() => Full(reference.EvaluateWork(actor, id, formula.ResultChannel, context)))
                                == Capture(() => Full(query.EvaluateWork(actor, id, formula.ResultChannel, context))), "Public full work trace changed from B40."); publicTrace++;
                        }
                    }
                }
        }
        var workFormula = all.First(value => value.ExecutionWorkTypeId.Length != 0
            && value.ResultChannel == CharacterPerformanceResultChannel.Speed);
        var validWork = new WorkTypeId(workFormula.ExecutionWorkTypeId);
        foreach (CharacterActor actor in new[] { actors[0], null })
        {
            CompareCapacity(actor); capacity++;
            foreach (string id in new[] { (string)null, "", MoveId, FatigueId, "qa:unknown-value-single" })
                foreach (float factor in new[] { -1f, float.NaN, float.PositiveInfinity, 0f, 1f })
                {
                    var context = new CharacterPerformanceEvaluationContext { ContextFactor = factor };
                    Compare(() => reference.Evaluate(actor, id, context), () => numeric.EvaluateValue(actor, id, context)); single++;
                }
            foreach (WorkTypeId id in new[] { default, new WorkTypeId("qa:unknown-value-work"), validWork })
                foreach (CharacterPerformanceResultChannel channel in new[] { CharacterPerformanceResultChannel.Speed,
                    workFormula.ResultChannel, (CharacterPerformanceResultChannel)int.MaxValue })
                    foreach (float factor in new[] { -1f, float.NaN, float.PositiveInfinity, 0f, 1f })
                    {
                        var context = new CharacterPerformanceEvaluationContext { ContextFactor = factor };
                        Compare(() => reference.EvaluateWork(actor, id, channel, context),
                            () => numeric.EvaluateWorkValue(actor, id, channel, context)); work++;
                    }
        }

        // An unused physical-power producer must still be rejected before a
        // movement/work result can hide invalid capacity state.
        CharacterActor first = actors[0];
        var anatomy = container.Resolve<IAnatomyHealthRuntime>().GetAnatomySnapshot(first);
        Require(container.Resolve<IAnatomyProfileCatalog>().TryGet(anatomy.ProfileId, out var profile), "No actual anatomy profile.");
        var nodes = profile.Nodes.Select(node => new AnatomyNodeDefinition(node.NodeId, node.DisplayName,
            node.ParentNodeId, node.Kind, node.Functions & ~AnatomyFunction.PhysicalPower,
            node.MaxHealth, node.CapacityWeight, node.Vital, node.Removable, node.PairedGroupId,
            node.LegacyBodyPart, node.MapsToLegacyBodyPart)).ToArray();
        var broken = Create(container, spy, new FixedProfiles(new AnatomyProfileDefinition(profile.ProfileId,
            profile.DisplayName, profile.AnatomyFamily, profile.SpeciesIds, nodes)));
        var brokenReference = new WorkMoveValueQueryReference(broken); var brokenValues = (ICharacterPerformanceValueQuery)broken;
        string originalFailure = Capture(() => Numeric(brokenReference.Evaluate(first, MoveId, null)));
        Require(originalFailure.StartsWith("error:", StringComparison.Ordinal)
            && originalFailure.Contains(CharacterFunctionalCapacityIds.GetStableId(CharacterFunctionalCapacityId.PhysicalPower))
            && originalFailure == Capture(() => Numeric(brokenValues.EvaluateValue(first, MoveId, null))),
            "Numeric single skipped unused capacity validation.");
        Require(Capture(() => Numeric(brokenReference.EvaluateWork(first, validWork, CharacterPerformanceResultChannel.Speed, null)))
            == Capture(() => Numeric(brokenValues.EvaluateWorkValue(first, validWork, CharacterPerformanceResultChannel.Speed, null))),
            "Numeric work changed capacity failure order.");

        foreach (var context in new[] { (CharacterPerformanceEvaluationContext)null,
            new CharacterPerformanceEvaluationContext { PrimaryProficiencyOverride = "qa:unknown-primary" },
            new CharacterPerformanceEvaluationContext { SecondaryProficiencyOverride = "qa:unknown-secondary" } })
        {
            Compare(() => reference.EvaluateWork(first, validWork, CharacterPerformanceResultChannel.Speed, context),
                () => numeric.EvaluateWorkValue(first, validWork, CharacterPerformanceResultChannel.Speed, context)); work++;
        }
        string frozen = Numeric(reference.Evaluate(first, MoveId, null));
        var heldFull = query.Evaluate(first, MoveId, (CharacterPerformanceEvaluationContext)null);
        Require(heldFull.Contributions.Count > 0, "Actual full trace fixture has no contributions.");
        string heldTrace = Full(heldFull);
        var detached = numeric.EvaluateValue(first, MoveId, null); detached.Value = -181f;
        Require(Numeric(numeric.EvaluateValue(first, MoveId, null)) == frozen && Full(heldFull) == heldTrace,
            "Numeric result mutation leaked into a later query or held public trace.");
        var heldCapacity = query.GetFunctionalCapacities(first);
        string heldCapTrace = JsonConvert.SerializeObject(heldCapacity.Values);
        _ = numeric.GetFunctionalCapacitiesValues(first);
        Require(JsonConvert.SerializeObject(heldCapacity.Values) == heldCapTrace, "Numeric capacity changed an earlier full trace.");

        var currentService = container.Resolve<CharacterStatsProjectionService>();
        var oldService = CloneService(currentService, new LegacyQuery(query, reference));
        foreach (CharacterActor actor in actors.Take(2))
            foreach (float sleep in new[] { 0f, 50f, 100f })
            {
                var context = new CharacterStatsProjectionContext(actor, actor.Identity, sleep, actor.Stats.InjurySeverity);
                Require(Capture(() => BitConverter.SingleToInt32Bits(oldService.GetMoveSpeed(context)))
                    == Capture(() => BitConverter.SingleToInt32Bits(currentService.GetMoveSpeed(context))),
                    "Numeric production movement/burden consumer changed result/error.");
            }
        var timings = MeasureCpu(first, query, reference, currentService, oldService, validWork);
        return new JObject { ["status"] = "PASS_WORK_MOVE_VALUES_ACTUAL", ["single_comparisons"] = single,
            ["work_comparisons"] = work, ["capacity_comparisons"] = capacity, ["matched_failures"] = failures,
            ["public_full_trace_comparisons"] = publicTrace, ["proficiency_read_comparisons"] = proficiency,
            ["all_numeric_and_failure_metadata_equal"] = true, ["all_float_bits_equal"] = true,
            ["unused_capacity_rejection_preserved"] = true, ["public_trace_and_result_isolation"] = true,
            ["production_movement_and_burden_comparisons"] = 6, ["all_14_capacity_validation_preserved"] = true,
            ["cpu"] = timings, ["allocationMeasured"] = false,
            ["scope"] = "Frozen B40 Evaluate/Work body and unchanged private capacity/resolve primitives, bound outside measurements. One captured actor per paired workload; not whole-game FPS. Natural work/move numeric markers and actual100/save/restore checked separately." };

        void Compare(Func<CharacterPerformanceSnapshot> before, Func<CharacterPerformanceSnapshot> after)
        {
            spy.Calls.Clear(); string expected = Capture(() => Numeric(before())); string[] calls = spy.Calls.ToArray();
            spy.Calls.Clear(); string actual = Capture(() => { var value = after(); Require(value.Contributions.Count == 0, "Production numeric result generated display trace."); return Numeric(value); });
            Require(expected == actual && calls.SequenceEqual(spy.Calls), "Numeric work/single metadata, float bits, failure or proficiency order changed.");
            if (calls.Length > 0) proficiency++;
            if (expected.StartsWith("error:", StringComparison.Ordinal)) failures++;
        }
        void CompareCapacity(CharacterActor actor)
        {
            string expected = Capture(() => Capacity(reference.GetFunctionalCapacities(actor)));
            string actual = Capture(() => { var value = numeric.GetFunctionalCapacitiesValues(actor);
                Require(value.Values.All(x => x.Contributions.Count == 0), "Production numeric capacities generated traces."); return Capacity(value); });
            Require(actual == expected, "All14 capacity metadata/value/error differs from B40.");
        }
    }

    internal static Action CreateRawProbe(IObjectResolver container, CharacterActor actor)
    {
        var query = (CharacterPerformanceQuery)container.Resolve<ICharacterPerformanceQuery>();
        var reference = new WorkMoveValueQueryReference(query);
        var current = container.Resolve<CharacterStatsProjectionService>();
        var original = CloneService(current, new LegacyQuery(query, reference));
        WorkTypeId work = new(container.Resolve<CharacterPerformanceFormulaCatalog>().All.First(value => value.ExecutionWorkTypeId.Length > 0
            && value.ResultChannel == CharacterPerformanceResultChannel.Speed).ExecutionWorkTypeId);
        var context = new CharacterStatsProjectionContext(actor, actor.Identity,
            actor.Stats.GetConditionValue(CharacterCondition.SLEEP, 100f), actor.Stats.InjurySeverity);
        Action[] before = { () => Consume(reference.EvaluateWork(actor, work, CharacterPerformanceResultChannel.Speed, null)),
            () => consumed += BitConverter.SingleToInt32Bits(original.GetMoveSpeed(context)),
            () => consumed += BitConverter.SingleToInt32Bits(reference.GetFunctionalCapacities(actor).Get(CharacterFunctionalCapacityId.PhysicalMobility).Value) };
        Action[] after = { () => Consume(((ICharacterPerformanceValueQuery)query).EvaluateWorkValue(actor, work, CharacterPerformanceResultChannel.Speed, null)),
            () => consumed += BitConverter.SingleToInt32Bits(current.GetMoveSpeed(context)),
            () => consumed += BitConverter.SingleToInt32Bits(((ICharacterPerformanceValueQuery)query).GetFunctionalCapacitiesValues(actor).Get(CharacterFunctionalCapacityId.PhysicalMobility).Value) };
        ProfilerMarker[] oldMarkers = { WorkBefore, MoveBefore, CapBefore }, newMarkers = { WorkAfter, MoveAfter, CapAfter };
        for (int warm = 0; warm < 16; warm++) for (int task = 0; task < 3; task++) { before[task](); after[task](); }
        bool reverse = false;
        return () => {
            for (int task = 0; task < 3; task++)
                for (int i = 0; i < 5; i++)
                    if (reverse) { Run(task, true); Run(task, false); } else { Run(task, false); Run(task, true); }
            reverse = !reverse;
        };
        void Run(int task, bool numeric)
        {
            if (numeric) { using (newMarkers[task].Auto()) after[task](); }
            else { using (oldMarkers[task].Auto()) before[task](); }
        }
    }

    private static JArray MeasureCpu(CharacterActor actor, CharacterPerformanceQuery query,
        WorkMoveValueQueryReference reference, CharacterStatsProjectionService current, CharacterStatsProjectionService original, WorkTypeId work)
    {
        var context = new CharacterStatsProjectionContext(actor, actor.Identity,
            actor.Stats.GetConditionValue(CharacterCondition.SLEEP, 100f), actor.Stats.InjurySeverity);
        Action[] before = { () => Consume(reference.EvaluateWork(actor, work, CharacterPerformanceResultChannel.Speed, null)),
            () => consumed += BitConverter.SingleToInt32Bits(original.GetMoveSpeed(context)),
            () => consumed += BitConverter.SingleToInt32Bits(reference.GetFunctionalCapacities(actor).Get(CharacterFunctionalCapacityId.PhysicalMobility).Value) };
        Action[] after = { () => Consume(((ICharacterPerformanceValueQuery)query).EvaluateWorkValue(actor, work, CharacterPerformanceResultChannel.Speed, null)),
            () => consumed += BitConverter.SingleToInt32Bits(current.GetMoveSpeed(context)),
            () => consumed += BitConverter.SingleToInt32Bits(((ICharacterPerformanceValueQuery)query).GetFunctionalCapacitiesValues(actor).Get(CharacterFunctionalCapacityId.PhysicalMobility).Value) };
        string[] tasks = { "work-query", "movement-consumer", "capacity-query" }; var rows = new JArray();
        for (int task = 0; task < tasks.Length; task++)
        {
            for (int warm = 0; warm < 16; warm++) { before[task](); after[task](); }
            for (int pair = 0; pair < 8; pair++) for (int turn = 0; turn < 2; turn++)
            {
                bool numeric = (turn == 0) == ((pair & 1) == 0); int gc = GC.CollectionCount(0);
                long start = System.Diagnostics.Stopwatch.GetTimestamp();
                for (int call = 0; call < 16; call++) if (numeric) after[task](); else before[task]();
                double ms = (System.Diagnostics.Stopwatch.GetTimestamp() - start) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                rows.Add(new JObject { ["task"] = tasks[task], ["pair"] = pair, ["variant"] = numeric ? "value" : "b40-full",
                    ["calls"] = 16, ["ms"] = ms, ["gen0"] = GC.CollectionCount(0) - gc });
            }
        }
        return rows;
    }

    private static void Consume(CharacterPerformanceSnapshot value) => consumed = unchecked(consumed
        + BitConverter.SingleToInt32Bits(value.Value) + BitConverter.SingleToInt32Bits(value.FunctionalCapacityFactor) + (value.IsApplicable ? 1 : 0));
    internal static string Numeric(CharacterPerformanceSnapshot value) => JsonConvert.SerializeObject(new {
        value.FormulaId, value.DisplayName, value.ResultChannel, value.IsApplicable, value.Failure,
        bits = new[] { value.BaseValue, value.FunctionalCapacityFactor, value.ProficiencyFactor, value.GameplayEffectFactor,
            value.ContextFactor, value.Value, value.WeightedCapacityValue, value.BottleneckCap,
            value.Failure?.CurrentValue ?? 0f, value.Failure?.RequiredValue ?? 0f }.Select(BitConverter.SingleToInt32Bits) });
    private static string Full(CharacterPerformanceSnapshot value) => Numeric(value) + "|" + JsonConvert.SerializeObject(value.Contributions)
        + "|" + string.Join(",", value.Contributions.SelectMany(x => new[] { x.AuthoredValue, x.AppliedValue }).Select(BitConverter.SingleToInt32Bits));
    private static string Capacity(CharacterFunctionalCapacitySnapshot snapshot) => JsonConvert.SerializeObject(snapshot.Values.OrderBy(x => x.CapacityId)
        .Select(x => new { x.CapacityId, x.StableId, x.IsApplicable, x.NonApplicableReason, bits = BitConverter.SingleToInt32Bits(x.Value) }));
    private static string Capture(Func<object> read)
    { try { return "value:" + read(); } catch (Exception error) { return "error:" + error.GetType().FullName + "|" + (error as ArgumentException)?.ParamName + "|" + error.Message; } }
    private static CharacterPerformanceQuery Create(IObjectResolver container, ICharacterProficiencyQuery proficiencies, IAnatomyProfileCatalog profiles = null) => new(
        container.Resolve<IAnatomyHealthRuntime>(), profiles ?? container.Resolve<IAnatomyProfileCatalog>(), proficiencies,
        container.Resolve<IGameCalendar>(), container.Resolve<CharacterDerivedStatsSnapshotProjector>(),
        container.Resolve<CharacterPerformanceFormulaCatalog>(), container.Resolve<IHeritableTraitEffectQuery>());
    private static CharacterStatsProjectionService CloneService(CharacterStatsProjectionService source, ICharacterPerformanceQuery query)
    {
        ConstructorInfo ctor = typeof(CharacterStatsProjectionService).GetConstructors().Single();
        object[] args = ctor.GetParameters().Select(parameter => parameter.Name == "performance" ? (object)query
            : typeof(CharacterStatsProjectionService).GetField(parameter.Name, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(source)).ToArray();
        return (CharacterStatsProjectionService)ctor.Invoke(args);
    }
    private sealed class LegacyQuery : ICharacterPerformanceQuery, ICharacterGameplayEffectValueQuery
    {
        private readonly CharacterPerformanceQuery query; private readonly WorkMoveValueQueryReference reference;
        internal LegacyQuery(CharacterPerformanceQuery query, WorkMoveValueQueryReference reference) { this.query = query; this.reference = reference; }
        public CharacterFunctionalCapacitySnapshot GetFunctionalCapacities(CharacterActor actor) => reference.GetFunctionalCapacities(actor);
        public CharacterPerformanceSnapshot Evaluate(CharacterActor actor, string id, float factor = 1f, GameplayEffectContext context = null) => reference.Evaluate(actor, id, factor, context);
        public CharacterPerformanceSnapshot Evaluate(CharacterActor actor, string id, CharacterPerformanceEvaluationContext context) => reference.Evaluate(actor, id, context);
        public CharacterPerformanceSnapshot EvaluateWork(CharacterActor actor, WorkTypeId id, CharacterPerformanceResultChannel channel, CharacterPerformanceEvaluationContext context) => reference.EvaluateWork(actor, id, channel, context);
        public IReadOnlyList<CharacterPerformanceSnapshot> EvaluateMany(CharacterActor actor, IReadOnlyList<string> ids, CharacterPerformanceEvaluationContext context = null) => query.EvaluateMany(actor, ids, context);
        public IReadOnlyList<CharacterPerformanceSnapshot> EvaluateManyValues(CharacterActor actor, IReadOnlyList<string> ids, CharacterPerformanceEvaluationContext context = null) => query.EvaluateManyValues(actor, ids, context);
        public IReadOnlyList<CharacterPerformanceSnapshot> EvaluateDomain(CharacterActor actor, CharacterPerformanceFormulaDomain domain) => query.EvaluateDomain(actor, domain);
        public GameplayEffectProjectionResult ProjectGameplayEffectValue(CharacterActor actor, string id, float value, GameplayEffectContext context = null) => query.ProjectGameplayEffectValue(actor, id, value, context);
    }
    private sealed class ProficiencySpy : ICharacterProficiencyQuery
    {
        private readonly ICharacterProficiencyQuery inner; internal readonly List<string> Calls = new();
        internal ProficiencySpy(ICharacterProficiencyQuery inner) { this.inner = inner; }
        public bool TryGetProficiency(CharacterId id, CharacterProficiencyId proficiencyId, long hour, out CharacterProficiencySnapshot value)
        { Calls.Add("try|" + id.Value + "|" + proficiencyId.Value + "|" + hour.ToString(CultureInfo.InvariantCulture)); return inner.TryGetProficiency(id, proficiencyId, hour, out value); }
        public IReadOnlyList<CharacterProficiencySnapshot> GetAllProficiencies(CharacterId id, long hour)
        { Calls.Add("all|" + id.Value + "|" + hour.ToString(CultureInfo.InvariantCulture)); return inner.GetAllProficiencies(id, hour); }
    }
    private sealed class FixedProfiles : IAnatomyProfileCatalog
    {
        private readonly AnatomyProfileDefinition profile; internal FixedProfiles(AnatomyProfileDefinition profile) { this.profile = profile; }
        public IReadOnlyList<AnatomyProfileDefinition> Profiles => new[] { profile };
        public AnatomyProfileDefinition GetDefaultHumanoid() => profile;
        public AnatomyProfileDefinition GetForSpecies(string id) => profile;
        public bool TryGet(string id, out AnatomyProfileDefinition value) { value = profile; return id == profile.ProfileId; }
        public IReadOnlyList<string> Validate() => Array.Empty<string>();
    }
    private static void Require(bool value, string message) { if (!value) throw new InvalidOperationException(message); }
}
#endif
