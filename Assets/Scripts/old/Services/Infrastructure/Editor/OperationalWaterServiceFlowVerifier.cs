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

internal static class OperationalWaterServiceFlowVerifier
{
    internal static IEnumerator Run(IObjectResolver services, string output)
    {
        Require(Application.isBatchMode && DungeonPersistencePaths.IsIsolatedVerification,
            "Service-flow verification requires isolated batch persistence.");
        int scale = 1;
        string requestedScale = Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_OPERATIONAL_SERVICE_FLOW_SPEED");
        if (requestedScale != null && (!int.TryParse(requestedScale, out scale) || scale is not (1 or 3 or 4)))
            throw new ArgumentException("Service-flow speed must be1,3 or4.");
        var speed = services.Resolve<IGameSpeedController>();
        speed.SetPaused(true);
        var world = services.Resolve<ICharacterAiWorldRegistry>();
        bool forcedWakeCheck = Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_FORCED_WAKE_CHECK") == "1";
        int desiredActors = world.Characters.Count(actor => actor != null && actor.gameObject.activeInHierarchy)
            + (forcedWakeCheck ? 6 : 2);
        var options = GameplayPerformanceOptions.CreateOperational(output, canonicalCity: true, actorCount: desiredActors);
        var report = new GameplayPerformanceReport();
        GameplayPerformanceReportEvaluator.Initialize(report, options);
        using var population = new GameplayPerformanceWorldConfigurator(options, report);
        yield return population.ConfigureMeasuredWorld();
        var city = new CanonicalOperationalCityLayout(services);
        yield return city.Prepare();
        Grid grid = city.Grid;
        var originalPause = world.Characters.Where(actor => actor != null)
            .Select(actor => (Actor: actor, Paused: actor.IsAiPaused())).ToArray();
        foreach (var entry in originalPause) entry.Actor.SetAiPaused(true);
        if (forcedWakeCheck)
        {
            // This command-boundary check uses real actors and facilities, but
            // does not depend on a full population operating interval passing.
            // The Game clock stays paused; ordinary production is tested apart.
            try
            {
                var wakeActors = world.Characters.Where(actor => actor != null && !actor.IsOwner
                        && !actor.IsDead && actor.Brain != null && !actor.Brain.HasRunningAction
                        && !actor.Brain.IsExternallyDrivenActionActive
                        && actor.TryGetAbility(out AbilityWork work) && !work.isWorking
                        && !work.HasPrioritySuppressTarget && work.PriorityWorkTarget == null
                        && !work.HasEmergencyResponseWorkGateForDiagnostics
                        && actor.GetComponent<AbilityHaul>()?.HasBoundDeliveryIntent != true)
                    .Take(6).ToArray();
                Require(wakeActors.Length == 6, "Forced wake setup needs six real idle workers.");
                foreach (CharacterActor actor in wakeActors)
                {
                    actor.SetAiPaused(false);
                    actor.GetComponent<AbilityWork>().SetDutyState(AbilityWork.DutyState.OnDuty);
                    actor.Brain.UseStaffWorkActions();
                }
                OperationalPopulationEditorChecks.VerifyForcedHaulWake(services, output);
            }
            finally
            {
                speed.SetPaused(true);
                foreach (var entry in originalPause)
                    if (entry.Actor != null) entry.Actor.SetAiPaused(entry.Paused);
            }
            yield break;
        }
        CharacterActor[] actors = world.Characters.Where(actor => actor != null && !actor.IsOwner
                && !actor.IsDead && actor.TryGetAbility(out AbilityWork _))
            .OrderBy(actor => actor.Identity.PersistentId, StringComparer.Ordinal).Take(2).ToArray();
        Require(actors.Length == 2, "Service-flow needs two actual workers.");
        CharacterActor consumer = actors[0], hauler = actors[1];
        Facility workshop = city.Facilities.OfType<Facility>().First(value => value.BuildingData.id == 1075);
        Facility[] washstands = city.Facilities.OfType<Facility>()
            .Where(value => value.SupportsFacilityRole(FacilityRole.Hygiene)).ToArray();
        Require(washstands.Length > 0, "Authored washstands missing.");
        Facility nearestWash = washstands.OrderBy(value => Mathf.Abs(value.centerPos.x - workshop.centerPos.x)
            + Mathf.Abs(value.centerPos.y - workshop.centerPos.y) * 4).First();
        Vector2Int waterPosition = Enumerable.Range(city.Layout.StartX, city.Layout.ColumnCount)
            .Select(x => new Vector2Int(x, nearestWash.centerPos.y))
            .Where(cell => grid.IsWalkable(cell) && Mathf.Abs(cell.x - nearestWash.centerPos.x) >= 8)
            .OrderBy(cell => Mathf.Abs(cell.x - nearestWash.centerPos.x)).First();
        var wetUse = services.Resolve<IWaterFixtureUseQuery>();
        Require(washstands.All(value => !wetUse.CanBeginWetUse(value, out _)),
            "Service-flow requires initially dry actual fixtures.");
        var research = services.Resolve<BlueprintResearchRuntime>();
        Require(research.TryCompleteProjectImmediatelyForVerification(
            new ResearchProjectId("research:forestry:sawmill"), out var researchFailure), researchFailure.ToString());
        var orders = services.Resolve<IProductionBillOrderCommand>();
        var billResult = orders.AddBill(workshop, "recipe:sawmill-lumber", ProductionOrderMode.RepeatCount, 4);
        Require(billResult.Succeeded, billResult.Failure.ToString());
        var bills = services.Resolve<IProductionBillQuery>();
        var items = services.Resolve<IWorldItemStackRuntime>();
        Spawn("resource:log", 2, workshop.centerPos, WorldItemStackState.FacilityBuffer,
            bills.GetBills(workshop).Single().MaterialDestinationId);
        Spawn("resource:clean-water", 20, waterPosition, WorldItemStackState.Loose, string.Empty);
        CharacterCondition[] needs = { CharacterCondition.HUNGER, CharacterCondition.THIRST,
            CharacterCondition.SLEEP, CharacterCondition.FUN, CharacterCondition.EXCRETION, CharacterCondition.HYGIENE };
        foreach (CharacterActor actor in actors)
        {
            foreach (var need in needs) actor.ChangesStat(need, 100f - actor.stats[need]);
            var work = actor.GetComponent<AbilityWork>();
            foreach (var definition in WorkTypeCatalog.All)
                work.SetWorkPriority(definition.WorkTypeId, WorkPriorityLevel.Off);
            work.SetWorkPriority(actor == consumer ? BuiltInWorkTypeIds.Craft : BuiltInWorkTypeIds.Haul,
                WorkPriorityLevel.Priority1);
            work.SetDutyState(AbilityWork.DutyState.OnDuty);
            actor.Brain.UseStaffWorkActions();
        }
        if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_OPERATIONAL_SERVICE_FLOW_BREAKDOWN_VARIANTS") == "1")
        {
            try
            {
                if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_OPERATIONAL_SERVICE_FLOW_BREAKDOWN_CONTROL") == "1")
                    yield return CharacterSelfCareControlPlayVerifier.Run(services, output, grid, consumer);
                else if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_OPERATIONAL_SERVICE_FLOW_BREAKDOWN_CONTEXT") == "1")
                    yield return CharacterBreakdownContextPlayVerifier.Run(services, output, grid, consumer, hauler);
                else
                {
                    yield return CharacterBreakdownVariantPlayVerifier.Run(services, output, grid, consumer, hauler);
                    foreach (CharacterActor actor in actors)
                        foreach (var need in needs) actor.ChangesStat(need, 100f - actor.stats[need]);
                    yield return VerifyEmergencyTriage(services, output, grid, consumer, waterPosition, items);
                }
            }
            finally
            {
                speed.SetPaused(true);
                foreach (var entry in originalPause)
                    if (entry.Actor != null) entry.Actor.SetAiPaused(entry.Paused);
            }
            yield break;
        }
        if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_OPERATIONAL_SERVICE_FLOW_NEED_POLICY") == "1")
        {
            try
            {
                yield return CharacterSelfCareControlPlayVerifier.Run(services, output, grid, consumer);
                foreach (CharacterActor actor in actors)
                    foreach (var need in needs) actor.ChangesStat(need, 100f - actor.stats[need]);
                yield return VerifyEmergencyTriage(services, output, grid, consumer, waterPosition, items);
            }
            finally
            {
                speed.SetPaused(true);
                foreach (var entry in originalPause)
                    if (entry.Actor != null) entry.Actor.SetAiPaused(entry.Paused);
            }
            yield break;
        }
        if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_OPERATIONAL_SERVICE_FLOW_EMERGENCY_TRIAGE") == "1")
        {
            try { yield return VerifyEmergencyTriage(services, output, grid, consumer, waterPosition, items); }
            finally
            {
                speed.SetPaused(true);
                foreach (var entry in originalPause)
                    if (entry.Actor != null) entry.Actor.SetAiPaused(entry.Paused);
            }
            yield break;
        }
        if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_OPERATIONAL_SERVICE_FLOW_TRANSIT_DRINK") == "1")
        {
            try { yield return VerifyTransitDrink(services, output, grid, hauler, nearestWash, waterPosition, items); }
            finally
            {
                speed.SetPaused(true);
                foreach (var entry in originalPause)
                    if (entry.Actor != null) entry.Actor.SetAiPaused(entry.Paused);
            }
            yield break;
        }
        if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_OPERATIONAL_SERVICE_FLOW_WET_QUEUE_SUPPLY_CHECK") == "1")
        {
            try { yield return WetQueueSupplyPlayVerifier.Run(services, output, grid, consumer, hauler, nearestWash, waterPosition); }
            finally
            {
                speed.SetPaused(true);
                foreach (var entry in originalPause)
                    if (entry.Actor != null) entry.Actor.SetAiPaused(entry.Paused);
            }
            yield break;
        }
        if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_OPERATIONAL_SERVICE_FLOW_REFUEL_READINESS_CHECK") == "1")
        {
            try { yield return RefuelReadinessPlayVerifier.Run(services, output, grid, consumer, hauler, city.Facilities); }
            finally
            {
                speed.SetPaused(true);
                foreach (var entry in originalPause)
                    if (entry.Actor != null) entry.Actor.SetAiPaused(entry.Paused);
            }
            yield break;
        }
        if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_OPERATIONAL_SERVICE_FLOW_WET_CONTINUATION_CHECK") == "1")
        {
            try { yield return PrimitiveWorkRecoveryPlayVerifier.RunWetContinuation(services, output, grid, consumer, nearestWash); }
            finally
            {
                speed.SetPaused(true);
                foreach (var entry in originalPause)
                    if (entry.Actor != null) entry.Actor.SetAiPaused(entry.Paused);
            }
            yield break;
        }
        if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_OPERATIONAL_SERVICE_FLOW_PRIMITIVE_WORK_RECOVERY_CHECK") == "1")
        {
            try { yield return PrimitiveWorkRecoveryPlayVerifier.Run(services, output, grid, consumer); }
            finally
            {
                speed.SetPaused(true);
                foreach (var entry in originalPause)
                    if (entry.Actor != null) entry.Actor.SetAiPaused(entry.Paused);
            }
            yield break;
        }
        consumer.transform.position = grid.GetWorldPos(workshop.centerPos);
        hauler.transform.position = grid.GetWorldPos(waterPosition);
        float routineStart = consumer.Stats.GetNeedResponse(CharacterCondition.HYGIENE).routineStart;
        consumer.ChangesStat(CharacterCondition.HYGIENE, routineStart - 1f - consumer.stats[CharacterCondition.HYGIENE]);
        bool helperNeedsCare = Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_OPERATIONAL_SERVICE_FLOW_HELPER_CARE") == "1";
        bool checkCareWake = Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_OPERATIONAL_SERVICE_FLOW_CARE_WAKE_CHECK") == "1";
        string careWakeMode = Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_OPERATIONAL_SERVICE_FLOW_CARE_WAKE_MODE") ?? "ADMITTED";
        Require(careWakeMode is "ADMITTED" or "APPROACHING" or "PENDING",
            "Care wake mode must be ADMITTED, APPROACHING or PENDING.");
        bool careWakeUnavailable = Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_OPERATIONAL_SERVICE_FLOW_CARE_WAKE_UNAVAILABLE") == "1";
        Require(!careWakeUnavailable || checkCareWake && careWakeMode != "ADMITTED",
            "Unavailable-care wake check requires a pending or approaching visit.");
        string requestedHelperNeed = Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_OPERATIONAL_SERVICE_FLOW_HELPER_NEED");
        CharacterCondition helperCareNeed = CharacterCondition.HYGIENE;
        if (requestedHelperNeed != null)
        {
            Require(requestedHelperNeed is "HYGIENE" or "HUNGER" or "SLEEP", "Helper care need must be HYGIENE, HUNGER or SLEEP.");
            helperCareNeed = requestedHelperNeed switch {
                "HUNGER" => CharacterCondition.HUNGER,
                "SLEEP" => CharacterCondition.SLEEP,
                _ => CharacterCondition.HYGIENE };
            Require(helperNeedsCare, "A helper care need requires helper care enabled.");
        }
        string helperNeedLevel = Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_OPERATIONAL_SERVICE_FLOW_HELPER_NEED_LEVEL") ?? "ROUTINE";
        Require(helperNeedLevel is "ROUTINE" or "EMERGENCY" or "DEPLETED",
            "Helper need level must be ROUTINE, EMERGENCY or DEPLETED.");
        bool emergencyCareInput = helperNeedLevel != "ROUTINE";
        Require(!emergencyCareInput || helperNeedsCare, "Emergency care input requires helper care.");
        bool unownedRoutineWater = Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_OPERATIONAL_SERVICE_FLOW_UNOWNED_ROUTINE_WATER") == "1";
        Require(!unownedRoutineWater || !helperNeedsCare, "Unowned routine water input cannot also establish another helper care owner.");
        if (unownedRoutineWater)
        {
            foreach (var actor in actors)
            {
                float value = actor.Stats.GetNeedResponse(CharacterCondition.HYGIENE).routineStart - 1f;
                actor.ChangesStat(CharacterCondition.HYGIENE, value - actor.stats[CharacterCondition.HYGIENE]);
                Require(!actor.GetComponent<AbilityWork>().RoutineNeedBlockingCondition.HasValue,
                    "Unowned routine input must begin without any work recovery owner.");
            }
        }
        float helperInitialNeedValue = unownedRoutineWater ? hauler.stats[CharacterCondition.HYGIENE] : 100f;
        bool? helperInitialWorkAdmitted = null;
        if (helperNeedsCare)
        {
            var response = hauler.Stats.GetNeedResponse(helperCareNeed);
            helperInitialNeedValue = helperNeedLevel == "DEPLETED" ? 0f
                : (emergencyCareInput ? response.emergencyStart : response.routineStart) - 1f;
            hauler.ChangesStat(helperCareNeed, response.routineStart - 1f - hauler.stats[helperCareNeed]);
            if (emergencyCareInput)
            {
                var helperWork = hauler.GetComponent<AbilityWork>();
                helperInitialWorkAdmitted = helperWork.CanStartWorkAction();
                Require(helperInitialWorkAdmitted == false && helperWork.RequiresRoutineNeedRecovery(helperCareNeed),
                    "Emergency care input must establish actual recovery ownership through normal work admission.");
                hauler.ChangesStat(helperCareNeed, helperInitialNeedValue - hauler.stats[helperCareNeed]);
            }
        }
        bool checkQueueWait = Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_OPERATIONAL_SERVICE_FLOW_QUEUE_WAIT_CHECK") == "1";
        bool checkQueueReservation = Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_OPERATIONAL_SERVICE_FLOW_QUEUE_RESERVATION_CHECK") == "1";
        if (checkQueueWait || checkQueueReservation)
        {
            Require(helperNeedsCare && helperCareNeed == CharacterCondition.SLEEP && !emergencyCareInput,
                "Queue-time selection control requires routine helper sleep.");
            var restFacilities = city.Facilities.OfType<Facility>()
                .Where(f => f.SupportsFacilityRole(FacilityRole.Rest)).ToArray();
            Facility occupied = restFacilities.First();
            Facility available = restFacilities.Where(f => f != occupied && f.centerPos.y == occupied.centerPos.y)
                .OrderBy(f => Mathf.Abs(Mathf.Abs(f.centerPos.x - occupied.centerPos.x) - 30)).First();
            var blockers = originalPause.Select(value => value.Actor).Where(a => a != hauler && !a.IsOwner
                && a.TryGetAbility(out AbilityWork _)).Take(occupied.EffectiveCapacity).ToArray();
            Require(blockers.Length == occupied.EffectiveCapacity && occupied.CurrentUserCount == 0
                && available.CurrentUserCount == 0, "Queue selection needs one controlled full bed and one free bed.");
            Vector3 originalPosition = hauler.transform.position;
            var admitted = new List<CharacterActor>();
            bool queuePreferred = false;
            try
            {
                hauler.transform.position = grid.GetWorldPos(occupied.centerPos);
                hauler.Brain.RequestImmediateReplan(clearFailures: false);
                var scoring = FacilityScoringContext.RequireFromActor(hauler);
                var choices = new BuildableObject[] { occupied, available };
                BuildableObject emptySelection = FacilityCandidateScorer.SelectBest(hauler, choices,
                    FacilityRole.Rest, null, scoring);
                bool emptyPrefersNear = emptySelection == occupied;
                foreach (var blocker in blockers)
                {
                    Require(occupied.TryBeginUse(blocker, out string reason), "Controlled bed admission failed: " + reason);
                    admitted.Add(blocker);
                }
                hauler.transform.position = grid.GetWorldPos(occupied.centerPos);
                hauler.Brain.RequestImmediateReplan(clearFailures: false);
                float occupiedScore = FacilityCandidateScorer.ScoreCandidate(hauler, occupied,
                    FacilityRole.Rest, null, scoring);
                float availableScore = FacilityCandidateScorer.ScoreCandidate(hauler, available,
                    FacilityRole.Rest, null, scoring);
                BuildableObject loadedSelection = FacilityCandidateScorer.SelectBest(hauler, choices,
                    FacilityRole.Rest, null, scoring);
                queuePreferred = emptyPrefersNear && availableScore > occupiedScore && loadedSelection == available;
                object reservationControl = null;
                if (checkQueueReservation)
                {
                    float timeout = BuildableObject.GetVisitQueueTimeout(hauler.BuildingVisitor);
                    float serviceSeconds = occupied.Facility.useDuration
                        * Mathf.Max(0.1f, hauler.BuildingVisitor.VisitorSnapshot.StayDurationMultiplier);
                    Require(serviceSeconds > timeout, "Controlled full bed does not exceed this actor's actual queue budget.");
                    AIRest restAction = hauler.Brain.availableActions.Select(value => value.actionset).OfType<AIRest>().First();
                    int beforeBusy = occupied.ActiveVisitReservationCount;
                    bool busyAccepted = restAction.TryReserveDestination(hauler, occupied, out AIActionFailure busyFailure);
                    int afterBusy = occupied.ActiveVisitReservationCount;
                    occupied.ReleaseVisitReservation(hauler);
                    bool manualAccepted = occupied.TryReserveVisit(hauler, out string manualFailure, approaching: true);
                    int beforeOwnedRenew = occupied.ActiveVisitReservationCount;
                    bool ownedRenewed = restAction.TryReserveDestination(hauler, occupied, out _);
                    int afterOwnedRenew = occupied.ActiveVisitReservationCount;
                    occupied.ReleaseVisitReservation(hauler);
                    bool freeAccepted = restAction.TryReserveDestination(hauler, available, out AIActionFailure freeFailure);
                    int beforeFreeRenew = available.ActiveVisitReservationCount;
                    bool freeRenewed = restAction.TryReserveDestination(hauler, available, out _);
                    int afterFreeRenew = available.ActiveVisitReservationCount;
                    available.ReleaseVisitReservation(hauler);
                    bool released = available.ActiveVisitReservationCount == 0 && occupied.ActiveVisitReservationCount == beforeBusy;
                    bool reservationPassed = !busyAccepted && afterBusy == beforeBusy
                        && manualAccepted && ownedRenewed && beforeOwnedRenew == 1 && afterOwnedRenew == 1
                        && freeAccepted && freeRenewed && beforeFreeRenew == 1 && afterFreeRenew == 1 && released;
                    reservationControl = new { passed = reservationPassed, timeout, estimatedServiceSeconds = serviceSeconds,
                        busyAccepted, beforeBusy, afterBusy, busyFailure = busyFailure.ToString(),
                        manualAccepted, manualFailure, ownedRenewed, beforeOwnedRenew, afterOwnedRenew,
                        freeAccepted, freeFailure = freeFailure.ToString(), freeRenewed,
                        beforeFreeRenew, afterFreeRenew, released };
                    queuePreferred &= reservationPassed;
                }
                File.WriteAllText(Path.Combine(output, "queue-selection.json"), JsonConvert.SerializeObject(new {
                    passed = queuePreferred, occupiedScore, availableScore, emptyPrefersNear,
                    reservationOnly = checkQueueReservation, reservationControl,
                    loadedPrefersAvailable = loadedSelection == available,
                    occupied = new { occupied.centerPos, occupied.CurrentUserCount, occupied.EffectiveCapacity,
                        authoredUseSeconds = occupied.Facility.useDuration },
                    available = new { available.centerPos, available.CurrentUserCount, available.EffectiveCapacity },
                    scope = "Paused real helper and real public bed occupancy from other actual actors; same authored bed definition. Scores compare waiting at a full nearby service to walking about30 cells to a free service. No use effect or completion is injected; occupancy/position are restored before continuing." }, Formatting.Indented));
            }
            finally
            {
                occupied.ReleaseVisitReservation(hauler);
                available.ReleaseVisitReservation(hauler);
                foreach (var blocker in admitted) occupied.EndUse(blocker);
                hauler.transform.position = originalPosition;
                hauler.Brain.RequestImmediateReplan(clearFailures: false);
            }
            Require(queuePreferred, checkQueueReservation
                ? "QUEUE_RESERVATION_EXCEEDS_EXISTING_PATIENCE; inspect queue-selection.json."
                : "QUEUE_WAIT_OPPORTUNITY_COST; inspect queue-selection.json.");
            if (checkQueueReservation)
            {
                File.WriteAllText(Path.Combine(output, "queue-reservation-only.txt"),
                    "PASS_QUEUE_RESERVATION_ONLY; actual service flow NOT_RUN.");
                yield break;
            }
        }
        if (checkCareWake)
        {
            Require(helperNeedsCare && helperCareNeed == CharacterCondition.SLEEP && !emergencyCareInput,
                "Care wake requires routine helper sleep recovery.");
            hauler.transform.position = grid.GetWorldPos(workshop.centerPos);
            Require(city.Facilities.OfType<Facility>().Where(f => f.SupportsFacilityRole(FacilityRole.Rest))
                .All(f => !f.ContainsGridPosition(hauler.GetNowXY())), "Care wake must begin outside actual rest facilities.");
        }
        bool helperMealNeedsDelivery = Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_OPERATIONAL_SERVICE_FLOW_HELPER_MEAL_NEEDS_DELIVERY") == "1";
        Require(!helperMealNeedsDelivery || helperNeedsCare && helperCareNeed == CharacterCondition.HUNGER && !emergencyCareInput,
            "Unprepared meal input requires routine helper hunger.");
        Facility[] helperDining = Array.Empty<Facility>();
        var preparedMeals = new List<object>();
        if (helperNeedsCare && helperCareNeed == CharacterCondition.HUNGER)
        {
            var owners = services.Resolve<ICharacterConsumablesInputOwnerRuntime>();
            Require(owners.TryReconcileLive(services.Resolve<ICharacterConsumablesInputOwnerDescriptorSource>()
                .BuildLiveInputOwnerDescriptors(), "service-flow-starting-meals", out string ownerFailure), ownerFailure);
            helperDining = city.Facilities.OfType<Facility>()
                .Where(value => value.SupportsFacilityRole(FacilityRole.Meal))
                .OrderBy(value => Mathf.Abs(value.centerPos.x - waterPosition.x)
                    + Mathf.Abs(value.centerPos.y - waterPosition.y) * 4).Take(2).ToArray();
            Require(helperDining.Length == 2, "Helper hunger recovery needs two actual meal facilities.");
            long unitGrams = services.Resolve<IPhysicalItemMassQuery>()
                .GetDefinitionUnitMass((ItemDefinitionId)"food:preserved-ration").Value;
            var capacityQuery = services.Resolve<IFacilityBufferMassCapacityQuery>();
            foreach (Facility facility in helperDining)
            {
                string destination = CharacterConsumablesRuntime.GetMealDestinationId(facility.RequirePersistentInstanceId(),
                    new ConsumableItemDefinitionId("food:preserved-ration"));
                Require(unitGrams > 0 && capacityQuery.TryGetCapacity(destination, facility.centerPos, out var capacity)
                    && capacity.Profile != null && capacity.Profile.MaxMassGrams >= unitGrams,
                    "Helper starting meal input cannot admit one serving.");
                WorldItemStackState mealState = helperMealNeedsDelivery
                    ? WorldItemStackState.Loose : WorldItemStackState.FacilityBuffer;
                Spawn("food:preserved-ration", 1, facility.centerPos, mealState,
                    helperMealNeedsDelivery ? string.Empty : destination);
                bool available = facility.HasMealAvailableFor(hauler, out var failure, includeDeliveryPending: false);
                preparedMeals.Add(new { facility = facility.PersistentInstanceId.Value, facility.centerPos,
                    quantity = 1, unitGrams, state = mealState.ToString(), available, failure = failure.Code.ToString() });
                Require(available == !helperMealNeedsDelivery,
                    "Helper starting meal readiness differs from the requested physical input: " + failure.Code);
            }
        }
        if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_OPERATIONAL_SERVICE_FLOW_MEAL_QUEUE_SUPPLY_CHECK") == "1")
        {
            Require(helperNeedsCare && helperCareNeed == CharacterCondition.HUNGER && !helperMealNeedsDelivery,
                "Meal queue supply control needs two prepared actual meal facilities.");
            try { VerifyMealQueueSupply(output, grid, items, consumer, hauler, helperDining); }
            finally
            {
                speed.SetPaused(true);
                foreach (var entry in originalPause)
                    if (entry.Actor != null) entry.Actor.SetAiPaused(entry.Paused);
            }
            yield break;
        }
        if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_OPERATIONAL_SERVICE_FLOW_HAUL_SCORE_CHECK") == "1")
        {
            Require(helperNeedsCare && helperCareNeed == CharacterCondition.HUNGER && !helperMealNeedsDelivery,
                "Haul prepared-score control needs prepared helper meals.");
            try { yield return HaulPreparedScorePlayVerifier.Run(services, output, consumer, hauler, nearestWash); }
            finally
            {
                speed.SetPaused(true);
                foreach (var entry in originalPause)
                    if (entry.Actor != null) entry.Actor.SetAiPaused(entry.Paused);
            }
            yield break;
        }
        bool checkMealAdmission = Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_OPERATIONAL_SERVICE_FLOW_MEAL_ADMISSION_CHECK") == "1";
        if (checkMealAdmission)
        {
            Require(helperNeedsCare && helperCareNeed == CharacterCondition.HUNGER && !emergencyCareInput,
                "Meal admission control requires routine helper hunger.");
            Facility admissionMeal = helperDining[0];
            var admissionRows = new List<object>();
            bool admissionPassed = true;
            void ObserveAdmission(string label, bool expectedReady, bool? expectedAdmission = null)
            {
                int beforeUsers = admissionMeal.CurrentUserCount;
                bool ready = admissionMeal.HasMealAvailableFor(hauler, out var foodFailure, includeDeliveryPending: false);
                bool queue = admissionMeal.CanQueueVisit(hauler.BuildingVisitor, out string queueReason);
                bool visit = admissionMeal.CanVisit(hauler.BuildingVisitor, out string visitReason);
                bool began = admissionMeal.TryBeginUse(hauler.BuildingVisitor, out string beginReason);
                if (began) admissionMeal.EndUse(hauler.BuildingVisitor);
                bool targetAdmission = expectedAdmission ?? expectedReady;
                bool passed = ready == expectedReady && queue && visit == targetAdmission && began == targetAdmission
                    && admissionMeal.CurrentUserCount == beforeUsers;
                admissionPassed &= passed;
                admissionRows.Add(new { label, passed, expectedReady, targetAdmission, ready, queue, visit, began,
                    foodFailure = foodFailure.Code.ToString(), queueReason, visitReason, beginReason,
                    beforeUsers, afterUsers = admissionMeal.CurrentUserCount });
            }
            void ObserveSatisfiedAdmission()
            {
                float hungerBefore = hauler.stats[CharacterCondition.HUNGER];
                try
                {
                    hauler.ChangesStat(CharacterCondition.HUNGER, 100f - hungerBefore);
                    ObserveAdmission("satisfied-visit-retirement", false, true);
                }
                finally { hauler.ChangesStat(CharacterCondition.HUNGER, hungerBefore - hauler.stats[CharacterCondition.HUNGER]); }
            }
            ObserveAdmission(helperMealNeedsDelivery ? "no-prepared-food" : "prepared-food", !helperMealNeedsDelivery);
            if (!helperMealNeedsDelivery)
            {
                var food = items.GetAllStacks().Where(v => v.ItemId == "food:preserved-ration"
                    && v.State == WorldItemStackState.FacilityBuffer).ToArray();
                try
                {
                    foreach (var stock in food) Require(items.SetForbidden(stock.StackId, true), "Cannot hold prepared food policy.");
                    ObserveAdmission("prepared-food-unavailable", false);
                    ObserveSatisfiedAdmission();
                }
                finally
                {
                    foreach (var stock in food) Require(items.SetForbidden(stock.StackId, stock.Forbidden), "Cannot restore prepared food policy.");
                }
            }
            else ObserveSatisfiedAdmission();
            File.WriteAllText(Path.Combine(output, "meal-admission.json"), JsonConvert.SerializeObject(new {
                passed = admissionPassed, checks = admissionRows,
                scope = "Paused actual routine-hungry worker and authored dining. Normal queries/BeginUse/EndUse only; no consumption/completion. Prepared food temporarily forbidden/restored or initial food Loose/unassigned. Queue remains valid; needed meals wait for food and satisfied visits retain their existing retirement path."
            }, Formatting.Indented));
            Require(admissionPassed, "MEAL_ADMISSION_WITHOUT_READY_FOOD; inspect meal-admission.json.");
        }
        bool checkMealContinuation = Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_OPERATIONAL_SERVICE_FLOW_HELPER_MEAL_CONTINUE_CHECK") == "1";
        Require(!helperMealNeedsDelivery || !checkMealContinuation,
            "Unprepared meal input cannot run a prepared-service control.");
        if (checkMealContinuation)
        {
            Require(helperNeedsCare && helperCareNeed == CharacterCondition.HUNGER,
                "Meal continuation input needs actual helper hunger recovery.");
            hauler.transform.position = grid.GetWorldPos(workshop.centerPos);
            Require(helperDining.All(f => !f.ContainsGridPosition(hauler.GetNowXY())),
                "Meal continuation input must start outside the prepared meal facilities.");
        }
        var consumerWork = consumer.GetComponent<AbilityWork>();
        var haul = AbilityHaul.Ensure(hauler);
        bool checkWetAdmission = Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_OPERATIONAL_SERVICE_FLOW_WET_ADMISSION_CHECK") == "1";
        if (checkWetAdmission)
        {
            int beforeUsers = nearestWash.CurrentUserCount;
            bool queueAllowed = nearestWash.CanQueueVisit(consumer.BuildingVisitor, out string queueReason);
            bool visitAllowed = nearestWash.CanVisit(consumer.BuildingVisitor, out string visitReason);
            bool began = nearestWash.TryBeginUse(consumer.BuildingVisitor, out string beginReason);
            if (began) nearestWash.EndUse(consumer.BuildingVisitor);
            int afterUsers = nearestWash.CurrentUserCount;
            var dryFallback = city.Facilities.OfType<Facility>().First(f => f.SupportsFacilityRole(FacilityRole.Toilet)
                && f.BuildingData.GetAbility<BuildingWaterFixtureAbility>()?.allowsDryFallback == true);
            bool dryFallbackAllowed = dryFallback.CanStartWaterDependentUse(out _)
                && dryFallback.CanVisit(consumer.BuildingVisitor, out _);
            string waterDestination = "plumbing:manual-water:" + IndustrialInfrastructureIdentity.GetNodeId(nearestWash);
            int beforeRouted = items.GetAllStacks().Where(v => v.DestinationId == waterDestination).Sum(v => v.Quantity);
            Require(beforeRouted == 0, "Direct visit producer needs an initially unrequested water route.");
            IEnumerator directVisit = nearestWash.Interact(consumer.BuildingVisitor);
            bool directVisitWaiting;
            try { directVisitWaiting = directVisit.MoveNext() && directVisit.Current is IEnumerator; }
            finally { (directVisit as IDisposable)?.Dispose(); }
            int afterRouted = items.GetAllStacks().Where(v => v.DestinationId == waterDestination).Sum(v => v.Quantity);
            bool directSupplyRequested = directVisitWaiting && afterRouted > beforeRouted
                && nearestWash.CurrentUserCount == beforeUsers && nearestWash.FacilityState.completedUses == 0;
            bool passed = queueAllowed && !visitAllowed && !began && beforeUsers == afterUsers
                && dryFallbackAllowed && directSupplyRequested;
            File.WriteAllText(Path.Combine(output, "wet-admission.json"), JsonConvert.SerializeObject(new {
                passed, queueAllowed, queueReason, visitAllowed, visitReason, began, beginReason,
                beforeUsers, afterUsers, dryFallbackAllowed, directSupplyRequested, beforeRouted, afterRouted,
                scope = "Actual dry authored washstand: public visit query/start withhold active use while retaining queue eligibility; dry-fallback toilet remains usable. The public direct visit is advanced only to its admission wait, then disposed; it must publish real physical water supply without active use/effects/completion. Subsequent real AI delivery/wash/work is checked by the normal service flow."
            }, Formatting.Indented));
            Require(passed, "DRY_WET_SERVICE_ADMISSION; inspect wet-admission.json.");
        }
        bool checkDispatchFairness = Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_OPERATIONAL_SERVICE_FLOW_DISPATCH_FAIRNESS_CHECK") == "1";
        if (checkDispatchFairness)
        {
            Require(!helperNeedsCare, "Dispatch allocation fixture requires a healthy actual hauler.");
            var inputOwners = services.Resolve<ICharacterConsumablesInputOwnerRuntime>();
            Require(inputOwners.TryReconcileLive(services.Resolve<ICharacterConsumablesInputOwnerDescriptorSource>()
                .BuildLiveInputOwnerDescriptors(), "service-dispatch-fixture", out string ownerFailure), ownerFailure);
            Facility[] dining = city.Facilities.OfType<Facility>().Where(f => f.SupportsFacilityRole(FacilityRole.Meal))
                .OrderBy(f => Mathf.Abs(f.centerPos.x - waterPosition.x) + Mathf.Abs(f.centerPos.y - waterPosition.y) * 4)
                .Take(2).ToArray();
            var destinations = new HashSet<string>(StringComparer.Ordinal);
            Spawn("food:preserved-ration", 2, waterPosition, WorldItemStackState.Loose, string.Empty);
            foreach (var facility in dining)
            {
                string destination = CharacterConsumablesRuntime.GetMealDestinationId(facility.RequirePersistentInstanceId(),
                    new ConsumableItemDefinitionId("food:preserved-ration"));
                var source = items.GetStacksAt(waterPosition).First(s => s.ItemId == "food:preserved-ration"
                    && s.State == WorldItemStackState.Loose && string.IsNullOrEmpty(s.DestinationId) && s.AvailableQuantity > 0);
                Require(items.TryRequestStackDelivery(source.StackId, 1, facility.centerPos, destination,
                    out int requested, out string requestFailure) && requested == 1, requestFailure);
                destinations.Add(destination);
            }
            Require(nearestWash.TryRequestWaterDependentUseSupply(consumer.BuildingCharacterId, out var supplyFailure),
                supplyFailure.ToString());
            destinations.Add("plumbing:manual-water:" + IndustrialInfrastructureIdentity.GetNodeId(nearestWash));
            Require(destinations.Count == 3, "Dispatch fixture requires three distinct actual service destinations.");
            var unrelated = items.GetAllStacks().Where(s => !s.Forbidden && s.AvailableQuantity > 0
                && s.State is WorldItemStackState.Loose or WorldItemStackState.Stored
                && !string.IsNullOrEmpty(s.DestinationId) && !destinations.Contains(s.DestinationId)).ToArray();
            var planning = services.Resolve<IWorldItemHaulPlanningService>();
            var leases = services.Resolve<IItemQuantityReservationService>();
            var choices = new List<string>();
            bool previewsStable = true;
            var quantityBefore = items.GetAllStacks().GroupBy(s => s.ItemId).ToDictionary(g => g.Key, g => g.Sum(s => s.Quantity));
            try
            {
                foreach (var stock in unrelated) Require(items.SetForbidden(stock.StackId, true), "Cannot isolate unrelated routed stock.");
                int frames = 0;
                while (!planning.TryPreviewBestPlan(hauler, out _, out string pending) && pending == "path search deferred" && frames++ < 128)
                    yield return null;
                for (int dispatch = 0; dispatch < destinations.Count; dispatch++)
                {
                    Require(planning.TryPreviewBestPlan(hauler, out var first, out string reason), reason);
                    Require(planning.TryPreviewBestPlan(hauler, out var second, out reason), reason);
                    previewsStable &= first.PrimaryDestinationId == second.PrimaryDestinationId;
                    Require(planning.TryReserveBestPlan(hauler, out var reserved, out reason), reason);
                    string[] operations = reserved.ReservedStackQuantities.Select(r => r.OwnerOperationId).Distinct().ToArray();
                    try { choices.Add(reserved.PrimaryDestinationId); }
                    finally
                    {
                        foreach (string operation in operations)
                        {
                            leases.ReleaseByOwner(operation, ItemReservationReleaseReason.Cancelled);
                            Require(items.ReleaseHaulDeliveryIntent(operation), "Cannot release unpicked dispatch intent.");
                        }
                    }
                }
            }
            finally
            {
                foreach (var stock in unrelated) Require(items.SetForbidden(stock.StackId, stock.Forbidden), "Cannot restore unrelated stock policy.");
            }
            var quantityAfter = items.GetAllStacks().GroupBy(s => s.ItemId).ToDictionary(g => g.Key, g => g.Sum(s => s.Quantity));
            bool conserved = quantityBefore.Count == quantityAfter.Count
                && quantityBefore.All(pair => quantityAfter.TryGetValue(pair.Key, out int quantity) && quantity == pair.Value)
                && items.GetAllStacks().Where(s => destinations.Contains(s.DestinationId)).All(s => s.ReservedQuantity == 0);
            bool fair = destinations.SetEquals(choices);
            File.WriteAllText(Path.Combine(output, "dispatch-fairness.json"), JsonConvert.SerializeObject(new {
                passed = fair && previewsStable && conserved, choices, expected = destinations, fair, previewsStable, conserved,
                scope = "Paused actual town/hauler, two normal meal delivery requests and required manual water. Other routed stock temporarily forbidden/restored. Three successful public plan reservations each cancelled before pickup; physical quantities/leases checked. Repeated previews must not consume dispatch order. This tests dispatch opportunities, not completed delivery or time fairness."
            }, Formatting.Indented));
            Require(fair && previewsStable && conserved, "SERVICE_DISPATCH_STARVATION; inspect dispatch-fairness.json.");
        }
        bool checkUnownedRecovery = Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_OPERATIONAL_SERVICE_FLOW_UNOWNED_RECOVERY_CHECK") == "1";
        Require(!helperMealNeedsDelivery || !checkUnownedRecovery,
            "Unprepared meal input cannot run a prepared-service control.");
        if (checkUnownedRecovery)
        {
            Require(helperNeedsCare && !emergencyCareInput && helperCareNeed is CharacterCondition.HUNGER or CharacterCondition.SLEEP,
                "Unowned recovery check requires routine helper meal/rest input.");
            AbilityWork unownedWork = hauler.GetComponent<AbilityWork>();
            Require(!unownedWork.RoutineNeedBlockingCondition.HasValue,
                "Unowned recovery input must precede normal work admission.");
            var unownedCache = services.Resolve<IFacilityCandidateCache>();
            bool coldIndexPendingBefore = unownedCache.HasPendingIndexBuild;
            bool coldInsidePreparedMeal = helperCareNeed == CharacterCondition.HUNGER
                && helperDining.Any(f => f.ContainsGridPosition(hauler.GetNowXY())
                    && f.HasMealAvailableFor(hauler, out _, includeDeliveryPending: false));
            bool coldHaulAdmitted;
            var coldHaulProbe = ScriptableObject.CreateInstance<AIHaul>();
            try { coldHaulAdmitted = coldHaulProbe.CanStart(hauler); }
            finally { UnityEngine.Object.DestroyImmediate(coldHaulProbe); }
            bool coldIndexPendingAfter = unownedCache.HasPendingIndexBuild;
            bool coldPassed = !coldIndexPendingBefore || !coldInsidePreparedMeal || !coldHaulAdmitted;
            File.WriteAllText(Path.Combine(output, "cold-recovery-admission.json"), JsonConvert.SerializeObject(new {
                passed = coldPassed, need = helperCareNeed.ToString(), coldIndexPendingBefore, coldIndexPendingAfter,
                coldInsidePreparedMeal, coldHaulAdmitted, value = hauler.stats[helperCareNeed],
                recovery = unownedWork.RoutineNeedBlockingCondition?.ToString(),
                haul.IsHauling, haul.HasBoundDeliveryIntent,
                scope = "First public admission before index/path warmup. Real worker and authored food at its current cell. No index/cache reset, owner, action or destination injected. Published-index comparison follows separately."
            }, Formatting.Indented));
            Require(coldPassed, "COLD_INDEX_ROUTINE_RECOVERY_HAUL_MISMATCH; inspect cold-recovery-admission.json.");
            for (int step = 0; unownedCache.HasPendingIndexBuild; step++)
                Require(step < 128 && unownedCache.AdvanceIndex(0.15) > 0, "Unowned recovery index setup failed.");
            GridPathSearchResult unownedPath = hauler.Brain.GetPathSearch(hauler);
            for (int frame = 0; unownedPath == null && frame < 16; frame++)
            {
                yield return null;
                unownedPath = hauler.Brain.GetPathSearch(hauler);
            }
            Require(unownedPath != null, "Unowned recovery actual path is not published.");
            FacilityRole unownedRole = helperCareNeed == CharacterCondition.HUNGER ? FacilityRole.Meal : FacilityRole.Rest;
            var unownedHaul = ScriptableObject.CreateInstance<AIHaul>();
            try
            {
                float beforeNeed = hauler.stats[helperCareNeed];
                float beforeUtility = CharacterNeedAiThresholds.GetRoutineUtility(hauler, helperCareNeed);
                bool beforeRecovery = unownedWork.RequiresRoutineNeedRecovery(helperCareNeed);
                bool beforeOffDuty = unownedWork.IsOffDuty;
                bool beforeReady = FacilityCandidateScorer.HasImmediateCandidate(hauler, unownedPath, unownedRole);
                bool beforePhysicalJob = haul.CanStartHauling(out string beforePhysicalFailure);
                bool beforeHaulAdmitted = unownedHaul.CanStart(hauler);
                bool ordinaryWorkAdmitted = unownedWork.CanStartWorkAction();
                bool afterRecovery = unownedWork.RequiresRoutineNeedRecovery(helperCareNeed);
                bool afterReady = FacilityCandidateScorer.HasImmediateCandidate(hauler, unownedPath, unownedRole);
                bool afterHaulAdmitted = unownedHaul.CanStart(hauler);
                bool checkPassed = beforeUtility > 0f && !beforeRecovery && beforeReady && beforePhysicalJob
                    && !beforeOffDuty && !unownedWork.IsOffDuty && !haul.IsHauling && !haul.HasBoundDeliveryIntent
                    && !ordinaryWorkAdmitted && afterRecovery && afterReady
                    && beforeNeed == hauler.stats[helperCareNeed] && !beforeHaulAdmitted && !afterHaulAdmitted;
                File.WriteAllText(Path.Combine(output, "unowned-recovery.json"), JsonConvert.SerializeObject(new {
                    passed = checkPassed, need = helperCareNeed.ToString(), beforeNeed, beforeUtility,
                    beforeRecovery, beforeReady, beforePhysicalJob, beforePhysicalFailure, beforeOffDuty,
                    beforeHaulAdmitted, ordinaryWorkAdmitted, afterRecovery, afterReady, afterHaulAdmitted,
                    afterNeed = hauler.stats[helperCareNeed], afterOffDuty = unownedWork.IsOffDuty,
                    scope = "Paused real worker, authored prepared service and physical job. Observe public fresh-haul admission before normal work admission creates recovery owner, then compare the same need/food/path after that call. No action, target, effect, completion or owner is injected directly; whole-flow result remains separate."
                }, Formatting.Indented));
                Require(checkPassed, "UNOWNED_ROUTINE_RECOVERY_HAUL_MISMATCH; inspect unowned-recovery.json.");
                float secondaryBefore = hauler.stats[CharacterCondition.HYGIENE];
                try
                {
                    var partialResponse = hauler.Stats.GetNeedResponse(helperCareNeed);
                    float partialNeed = (partialResponse.routineStart + partialResponse.resumeTarget) * 0.5f;
                    hauler.ChangesStat(helperCareNeed, partialNeed - hauler.stats[helperCareNeed]);
                    hauler.ChangesStat(CharacterCondition.HYGIENE,
                        hauler.Stats.GetNeedResponse(CharacterCondition.HYGIENE).routineStart - 1f - secondaryBefore);
                    bool partialOwned = unownedWork.RequiresRoutineNeedRecovery(helperCareNeed);
                    bool partialReady = FacilityCandidateScorer.HasImmediateCandidate(hauler, unownedPath, unownedRole);
                    bool secondaryReady = FacilityCandidateScorer.HasImmediateCandidate(hauler, unownedPath, FacilityRole.Hygiene);
                    bool mixedAdmitted = unownedHaul.CanStart(hauler);
                    bool mixedPassed = partialOwned && partialReady && !secondaryReady && !mixedAdmitted;
                    File.WriteAllText(Path.Combine(output, "unowned-recovery-mixed.json"), JsonConvert.SerializeObject(new {
                        passed = mixedPassed, need = helperCareNeed.ToString(), partialNeed, partialOwned,
                        partialReady, secondaryReady, mixedAdmitted,
                        scope = "Same actual worker after normal work admission. Public need deltas create partial recovery above start plus a dry hygiene need; existing recovery must keep its priority. Both values are restored before yielding."
                    }, Formatting.Indented));
                    Require(mixedPassed, "PARTIAL_RECOVERY_PRIORITY_MISMATCH; inspect unowned-recovery-mixed.json.");
                }
                finally
                {
                    hauler.ChangesStat(helperCareNeed, beforeNeed - hauler.stats[helperCareNeed]);
                    hauler.ChangesStat(CharacterCondition.HYGIENE, secondaryBefore - hauler.stats[CharacterCondition.HYGIENE]);
                }
            }
            finally { UnityEngine.Object.DestroyImmediate(unownedHaul); }
        }
        bool checkRecoveryAdmission = Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_OPERATIONAL_SERVICE_FLOW_HELPER_ADMISSION_CHECK") == "1";
        Require(!helperMealNeedsDelivery || !checkRecoveryAdmission,
            "Unprepared meal input cannot run a prepared-service control.");
        Require(!checkCareWake || checkRecoveryAdmission, "Care wake requires normal work recovery admission setup.");
        if (checkRecoveryAdmission)
        {
            Require(helperNeedsCare && helperCareNeed is CharacterCondition.HUNGER or CharacterCondition.SLEEP,
                "Recovery admission check needs actual meal or rest care.");
            var helperWork = hauler.GetComponent<AbilityWork>();
            helperInitialWorkAdmitted = helperWork.CanStartWorkAction();
            Require(helperInitialWorkAdmitted == false && helperWork.RequiresRoutineNeedRecovery(helperCareNeed),
                "Recovery admission input must establish an unsatisfied owner through normal work admission.");
            var cache = services.Resolve<IFacilityCandidateCache>();
            for (int step = 0; cache.HasPendingIndexBuild; step++)
                Require(step < 128 && cache.AdvanceIndex(0.15) > 0, "Recovery admission facility index setup failed.");
            GridPathSearchResult path = hauler.Brain.GetPathSearch(hauler);
            for (int frame = 0; path == null && frame < 16; frame++)
            {
                yield return null;
                path = hauler.Brain.GetPathSearch(hauler);
            }
            Require(path != null, "Recovery admission actual actor path is not published.");
            FacilityRole role = helperCareNeed == CharacterCondition.HUNGER ? FacilityRole.Meal : FacilityRole.Rest;
            var action = ScriptableObject.CreateInstance<AIHaul>();
            var fixtures = city.Facilities.OfType<Facility>().Where(value => value.SupportsFacilityRole(role))
                .Select(value => (Facility: value, Damaged: value.IsDamaged)).ToArray();
            var admissionChecks = new List<object>();
            bool passed = true;
            try
            {
                CheckAdmission(expectedReady: true, expectedHaulAdmission: false);
                foreach (var entry in fixtures) entry.Facility.SetDamaged(true);
                CheckAdmission(expectedReady: false, expectedHaulAdmission: true);
            }
            finally
            {
                foreach (var entry in fixtures) entry.Facility.SetDamaged(entry.Damaged);
                UnityEngine.Object.DestroyImmediate(action);
                File.WriteAllText(Path.Combine(output, "recovery-admission.json"), JsonConvert.SerializeObject(new {
                    passed, need = helperCareNeed.ToString(), checks = admissionChecks,
                    scope = "Paused actual workers, authored facilities and real stock/path. Normal public work admission establishes recovery. Only public fresh-haul admission queried. Temporary actual facility damage checks unavailable care and is restored. No running action or destination injected."
                }, Formatting.Indented));
            }
            Require(passed, "RECOVERY_HAUL_ADMISSION_MISMATCH; inspect recovery-admission.json.");

            void CheckAdmission(bool expectedReady, bool expectedHaulAdmission)
            {
                bool ready = FacilityCandidateScorer.HasImmediateCandidate(hauler, path, role);
                bool physicalJob = haul.CanStartHauling(out string failure);
                bool admitted = action.CanStart(hauler);
                bool recoveryRequired = helperWork.RequiresRoutineNeedRecovery(helperCareNeed);
                bool checkPassed = ready == expectedReady && physicalJob && recoveryRequired
                    && !haul.IsHauling && !haul.HasBoundDeliveryIntent && admitted == expectedHaulAdmission;
                passed &= checkPassed;
                admissionChecks.Add(new { passed = checkPassed, expectedReady, ready, physicalJob, failure,
                    recoveryRequired, value = hauler.stats[helperCareNeed],
                    resumeTarget = hauler.Stats.GetNeedResponse(helperCareNeed).resumeTarget,
                    admitted, expectedHaulAdmission, haul.IsHauling, haul.HasBoundDeliveryIntent });
            }
        }
        int uses = 0, helperUses = 0, helperMealUses = 0, helperRestUses = 0;
        var helperMealHungerValues = new List<float>();
        var helperRestSleepValues = new List<float>();
        bool helperRecovered = !helperNeedsCare && !unownedRoutineWater;
        float workAtCare = 0f;
        int remainingAtCare = 0;
        bool workAfterCare = false, requestObserved = false, wetReadyObserved = false;
        var timeline = new List<object>();
        var previous = CharacterBuildingVisitorAdapter.FacilityUseCompletedObservedForDiagnostics;
        CharacterBuildingVisitorAdapter.FacilityUseCompletedObservedForDiagnostics = (actor, facility) => {
            previous?.Invoke(actor, facility);
            if (actor == hauler && facility.SupportsFacilityRole(FacilityRole.Meal))
            {
                helperMealUses++;
                helperMealHungerValues.Add(hauler.stats[CharacterCondition.HUNGER]);
            }
            if (actor == hauler && facility.SupportsFacilityRole(FacilityRole.Rest))
            {
                helperRestUses++;
                helperRestSleepValues.Add(hauler.stats[CharacterCondition.SLEEP]);
            }
            if (!washstands.Contains(facility)) return;
            if (actor == hauler) { helperUses++; return; }
            if (actor != consumer) return;
            uses++;
            workAtCare = WorkDone();
            remainingAtCare = Remaining();
        };
        var clock = services.Resolve<IGameClock>();
        double start = clock.Time, realStart = Time.realtimeSinceStartupAsDouble, nextSample = start;
        bool checkCarriedWake = Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_OPERATIONAL_SERVICE_FLOW_CARRIED_WAKE_CHECK") == "1";
        bool checkGenericWake = Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_OPERATIONAL_SERVICE_FLOW_GENERIC_WAKE_CHECK") == "1";
        bool checkHaulWake = checkCarriedWake || checkGenericWake
            || Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_OPERATIONAL_SERVICE_FLOW_HAUL_WAKE_CHECK") == "1";
        Require(!checkCareWake || !checkHaulWake && !checkMealContinuation,
            "Care wake must be isolated from other controlled wake/continuation inputs.");
        bool careWakeObserved = false, careWakePassed = false;
        var mealContinuationChecks = new List<object>();
        bool mealLossChecked = false, admittedMealChecked = false, mealResourceReplanObserved = false, mealContinuationPassed = true;
        var helperRecovery = hauler.GetComponent<AbilityWork>();
        if (checkMealContinuation)
        {
            Require(checkRecoveryAdmission, "Meal continuation needs the published actual path/facility admission setup.");
            Require(!helperRecovery.CanStartWorkAction() && helperRecovery.RequiresRoutineNeedRecovery(CharacterCondition.HUNGER),
                "Meal continuation must establish recovery through normal work admission.");
        }
        int expectedHaulWakeChecks = checkGenericWake ? 1 : 2;
        var haulWakeResults = new List<object>();
        var helperPrimitiveCare = new List<object>();
        var consumerPrimitiveCare = new List<object>();
        using var primitiveEvents = services.Resolve<IGameEventBus>().Subscribe<PrimitiveSurvivalChangedEvent>(value => {
            if (value.Actor == consumer)
                consumerPrimitiveCare.Add(new { gameSeconds = clock.Time - start, transition = value.Transition.ToString(),
                    value.Kind, value.ReasonCode, value.Detail, hunger = consumer.stats[CharacterCondition.HUNGER],
                    hygiene = consumer.stats[CharacterCondition.HYGIENE] });
            if (value.Actor == hauler)
                helperPrimitiveCare.Add(new { gameSeconds = clock.Time - start, transition = value.Transition.ToString(),
                    value.Kind, value.ReasonCode, value.Detail, hunger = hauler.stats[CharacterCondition.HUNGER],
                    hygiene = hauler.stats[CharacterCondition.HYGIENE] });
        });
        var careWakeProbe = checkCareWake ? ScriptableObject.CreateInstance<AIHaul>() : null;
        try
        {
            services.Resolve<IGameCalendar>().Start();
            speed.SetSpeed(scale);
            foreach (CharacterActor actor in actors)
            {
                if ((checkGenericWake || checkCareWake) && actor == consumer) continue;
                actor.SetAiPaused(false);
                actor.Brain.RequestImmediateReplan(clearFailures: true);
            }
            speed.SetPaused(false);
            while (clock.Time - start < 180 && Time.realtimeSinceStartupAsDouble - realStart < 210)
            {
                if (checkCareWake && !careWakeObserved)
                {
                    AIAction careAction = hauler.Brain.bestAction;
                    Facility careFacility = careAction?.destination as Facility;
                    bool admittedCare = careFacility?.IsActiveUser(hauler.BuildingCharacterId) == true;
                    bool pendingCare = !hauler.Brain.HasRunningAction && hauler.Brain.IsActionScoringPending;
                    bool careTrigger = careWakeMode == "PENDING" ? pendingCare
                        : careAction?.actionset is AIRest && careAction.HasStarted && careFacility != null
                            && (careWakeMode == "ADMITTED"
                                ? admittedCare && hauler.Brain.CurrentRuntimePhase == CharacterAiRuntimePhase.FacilityService
                                : !admittedCare && hauler.Brain.CurrentRuntimePhase == CharacterAiRuntimePhase.Moving);
                    if (careTrigger && !careWakeProbe.CanStart(hauler))
                    {
                        var careFixtures = city.Facilities.OfType<Facility>()
                            .Where(value => value.SupportsFacilityRole(FacilityRole.Rest))
                            .Select(value => (Facility: value, Damaged: value.IsDamaged)).ToArray();
                        try
                        {
                            if (careWakeUnavailable)
                                foreach (var entry in careFixtures) entry.Facility.SetDamaged(true);
                            bool careReady = FacilityCandidateScorer.HasImmediateCandidate(hauler,
                                hauler.Brain.GetPathSearch(hauler), FacilityRole.Rest);
                            bool careFreshHaulAdmitted = careWakeProbe.CanStart(hauler);
                            bool carePhysicalJob = haul.CanStartHauling(out string carePhysicalFailure);
                            Require(careReady == !careWakeUnavailable && carePhysicalJob
                                && careFreshHaulAdmitted == careWakeUnavailable
                                && (pendingCare ? hauler.Brain.IsActionScoringPending
                                    : ReferenceEquals(careAction, hauler.Brain.bestAction) && hauler.Brain.HasRunningAction)
                                && !haul.IsHauling && !haul.HasBoundDeliveryIntent
                                && hauler.GetComponent<AbilityWork>().RequiresRoutineNeedRecovery(CharacterCondition.SLEEP),
                                "Care wake requires actual owned recovery, prepared/unavailable care and physical fresh work.");
                            string careWaterDestination = "plumbing:manual-water:" + IndustrialInfrastructureIdentity.GetNodeId(nearestWash);
                            Require(!items.GetAllStacks().Any(v => v.DestinationId == careWaterDestination),
                                "Care wake needs a fresh actual water demand.");
                            float careNeedBefore = hauler.stats[CharacterCondition.SLEEP];
                            long careResetBefore = hauler.Brain.CandidatePendingResetCountForDiagnostics;
                            string carePendingBefore = hauler.Brain.CandidatePendingDetailForDiagnostics;
                            bool careSupplyRequested = nearestWash.TryRequestWaterDependentUseSupply(consumer.BuildingCharacterId,
                                out var careWakeFailure);
                            bool carePreserved = pendingCare
                                ? hauler.Brain.CandidatePendingResetCountForDiagnostics == careResetBefore
                                    && hauler.Brain.IsActionScoringPending
                                    && hauler.Brain.CandidatePendingDetailForDiagnostics == carePendingBefore
                                : ReferenceEquals(careAction, hauler.Brain.bestAction)
                                    && careFacility.IsActiveUser(hauler.BuildingCharacterId) == admittedCare;
                            bool careExpectedPreserved = admittedCare || !careFreshHaulAdmitted;
                            careWakeObserved = true;
                            careWakePassed = careSupplyRequested && carePreserved == careExpectedPreserved;
                            File.WriteAllText(Path.Combine(output, "care-wake.json"), JsonConvert.SerializeObject(new {
                                passed = careWakePassed, careWakeMode, careWakeUnavailable, admittedCare, pendingCare,
                                careReady, careFreshHaulAdmitted, carePhysicalJob, carePhysicalFailure,
                                carePreserved, careExpectedPreserved, careSupplyRequested, failure = careWakeFailure.Code.ToString(),
                                careResetBefore, careResetAfter = hauler.Brain.CandidatePendingResetCountForDiagnostics,
                                carePendingBefore, carePendingAfter = hauler.Brain.CandidatePendingDetailForDiagnostics,
                                careNeedBefore, careNeedAfter = hauler.stats[CharacterCondition.SLEEP], helperRestUses,
                                activeAfter = careFacility?.IsActiveUser(hauler.BuildingCharacterId) == true,
                                wakeDetail = ((DungeonWorkforceReplanService)services.Resolve<IWorkforceReplanService>()).LastHaulReplanDetail,
                                gameSeconds = clock.Time - start,
                                scope = "Real Brain pending selection/AIRest and authored beds. Public fresh-haul admission and physical work queried before fresh normal water request. Optional actual damage is restored before yielding. No action/target/recovery/completion injected; original180g whole-flow bound retained."
                            }, Formatting.Indented));
                            Require(careWakePassed, "CARE_SUPPLY_WAKE_POLICY_MISMATCH; inspect care-wake.json.");
                            consumer.SetAiPaused(false);
                            consumer.Brain.RequestImmediateReplan(clearFailures: true);
                        }
                        finally
                        {
                            if (careWakeUnavailable)
                                foreach (var entry in careFixtures) entry.Facility.SetDamaged(entry.Damaged);
                        }
                    }
                }
                if (checkMealContinuation && hauler.Brain.bestAction is AIAction eating
                    && eating.actionset is AIEat && eating.HasStarted && eating.destination is Facility dining)
                {
                    if (!mealLossChecked && eating.RunningSeconds >= eating.actionset.MinimumDuration
                        && !dining.IsActiveUser(hauler.BuildingCharacterId)
                        && dining.HasMealAvailableFor(hauler, out _, includeDeliveryPending: false))
                    {
                        float hungerBefore = hauler.stats[CharacterCondition.HUNGER];
                        string destination = CharacterConsumablesRuntime.GetMealDestinationId(dining.RequirePersistentInstanceId(),
                            new ConsumableItemDefinitionId("food:preserved-ration"));
                        var food = items.GetAllStacks().Where(s => s.DestinationId == destination
                            && s.State == WorldItemStackState.FacilityBuffer && !s.Forbidden).ToArray();
                        Require(food.Length > 0, "Continuation input needs actual arrived meal stock.");
                        ObserveMealContinuation("prepared", eating, dining, true, true, true);
                        try
                        {
                            foreach (var stock in food) Require(items.SetForbidden(stock.StackId, true), "Cannot forbid selected meal stock.");
                            ObserveMealContinuation("unready-owned", eating, dining, false, true, false);
                            float target = hauler.Stats.GetNeedResponse(CharacterCondition.HUNGER).resumeTarget;
                            hauler.ChangesStat(CharacterCondition.HUNGER, target - hauler.stats[CharacterCondition.HUNGER]);
                            ObserveMealContinuation("satisfied-recovery", eating, dining, true, false, false);
                        }
                        finally
                        {
                            hauler.ChangesStat(CharacterCondition.HUNGER, hungerBefore - hauler.stats[CharacterCondition.HUNGER]);
                            foreach (var stock in food) Require(items.SetForbidden(stock.StackId, stock.Forbidden), "Cannot restore selected meal stock policy.");
                        }
                        ObserveMealContinuation("prepared-again", eating, dining, true, true, true);
                        mealLossChecked = true;
                        Require(mealContinuationPassed, "MEAL_RECOVERY_CONTINUATION_MISMATCH; inspect meal-continuation.json.");
                        Require(ReferenceEquals(hauler.Brain.bestAction, eating), "Synchronous continuation inputs replaced the running action.");
                        try
                        {
                            foreach (var stock in food) Require(items.SetForbidden(stock.StackId, true), "Cannot hold selected food unavailable.");
                            double lossStartedAt = clock.Time;
                            while (ReferenceEquals(hauler.Brain.bestAction, eating)
                                && clock.Time - start < 180 && Time.realtimeSinceStartupAsDouble - realStart < 210)
                            {
                                if (clock.Time >= nextSample) { Capture(); nextSample = clock.Time + 2; }
                                yield return null;
                            }
                            AIAction replacement = hauler.Brain.bestAction;
                            mealResourceReplanObserved = !ReferenceEquals(replacement, eating);
                            mealContinuationPassed &= mealResourceReplanObserved;
                            mealContinuationChecks.Add(new { input = "actual-brain-replan", passed = mealResourceReplanObserved,
                                gameSeconds = clock.Time - start, oldDestination = dining.RequirePersistentInstanceId().Value,
                                newDestination = replacement?.destination?.RequirePersistentInstanceId().Value,
                                action = replacement?.actionset?.GetType().Name,
                                releasedAfterGameSeconds = clock.Time - lossStartedAt,
                                phase = hauler.Brain.CurrentRuntimePhase.ToString(),
                                pending = hauler.Brain.CandidatePendingDetailForDiagnostics,
                                helperMealUses, hunger = hauler.stats[CharacterCondition.HUNGER] });
                            WriteMealContinuation();
                            Require(mealResourceReplanObserved, "Actual Brain did not release the unavailable meal action.");
                        }
                        finally
                        {
                            foreach (var stock in food) Require(items.SetForbidden(stock.StackId, stock.Forbidden), "Cannot restore held food policy.");
                        }
                    }
                    if (mealLossChecked && !admittedMealChecked && dining.IsActiveUser(hauler.BuildingCharacterId)
                        && !dining.HasMealAvailableFor(hauler, out _, includeDeliveryPending: false))
                    {
                        ObserveMealContinuation("actual-admitted-unready", eating, dining, true,
                            helperRecovery.RequiresRoutineNeedRecovery(CharacterCondition.HUNGER), false);
                        admittedMealChecked = true;
                        Require(mealContinuationPassed, "Admitted physical meal lost continuation.");
                    }
                }
                if (checkHaulWake && haulWakeResults.Count == 0 && haul.IsHauling
                    && hauler.Brain.bestAction?.actionset is AIHaul
                    && (checkGenericWake ? !haul.IsExecutingFacilityDelivery : haul.IsExecutingFacilityDelivery)
                    && (!checkCarriedWake || hauler.CarryInventory.Items.Any(i => i.quantity > 0
                        && haul.ActiveReservationsForDiagnostics.Any(r => r.OwnerOperationId == i.ownerOperationId))))
                {
                    var workforce = services.Resolve<IWorkforceReplanService>();
                    var movement = hauler.GetComponent<AbilityMove>();
                    foreach (bool fanout in (checkGenericWake ? new[] { true } : new[] { true, false }))
                    {
                        AIAction beforeAction = hauler.Brain.bestAction;
                        int beforeMovement = movement.MovementOperationVersionForDiagnostics;
                        long beforeStarts = haul.RuntimeHaulStartCount;
                        bool facilityDelivery = haul.IsExecutingFacilityDelivery;
                        bool nonPriorityWarehouse = haul.IsExecutingNonPriorityWarehouseDelivery;
                        if (checkCarriedWake && checkGenericWake)
                            Require(nonPriorityWarehouse, "Carried supply control requires a non-priority warehouse plan.");
                        var owners = new HashSet<string>(haul.ActiveReservationsForDiagnostics.Select(r => r.OwnerOperationId), StringComparer.Ordinal);
                        var cargo = hauler.CarryInventory.Items.Where(i => i.quantity > 0 && owners.Contains(i.ownerOperationId)).ToArray();
                        string[] itemIds = cargo.Select(i => i.itemId).Distinct(StringComparer.Ordinal).ToArray();
                        Vector2Int beforeCell = hauler.GetNowXY();
                        int PhysicalQuantity(string itemId) => items.GetAllStacks().Where(v => v.ItemId == itemId
                                && v.State is not (WorldItemStackState.Carried or WorldItemStackState.InTransit)).Sum(v => v.Quantity)
                            + world.Characters.Where(a => a != null && a.CarryInventory != null)
                                .SelectMany(a => a.CarryInventory.Items).Where(i => i.itemId == itemId).Sum(i => i.quantity);
                        int LooseAtCell(string itemId) => items.GetStacksAt(beforeCell)
                            .Where(v => v.ItemId == itemId && v.State == WorldItemStackState.Loose).Sum(v => v.Quantity);
                        var quantityBefore = itemIds.ToDictionary(id => id, PhysicalQuantity);
                        var looseBefore = itemIds.ToDictionary(id => id, LooseAtCell);
                        bool carriedSupply = checkCarriedWake && checkGenericWake;
                        bool supplyRequested = true;
                        string supplyFailureDetail = null;
                        if (carriedSupply)
                        {
                            string destination = "plumbing:manual-water:" + IndustrialInfrastructureIdentity.GetNodeId(nearestWash);
                            Require(!items.GetAllStacks().Any(v => v.DestinationId == destination),
                                "Carried generic supply check needs a fresh real water request.");
                            supplyRequested = nearestWash.TryRequestWaterDependentUseSupply(consumer.BuildingCharacterId, out var supplyFailure);
                            supplyFailureDetail = supplyFailure.ToString();
                        }
                        else
                            workforce.RequestOneHaulerToReplan(clearFailures: true, forceInterrupt: true,
                                protectedCharacterId: consumer.BuildingCharacterId, forcePriorityWakeFanout: fanout);
                        bool preserved = haul.IsHauling && ReferenceEquals(beforeAction, hauler.Brain.bestAction)
                            && movement.MovementOperationVersionForDiagnostics == beforeMovement;
                        bool quantitiesConserved = quantityBefore.All(v => PhysicalQuantity(v.Key) == v.Value);
                        bool yieldedForSupply = !carriedSupply || supplyRequested && cargo.Length > 0
                            && !haul.HasBoundDeliveryIntent
                            && !hauler.CarryInventory.Items.Any(i => owners.Contains(i.ownerOperationId))
                            && itemIds.All(id => LooseAtCell(id) - looseBefore[id] >= cargo.Where(i => i.itemId == id).Sum(i => i.quantity));
                        haulWakeResults.Add(new { fanout, preserved, expectedPreserved = !checkGenericWake,
                            checkCarriedWake, carriedSupply, supplyRequested, supplyFailureDetail, yieldedForSupply, quantitiesConserved,
                            cargoBefore = cargo.Select(i => new { i.itemId, i.quantity, i.ownerOperationId }).ToArray(),
                            boundAfter = haul.HasBoundDeliveryIntent, beforeCell,
                            wakeDetail = (workforce as DungeonWorkforceReplanService)?.LastHaulReplanDetail,
                            facilityDelivery, nonPriorityWarehouse, gameSeconds = clock.Time - start,
                            beforeMovement, afterMovement = movement.MovementOperationVersionForDiagnostics,
                            beforeStarts, afterStarts = haul.RuntimeHaulStartCount, haul.CurrentExecutionStage });
                        File.WriteAllText(Path.Combine(output, "haul-wake.json"), JsonConvert.SerializeObject(new {
                            checks = haulWakeResults,
                            scope = "Actual facility/generic haul and normal supply wake. Optional carried generic control creates one real manual-water request after physical pickup; the superseded warehouse cargo must be conserved at the actor cell and released so the next actual supply can run. Generic consumer starts after this check; normal AI delivery/wash/work remains required."
                        }, Formatting.Indented));
                        Require(preserved == !checkGenericWake && quantitiesConserved && yieldedForSupply,
                            $"HAUL_WAKE_POLICY_MISMATCH generic={checkGenericWake}; carried={checkCarriedWake}; preserved={preserved}; yielded={yieldedForSupply}; conserved={quantitiesConserved}");
                    }
                    if (checkGenericWake)
                    {
                        consumer.SetAiPaused(false);
                        consumer.Brain.RequestImmediateReplan(clearFailures: true);
                    }
                }
                if (helperNeedsCare || unownedRoutineWater)
                    helperRecovered |= CharacterNeedAiThresholds.IsSatisfied(hauler, helperCareNeed);
                if (uses > 0 && (WorkDone() > workAtCare + 0.001f || Remaining() < remainingAtCare))
                    workAfterCare = true;
                if (workAfterCare && helperRecovered && (!unownedRoutineWater || helperUses > 0) && VisitsFinished()
                    && (!checkCareWake || careWakeObserved && careWakePassed)
                    && (!checkHaulWake || haulWakeResults.Count == expectedHaulWakeChecks)
                    && (!checkMealContinuation || mealLossChecked && admittedMealChecked && mealResourceReplanObserved)) break;
                if (clock.Time >= nextSample)
                {
                    Capture(); nextSample = clock.Time + 2;
                }
                yield return null;
            }
            Capture();
            bool helperMealUsed = !helperNeedsCare || helperCareNeed != CharacterCondition.HUNGER || helperMealUses > 0;
            bool helperRestUsed = !helperNeedsCare || helperCareNeed != CharacterCondition.SLEEP || helperRestUses > 0;
            bool visitsFinished = VisitsFinished();
            bool helperWetUsed = !unownedRoutineWater || helperUses > 0;
            bool passed = requestObserved && uses > 0 && workAfterCare && helperRecovered && helperMealUsed && helperRestUsed && helperWetUsed
                && visitsFinished && (!checkCareWake || careWakeObserved && careWakePassed) && (!checkHaulWake || haulWakeResults.Count == expectedHaulWakeChecks)
                && (!checkMealContinuation || mealLossChecked && admittedMealChecked && mealResourceReplanObserved && mealContinuationPassed);
            File.WriteAllText(Path.Combine(output, "service-flow.json"), JsonConvert.SerializeObject(new {
                passed, scale, placement = city.Describe(), selectedWorkers = actors.Select(actor => actor.Identity.PersistentId).ToArray(),
                backgroundActorsPaused = originalPause.Length - 2, authoredDefinitionsUnmodified = true,
                waterPosition, workshop = workshop.centerPos, routineStart, requestObserved, wetReadyObserved,
                uses, helperNeedsCare, unownedRoutineWater, helperWetUsed, helperCareNeed = helperCareNeed.ToString(), helperNeedLevel,
                helperInitialNeedValue, helperInitialWorkAdmitted, helperUses, helperRecovered,
                helperMealUses, helperMealHungerValues, helperRestUses, helperRestSleepValues, preparedMeals, helperMealNeedsDelivery, checkMealAdmission,
                helperPrimitiveCare, consumerPrimitiveCare, visitsFinished, checkUnownedRecovery, checkRecoveryAdmission, checkCareWake, careWakeMode, careWakeUnavailable, careWakeObserved, careWakePassed,
                checkHaulWake, checkGenericWake, checkCarriedWake, haulWakeChecks = haulWakeResults.Count,
                checkMealContinuation, mealLossChecked, admittedMealChecked, mealResourceReplanObserved, mealContinuationPassed, checkDispatchFairness, checkWetAdmission,
                workAfterCare, gameSeconds = clock.Time - start,
                realSeconds = Time.realtimeSinceStartupAsDouble - realStart, timeline,
                scope = "Actual authored city/room rules and two real Brain workers. Water starts remote and dry fixtures must request and receive physical delivery. No direct destination/action execution, water buffer, use effect, work completion or mood injected. Optional controlled workforce wake inputs are reported separately. One-day bound; not300-resident operation or FPS proof."
            }, Formatting.Indented));
            Debug.Log($"OPERATIONAL_SERVICE_FLOW passed={passed}; request={requestObserved}; wet={wetReadyObserved}; uses={uses}; workAfterCare={workAfterCare}");
            Require(passed, "Service-flow stopped before request -> physical wet use -> actual work progress; inspect service-flow.json.");
        }
        finally
        {
            speed.SetPaused(true);
            if (careWakeProbe != null) UnityEngine.Object.DestroyImmediate(careWakeProbe);
            CharacterBuildingVisitorAdapter.FacilityUseCompletedObservedForDiagnostics = previous;
            foreach (var entry in originalPause) if (entry.Actor != null) entry.Actor.SetAiPaused(entry.Paused);
        }

        void ObserveMealContinuation(string input, AIAction running, Facility dining,
            bool expectedContinue, bool expectedRecovery, bool expectedReady)
        {
            bool ready = dining.HasMealAvailableFor(hauler, out var failure, includeDeliveryPending: false);
            bool recovery = helperRecovery.RequiresRoutineNeedRecovery(CharacterCondition.HUNGER);
            bool continues = running.actionset.CanContinue(hauler, running, out string reason);
            bool stopsForReplan = AIBrainActionContinuationPolicy.ShouldStopForReplan(hauler, running, 0f, out string replanReason);
            bool passed = continues == expectedContinue && stopsForReplan == !expectedContinue
                && recovery == expectedRecovery && ready == expectedReady;
            mealContinuationPassed &= passed;
            mealContinuationChecks.Add(new { input, passed, ready, expectedReady, recovery, expectedRecovery,
                continues, expectedContinue, stopsForReplan, reason, replanReason, foodFailure = failure.Code.ToString(),
                gameSeconds = clock.Time - start, hunger = hauler.stats[CharacterCondition.HUNGER],
                admitted = dining.IsActiveUser(hauler.BuildingCharacterId), phase = hauler.Brain.CurrentRuntimePhase.ToString() });
            WriteMealContinuation();
        }
        void WriteMealContinuation() =>
            File.WriteAllText(Path.Combine(output, "meal-continuation.json"), JsonConvert.SerializeObject(new {
                passed = mealContinuationPassed, checks = mealContinuationChecks,
                scope = "Actual running Brain AIEat and authored meals. Normal item forbidden commands test food loss and are restored. Public hunger target input tests satisfied recovery and is restored before yielding. A second food-loss input stays active until the actual Brain releases the previous action; subsequent real meal recovery and work return are checked by the unchanged flow, within the existing flow bound. Admitted control observes actual reservation/consumption. No destination, action execution, completion or effect injected."
            }, Formatting.Indented));
        bool VisitsFinished() => actors.All(actor => actor.GetComponent<AbilityShopping>()
            ?.HasActiveShoppingRoutineForDiagnostics != true);
        float WorkDone() => bills.GetBills(workshop).Sum(value => value.CompletedWork);
        int Remaining() => bills.GetBills(workshop).Sum(value => value.RemainingCycles);
        void Spawn(string id, int quantity, Vector2Int position, WorldItemStackState state, string destination)
        {
            Require(items.SpawnItemAt(id, quantity, position, state, destination, out int admitted)
                && admitted == quantity, "Service-flow starting stock admission failed: " + id);
        }
        void Capture()
        {
            var stock = items.GetAllStacks();
            string workshopDestination = bills.GetBills(workshop).Single().MaterialDestinationId;
            var routed = stock.Where(value => value.ItemId == "resource:clean-water"
                && value.DestinationId?.StartsWith("plumbing:manual-water:", StringComparison.Ordinal) == true).ToArray();
            requestObserved |= routed.Length > 0;
            wetReadyObserved |= washstands.Any(value => wetUse.CanBeginWetUse(value, out _));
            timeline.Add(new { gameSeconds = clock.Time - start, uses, helperUses, helperMealUses, helperRestUses, helperRecovered,
                work = WorkDone(), remaining = Remaining(),
                helperMeals = helperDining.Select(facility => {
                    bool available = facility.HasMealAvailableFor(hauler, out var failure, includeDeliveryPending: false);
                    return new { facility = facility.PersistentInstanceId.Value, available, failure = failure.Code.ToString() };
                }).ToArray(),
                workshopInputs = stock.Where(value => value.DestinationId == workshopDestination)
                    .Select(value => new { value.ItemId, value.Quantity, value.AvailableQuantity,
                        value.ReservedQuantity, state = value.State.ToString(), value.Position }).ToArray(),
                routed = routed.Select(value => new { value.StackId, value.DestinationId, value.Quantity,
                    value.AvailableQuantity, value.ReservedQuantity, state = value.State.ToString(), value.Position }).ToArray(),
                mealStock = helperMealNeedsDelivery ? stock.Where(value => value.ItemId == "food:preserved-ration")
                    .Select(value => new { value.StackId, value.DestinationId, value.Quantity, value.AvailableQuantity,
                        value.ReservedQuantity, state = value.State.ToString(), value.Position }).ToArray() : null,
                helperCargo = helperMealNeedsDelivery ? haul.ActiveReservationsForDiagnostics
                    .Select(value => new { value.StackId, value.ItemId, value.Quantity, value.Position,
                        value.DestinationId, value.OwnerOperationId, value.LeaseId }).ToArray() : null,
                people = actors.Select(actor => new {
                    actor.Identity.PersistentId, position = actor.GetNowXY(), hygiene = actor.stats[CharacterCondition.HYGIENE],
                    hunger = actor.stats[CharacterCondition.HUNGER], sleep = actor.stats[CharacterCondition.SLEEP],
                    hungerRoutineUtility = CharacterNeedAiThresholds.GetRoutineUtility(actor, CharacterCondition.HUNGER),
                    hungerResumeTarget = actor.Stats.GetNeedResponse(CharacterCondition.HUNGER).resumeTarget,
                    hygieneRoutineUtility = CharacterNeedAiThresholds.GetRoutineUtility(actor, CharacterCondition.HYGIENE),
                    hygieneResumeTarget = actor.Stats.GetNeedResponse(CharacterCondition.HYGIENE).resumeTarget,
                    recoveryNeeds = needs.Where(need => actor.GetComponent<AbilityWork>().RequiresRoutineNeedRecovery(need))
                        .Select(need => need.ToString()).ToArray(),
                    action = actor.Brain?.bestAction?.actionset?.GetType().Name,
                    phase = actor.Brain?.CurrentRuntimePhase.ToString(), pending = actor.Brain?.CandidatePendingDetailForDiagnostics,
                    brain = actor.Brain?.GetDebugSummary(),
                    duty = actor.GetComponent<AbilityWork>().CurrentDutyState.ToString(),
                    gates = actor.GetComponent<AbilityWork>().CaptureWorkStartDiagnostics(),
                    rejected = actor.GetComponent<AbilityWork>().LastRejectedWorkCandidate.FailureReason
                }).ToArray(), haul.IsHauling, haul.HasBoundDeliveryIntent,
                haul.CurrentExecutionStage, haul.LastFailureReason, haul.LastTerminalDiagnostics,
                consumerPreWorkExit = consumerWork.LastPreWuExitDetailForDiagnostics });
        }
    }

    private static IEnumerator VerifyEmergencyTriage(IObjectResolver services, string output, Grid grid,
        CharacterActor actor, Vector2Int position, IWorldItemStackRuntime items)
    {
        var speed = services.Resolve<IGameSpeedController>();
        var deprivation = services.Resolve<ICharacterDeprivationRuntime>();
        var oldForbidden = items.GetAllStacks().Select(s => (s.StackId, s.Forbidden)).ToArray();
        var rows = new List<object>();
        var starts = new List<string>();
        bool passed = false;
        string stage = "setup";
        using var observed = services.Resolve<IGameEventBus>().Subscribe<PrimitiveSurvivalChangedEvent>(value => {
            if (value.Actor == actor && value.Transition == PrimitiveSurvivalTransition.Started)
                starts.Add(value.Kind);
        });
        void Need(CharacterCondition condition, float value) => actor.ChangesStat(condition, value - actor.stats[condition]);
        void RetireCare()
        {
            Require(actor.Brain.TryBeginExternallyDrivenAction("qa:triage-reset", CharacterActionIntentKind.ProtectedAction,
                "QA triage reset", "QA", "QA", out var lease), "Cannot retire the preceding QA care lease.");
            actor.Brain.EndExternallyDrivenAction(lease, clearFailures: true);
        }
        int Water() => items.GetStacksAt(position, true).Where(s => s.ItemId == "resource:clean-water").Sum(s => s.Quantity);
        int Food() => items.GetStacksAt(position, true).Where(s => s.ItemId == "food:preserved-ration").Sum(s => s.Quantity);
        void SaveReport() => File.WriteAllText(Path.Combine(output, "emergency-triage.json"),
            JsonConvert.SerializeObject(new { passed, stage, rows, starts,
                scope = "Live public CharacterDeprivationRuntime triage, actual NPC/Brain intent and primitive coroutines, real local water/food reservation, consumption and need recovery. Initial stock forbidden flags and needs/source placement controlled; other actors paused. No natural300, save/restore, rendered FPS or inference claim." }, Formatting.Indented));
        try
        {
            foreach (var entry in oldForbidden) Require(items.SetForbidden(entry.StackId, true), "Cannot isolate initial QA stock.");
            position = Enumerable.Range(0, grid.width).Select(x => new Vector2Int(x, position.y))
                .First(cell => grid.IsWalkable(cell) && !items.GetStacksAt(cell, true).Any());
            actor.transform.position = grid.GetWorldPos(position);
            Require(items.SpawnItemAt("resource:clean-water", 2, position, WorldItemStackState.Loose, "", out int water)
                && water == 2, "Cannot prepare two real local wash units.");
            actor.SetAiPaused(false);
            Need(CharacterCondition.HYGIENE, 0f);
            var cache = actor.Brain.RequireFacilityCandidateCache();
            for (int step = 0; cache.HasPendingIndexBuild; step++)
                Require(step < 128 && cache.AdvanceIndex(0.15) > 0, "Emergency triage QA index setup failed.");
            bool washEligible = false;
            for (int frame = 0; frame < 128; frame++)
            {
                actor.Brain.GetPathSearch(actor);
                washEligible = AIPrimitiveSurvivalAction.CanUsePrimitiveFallback(actor, FacilityRole.Hygiene, CharacterCondition.HYGIENE);
                if (washEligible && deprivation.NeedsPrimitiveWash(actor, out _)) break;
                yield return null;
            }
            bool washWaterAvailable = deprivation.NeedsPrimitiveWash(actor, out string washReason);
            rows.Add(new { stage, washEligible, washWaterAvailable, washReason, cache.HasPendingIndexBuild,
                pathPublished = actor.Brain.GetPathSearch(actor) != null, position = actor.GetNowXY(), water = Water() });
            Require(washEligible && washWaterAvailable, "QA setup did not expose actual available primitive wash.");
            bool targetCasesPassed = true;
            foreach (float hunger in new[] { 30f, 35f })
            {
                stage = "unavailable-food-" + hunger;
                Need(CharacterCondition.HUNGER, hunger);
                bool hungerDue = CharacterNeedAiThresholds.IsEmergencyOrImminentPhysicalHarm(actor, CharacterCondition.HUNGER);
                bool mealAvailable = deprivation.NeedsPrimitiveMeal(actor, out string mealReason);
                Require(hungerDue && !mealAvailable && Water() == 2, "QA setup requires imminent hunger, unavailable food and untouched wash water.");
                int before = starts.Count;
                bool accepted = deprivation.TryRunMostUrgentEmergencySelfCare(actor, out string status);
                bool washSelected = accepted && starts.Count == before + 1 && starts.Last() == "BucketWash";
                targetCasesPassed &= washSelected;
                rows.Add(new { stage, hunger, hungerDue, mealAvailable, mealReason, accepted, washSelected, status,
                    externalKind = actor.Brain.ExternalIntentKind.ToString(), owner = actor.Brain.ExternalIntentOwnerId });
                RetireCare();
            }
            stage = "healthy-hunger-wash-control";
            Need(CharacterCondition.HUNGER, 100f);
            Require(deprivation.TryRunMostUrgentEmergencySelfCare(actor, out string washStatus), "Healthy-hunger positive wash control did not start.");
            speed.SetSpeed(1); speed.SetPaused(false);
            double until = Time.realtimeSinceStartupAsDouble + 12d;
            while (actor.stats[CharacterCondition.HYGIENE] < 40f && Time.realtimeSinceStartupAsDouble < until) yield return null;
            speed.SetPaused(true);
            bool washCompleted = actor.stats[CharacterCondition.HYGIENE] >= 40f && Water() == 1;
            rows.Add(new { stage, washStatus, washCompleted, hygiene = actor.stats[CharacterCondition.HYGIENE], water = Water() });
            Require(washCompleted, "Real wash control did not consume once and recover hygiene.");
            RetireCare();
            stage = "protected-intent";
            Need(CharacterCondition.HYGIENE, 0f); Need(CharacterCondition.HUNGER, 35f);
            Require(actor.Brain.TryBeginExternallyDrivenAction("qa:triage-protected", CharacterActionIntentKind.ProtectedAction,
                "QA protected", "QA", "QA", out var protectedLease), "Cannot establish protected QA intent.");
            bool protectedAccepted = deprivation.TryRunMostUrgentEmergencySelfCare(actor, out string protectedStatus);
            bool protectedPreserved = !protectedAccepted && actor.Brain.IsExternalIntentCurrent(protectedLease) && Water() == 1;
            rows.Add(new { stage, protectedAccepted, protectedStatus, protectedPreserved });
            actor.Brain.EndExternallyDrivenAction(protectedLease, clearFailures: true);
            Require(protectedPreserved, "Emergency triage displaced protected ownership.");
            stage = "available-critical-food";
            Require(items.SpawnItemAt("food:preserved-ration", 1, position, WorldItemStackState.Loose, "", out int food)
                && food == 1, "Cannot prepare the real critical meal source.");
            Need(CharacterCondition.HUNGER, 0f);
            bool mealEligible = deprivation.NeedsPrimitiveMeal(actor, out string foodReason)
                && AIPrimitiveSurvivalAction.CanUsePrimitiveFallback(actor, FacilityRole.Meal, CharacterCondition.HUNGER);
            Require(mealEligible, "QA setup did not expose available critical primitive meal: " + foodReason);
            int foodBefore = starts.Count;
            bool foodAccepted = deprivation.TryRunMostUrgentEmergencySelfCare(actor, out string foodStatus);
            bool criticalFoodSelected = foodAccepted && starts.Count == foodBefore + 1 && starts.Last() == "FieldMeal";
            rows.Add(new { stage, foodAccepted, foodStatus, criticalFoodSelected });
            Require(criticalFoodSelected, "Available critical food lost priority to hygiene.");
            speed.SetPaused(false); until = Time.realtimeSinceStartupAsDouble + 12d;
            while (actor.stats[CharacterCondition.HUNGER] < 20f && Time.realtimeSinceStartupAsDouble < until) yield return null;
            speed.SetPaused(true);
            bool foodCompleted = actor.stats[CharacterCondition.HUNGER] >= 20f && Food() == 0 && Water() == 1;
            rows.Add(new { stage = "critical-food-completion", foodCompleted, hunger = actor.stats[CharacterCondition.HUNGER], food = Food(), water = Water() });
            Require(foodCompleted, "Critical food did not consume once while leaving wash water intact.");
            passed = targetCasesPassed && washCompleted && protectedPreserved && criticalFoodSelected && foodCompleted;
            stage = "completed";
            SaveReport();
            Require(passed, "Unavailable higher emergency need hid actionable lower self-care.");
        }
        finally
        {
            speed.SetPaused(true);
            foreach (var entry in oldForbidden)
                if (items.GetAllStacks().Any(s => s.StackId == entry.StackId)) items.SetForbidden(entry.StackId, entry.Forbidden);
            SaveReport();
        }
    }

    private static IEnumerator VerifyTransitDrink(IObjectResolver services, string output, Grid grid,
        CharacterActor hauler, Facility destination, Vector2Int pickup, IWorldItemStackRuntime items)
    {
        var speed = services.Resolve<IGameSpeedController>();
        var clock = services.Resolve<IGameClock>();
        var deprivation = (CharacterDeprivationRuntime)services.Resolve<ICharacterDeprivationRuntime>();
        var wetUse = services.Resolve<IWaterFixtureUseQuery>();
        AbilityHaul haul = AbilityHaul.Ensure(hauler);
        var observations = new List<object>();
        var drink = ScriptableObject.CreateInstance<AIDrink>();
        var oldForbidden = items.GetAllStacks().Where(s => s.ItemId == "resource:clean-water")
            .Select(s => (s.StackId, s.Forbidden)).ToArray();
        bool passed = false;
        string stage = "setup";
        int CarriedWater() => items.GetAllStacks().Where(s => s.ItemId == "resource:clean-water"
            && s.State == WorldItemStackState.Carried && s.DestinationId == hauler.Identity.PersistentId).Sum(s => s.Quantity);
        void SaveReport() => File.WriteAllText(Path.Combine(output, "transit-drink-continuation.json"),
            JsonConvert.SerializeObject(new { passed, stage, observations,
                scope = "Isolated live NPC and real haul pickup/bound delivery, safe-drink planner/intent, physical consumption and fluid delivery. Inputs/needs/source timing controlled. Pickup interruption and existing planning lease admission are explicit Brain controls; physical pickup and delivery are normal AI. No population, rendered FPS or world-save compatibility claim." }, Formatting.Indented));
        try
        {
            foreach (var entry in oldForbidden) Require(items.SetForbidden(entry.StackId, true), "Cannot isolate initial QA water.");
            Require(!haul.HasBoundDeliveryIntent, "Transit drink fixture starts with an unexpected delivery owner.");
            // Spawn merges into existing lots, including forbidden ones. Use an empty
            // walkable cell so the isolated shipment has exactly one available unit.
            pickup = Enumerable.Range(-4, 9).Select(dx => pickup + new Vector2Int(dx, 0))
                .First(cell => grid.IsWalkable(cell) && Mathf.Abs(cell.x - destination.centerPos.x) >= 8
                    && !items.GetStacksAt(cell, true).Any(s => s.ItemId == "resource:clean-water"));
            Require(items.SpawnItemAt("resource:clean-water", 1, pickup, WorldItemStackState.Loose, "", out int admitted)
                && admitted == 1, "Transit drink fixture could not spawn its actual shipment.");
            var source = items.GetStacksAt(pickup, true).Single(s => s.ItemId == "resource:clean-water" && !s.Forbidden);
            Require(items.PrioritizeHaul(source.StackId), "Cannot prioritize the actual QA water shipment.");
            Require(destination.TryRequestWaterDependentUseSupply(hauler.BuildingCharacterId, out var supplyFailure),
                "Transit drink fixture supply request failed: " + supplyFailure);
            hauler.transform.position = grid.GetWorldPos(pickup);
            hauler.SetAiPaused(false);
            hauler.Brain.RequestImmediateReplan(clearFailures: true);
            speed.SetSpeed(1); speed.SetPaused(false);
            double until = Time.realtimeSinceStartupAsDouble + 25d;
            while (CarriedWater() == 0 && Time.realtimeSinceStartupAsDouble < until) yield return null;
            speed.SetPaused(true);
            observations.Add(new { stage = "normal-pickup", carried = CarriedWater(), haul.IsHauling,
                haul.CurrentPlanSummary, haul.LastFailureReason, haul.LastTerminalDiagnostics });
            Require(CarriedWater() == 1 && haul.IsHauling, "Normal AI did not pick up the one-unit physical water delivery.");
            // A normal pickup becomes a bound resume after interruption. Use the
            // real Brain/OnStop handoff, preserving its actual carried commitment.
            hauler.ChangesStat(CharacterCondition.THIRST, -hauler.stats[CharacterCondition.THIRST]);
            Require(hauler.Brain.TryBeginExternallyDrivenAction("qa:transit-drink-handoff",
                CharacterNeedAiThresholds.GetEmergencyIntentKind(hauler, CharacterCondition.THIRST),
                "QA carried delivery handoff", "Waiting", "", out var handoffLease), "Cannot interrupt the real picked shipment.");
            hauler.Brain.EndExternallyDrivenAction(handoffLease, clearFailures: false);
            Require(haul.HasBoundDeliveryIntent && CarriedWater() == 1, "The public interruption did not retain the actual bound delivery.");
            stage = "incoming-only";
            Require(deprivation.NeedsSafeEmergencyRelief(hauler, out _), "Transit drink actor is not eligible for emergency hydration.");
            var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            var planner = (CharacterSafeDrinkPlanner)typeof(CharacterDeprivationRuntime).GetField("safeDrinkPlanner", flags).GetValue(deprivation);
            bool hasPlan = planner.TryCreateTravelPlan(hauler, hauler.Identity.PersistentId, out _, out var pending);
            Require(!hasPlan && pending == CharacterSafeDrinkPendingKind.StockInTransit,
                "Transit drink fixture must have only in-transit safe stock; observed=" + pending);
            bool accepted = deprivation.TryRunSafeEmergencyRelief(hauler, out string status);
            bool claimed = hauler.Brain.IsExternallyDrivenActionActive && hauler.Brain.ExternalIntentOwnerId == "survival:safe-relief";
            bool routineEligible = drink.CanStart(hauler);
            observations.Add(new { stage, gameTime = clock.Time, accepted, claimed, routineEligible, status,
                bound = haul.HasBoundDeliveryIntent, carried = CarriedWater(), pending = pending.ToString() });
            SaveReport();
            Require(!accepted && !claimed && !routineEligible && haul.HasBoundDeliveryIntent && CarriedWater() == 1,
                "Incoming stock without a real drinking plan must not capture its bound courier or select routine drinking.");
            stage = "existing-planning";
            Require(hauler.Brain.TryBeginExternallyDrivenAction("survival:safe-relief",
                CharacterNeedAiThresholds.GetEmergencyIntentKind(hauler, CharacterCondition.THIRST),
                "QA existing hydration planning", "Waiting", "", out var existingLease), "Cannot establish the actual planning lease control.");
            var runner = (CharacterSafeReliefRunner)typeof(CharacterDeprivationRuntime).GetField("safeReliefRunner", flags).GetValue(deprivation);
            var planning = (IEnumerator)typeof(CharacterSafeReliefRunner).GetMethod("ContinueEmergencyPlanning", flags)
                .Invoke(runner, new object[] { hauler, CharacterPersistentIdentity.Require(hauler), existingLease });
            bool continuedClaim;
            try { planning.MoveNext(); planning.MoveNext(); continuedClaim = hauler.Brain.IsExternalIntentCurrent(existingLease); }
            finally { (planning as IDisposable)?.Dispose(); }
            observations.Add(new { stage, continuedClaim, bound = haul.HasBoundDeliveryIntent, carried = CarriedWater() });
            SaveReport();
            Require(!continuedClaim && haul.HasBoundDeliveryIntent && CarriedWater() == 1,
                "An existing path-planning owner must retire when only unbounded in-transit stock remains.");
            stage = "courier-progress";
            Vector2Int before = hauler.GetNowXY();
            hauler.Brain.RequestImmediateReplan(clearFailures: true);
            speed.SetPaused(false); until = Time.realtimeSinceStartupAsDouble + 6d;
            while (hauler.GetNowXY() == before && haul.HasBoundDeliveryIntent
                && Time.realtimeSinceStartupAsDouble < until) yield return null;
            speed.SetPaused(true);
            bool courierProgress = hauler.GetNowXY() != before && haul.HasBoundDeliveryIntent && CarriedWater() == 1;
            observations.Add(new { stage, courierProgress, before, after = hauler.GetNowXY(), carried = CarriedWater() });
            SaveReport();
            Require(courierProgress, "The thirsty courier did not resume its already-owned physical delivery.");
            stage = "prepared-emergency";
            Vector2Int drinkPosition = Enumerable.Range(-1, 3).Select(dx => hauler.GetNowXY() + new Vector2Int(dx, 0))
                .First(cell => grid.IsWalkable(cell)
                    && !items.GetStacksAt(cell, true).Any(s => s.ItemId == "resource:clean-water"));
            Require(items.SpawnItemAt("resource:clean-water", 1, drinkPosition, WorldItemStackState.Loose, "", out int drinkWater)
                && drinkWater == 1, "Cannot prepare the separate real emergency drink source.");
            int successes = deprivation.GetDiagnostics().SafeReliefSuccesses;
            bool readyAccepted = deprivation.TryRunSafeEmergencyRelief(hauler, out string readyStatus);
            bool readyClaimed = hauler.Brain.IsExternallyDrivenActionActive && hauler.Brain.ExternalIntentOwnerId == "survival:safe-relief";
            observations.Add(new { stage, readyAccepted, readyClaimed, readyStatus });
            SaveReport();
            Require(readyAccepted && readyClaimed, "Prepared emergency hydration must still preempt a committed delivery.");
            speed.SetPaused(false); until = Time.realtimeSinceStartupAsDouble + 12d;
            while (deprivation.GetDiagnostics().SafeReliefSuccesses == successes
                && Time.realtimeSinceStartupAsDouble < until) yield return null;
            speed.SetPaused(true);
            Require(deprivation.GetDiagnostics().SafeReliefSuccesses == successes + 1
                && hauler.stats[CharacterCondition.THIRST] > 0f && CarriedWater() == 1,
                "Prepared emergency drinking did not consume once while preserving the committed shipment.");
            stage = "delivery-completion";
            hauler.ChangesStat(CharacterCondition.THIRST, 100f - hauler.stats[CharacterCondition.THIRST]);
            hauler.Brain.RequestImmediateReplan(clearFailures: true);
            speed.SetPaused(false); until = Time.realtimeSinceStartupAsDouble + 25d;
            while ((haul.HasBoundDeliveryIntent || !wetUse.CanBeginWetUse(destination, out _))
                && Time.realtimeSinceStartupAsDouble < until) yield return null;
            speed.SetPaused(true);
            bool delivered = !haul.HasBoundDeliveryIntent && CarriedWater() == 0
                && wetUse.CanBeginWetUse(destination, out _);
            observations.Add(new { stage, delivered, carried = CarriedWater(), haul.LastTerminalDiagnostics });
            Require(delivered, "The original physical water shipment did not finish through normal delivery.");
            passed = true; stage = "completed";
        }
        finally
        {
            speed.SetPaused(true);
            foreach (var entry in oldForbidden)
                if (items.GetAllStacks().Any(s => s.StackId == entry.StackId)) items.SetForbidden(entry.StackId, entry.Forbidden);
            UnityEngine.Object.Destroy(drink);
            SaveReport();
        }
    }

    private static void VerifyMealQueueSupply(string output, Grid grid, IWorldItemStackRuntime items,
        CharacterActor blocker, CharacterActor actor, Facility[] dining)
    {
        Facility near = dining[0], alternative = dining[1];
        var rows = new List<object>();
        AIEat eat = actor.Brain.availableActions.Select(value => value.actionset).OfType<AIEat>().First();
        Vector3 oldActorPosition = actor.transform.position, oldBlockerPosition = blocker.transform.position;
        float oldBlockerHunger = blocker.stats[CharacterCondition.HUNGER];
        int FoodCount() => items.GetAllStacks().Where(s => s.ItemId == "food:preserved-ration").Sum(s => s.Quantity);
        int beforeFood = FoodCount();
        bool passed = true;
        try
        {
            actor.transform.position = grid.GetWorldPos(near.centerPos);
            blocker.transform.position = grid.GetWorldPos(near.centerPos);
            blocker.ChangesStat(CharacterCondition.HUNGER,
                blocker.Stats.GetNeedResponse(CharacterCondition.HUNGER).routineStart - 1f - oldBlockerHunger);
            Require(near.CurrentUserCount == 0 && near.ActiveVisitReservationCount == 0
                && alternative.CurrentUserCount == 0 && alternative.ActiveVisitReservationCount == 0,
                "Meal queue test requires empty initial occupancy.");
            Require(near.HasMealAvailableFor(actor, out _, includeDeliveryPending: false)
                && !near.HasMealAvailableFor(actor, out _, includeDeliveryPending: false, requiredPreparedServings: 2),
                "Near facility must hold exactly one prepared usable serving.");
            BuildableObject Select(CharacterActor visitor, params BuildableObject[] choices) =>
                FacilityCandidateScorer.SelectBest(visitor, choices, FacilityRole.Meal, null,
                    FacilityScoringContext.RequireFromActor(visitor));
            bool initialSelected = Select(actor, near) == near;
            bool firstReserved = eat.TryReserveDestination(actor, near, out _);
            bool ownRenewed = eat.TryReserveDestination(actor, near, out _);
            bool ownSelected = Select(actor, near) == near;
            bool firstPassed = initialSelected && firstReserved && ownRenewed && ownSelected
                && near.ActiveVisitReservationCount == 1;
            passed &= firstPassed;
            rows.Add(new { label = "one-serving-uncontended-and-own-renewal", passed = firstPassed,
                initialSelected, firstReserved, ownRenewed, ownSelected, reservations = near.ActiveVisitReservationCount });
            near.ReleaseVisitReservation(actor);

            Require(near.TryReserveVisit(blocker, out string blockerFailure, approaching: true), blockerFailure);
            int beforeReservations = near.ActiveVisitReservationCount;
            bool stillOneMeal = near.HasMealAvailableFor(actor, out _, includeDeliveryPending: false);
            bool candidateRejected = Select(actor, near) == null;
            bool selectedAlternative = Select(actor, near, alternative) == alternative;
            bool racedReservation = eat.TryReserveDestination(actor, near, out AIActionFailure racedFailure);
            int afterReservations = near.ActiveVisitReservationCount;
            bool contendedPassed = stillOneMeal && candidateRejected && selectedAlternative && !racedReservation
                && afterReservations == beforeReservations;
            passed &= contendedPassed;
            rows.Add(new { label = "one-serving-already-promised-to-another-approach", passed = contendedPassed,
                stillOneMeal, candidateRejected, selectedAlternative, racedReservation,
                racedFailure = racedFailure.ToString(), beforeReservations, afterReservations });
            near.ReleaseVisitReservation(actor);
            near.ReleaseVisitReservation(blocker);

            Require(near.TryReserveVisit(actor, out string headFailure, approaching: false), headFailure);
            Require(near.TryReserveVisit(blocker, out string tailFailure, approaching: false), tailFailure);
            bool headSelected = Select(actor, near) == near;
            bool tailRejected = Select(blocker, near) == null;
            bool fifoPassed = near.GetVisitQueuePosition(actor) == 1 && near.GetVisitQueuePosition(blocker) == 2
                && headSelected && tailRejected;
            passed &= fifoPassed;
            rows.Add(new { label = "arrived-head-keeps-its-serving", passed = fifoPassed,
                headPosition = near.GetVisitQueuePosition(actor), tailPosition = near.GetVisitQueuePosition(blocker),
                headSelected, tailRejected });
        }
        finally
        {
            near.ReleaseVisitReservation(actor);
            near.ReleaseVisitReservation(blocker);
            alternative.ReleaseVisitReservation(actor);
            actor.transform.position = oldActorPosition;
            blocker.transform.position = oldBlockerPosition;
            blocker.ChangesStat(CharacterCondition.HUNGER, oldBlockerHunger - blocker.stats[CharacterCondition.HUNGER]);
            bool conserved = FoodCount() == beforeFood && near.CurrentUserCount == 0
                && near.ActiveVisitReservationCount == 0 && alternative.ActiveVisitReservationCount == 0;
            passed &= conserved;
            File.WriteAllText(Path.Combine(output, "meal-queue-supply.json"), JsonConvert.SerializeObject(new {
                passed, checks = rows, beforeFood, afterFood = FoodCount(), conserved,
                scope = "Paused actual workers, authored dining and physical prepared servings. Real selection and visit reservation commands; no eating, completion, delivery or need recovery is injected. Full operating AI is verified separately."
            }, Formatting.Indented));
        }
        Require(passed, "MEAL_QUEUE_SUPPLY_MISMATCH; inspect meal-queue-supply.json.");
        Debug.Log("MEAL_QUEUE_SUPPLY=PASS; uncontended/own renewal; contended supply rejected at selection and commit; prepared alternative; arrived FIFO head; physical food conserved");
    }

    private static void Require(bool condition, string detail)
    { if (!condition) throw new InvalidOperationException(detail); }
}
#endif
