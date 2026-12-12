#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DungeonStory.Foundation;
using UnityEngine;
using VContainer;

internal static class HaulPreparedScorePlayVerifier
{
    internal static IEnumerator Run(IObjectResolver services, string output, CharacterActor consumer,
        CharacterActor actor, Facility waterTarget)
    {
        var items = services.Resolve<IWorldItemStackRuntime>();
        var work = actor.GetComponent<AbilityWork>();
        AIAction action = actor.Brain.availableActions.First(value => value.actionset is AIHaul);
        var definition = (AIHaul)action.actionset;
        var clock = services.Resolve<IGameClock>();
        var evaluator = new AIBrainActionEvaluator(clock, services.Resolve<ICharacterAiPerformanceRecorder>());
        float oldHunger = actor.stats[CharacterCondition.HUNGER];
        WorkPriorityLevel oldPriority = work.WorkPriorities.GetPriority(BuiltInWorkTypeIds.Haul);
        var forbidden = items.GetAllStacks().Where(value => value.State == WorldItemStackState.FacilityBuffer
            && value.ItemId == "food:preserved-ration").Select(value => (value.StackId, value.Forbidden)).ToArray();
        var checks = new List<object>();
        var timings = new List<object>();
        bool passed = false;
        string stage = "setup";
        (int Total, int Reserved) Quantities()
        {
            var stock = items.GetAllStacks();
            return (stock.Sum(value => value.Quantity), stock.Sum(value => value.ReservedQuantity));
        }
        var before = Quantities();
        try
        {
            Require(waterTarget.TryRequestWaterDependentUseSupply(consumer.BuildingCharacterId, out var supplyFailure),
                supplyFailure.ToString());
            actor.ChangesStat(CharacterCondition.HUNGER, 100f - actor.stats[CharacterCondition.HUNGER]);
            yield return SettleFacilityIndex();
            int frame = 0;
            while (!definition.CanStart(actor) && frame++ < 120) yield return null;
            Require(definition.CanStart(actor), "Real public water delivery did not provide an eligible haul candidate.");
            stage = "healthy-delivery";
            Check(stage, expected: true, measure: true);
            work.SetWorkPriority(BuiltInWorkTypeIds.Haul, WorkPriorityLevel.Off);
            stage = "disabled-priority";
            Check(stage, expected: false, measure: false);
            work.SetWorkPriority(BuiltInWorkTypeIds.Haul, oldPriority);
            actor.ChangesStat(CharacterCondition.HUNGER,
                actor.Stats.GetNeedResponse(CharacterCondition.HUNGER).routineStart - 1f - actor.stats[CharacterCondition.HUNGER]);
            stage = "prepared-recovery";
            Require(AIHaul.ShouldDeferForRoutineRecovery(actor), "Actual prepared meal recovery was not available.");
            Check(stage, expected: false, measure: false);
            foreach (var value in forbidden) Require(items.SetForbidden(value.StackId, true), "Cannot hold prepared meal supply.");
            stage = "missing-recovery-supply";
            yield return SettleFacilityIndex();
            bool recoveryBlocked = AIHaul.ShouldDeferForRoutineRecovery(actor);
            checks.Add(new { label = "missing-supply-input", recoveryBlocked,
                indexPending = actor.Brain.RequireFacilityCandidateCache().HasPendingIndexBuild,
                prepared = services.Resolve<IBuildingWorldQuery>().Buildings.OfType<Facility>()
                    .Where(value => value.SupportsFacilityRole(FacilityRole.Meal))
                    .Select(value => new { facility = value.PersistentInstanceId.Value,
                        ready = value.HasMealAvailableFor(actor, out _, includeDeliveryPending: false) }).ToArray() });
            Require(!recoveryBlocked, "Recovery must be unprepared before testing supply work.");
            Check(stage, expected: true, measure: true);
            passed = true;
            stage = "completed";
        }
        finally
        {
            bool restored = true;
            foreach (var value in forbidden) restored &= items.SetForbidden(value.StackId, value.Forbidden);
            work.SetWorkPriority(BuiltInWorkTypeIds.Haul, oldPriority);
            actor.ChangesStat(CharacterCondition.HUNGER, oldHunger - actor.stats[CharacterCondition.HUNGER]);
            var after = Quantities();
            bool conserved = before == after;
            passed &= conserved && restored;
            File.WriteAllText(Path.Combine(output, "haul-prepared-score.json"), Newtonsoft.Json.JsonConvert.SerializeObject(new {
                passed, stage, checks, timings, before, after, conserved, restored,
                scope = "Paused actual worker and public routed water request. Legacy public preparation+score versus preparation-local score; actual evaluator result compared separately. Same physical stock, priorities and prepared meal controls. ABBA warmed timing with seven paired blocks of16calls; no rendering/FPS or allocation claim. Actual committed delivery is verified separately."
            }, Newtonsoft.Json.Formatting.Indented));
        }
        Require(passed, "Haul candidate score verification failed; inspect haul-prepared-score.json.");
        Debug.Log("HAUL_PREPARED_SCORE=PASS; actual eligibility/score equality with/without context; disabled/prepared/missing-supply boundaries; physical quantities conserved");

        IEnumerator SettleFacilityIndex()
        {
            Require(actor.Brain.TryGetRuntimeGrid(out Grid grid), "Haul score input has no actual grid.");
            var cache = actor.Brain.RequireFacilityCandidateCache();
            cache.GetAvailableRoles(grid);
            int frame = 0;
            while (cache.HasPendingIndexBuild && frame++ < 120)
            {
                cache.GetAvailableRoles(grid);
                yield return null;
            }
            Require(!cache.HasPendingIndexBuild, "Actual facility index did not finish before paused scoring.");
        }

        void Check(string label, bool expected, bool measure)
        {
            var context = CharacterAiDecisionContext.Capture(actor, CharacterAiBranch.Work);
            float expectedScore = 0f;
            foreach (bool hasContext in new[] { true, false })
            {
                float legacy = Probe(prepared: false, hasContext, out bool legacyPrepared);
                float current = Probe(prepared: true, hasContext, out bool currentPrepared);
                evaluator.ClearEvaluations();
                bool engine = hasContext ? evaluator.TryEvaluate(actor, action, in context, out _)
                    : evaluator.TryEvaluate(actor, action, out _);
                float engineScore = engine ? action.score : 0f;
                bool valid = legacyPrepared == expected && currentPrepared == expected && engine == expected
                    && Mathf.Abs(legacy - current) <= 0.00001f && Mathf.Abs(legacy - engineScore) <= 0.00001f;
                checks.Add(new { label, hasContext, expected, legacyPrepared, currentPrepared, engine,
                    legacy, current, engineScore, passed = valid });
                Require(valid, "Actual haul eligibility/score differs: " + label);
                if (hasContext) expectedScore = legacy;
            }
            if (!measure) return;
            for (int index = 0; index < 8; index++)
            {
                Probe(false, true, out _);
                Probe(true, true, out _);
            }
            const int iterations = 16;
            int verifiedTimedCandidates = 0;
            var legacyTimes = new double[7];
            var currentTimes = new double[7];
            for (int pair = 0; pair < legacyTimes.Length; pair++)
            {
                double a1 = Batch(false), b1 = Batch(true), b2 = Batch(true), a2 = Batch(false);
                legacyTimes[pair] = (a1 + a2) / (2 * iterations);
                currentTimes[pair] = (b1 + b2) / (2 * iterations);
            }
            timings.Add(new { label, iterationsPerBatch = iterations, pairedBlocks = legacyTimes.Length,
                verifiedTimedCandidates,
                legacyMedianMillisecondsPerCandidate = legacyTimes.OrderBy(value => value).ElementAt(3),
                preparedMedianMillisecondsPerCandidate = currentTimes.OrderBy(value => value).ElementAt(3),
                legacySamples = legacyTimes, preparedSamples = currentTimes });
            float Probe(bool prepared, bool hasContext, out bool allowed)
            {
                allowed = hasContext ? definition.TryPrepareCandidate(actor, in context, null, out _, out _)
                    : definition.TryPrepareCandidate(actor, null, out _, out _);
                if (!allowed) return 0f;
                return prepared ? action.CalculatePreparedScore(actor, hasContext, in context)
                    : hasContext ? action.CalculateScore(actor, in context) : action.CalculateScore(actor);
            }
            double Batch(bool prepared)
            {
                var timer = System.Diagnostics.Stopwatch.StartNew();
                for (int index = 0; index < iterations; index++)
                {
                    float score = Probe(prepared, true, out bool allowed);
                    Require(allowed && score > 0f && Mathf.Abs(score - expectedScore) <= 0.00001f,
                        "Eligible candidate changed during paused timing: " + label);
                    verifiedTimedCandidates++;
                }
                return timer.Elapsed.TotalMilliseconds;
            }
        }
    }
    private static void Require(bool condition, string reason)
    { if (!condition) throw new InvalidOperationException(reason); }
}
#endif
