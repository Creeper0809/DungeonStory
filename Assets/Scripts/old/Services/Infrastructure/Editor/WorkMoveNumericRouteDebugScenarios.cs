#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;

public static class WorkMoveNumericRouteDebugScenarios
{
    public static JObject VerifyForBatch() => new Verification().Run();

    private sealed class Verification
    {
        private const string Formula = "  performance:qa:unknown-numeric-route  ";
        private readonly WorkTypeId workType = new("work:qa:unknown-numeric-route");
        private int checks;

        internal JObject Run()
        {
            VerifyBackend(new LegacySpy(), numeric: false);
            VerifyBackend(new DualSpy(), numeric: true);
            VerifyNullQuery();
            return new JObject
            {
                ["status"] = "PASS_WORK_MOVE_NUMERIC_ROUTES",
                ["checks"] = new JArray("legacy-four-routes", "numeric-four-routes",
                    "argument-boundaries", "exception-identity", "metadata-identity", "null-query-parity"),
                ["count"] = checks,
                ["legacy_passthrough"] = true,
                ["numeric_only_dispatch"] = true,
                ["failure_identity"] = true,
                ["metadata_identity"] = true
            };
        }

        private void VerifyBackend(LegacySpy spy, bool numeric)
        {
            // Null actors and unknown IDs are deliberately forwarded to the spy.
            CharacterActor actor = null;
            var effectContext = new GameplayEffectContext(new[] { "qa:route-condition" });
            var context = new CharacterPerformanceEvaluationContext
            {
                ContextFactor = 2.25f,
                GameplayEffectContext = effectContext,
                PrimaryProficiencyOverride = "qa:primary",
                SecondaryProficiencyOverride = "qa:secondary"
            };
            const CharacterPerformanceResultChannel channel = CharacterPerformanceResultChannel.Quality;
            float factor = BitConverter.Int32BitsToSingle(int.MinValue);

            CharacterFunctionalCapacitySnapshot capacities =
                CharacterPerformanceValueQueries.GetFunctionalCapacities(spy, actor);
            Check(ReferenceEquals(capacities, spy.Capacities), "Capacity token identity changed.");
            Check(capacities.Values.Count == 14, "Capacity token is incomplete.");
            CharacterFunctionalCapacityValue unavailable = capacities.Get(CharacterFunctionalCapacityId.ImmuneDefense);
            Check(!unavailable.IsApplicable && unavailable.NonApplicableReason == "qa:capacity-unavailable"
                && ReferenceEquals(unavailable.Contributions, spy.Trace), "Capacity metadata changed.");
            CheckRoute(spy, numeric ? "numeric-capacities" : "legacy-capacities", actor);

            CheckSnapshot(CharacterPerformanceValueQueries.Evaluate(spy, actor, Formula, factor, effectContext), spy);
            CheckRoute(spy, numeric ? "numeric-evaluate" : "legacy-float", actor);
            Check(spy.LastFormula == Formula, "Float overload normalized the formula ID.");
            Check(numeric
                ? spy.LastContext != null
                    && Bits(spy.LastContext.ContextFactor) == Bits(factor)
                    && ReferenceEquals(spy.LastContext.GameplayEffectContext, effectContext)
                : Bits(spy.LastFactor) == Bits(factor)
                    && ReferenceEquals(spy.LastEffectContext, effectContext), "Float overload arguments changed.");
            CharacterPerformanceEvaluationContext firstNumericContext = spy.LastContext;

            CheckSnapshot(CharacterPerformanceValueQueries.Evaluate(spy, actor, Formula, context), spy);
            CheckRoute(spy, numeric ? "numeric-evaluate" : "legacy-context", actor);
            Check(spy.LastFormula == Formula && ReferenceEquals(spy.LastContext, context)
                && context.ContextFactor == 2.25f && ReferenceEquals(context.GameplayEffectContext, effectContext)
                && context.PrimaryProficiencyOverride == "qa:primary" && context.SecondaryProficiencyOverride == "qa:secondary",
                "Context overload did not forward the original context.");

            CheckSnapshot(CharacterPerformanceValueQueries.EvaluateWork(spy, actor, workType, channel, context), spy);
            CheckRoute(spy, numeric ? "numeric-work" : "legacy-work", actor);
            Check(spy.LastWorkType == workType && spy.LastChannel == channel
                && ReferenceEquals(spy.LastContext, context) && context.ContextFactor == 2.25f
                && ReferenceEquals(context.GameplayEffectContext, effectContext)
                && context.PrimaryProficiencyOverride == "qa:primary" && context.SecondaryProficiencyOverride == "qa:secondary",
                "Work route arguments changed.");
            Check(numeric
                ? spy.FullCalls == 0 && ((DualSpy)spy).NumericCapacityCalls == 1
                    && ((DualSpy)spy).NumericEvaluationCalls == 2 && ((DualSpy)spy).NumericWorkCalls == 1
                : spy.CapacityCalls == 1 && spy.FloatCalls == 1 && spy.ContextCalls == 1 && spy.WorkCalls == 1,
                "A route called the wrong capability or legacy overload.");

            CheckSnapshot(CharacterPerformanceValueQueries.Evaluate(spy, actor, Formula, factor, effectContext, capacities), spy);
            CheckRoute(spy, numeric ? "numeric-evaluate" : "legacy-float", actor);
            Check(!numeric || ReferenceEquals(((DualSpy)spy).LastCapacities, capacities), "Movement capacity snapshot was not forwarded.");

            float nan = BitConverter.Int32BitsToSingle(unchecked((int)0x7fc12345));
            CheckSnapshot(CharacterPerformanceValueQueries.Evaluate(spy, actor, Formula, nan, effectContext), spy);
            CheckRoute(spy, numeric ? "numeric-evaluate" : "legacy-float", actor);
            Check(Bits(numeric ? spy.LastContext.ContextFactor : spy.LastFactor) == Bits(nan),
                "The router rejected or normalized a NaN factor.");
            Check(numeric
                ? !ReferenceEquals(spy.LastContext, firstNumericContext)
                    && !ReferenceEquals(spy.LastContext, context)
                    && ReferenceEquals(spy.LastContext.GameplayEffectContext, effectContext)
                : ReferenceEquals(spy.LastEffectContext, effectContext), "Float context ownership changed.");

            var failure = new InvalidOperationException("qa:route-failure");
            spy.ExceptionToThrow = failure;
            Action[] routes =
            {
                () => CharacterPerformanceValueQueries.GetFunctionalCapacities(spy, actor),
                () => CharacterPerformanceValueQueries.Evaluate(spy, actor, Formula, factor, effectContext),
                () => CharacterPerformanceValueQueries.Evaluate(spy, actor, Formula, context),
                () => CharacterPerformanceValueQueries.Evaluate(spy, actor, Formula, factor, effectContext, capacities),
                () => CharacterPerformanceValueQueries.EvaluateWork(spy, actor, workType, channel, context)
            };
            foreach (Action route in routes)
                Check(ReferenceEquals(CaptureFailure(route), failure), "A route replaced or swallowed the backend exception.");
            Check(!numeric || spy.FullCalls == 0, "Numeric failure dispatch called a public full method.");
        }

        private void VerifyNullQuery()
        {
            ICharacterPerformanceQuery query = null;
            var context = new CharacterPerformanceEvaluationContext();
            var effectContext = new GameplayEffectContext();
            AssertSameNullFailure(() => query.GetFunctionalCapacities(null),
                () => CharacterPerformanceValueQueries.GetFunctionalCapacities(query, null));
            AssertSameNullFailure(() => query.Evaluate(null, Formula, float.NaN, effectContext),
                () => CharacterPerformanceValueQueries.Evaluate(query, null, Formula, float.NaN, effectContext));
            AssertSameNullFailure(() => query.Evaluate(null, Formula, context),
                () => CharacterPerformanceValueQueries.Evaluate(query, null, Formula, context));
            AssertSameNullFailure(() => query.EvaluateWork(null, workType, CharacterPerformanceResultChannel.Quality, context),
                () => CharacterPerformanceValueQueries.EvaluateWork(query, null, workType, CharacterPerformanceResultChannel.Quality, context));
        }

        private void AssertSameNullFailure(Action direct, Action routed)
        {
            Exception expected = CaptureFailure(direct);
            Exception actual = CaptureFailure(routed);
            Check(expected != null && actual != null && expected.GetType() == actual.GetType()
                && expected.Message == actual.Message, "Null query failure differs from the original public call.");
        }

        private void CheckRoute(LegacySpy spy, string route, CharacterActor actor) =>
            Check(spy.LastRoute == route && ReferenceEquals(spy.LastActor, actor), "Route or actor argument changed.");

        private void CheckSnapshot(CharacterPerformanceSnapshot actual, LegacySpy spy)
        {
            Check(ReferenceEquals(actual, spy.Snapshot), "Performance token identity changed.");
            Check(!actual.IsApplicable && actual.FormulaId == "qa:sentinel-formula"
                && actual.DisplayName == "qa:sentinel-display" && actual.ResultChannel == CharacterPerformanceResultChannel.Recovery
                && ReferenceEquals(actual.Failure, spy.Failure) && actual.Failure.Message == "qa:sentinel-failure"
                && actual.Failure.Code == "qa:sentinel-code" && actual.Failure.CurrentValue == 0.25f
                && actual.Failure.RequiredValue == 0.5f && actual.Failure.CapacityId == CharacterFunctionalCapacityIds.ImmuneDefense
                && actual.Value == 0.625f && actual.BaseValue == 2f && actual.FunctionalCapacityFactor == 0.75f
                && actual.ProficiencyFactor == 1.25f && actual.GameplayEffectFactor == 1.5f
                && actual.ContextFactor == 0.5f && actual.WeightedCapacityValue == 0.6f && actual.BottleneckCap == 0.8f
                && ReferenceEquals(actual.Contributions, spy.Trace) && actual.Contributions.Count == 1
                && actual.Contributions[0].SourceKind == "qa:source-kind"
                && actual.Contributions[0].SourceId == "qa:source" && actual.Contributions[0].TargetId == "qa:target"
                && actual.Contributions[0].AuthoredValue == 0.5f && actual.Contributions[0].AppliedValue == 0.25f
                && actual.Contributions[0].Detail == "qa:trace", "Router altered snapshot metadata.");
        }

        private void Check(bool value, string message)
        {
            checks++;
            if (!value) throw new InvalidOperationException("WorkMoveNumericRoute: " + message);
        }

        private static int Bits(float value) => BitConverter.SingleToInt32Bits(value);

        private static Exception CaptureFailure(Action action)
        {
            try { action(); return null; }
            catch (Exception error) { return error; }
        }
    }

    private class LegacySpy : ICharacterPerformanceQuery
    {
        internal readonly CharacterPerformanceContributionTrace[] Trace =
        {
            new() { SourceKind = "qa:source-kind", SourceId = "qa:source", TargetId = "qa:target",
                AuthoredValue = 0.5f, AppliedValue = 0.25f, Detail = "qa:trace" }
        };
        internal readonly CharacterPerformanceFailure Failure = new()
        {
            Code = "qa:sentinel-code", CapacityId = CharacterFunctionalCapacityIds.ImmuneDefense,
            CurrentValue = 0.25f, RequiredValue = 0.5f, Message = "qa:sentinel-failure"
        };
        internal readonly CharacterPerformanceSnapshot Snapshot;
        internal readonly CharacterFunctionalCapacitySnapshot Capacities;
        internal Exception ExceptionToThrow;
        internal int CapacityCalls, FloatCalls, ContextCalls, WorkCalls;
        internal int FullCalls => CapacityCalls + FloatCalls + ContextCalls + WorkCalls;
        internal string LastRoute, LastFormula;
        internal CharacterActor LastActor;
        internal float LastFactor;
        internal GameplayEffectContext LastEffectContext;
        internal CharacterPerformanceEvaluationContext LastContext;
        internal WorkTypeId LastWorkType;
        internal CharacterPerformanceResultChannel LastChannel;

        internal LegacySpy()
        {
            var values = new List<CharacterFunctionalCapacityValue>();
            foreach (CharacterFunctionalCapacityId id in Enum.GetValues(typeof(CharacterFunctionalCapacityId)))
                values.Add(new CharacterFunctionalCapacityValue(id, id != CharacterFunctionalCapacityId.ImmuneDefense,
                    0.5f + (int)id / 32f, id == CharacterFunctionalCapacityId.ImmuneDefense ? "qa:capacity-unavailable" : string.Empty, Trace));
            Capacities = new CharacterFunctionalCapacitySnapshot(values);
            Snapshot = new CharacterPerformanceSnapshot
            {
                FormulaId = "qa:sentinel-formula", DisplayName = "qa:sentinel-display",
                ResultChannel = CharacterPerformanceResultChannel.Recovery, IsApplicable = false,
                Failure = Failure, Contributions = Trace, Value = 0.625f, BaseValue = 2f,
                FunctionalCapacityFactor = 0.75f, ProficiencyFactor = 1.25f, GameplayEffectFactor = 1.5f,
                ContextFactor = 0.5f, WeightedCapacityValue = 0.6f, BottleneckCap = 0.8f
            };
        }

        protected void Observe(string route, CharacterActor actor)
        {
            LastRoute = route;
            LastActor = actor;
        }

        protected void ThrowIfRequested()
        {
            if (ExceptionToThrow != null) throw ExceptionToThrow;
        }

        public CharacterFunctionalCapacitySnapshot GetFunctionalCapacities(CharacterActor actor)
        { CapacityCalls++; Observe("legacy-capacities", actor); ThrowIfRequested(); return Capacities; }

        public CharacterPerformanceSnapshot Evaluate(CharacterActor actor, string formulaId,
            float contextFactor = 1f, GameplayEffectContext effectContext = null)
        {
            FloatCalls++; Observe("legacy-float", actor); LastFormula = formulaId;
            LastFactor = contextFactor; LastEffectContext = effectContext; ThrowIfRequested(); return Snapshot;
        }

        public CharacterPerformanceSnapshot Evaluate(CharacterActor actor, string formulaId,
            CharacterPerformanceEvaluationContext context)
        {
            ContextCalls++; Observe("legacy-context", actor); LastFormula = formulaId;
            LastContext = context; ThrowIfRequested(); return Snapshot;
        }

        public CharacterPerformanceSnapshot EvaluateWork(CharacterActor actor, WorkTypeId workTypeId,
            CharacterPerformanceResultChannel resultChannel, CharacterPerformanceEvaluationContext context)
        {
            WorkCalls++; Observe("legacy-work", actor); LastWorkType = workTypeId;
            LastChannel = resultChannel; LastContext = context; ThrowIfRequested(); return Snapshot;
        }

        public IReadOnlyList<CharacterPerformanceSnapshot> EvaluateDomain(CharacterActor actor,
            CharacterPerformanceFormulaDomain domain) => throw new NotSupportedException();
        public IReadOnlyList<CharacterPerformanceSnapshot> EvaluateMany(CharacterActor actor,
            IReadOnlyList<string> formulaIds, CharacterPerformanceEvaluationContext context = null) => throw new NotSupportedException();
        public IReadOnlyList<CharacterPerformanceSnapshot> EvaluateManyValues(CharacterActor actor,
            IReadOnlyList<string> formulaIds, CharacterPerformanceEvaluationContext context = null) => throw new NotSupportedException();
    }

    private sealed class DualSpy : LegacySpy, ICharacterPerformanceValueQuery
    {
        internal int NumericCapacityCalls, NumericWorkCalls, NumericEvaluationCalls;
        internal CharacterFunctionalCapacitySnapshot LastCapacities;

        public CharacterFunctionalCapacitySnapshot GetFunctionalCapacitiesValues(CharacterActor actor)
        { NumericCapacityCalls++; Observe("numeric-capacities", actor); ThrowIfRequested(); return Capacities; }

        public CharacterPerformanceSnapshot EvaluateValue(CharacterActor actor, string formulaId,
            CharacterPerformanceEvaluationContext context, CharacterFunctionalCapacitySnapshot capacities = null)
        {
            NumericEvaluationCalls++; Observe("numeric-evaluate", actor); LastFormula = formulaId;
            LastContext = context; LastCapacities = capacities; ThrowIfRequested(); return Snapshot;
        }

        public CharacterPerformanceSnapshot EvaluateWorkValue(CharacterActor actor, WorkTypeId workTypeId,
            CharacterPerformanceResultChannel resultChannel, CharacterPerformanceEvaluationContext context)
        {
            NumericWorkCalls++; Observe("numeric-work", actor); LastWorkType = workTypeId;
            LastChannel = resultChannel; LastContext = context; ThrowIfRequested(); return Snapshot;
        }
    }
}
#endif
