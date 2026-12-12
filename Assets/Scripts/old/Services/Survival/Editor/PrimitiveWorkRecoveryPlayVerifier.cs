#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DungeonStory.Foundation;
using Newtonsoft.Json;
using UnityEngine;
using VContainer;

internal static class PrimitiveWorkRecoveryPlayVerifier
{
    internal static IEnumerator Run(IObjectResolver services, string output, Grid grid, CharacterActor actor)
    {
        var speed = services.Resolve<IGameSpeedController>();
        var items = services.Resolve<IWorldItemStackRuntime>();
        var commands = services.Resolve<ICharacterDeprivationCommand>();
        var query = services.Resolve<ICharacterDeprivationQuery>();
        var clock = services.Resolve<IGameClock>();
        AbilityWork work = actor.GetComponent<AbilityWork>();
        var rows = new List<object>();
        var transitions = new List<object>();
        var automaticMealTrace = new List<object>();
        var oldForbidden = items.GetAllStacks().Select(s => (s.StackId, s.Forbidden)).ToArray();
        Vector3 oldPosition = actor.transform.position;
        bool oldPaused = actor.IsAiPaused();
        bool passed = false, allChecks = true;
        string stage = "setup";
        var needs = new[] { CharacterCondition.HUNGER, CharacterCondition.THIRST, CharacterCondition.SLEEP,
            CharacterCondition.FUN, CharacterCondition.EXCRETION, CharacterCondition.HYGIENE };
        var oldNeeds = needs.ToDictionary(n => n, n => actor.stats[n]);
        bool pauseOnCompletion = true;
        int completions = 0, washFailures = 0;
        string lastWashFailure = "";
        string observedLatch = null;
        float recovered = 0f;
        CharacterCondition currentNeed = CharacterCondition.HUNGER;
        void Observe(CharacterPrimitiveSurvivalCompletedEvent e)
        {
            if (e.CharacterId.Value != actor.Identity.PersistentId) return;
            completions++;
            recovered = actor.stats[currentNeed];
            // Freeze later scheduler/admission decisions after the real effect.
            // Inspect recovery after the entire completion returns.
            if (pauseOnCompletion) actor.SetAiPaused(true);
        }
        using var events = services.Resolve<IGameEventBus>().Subscribe<CharacterPrimitiveSurvivalCompletedEvent>(Observe);
        using var primitiveEvents = services.Resolve<IGameEventBus>().Subscribe<PrimitiveSurvivalChangedEvent>(e => {
            if (e.Actor != actor) return;
            transitions.Add(new { stage, transition = e.Transition.ToString(), e.Kind, e.Phase,
                e.SourceRevision, e.SourceStackId, e.SourcePosition, e.ReasonCode, e.Detail,
                position = actor.GetNowXY(), hygiene = actor.stats[CharacterCondition.HYGIENE] });
            if (e.Transition == PrimitiveSurvivalTransition.Failed)
            {
                actor.SetAiPaused(true);
                if (e.Kind == "BucketWash") { washFailures++; lastWashFailure = e.ReasonCode; }
            }
        });
        int Count(string id) => items.GetAllStacks().Where(s => s.ItemId == id).Sum(s => s.Quantity);
        void Need(CharacterCondition need, float value) => actor.ChangesStat(need, value - actor.stats[need]);
        void ResetNeeds()
        {
            foreach (var need in needs) Need(need, 100f);
            // Retire the preceding case through the existing admission command.
            Require(work.CanStartWorkAction(), "Healthy worker could not retire the previous recovery owner.");
            Require(!work.RoutineNeedBlockingCondition.HasValue, "Healthy admission retained a recovery owner.");
        }
        void BeginRecovery(CharacterCondition need, float initial)
        {
            ResetNeeds(); currentNeed = need; observedLatch = "not-completed"; recovered = -1f;
            Need(need, actor.Stats.GetNeedResponse(need).routineStart - 1f);
            Require(!work.CanStartWorkAction() && work.RoutineNeedBlockingCondition == need
                && work.RequiresRoutineNeedRecovery(need), "Normal admission did not establish exact recovery ownership.");
            Need(need, initial);
        }
        bool ClearedAndStaysRetired(CharacterCondition need)
        {
            var response = actor.Stats.GetNeedResponse(need);
            bool cleared = observedLatch == null && !work.RoutineNeedBlockingCondition.HasValue;
            // Controlled subsequent decay remains above the ordinary start line.
            Need(need, (response.routineStart + response.resumeTarget) * 0.5f);
            bool retired = !work.RequiresRoutineNeedRecovery(need) && work.CanStartWorkAction()
                && !work.RoutineNeedBlockingCondition.HasValue;
            return cleared && retired;
        }
        IEnumerator AwaitCompletion(int expected, double windowSeconds = 12d)
        {
            speed.SetPaused(false);
            double until = Time.realtimeSinceStartupAsDouble + windowSeconds;
            while ((completions < expected || actor.Brain.IsExternallyDrivenActionActive)
                && Time.realtimeSinceStartupAsDouble < until) yield return null;
            speed.SetPaused(true); actor.SetAiPaused(true);
            Require(completions == expected && !actor.Brain.IsExternallyDrivenActionActive,
                "Actual primitive action did not complete once and release its external owner.");
            observedLatch = work.RoutineNeedBlockingCondition?.ToString();
        }
        void Save() => File.WriteAllText(Path.Combine(output, "primitive-work-recovery.json"),
            JsonConvert.SerializeObject(new { passed, stage, checks = rows, completions, transitions, automaticMealTrace,
                scope = "Paused real worker, actual public admission and primitive commands, physical ration/water consumption, need recovery and completed-event observation. Sources, initial needs, source loss through a competing physical consumption command and later above-start decay are controlled; no manual completion callback, fake recovery, population or FPS claim." }, Formatting.Indented));
        try
        {
            actor.SetAiPaused(true);
            foreach (var entry in oldForbidden) Require(items.SetForbidden(entry.StackId, true), "Cannot isolate existing QA supplies.");
            Vector2Int place = grid.SearchPath(actor.GetNowXY()).GetReachablePositions().Where(grid.IsWalkable)
                .First(cell => !items.GetStacksAt(cell, true).Any());
            actor.transform.position = grid.GetWorldPos(place);
            Require(items.SpawnItemAt("food:preserved-ration", 1, place, WorldItemStackState.Loose, "", out int food)
                && food == 1, "Cannot prepare the actual primitive ration.");
            Require(items.SpawnItemAt("resource:clean-water", 3, place, WorldItemStackState.Loose, "", out int water)
                && water == 3, "Cannot prepare actual primitive wash water.");
            Require(!query.HasActiveBreakdown(actor), "Recovery control requires a normal self-care episode.");
            services.Resolve<IGameCalendar>().Start(); speed.SetSpeed(1);

            stage = "idle-yields-to-routine-needs";
            ResetNeeds();
            var waitAction = actor.Brain.availableActions.Select(a => a.actionset).OfType<AIWait>().FirstOrDefault();
            Require(waitAction != null, "Actual worker has no authored wait action.");
            bool healthyWaitRetained = !waitAction.CanInterrupt(actor, null, out _);
            var idleNeedChecks = new List<object>();
            bool allIdleNeedsYield = true;
            foreach (var need in needs)
            {
                ResetNeeds();
                var response = actor.Stats.GetNeedResponse(need);
                Need(need, response.routineStart - 1f);
                bool nonEmergency = !CharacterNeedAiThresholds.IsEmergency(actor, need);
                bool yields = waitAction.CanInterrupt(actor, null, out string reason);
                idleNeedChecks.Add(new { need = need.ToString(), nonEmergency, yields, reason });
                allIdleNeedsYield &= nonEmergency && yields;
            }
            rows.Add(new { label = stage, passed = healthyWaitRetained && allIdleNeedsYield,
                healthyWaitRetained, needs = idleNeedChecks });
            Save();
            Require(healthyWaitRetained && allIdleNeedsYield,
                "Authored idle wait did not yield to a due non-emergency routine need.");

            stage = "idle-to-drink-actual-ai";
            ResetNeeds();
            actor.Brain.RequestImmediateReplanForAction<AIWait>(clearFailures: true);
            actor.SetAiPaused(false); speed.SetPaused(false);
            double waitDeadline = Time.realtimeSinceStartupAsDouble + 8d;
            while (!(actor.Brain.HasRunningAction && actor.Brain.bestAction?.actionset is AIWait)
                && Time.realtimeSinceStartupAsDouble < waitDeadline) yield return null;
            speed.SetPaused(true); actor.SetAiPaused(true);
            Require(actor.Brain.HasRunningAction && actor.Brain.bestAction.actionset is AIWait,
                "Normal AI did not start the authored idle action for the controlled long-wait boundary.");
            // Keep the real movement lifecycle alive long enough to exercise
            // continuation review; the production stall was deferred wandering.
            actor.GetComponent<AbilityMove>().StartWait(30f);
            int idleWaterBefore = Count("resource:clean-water");
            long idleDrinksBefore = query.GetDiagnostics().SafeReliefSuccesses;
            Need(CharacterCondition.THIRST, actor.Stats.GetNeedResponse(CharacterCondition.THIRST).routineStart - 1f);
            actor.SetAiPaused(false); speed.SetPaused(false);
            double idleDrinkDeadline = Time.realtimeSinceStartupAsDouble + 12d;
            while ((query.GetDiagnostics().SafeReliefSuccesses == idleDrinksBefore
                    || query.IsRoutineDrinkActionActive(actor))
                && Time.realtimeSinceStartupAsDouble < idleDrinkDeadline) yield return null;
            speed.SetPaused(true); actor.SetAiPaused(true);
            bool idleToDrinkPassed = query.GetDiagnostics().SafeReliefSuccesses == idleDrinksBefore + 1
                && !query.IsRoutineDrinkActionActive(actor)
                && actor.stats[CharacterCondition.THIRST] >= actor.Stats.GetNeedResponse(CharacterCondition.THIRST).resumeTarget
                && Count("resource:clean-water") == idleWaterBefore - 1
                && !query.HasActiveBreakdown(actor) && work.CanStartWorkAction();
            rows.Add(new { label = stage, passed = idleToDrinkPassed, idleWaterBefore,
                waterAfter = Count("resource:clean-water"), thirst = actor.stats[CharacterCondition.THIRST],
                action = actor.Brain.bestAction?.actionset?.GetType().Name,
                scope = "Authored wait selected by AI; movement wait held for 30 seconds as controlled long-wander input. A new ordinary thirst must trigger the existing continuation review and actual AI drinking within 12 seconds; no replan request after the need, direct drink, or completion callback." });
            Save();
            Require(idleToDrinkPassed, "Due ordinary thirst remained behind the running idle wait.");
            actor.Brain.RequestImmediateReplan(clearFailures: true);
            Require(items.SpawnItemAt("resource:clean-water", 1, place, WorldItemStackState.Loose, "", out int idleReplenished)
                && idleReplenished == 1, "Cannot restore the independent following cases' physical water input.");

            stage = "routine-drink-partial-work-recovery";
            ResetNeeds();
            var thirstResponse = actor.Stats.GetNeedResponse(CharacterCondition.THIRST);
            float partialThirst = (thirstResponse.routineStart + thirstResponse.resumeTarget) * 0.5f;
            var drinkAction = actor.Brain.availableActions.Select(a => a.actionset).OfType<AIDrink>().FirstOrDefault();
            Require(drinkAction != null, "Actual worker has no authored drinking action.");
            Need(CharacterCondition.THIRST, partialThirst);
            bool unlatchedRejected = !query.NeedsRoutineDrink(actor, out _) && !drinkAction.CanStart(actor);
            Need(CharacterCondition.THIRST, Mathf.Max(0f, thirstResponse.routineStart - 1f));
            bool thirstLatched = !work.CanStartWorkAction()
                && work.RoutineNeedBlockingCondition == CharacterCondition.THIRST;
            Need(CharacterCondition.THIRST, partialThirst);
            bool partialQuery = query.NeedsRoutineDrink(actor, out _);
            bool partialAction = drinkAction.CanStart(actor);
            bool partialDrinkPassed = unlatchedRejected && thirstLatched && partialQuery && partialAction;
            rows.Add(new { label = stage, passed = partialDrinkPassed, partialThirst,
                thirstResponse.routineStart, thirstResponse.resumeTarget,
                unlatchedRejected, thirstLatched, partialQuery, partialAction });
            Save();
            Require(partialDrinkPassed, "Latched thirst between routine start and recovery target lost actual drinking eligibility.");
            int beforeDrinkWater = Count("resource:clean-water");
            var beforeDrinks = query.GetDiagnostics().SafeReliefSuccesses;
            actor.SetAiPaused(false);
            actor.Brain.RequestImmediateReplan(clearFailures: true);
            speed.SetPaused(false);
            double drinkDeadline = Time.realtimeSinceStartupAsDouble + 12d;
            while ((query.GetDiagnostics().SafeReliefSuccesses == beforeDrinks
                    || query.IsRoutineDrinkActionActive(actor))
                && Time.realtimeSinceStartupAsDouble < drinkDeadline)
                yield return null;
            speed.SetPaused(true); actor.SetAiPaused(true);
            float actualDrinkRecovery = actor.stats[CharacterCondition.THIRST];
            bool actualDrinkPassed = query.GetDiagnostics().SafeReliefSuccesses == beforeDrinks + 1
                && !query.IsRoutineDrinkActionActive(actor)
                && actualDrinkRecovery >= thirstResponse.resumeTarget
                && Count("resource:clean-water") == beforeDrinkWater - 1
                && work.CanStartWorkAction();
            rows.Add(new { label = "routine-drink-actual-ai-recovery", passed = actualDrinkPassed,
                actualDrinkRecovery, beforeDrinkWater, afterDrinkWater = Count("resource:clean-water"),
                scope = "Normal AI chooses AIDrink from partial latched thirst; actual physical consumption and recovery, no direct drinking or completion command." });
            Save();
            Require(actualDrinkPassed, "Actual partial-recovery drinking did not consume once and release work admission.");
            actor.Brain.RequestImmediateReplan(clearFailures: true);
            Require(items.SpawnItemAt("resource:clean-water", 1, place, WorldItemStackState.Loose, "", out int replenishedWater)
                && replenishedWater == 1, "Cannot prepare the original water quantity for the following independent primitive cases.");
            Need(CharacterCondition.THIRST, thirstResponse.resumeTarget);
            bool drinkRecoveryRetired = work.CanStartWorkAction()
                && !work.RoutineNeedBlockingCondition.HasValue
                && !query.NeedsRoutineDrink(actor, out _) && !drinkAction.CanStart(actor);
            rows.Add(new { label = "routine-drink-exact-recovery", passed = drinkRecoveryRetired });
            Require(drinkRecoveryRetired, "Exact thirst recovery did not retire drinking and release work admission.");
            ResetNeeds();

            stage = "field-meal-completion";
            BeginRecovery(CharacterCondition.HUNGER, 49f);
            int beforeFood = Count("food:preserved-ration");
            actor.SetAiPaused(false);
            Require(commands.TryRunPrimitiveMeal(actor, out string mealStatus), "Cannot start actual field meal: " + mealStatus);
            yield return AwaitCompletion(1);
            float mealRecovery = recovered; string mealLatch = observedLatch;
            bool mealPassed = mealRecovery >= actor.Stats.GetNeedResponse(CharacterCondition.HUNGER).resumeTarget
                && Count("food:preserved-ration") == beforeFood - 1 && ClearedAndStaysRetired(CharacterCondition.HUNGER);
            rows.Add(new { label = stage, passed = mealPassed, mealRecovery, mealLatch,
                beforeFood, afterFood = Count("food:preserved-ration"), latchAfterDecay = work.RoutineNeedBlockingCondition?.ToString() });
            allChecks &= mealPassed;

            stage = "partial-wash-retains-recovery";
            BeginRecovery(CharacterCondition.HYGIENE, 0f);
            int beforeWater = Count("resource:clean-water");
            actor.SetAiPaused(false);
            Require(commands.TryRunPrimitiveWash(actor, out string washStatus), "Cannot start actual partial wash: " + washStatus);
            yield return AwaitCompletion(2);
            float partialRecovery = recovered; string partialLatch = observedLatch;
            bool partialPassed = partialRecovery > actor.Stats.GetNeedResponse(CharacterCondition.HYGIENE).routineStart
                && partialRecovery < actor.Stats.GetNeedResponse(CharacterCondition.HYGIENE).resumeTarget
                && partialLatch == CharacterCondition.HYGIENE.ToString()
                && work.RequiresRoutineNeedRecovery(CharacterCondition.HYGIENE) && !work.CanStartWorkAction()
                && Count("resource:clean-water") == beforeWater - 1;
            rows.Add(new { label = stage, passed = partialPassed, partialRecovery, partialLatch,
                beforeWater, afterWater = Count("resource:clean-water") });
            allChecks &= partialPassed;

            stage = "follow-up-wash-completion";
            observedLatch = "not-completed"; recovered = -1f;
            beforeWater = Count("resource:clean-water");
            actor.SetAiPaused(false);
            Require(commands.TryRunPrimitiveWash(actor, out string followStatus), "Cannot start actual follow-up wash: " + followStatus);
            yield return AwaitCompletion(3);
            float followRecovery = recovered; string followLatch = observedLatch;
            bool followPassed = followRecovery >= actor.Stats.GetNeedResponse(CharacterCondition.HYGIENE).resumeTarget
                && Count("resource:clean-water") == beforeWater - 1 && ClearedAndStaysRetired(CharacterCondition.HYGIENE);
            rows.Add(new { label = stage, passed = followPassed, followRecovery, followLatch,
                beforeWater, afterWater = Count("resource:clean-water"), latchAfterDecay = work.RoutineNeedBlockingCondition?.ToString() });
            allChecks &= followPassed;
            stage = "wash-source-lost-during-approach";
            foreach (var stack in items.GetAllStacks().Where(s => s.ItemId == "resource:clean-water" && !s.Forbidden))
                Require(items.SetForbidden(stack.StackId, true), "Cannot isolate the source-loss input.");
            Vector2Int approachStart = grid.SearchPath(actor.GetNowXY()).GetReachablePositions()
                .First(cell => Enumerable.Range(0, 9).All(dx => {
                    Vector2Int at = cell + Vector2Int.right * dx;
                    return grid.IsValidGridPos(at) && grid.IsWalkable(at) && !items.GetStacksAt(at, true).Any();
                }));
            actor.transform.position = grid.GetWorldPos(approachStart);
            Vector2Int firstWater = approachStart + Vector2Int.right * 4;
            Vector2Int secondWater = approachStart + Vector2Int.right * 8;
            Require(items.SpawnItemAt("resource:clean-water", 1, firstWater, WorldItemStackState.Loose, "", out int firstAmount)
                && firstAmount == 1 && items.SpawnItemAt("resource:clean-water", 1, secondWater, WorldItemStackState.Loose, "", out int secondAmount)
                && secondAmount == 1, "Cannot prepare two physical wash sources.");
            string firstStack = items.GetStacksAt(firstWater, true).Single(s => s.ItemId == "resource:clean-water").StackId;
            BeginRecovery(CharacterCondition.HYGIENE, 39f);
            beforeWater = Count("resource:clean-water");
            actor.SetAiPaused(false);
            Require(commands.TryRunPrimitiveWash(actor, out string sourceStatus), "Cannot start source-loss wash: " + sourceStatus);
            speed.SetPaused(false);
            double approachDeadline = Time.realtimeSinceStartupAsDouble + 6d;
            while (actor.GetNowXY() == approachStart && actor.Brain.IsExternallyDrivenActionActive
                && Time.realtimeSinceStartupAsDouble < approachDeadline) yield return null;
            speed.SetPaused(true);
            Require(actor.GetNowXY() != approachStart && actor.Brain.IsExternallyDrivenActionActive,
                "The original wash did not begin real movement before source loss.");
            Vector2Int lossPosition = actor.GetNowXY();
            var movingItems = items.Capture();
            Require(movingItems.reservationIntents.All(i => !i.ownerOperationId.StartsWith("primitive:wash:", StringComparison.Ordinal)),
                "Primitive approach introduced an unserialized quantity owner.");
            Require(items.TryCommitPhysicalDisposition(firstStack, 1, PhysicalItemDispositionKind.Sink,
                "qa:primitive-wash:competing-consumption", "qa-competing-water-consumption", out _, out _),
                "Competing physical consumption could not remove the selected source.");
            yield return AwaitCompletion(4, 20d);
            bool sourcePassed = recovered >= actor.Stats.GetNeedResponse(CharacterCondition.HYGIENE).resumeTarget
                && Count("resource:clean-water") == beforeWater - 2
                && Mathf.Abs(actor.GetNowXY().x - secondWater.x) + Mathf.Abs(actor.GetNowXY().y - secondWater.y) <= 1
                && ClearedAndStaysRetired(CharacterCondition.HYGIENE);
            rows.Add(new { label = stage, passed = sourcePassed, lossPosition, secondWater,
                completedAt = actor.GetNowXY(), recovery = recovered, beforeWater, afterWater = Count("resource:clean-water") });
            allChecks &= sourcePassed;

            stage = "wash-source-exhausted-without-replacement";
            BeginRecovery(CharacterCondition.HYGIENE, 39f);
            Vector2Int lastWaterPosition = actor.GetNowXY();
            Require(items.SpawnItemAt("resource:clean-water", 1, lastWaterPosition, WorldItemStackState.Loose, "", out int lastAmount)
                && lastAmount == 1, "Cannot prepare the final wash source.");
            string lastStack = items.GetStacksAt(lastWaterPosition, true)
                .Single(s => s.ItemId == "resource:clean-water" && !s.Forbidden).StackId;
            beforeWater = Count("resource:clean-water");
            int failuresBefore = washFailures;
            float washStarted = clock.Time;
            actor.SetAiPaused(false);
            Require(commands.TryRunPrimitiveWash(actor, out string emptyStatus), "Cannot start exhausting wash: " + emptyStatus);
            speed.SetPaused(false);
            double sourceDeadline = Time.realtimeSinceStartupAsDouble + 4d;
            while (clock.Time < washStarted + 1f && Time.realtimeSinceStartupAsDouble < sourceDeadline) yield return null;
            speed.SetPaused(true);
            Require(actor.Brain.IsExternallyDrivenActionActive && clock.Time >= washStarted + 1f,
                "Exhaustion input did not reach actual timed washing.");
            float beforeFailedNeed = actor.stats[CharacterCondition.HYGIENE];
            Require(items.TryCommitPhysicalDisposition(lastStack, 1, PhysicalItemDispositionKind.Sink,
                "qa:primitive-wash:last-source-consumed", "qa-competing-water-consumption", out _, out _),
                "Cannot exhaust the last physical water.");
            speed.SetPaused(false);
            double failureDeadline = Time.realtimeSinceStartupAsDouble + 10d;
            while (actor.Brain.IsExternallyDrivenActionActive && Time.realtimeSinceStartupAsDouble < failureDeadline) yield return null;
            speed.SetPaused(true); actor.SetAiPaused(true);
            bool exhaustedPassed = completions == 4 && washFailures == failuresBefore + 1
                && lastWashFailure == "bucket-wash-water-missing" && !actor.Brain.IsExternallyDrivenActionActive
                && actor.stats[CharacterCondition.HYGIENE] <= beforeFailedNeed
                && Count("resource:clean-water") == beforeWater - 1
                && work.RequiresRoutineNeedRecovery(CharacterCondition.HYGIENE);
            rows.Add(new { label = stage, passed = exhaustedPassed, lastWashFailure, completions,
                beforeFailedNeed, afterNeed = actor.stats[CharacterCondition.HYGIENE],
                beforeWater, afterWater = Count("resource:clean-water") });
            allChecks &= exhaustedPassed;

            stage = "automatic-partial-meal-follow-up";
            BeginRecovery(CharacterCondition.HUNGER, 31f);
            Require(items.SpawnItemAt("food:preserved-ration", 2, actor.GetNowXY(), WorldItemStackState.Loose, "", out int autoFood)
                && autoFood == 2, "Cannot prepare two actual follow-up rations.");
            int beforeAutomaticFood = Count("food:preserved-ration");
            int beforeAutomaticCompletions = completions;
            pauseOnCompletion = false;
            actor.SetAiPaused(false);
            actor.Brain.RequestImmediateReplan(clearFailures: true);
            speed.SetPaused(false);
            double automaticDeadline = Time.realtimeSinceStartupAsDouble + 24d;
            double nextAutomaticSample = 0d;
            while ((completions < beforeAutomaticCompletions + 2 || actor.Brain.IsExternallyDrivenActionActive)
                && Time.realtimeSinceStartupAsDouble < automaticDeadline)
            {
                if (Time.realtimeSinceStartupAsDouble >= nextAutomaticSample)
                {
                    automaticMealTrace.Add(new { gameTime = clock.Time, completions,
                        hunger = actor.stats[CharacterCondition.HUNGER],
                        blocking = work.RoutineNeedBlockingCondition?.ToString(),
                        utility = CharacterNeedAiThresholds.GetRoutineUtility(actor, CharacterCondition.HUNGER),
                        action = actor.Brain.bestAction?.actionset?.GetType().Name,
                        phase = actor.Brain.CurrentRuntimePhase.ToString(),
                        external = actor.Brain.IsExternallyDrivenActionActive,
                        pending = actor.Brain.CandidatePendingDetailForDiagnostics });
                    nextAutomaticSample = Time.realtimeSinceStartupAsDouble + 0.5d;
                }
                yield return null;
            }
            speed.SetPaused(true); actor.SetAiPaused(true); pauseOnCompletion = true;
            float automaticHunger = actor.stats[CharacterCondition.HUNGER];
            bool automaticPassed = completions == beforeAutomaticCompletions + 2
                && automaticHunger >= actor.Stats.GetNeedResponse(CharacterCondition.HUNGER).resumeTarget
                && !actor.Brain.IsExternallyDrivenActionActive
                && !work.RoutineNeedBlockingCondition.HasValue
                && !work.RequiresRoutineNeedRecovery(CharacterCondition.HUNGER)
                && Count("food:preserved-ration") == beforeAutomaticFood - 2;
            rows.Add(new { label = stage, passed = automaticPassed, automaticHunger,
                actualCompletions = completions - beforeAutomaticCompletions,
                blocking = work.RoutineNeedBlockingCondition?.ToString(),
                beforeAutomaticFood, afterFood = Count("food:preserved-ration"),
                scope = "Actual normal AI decisions for two meals after incomplete first recovery; no direct primitive start or completion command." });
            allChecks &= automaticPassed;

            passed = allChecks;
            stage = "complete";
        }
        finally
        {
            speed.SetPaused(true);
            foreach (var entry in oldForbidden)
                if (items.GetAllStacks().Any(s => s.StackId == entry.StackId))
                    Require(items.SetForbidden(entry.StackId, entry.Forbidden), "Cannot restore original supply policy.");
            foreach (var pair in oldNeeds) Need(pair.Key, pair.Value);
            actor.transform.position = oldPosition; actor.SetAiPaused(oldPaused);
            Save();
        }
        Require(passed, "PRIMITIVE_WORK_RECOVERY_MISMATCH; inspect primitive-work-recovery.json.");
        Debug.Log("PRIMITIVE_WORK_RECOVERY=PASS; real field meal, partial/follow-up washes, source-loss reroute, explicit no-water failure and automatic partial-meal follow-up; recovery ownership preserved");
    }

    internal static IEnumerator RunWetContinuation(IObjectResolver services, string output,
        Grid grid, CharacterActor actor, Facility fixture)
    {
        var speed = services.Resolve<IGameSpeedController>();
        var items = services.Resolve<IWorldItemStackRuntime>();
        var query = services.Resolve<ICharacterDeprivationQuery>();
        var ready = services.Resolve<IWaterFixtureUseQuery>();
        var fluid = services.Resolve<IFluidInfrastructurePersistence>();
        var work = actor.GetComponent<AbilityWork>();
        var needs = new[] { CharacterCondition.HUNGER, CharacterCondition.THIRST, CharacterCondition.SLEEP,
            CharacterCondition.HYGIENE, CharacterCondition.EXCRETION, CharacterCondition.FUN };
        var oldNeeds = needs.ToDictionary(n => n, n => actor.stats[n]);
        var oldForbidden = items.GetAllStacks().Select(s => (s.StackId, s.Forbidden)).ToArray();
        Vector3 oldPosition = actor.transform.position;
        bool oldPaused = actor.IsAiPaused(), passed = false;
        string stage = "setup";
        var checks = new List<object>();
        string nodeId = IndustrialInfrastructureIdentity.GetNodeId(fixture);
        string destination = "plumbing:manual-water:" + nodeId;
        int primitiveCompletions = 0;
        using var primitiveEvents = services.Resolve<IGameEventBus>()
            .Subscribe<CharacterPrimitiveSurvivalCompletedEvent>(e => {
                if (e.CharacterId.Value == actor.Identity.PersistentId) primitiveCompletions++;
            });
        float Supply() => items.GetAllStacks().Where(s => s.ItemId == "resource:clean-water"
                && s.State == WorldItemStackState.FacilityBuffer && s.DestinationId == destination)
            .Sum(s => s.Quantity) + fluid.Capture().nodes.Single(n => n.buildingInstanceId == nodeId).manualWaterReserve;
        void Need(CharacterCondition n, float value) => actor.ChangesStat(n, value - actor.stats[n]);
        try
        {
            actor.SetAiPaused(true);
            foreach (var entry in oldForbidden) Require(items.SetForbidden(entry.StackId, true), "Cannot isolate original water.");
            foreach (var n in needs) Need(n, 100f);
            Require(work.CanStartWorkAction(), "Healthy worker retained an old recovery owner.");
            var response = actor.Stats.GetNeedResponse(CharacterCondition.HYGIENE);
            Need(CharacterCondition.HYGIENE, response.routineStart - 1f);
            Require(!work.CanStartWorkAction() && work.RequiresRoutineNeedRecovery(CharacterCondition.HYGIENE),
                "Actual worker did not own hygiene recovery.");
            Vector2Int start = grid.SearchPath(actor.GetNowXY()).GetReachablePositions()
                .Where(p => p.y == fixture.centerPos.y && grid.IsWalkable(p)
                    && Mathf.Abs(p.x - fixture.centerPos.x) >= 12 && Mathf.Abs(p.x - fixture.centerPos.x) <= 18)
                .OrderBy(p => Mathf.Abs(p.x - fixture.centerPos.x)).First();
            actor.transform.position = grid.GetWorldPos(start);
            Require(items.SpawnItemAt("resource:clean-water", 1, fixture.centerPos,
                WorldItemStackState.FacilityBuffer, destination, out int supplied) && supplied == 1,
                "Cannot prepare one real delivered manual-water container.");
            Require(services.Resolve<IWaterFixtureUseRuntime>().TryRequestUseSupply(fixture,
                actor.BuildingCharacterId, out var supplyFailure), "Cannot register actual wet supply: " + supplyFailure.Code);
            Require(ready.CanBeginWetUse(fixture, out var wetFailure), "Actual wet fixture is not ready: " + wetFailure.Code);
            Require(!query.NeedsPrimitiveWash(actor, out _), "Private fixture water leaked into loose primitive eligibility.");
            long beforeUses = fixture.FacilityState.completedUses;
            float beforeSupply = Supply();
            actor.Brain.RequestImmediateReplan(clearFailures: true);
            actor.SetAiPaused(false);
            services.Resolve<IGameCalendar>().Start(); speed.SetSpeed(1); speed.SetPaused(false);
            stage = "actual-facility-approach";
            double until = Time.realtimeSinceStartupAsDouble + 16d;
            while (!(actor.Brain.HasRunningAction && actor.Brain.bestAction?.destination == fixture
                    && actor.GetNowXY() != start) && Time.realtimeSinceStartupAsDouble < until) yield return null;
            speed.SetPaused(true); actor.SetAiPaused(true);
            Require(actor.Brain.HasRunningAction && actor.Brain.bestAction?.destination == fixture
                && !fixture.IsActiveUser(actor.BuildingCharacterId), "Normal AI did not begin a real unadmitted wet visit.");
            Need(CharacterCondition.HYGIENE, 0f);
            bool deadline = AIPrimitiveSurvivalAction.CanUsePrimitiveFallback(actor, FacilityRole.Hygiene, CharacterCondition.HYGIENE);
            bool noPrimitive = !query.NeedsPrimitiveWash(actor, out _);
            bool withoutWater = actor.Brain.CanContinueCurrentAction(out string withoutReason);
            bool stopWithoutWater = actor.Brain.ShouldStopCurrentActionForReplan(out _);
            Require(deadline && noPrimitive, "Continuation control did not reach the missing-alternative deadline boundary.");
            checks.Add(new { label = "ready-visit-without-primitive-water", passed = withoutWater && !stopWithoutWater,
                deadline, noPrimitive, continues = withoutWater, stopWithoutWater, reason = withoutReason });
            Require(items.SpawnItemAt("resource:clean-water", 1, actor.GetNowXY(),
                WorldItemStackState.Loose, "", out int loose) && loose == 1, "Cannot prepare physical alternative water.");
            string looseId = items.GetStacksAt(actor.GetNowXY(), true)
                .Single(s => s.ItemId == "resource:clean-water" && s.State == WorldItemStackState.Loose && !s.Forbidden).StackId;
            bool alternative = query.NeedsPrimitiveWash(actor, out _);
            bool withWater = actor.Brain.CanContinueCurrentAction(out string withReason);
            bool stopWithWater = actor.Brain.ShouldStopCurrentActionForReplan(out _);
            checks.Add(new { label = "eligible-primitive-still-preempts", passed = alternative && !withWater && stopWithWater,
                alternative, continues = withWater, stopWithWater, reason = withReason });
            Require(items.SetForbidden(looseId, true), "Cannot withdraw eligibility of the controlled alternative.");
            bool forbiddenUnavailable = !query.NeedsPrimitiveWash(actor, out _);
            bool forbiddenContinues = actor.Brain.CanContinueCurrentAction(out _);
            bool stopWithForbidden = actor.Brain.ShouldStopCurrentActionForReplan(out _);
            checks.Add(new { label = "forbidden-water-is-not-an-alternative",
                passed = forbiddenUnavailable && forbiddenContinues && !stopWithForbidden, forbiddenUnavailable, continues = forbiddenContinues, stopWithForbidden });
            stage = "actual-wet-completion";
            actor.SetAiPaused(false); speed.SetPaused(false);
            until = Time.realtimeSinceStartupAsDouble + 24d;
            while (fixture.FacilityState.completedUses == beforeUses
                && Time.realtimeSinceStartupAsDouble < until) yield return null;
            speed.SetPaused(true); actor.SetAiPaused(true);
            float afterSupply = Supply();
            float recovered = actor.stats[CharacterCondition.HYGIENE];
            bool completed = fixture.FacilityState.completedUses == beforeUses + 1 && recovered > 0f
                && afterSupply < beforeSupply && primitiveCompletions == 0
                && items.GetAllStacks().Single(s => s.StackId == looseId).Quantity == 1;
            checks.Add(new { label = "actual-normal-wet-service-completes", passed = completed,
                beforeUses, afterUses = fixture.FacilityState.completedUses, recovered,
                beforeSupply, afterSupply, primitiveCompletions });
            bool followUpsPassed = true;
            for (int episode = 0; episode < 2; episode++)
            {
                stage = episode == 0 ? "actual-partial-wet-follow-up" : "near-resume-target-wet-follow-up";
                if (episode == 1)
                {
                    actor.Brain.StopCurrentActionForReplan("wet-follow-up-next-episode");
                    foreach (var n in needs) Need(n, 100f);
                    Require(work.CanStartWorkAction(), "Completed prior episode retained a recovery owner.");
                    Need(CharacterCondition.HYGIENE, response.routineStart - 1f);
                    Require(!work.CanStartWorkAction(), "Cannot establish the new controlled recovery episode.");
                    Need(CharacterCondition.HYGIENE, response.resumeTarget - 0.5f);
                }
                Require(work.RequiresRoutineNeedRecovery(CharacterCondition.HYGIENE),
                    "Partial wet follow-up has no unfinished recovery owner.");
                float initial = actor.stats[CharacterCondition.HYGIENE];
                long uses = fixture.FacilityState.completedUses;
                float supply = Supply();
                actor.Brain.RequestImmediateReplan(clearFailures: true);
                actor.SetAiPaused(false); speed.SetPaused(false);
                until = Time.realtimeSinceStartupAsDouble + 24d;
                while ((fixture.FacilityState.completedUses == uses
                        || work.RequiresRoutineNeedRecovery(CharacterCondition.HYGIENE))
                    && Time.realtimeSinceStartupAsDouble < until) yield return null;
                speed.SetPaused(true); actor.SetAiPaused(true);
                bool success = fixture.FacilityState.completedUses > uses
                    && actor.stats[CharacterCondition.HYGIENE] >= response.resumeTarget
                    && !work.RequiresRoutineNeedRecovery(CharacterCondition.HYGIENE)
                    && Supply() < supply && primitiveCompletions == 0;
                checks.Add(new { label = stage, passed = success, initial,
                    recovered = actor.stats[CharacterCondition.HYGIENE],
                    usesBefore = uses, usesAfter = fixture.FacilityState.completedUses,
                    supplyBefore = supply, supplyAfter = Supply(),
                    blocking = work.RoutineNeedBlockingCondition?.ToString(),
                    utility = CharacterNeedAiThresholds.GetRoutineUtility(actor, CharacterCondition.HYGIENE),
                    action = actor.Brain.bestAction?.actionset?.GetType().Name,
                    pending = actor.Brain.CandidatePendingDetailForDiagnostics });
                followUpsPassed &= success;
                if (!success) break;
            }
            passed = withoutWater && !stopWithoutWater && alternative && !withWater && stopWithWater
                && forbiddenUnavailable && forbiddenContinues && !stopWithForbidden && completed && followUpsPassed;
            stage = "complete";
        }
        finally
        {
            speed.SetPaused(true); actor.SetAiPaused(true);
            actor.Brain.StopCurrentActionForReplan("wet-continuation-fixture-cleanup");
            actor.Brain.RequestImmediateReplan(clearFailures: true);
            foreach (var entry in oldForbidden)
                if (items.GetAllStacks().Any(s => s.StackId == entry.StackId)) items.SetForbidden(entry.StackId, entry.Forbidden);
            foreach (var pair in oldNeeds) Need(pair.Key, pair.Value);
            actor.transform.position = oldPosition; actor.SetAiPaused(oldPaused);
            File.WriteAllText(Path.Combine(output, "wet-visit-continuation.json"),
                JsonConvert.SerializeObject(new { passed, stage, checks,
                    scope = "Normal AI selects and approaches an authored wet fixture. Need and real private/loose/forbidden water are controlled; actual movement, admission, water debit and need recovery. No manual completion or recovery injection." }, Formatting.Indented));
        }
        Require(passed, "WET_VISIT_CONTINUATION_MISMATCH; inspect wet-visit-continuation.json.");
        Debug.Log("WET_VISIT_CONTINUATION=PASS; unavailable primitive water preserves actual wet recovery");
    }

    private static void Require(bool condition, string detail)
    { if (!condition) throw new InvalidOperationException(detail); }
}
#endif
