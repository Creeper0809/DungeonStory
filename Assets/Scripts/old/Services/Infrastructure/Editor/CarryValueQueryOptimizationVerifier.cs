#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Unity.Profiling;
using UnityEngine;

internal static class CarryValueQueryOptimizationVerifier
{
    internal const string BeforeName = "Audit.CarryLimit.Before", AfterName = "Audit.CarryLimit.After";
    private const string Formula = "performance:survival:haul-capacity";
    private static readonly ProfilerMarker Before = new(BeforeName), After = new(AfterName);
    private static long consumed;

    internal static JObject VerifyControlled()
    {
        var host = new GameObject("QA carry numeric facade"); host.SetActive(false);
        CharacterActor actor = null;
        int comparisons = 0, rejected = 0, routes = 0;
        try
        {
            actor = host.AddComponent<CharacterActor>();
            var stats = host.GetComponent<CharacterStats>();
            var carry = host.AddComponent<CharacterCarryInventory>();
            Set(actor, "runtimeStateInitialized", true);
            Set(actor, "abilityCache", host.GetComponent<CharacterAbilityCache>());
            Set(actor, "characterStats", stats);
            Set(stats, "actor", actor);
            foreach (Spy spy in new Spy[] { new Spy(), new NumericSpy() })
            {
                Set(stats, "performance", spy);
                spy.Snapshot = Snapshot(0.76f);
                var context = new CharacterPerformanceEvaluationContext { ContextFactor = -0f,
                    GameplayEffectContext = new GameplayEffectContext(new[] { "qa:carry" }) };
                foreach (var value in new[] { (CharacterPerformanceEvaluationContext)null, context })
                {
                    spy.Calls.Clear();
                    Require(ReferenceEquals(stats.EvaluatePerformanceValue(Formula, value), spy.Snapshot), "Numeric facade changed snapshot identity.");
                    Require(spy.Calls.SequenceEqual(new[] { spy is NumericSpy ? "value" : value == null ? "float" : "context" })
                        && ReferenceEquals(spy.Actor, actor) && spy.Id == Formula, "Numeric facade changed route/actor/formula.");
                    if (spy is NumericSpy)
                        Require(value == null ? spy.Context.ContextFactor == 1f && spy.Context.GameplayEffectContext == null
                            : ReferenceEquals(spy.Context, value), "Numeric facade changed the evaluation context.");
                    else
                        Require(value == null ? spy.Factor == 1f && spy.EffectContext == null
                            : ReferenceEquals(spy.Context, value), "Legacy facade changed the original overload arguments.");
                    spy.Calls.Clear();
                    Require(ReferenceEquals(stats.EvaluatePerformance(Formula, value), spy.Snapshot)
                        && spy.Calls.SequenceEqual(new[] { value == null ? "float" : "context" }), "Public full facade changed route or snapshot.");
                    routes++;
                }
                foreach (var snapshot in Matrix())
                {
                    spy.Snapshot = snapshot;
                    Set(carry, "actor", null);
                    var reference = new CarryValueQueryReference(carry);
                    string expected = Capture(reference.GetBaseCarryLimit);
                    string actual = Capture(carry.GetBaseCarryLimit);
                    Require(expected == actual, "Carry numeric route changed strict result/failure contract: " + expected + " != " + actual);
                    Require(ReferenceEquals(Get(carry, "actor"), actor), "Carry actor cache stopped resolving its component.");
                    if (expected.StartsWith("error:", StringComparison.Ordinal)) rejected++;
                    comparisons++;
                }
                spy.Snapshot = Snapshot(0.76f);
                Require(Capture(carry.GetBaseCarryLimit) == "value:" + BitConverter.SingleToInt32Bits(19f), "Ordinary carry fixture did not exercise the expected 19kg value.");
                spy.Snapshot = Snapshot(0f, false, Failure(0.09f, 0.1f));
                Require(Capture(carry.GetBaseCarryLimit) == "value:0", "Valid unavailable carry did not return exact zero.");
                var sentinel = new InvalidOperationException("qa-carry-authority-failure");
                spy.Error = sentinel;
                Require(ReferenceEquals(Catch(() => stats.EvaluatePerformance(Formula)), sentinel)
                    && ReferenceEquals(Catch(() => stats.EvaluatePerformanceValue(Formula)), sentinel), "Facade replaced the authority exception.");
                spy.Error = null;
                Set(stats, "actor", null); spy.Calls.Clear();
                Require(Capture(() => stats.EvaluatePerformance(Formula).Value) == Capture(() => stats.EvaluatePerformanceValue(Formula).Value)
                    && spy.Calls.Count == 0, "Unbound actor guard changed or read the backend.");
                Set(stats, "actor", actor);
            }
            Set(stats, "performance", null);
            Require(Capture(() => stats.EvaluatePerformance(Formula).Value) == Capture(() => stats.EvaluatePerformanceValue(Formula).Value), "Missing stats authority guard changed.");
            Set(actor, "characterStats", null);
            Require(Capture(new CarryValueQueryReference(carry).GetBaseCarryLimit) == Capture(carry.GetBaseCarryLimit), "Missing actor Stats failure changed.");
        }
        finally
        {
            if (actor != null) Set(actor, "characterStats", null);
            UnityEngine.Object.DestroyImmediate(host);
        }
        // Reuse the existing focused public-behavior fixtures, including a real
        // equipped physical harness, retained load, zero movement and round trip.
        var existing = new JArray();
        foreach (string name in new[] { "VerifyCarryTargetBandAuthority", "VerifyCarryWeightPenalty",
            "VerifyUnavailableCarryAndZeroMovement", "VerifyEquippedHaulingHarnessMassSingleAuthority" })
        {
            var method = typeof(PhysicalItemDebugScenarios).GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic);
            Require(method != null, "Existing focused carry fixture is missing: " + name);
            existing.Add(new JObject { ["case"] = name, ["details"] = (string)method.Invoke(null, null) });
        }
        return new JObject { ["status"] = "PASS_CARRY_VALUE_CONTROLLED", ["carry_comparisons"] = comparisons,
            ["matched_rejections"] = rejected, ["facade_route_cases"] = routes,
            ["legacy_and_numeric_backend"] = true, ["exception_identity"] = true,
            ["strict_null_formula_threshold_failure_guards"] = true, ["public_full_facade_unchanged"] = true,
            ["existing_focused_carry_cases"] = existing };
    }

    internal static JObject VerifyActual(IReadOnlyList<CharacterActor> actors)
    {
        Require(actors.Count >= 2, "Carry values require two real actors.");
        var cases = new JArray();
        foreach (var actor in actors.Take(2))
        {
            var carry = actor.CarryInventory ?? throw new InvalidOperationException("Actual actor has no carry owner.");
            var reference = new CarryValueQueryReference(carry);
            _ = reference.GetBaseCarryLimit(); _ = carry.GetBaseCarryLimit();
            string owner = JsonConvert.SerializeObject(carry.Capture());
            string expected = Capture(reference.GetBaseCarryLimit), actual = Capture(carry.GetBaseCarryLimit);
            Require(expected == actual && expected.StartsWith("value:", StringComparison.Ordinal), "Actual carry differs from B41 or fixture is unavailable.");
            var full = actor.Stats.EvaluatePerformance(Formula);
            string trace = JsonConvert.SerializeObject(full);
            var numeric = actor.Stats.EvaluatePerformanceValue(Formula);
            Require(numeric.Contributions.Count == 0 && full.Contributions.Count > 0, "Actual numeric/full carry trace separation was not exercised.");
            Require(trace == JsonConvert.SerializeObject(full) && owner == JsonConvert.SerializeObject(carry.Capture()), "Carry query changed the owner or a held public trace.");
            cases.Add(new JObject { ["result"] = actual, ["owner_unchanged"] = true,
                ["full_trace_count"] = full.Contributions.Count, ["numeric_trace_count"] = numeric.Contributions.Count });
        }
        var first = actors[0].CarryInventory;
        var old = new CarryValueQueryReference(first);
        Action before = () => Consume(old.GetBaseCarryLimit()), after = () => Consume(first.GetBaseCarryLimit());
        for (int i = 0; i < 16; i++) { before(); after(); }
        var timings = new JArray();
        for (int pair = 0; pair < 8; pair++) for (int turn = 0; turn < 2; turn++)
        {
            bool numeric = (turn == 0) == ((pair & 1) == 0); int gc = GC.CollectionCount(0);
            long start = System.Diagnostics.Stopwatch.GetTimestamp();
            for (int call = 0; call < 16; call++) if (numeric) after(); else before();
            double ms = (System.Diagnostics.Stopwatch.GetTimestamp() - start) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            timings.Add(new JObject { ["pair"] = pair, ["variant"] = numeric ? "value" : "b41-full", ["calls"] = 16,
                ["ms"] = ms, ["gen0"] = GC.CollectionCount(0) - gc });
        }
        return new JObject { ["status"] = "PASS_CARRY_VALUES_ACTUAL", ["actors"] = cases,
            ["cpu"] = timings, ["allocationMeasured"] = false,
            ["scope"] = "Exact B41 consumer/full stats facade versus current numeric consumer; same captured actor/physical harness query. Binding, JSON and owner snapshots outside measured scopes; no whole-game FPS/RAM claim." };
    }

    internal static Action CreateRawProbe(CharacterActor actor)
    {
        var carry = actor.CarryInventory ?? throw new InvalidOperationException("Raw carry probe has no actual owner.");
        var reference = new CarryValueQueryReference(carry);
        for (int i = 0; i < 16; i++) { Consume(reference.GetBaseCarryLimit()); Consume(carry.GetBaseCarryLimit()); }
        bool reverse = false;
        return () => { for (int i = 0; i < 5; i++)
            if (reverse) { Run(true); Run(false); } else { Run(false); Run(true); } reverse = !reverse; };
        void Run(bool numeric)
        {
            if (numeric) { using (After.Auto()) Consume(carry.GetBaseCarryLimit()); }
            else { using (Before.Auto()) Consume(reference.GetBaseCarryLimit()); }
        }
    }

    private static IEnumerable<CharacterPerformanceSnapshot> Matrix()
    {
        yield return null;
        foreach (string id in new[] { (string)null, "", "qa:wrong-carry-formula" })
        { var value = Snapshot(1f); value.FormulaId = id; yield return value; }
        foreach (float value in new[] { 1f, 0.76f, float.Epsilon, float.MaxValue, 0f, -0f, -1f, float.NaN, float.PositiveInfinity, float.NegativeInfinity })
        {
            yield return Snapshot(value);
            yield return Snapshot(value, false, Failure(0.09f, 0.1f));
            yield return Snapshot(value, true, Failure(0.09f, 0.1f));
        }
        yield return Snapshot(0f, false);
        foreach (float current in new[] { -1f, -0f, 0f, 0.09f, 0.1f, 0.2f, float.NaN, float.PositiveInfinity })
            foreach (float required in new[] { -1f, 0f, 0.1f, float.NaN, float.PositiveInfinity })
                yield return Snapshot(0f, false, Failure(current, required));
        foreach (string code in new[] { (string)null, "", "MissingProficiencyContext" })
        { var failure = Failure(0.09f, 0.1f); failure.Code = code; yield return Snapshot(0f, false, failure); }
        foreach (string id in new[] { (string)null, "", " " })
        { var failure = Failure(0.09f, 0.1f); failure.CapacityId = id; yield return Snapshot(0f, false, failure); }
    }
    private static CharacterPerformanceSnapshot Snapshot(float value, bool applicable = true, CharacterPerformanceFailure failure = null) => new()
    { FormulaId = Formula, DisplayName = "QA carry", Value = value, IsApplicable = applicable, Failure = failure,
        Contributions = Array.Empty<CharacterPerformanceContributionTrace>() };
    private static CharacterPerformanceFailure Failure(float current, float required) => new()
    { Code = "RequiredFunctionalCapacityBelowThreshold", CapacityId = CharacterFunctionalCapacityIds.PhysicalPower,
        CurrentValue = current, RequiredValue = required, Message = "qa carry unavailable" };
    private static object Get(object target, string field) => target.GetType().GetField(field, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(target);
    private static void Set(object target, string field, object value) => target.GetType().GetField(field, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(target, value);
    private static string Capture(Func<float> read)
    { try { return "value:" + BitConverter.SingleToInt32Bits(read()); } catch (Exception error) { return "error:" + error.GetType().FullName + "|" + (error as ArgumentException)?.ParamName + "|" + error.Message; } }
    private static Exception Catch(Action read) { try { read(); return null; } catch (Exception error) { return error; } }
    private static void Consume(float value) => consumed = unchecked(consumed + BitConverter.SingleToInt32Bits(value));
    private static void Require(bool value, string message) { if (!value) throw new InvalidOperationException(message); }

    private class Spy : ICharacterPerformanceQuery
    {
        internal readonly List<string> Calls = new(); internal CharacterPerformanceSnapshot Snapshot;
        internal CharacterActor Actor; internal string Id; internal CharacterPerformanceEvaluationContext Context;
        internal float Factor; internal GameplayEffectContext EffectContext; internal Exception Error;
        protected CharacterPerformanceSnapshot Read(string route, CharacterActor actor, string id, CharacterPerformanceEvaluationContext context)
        { Calls.Add(route); Actor = actor; Id = id; Context = context; if (Error != null) throw Error; return Snapshot; }
        public CharacterPerformanceSnapshot Evaluate(CharacterActor actor, string id, float factor = 1f, GameplayEffectContext context = null)
        { Factor = factor; EffectContext = context; return Read("float", actor, id, null); }
        public CharacterPerformanceSnapshot Evaluate(CharacterActor actor, string id, CharacterPerformanceEvaluationContext context) => Read("context", actor, id, context);
        public CharacterFunctionalCapacitySnapshot GetFunctionalCapacities(CharacterActor actor) => throw new NotSupportedException();
        public CharacterPerformanceSnapshot EvaluateWork(CharacterActor actor, WorkTypeId id, CharacterPerformanceResultChannel channel, CharacterPerformanceEvaluationContext context) => throw new NotSupportedException();
        public IReadOnlyList<CharacterPerformanceSnapshot> EvaluateMany(CharacterActor actor, IReadOnlyList<string> ids, CharacterPerformanceEvaluationContext context = null) => throw new NotSupportedException();
        public IReadOnlyList<CharacterPerformanceSnapshot> EvaluateManyValues(CharacterActor actor, IReadOnlyList<string> ids, CharacterPerformanceEvaluationContext context = null) => throw new NotSupportedException();
        public IReadOnlyList<CharacterPerformanceSnapshot> EvaluateDomain(CharacterActor actor, CharacterPerformanceFormulaDomain domain) => throw new NotSupportedException();
    }
    private sealed class NumericSpy : Spy, ICharacterPerformanceValueQuery
    {
        public CharacterPerformanceSnapshot EvaluateValue(CharacterActor actor, string id, CharacterPerformanceEvaluationContext context, CharacterFunctionalCapacitySnapshot capacities = null) => Read("value", actor, id, context);
        public CharacterFunctionalCapacitySnapshot GetFunctionalCapacitiesValues(CharacterActor actor) => throw new NotSupportedException();
        public CharacterPerformanceSnapshot EvaluateWorkValue(CharacterActor actor, WorkTypeId id, CharacterPerformanceResultChannel channel, CharacterPerformanceEvaluationContext context) => throw new NotSupportedException();
    }
}
#endif
