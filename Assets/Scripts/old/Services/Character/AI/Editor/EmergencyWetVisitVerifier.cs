#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.Foundation;
using Newtonsoft.Json.Linq;
using UnityEngine;
using VContainer;

internal static class EmergencyWetVisitVerifier
{
    internal static JObject VerifyActual(IObjectResolver services, Grid grid, CharacterActor[] actors)
    {
        CharacterActor actor = actors.First(value => value.Brain != null && value.Brain.bestAction == null);
        Vector3 originalPosition = actor.transform.position;
        var cache = services.Resolve<IFacilityCandidateCache>();
        var reports = new List<object>();
        int checks = 0;
        void Check(bool passed, string detail)
        { if (!passed) throw new InvalidOperationException(detail); checks++; }
        // Owned paused preparation; discard these query indices afterwards so
        // the following operating run uses its ordinary scheduler/index path.
        for (int step = 0; cache.HasPendingIndexBuild; step++)
            if (step >= 128 || cache.AdvanceIndex(0.15) <= 0)
                throw new InvalidOperationException("Wet-visit setup could not prepare the actual facility index.");
        try
        {
            foreach (var spec in new[] {
                (Role: FacilityRole.Toilet, Need: CharacterCondition.EXCRETION, Definition: 1057),
                (Role: FacilityRole.Hygiene, Need: CharacterCondition.HYGIENE, Definition: 1059) })
            {
                Facility[] fixtures = services.Resolve<IBuildingWorldQuery>().Buildings.OfType<Facility>()
                    .Where(value => value.BuildingData.id == spec.Definition)
                    .OrderBy(value => value.centerPos.y).ThenBy(value => value.centerPos.x).ToArray();
                if (fixtures.Length < 2 || fixtures.Any(value => value.CurrentUserCount != 0))
                    throw new InvalidOperationException("Wet-visit fixture requires unused actual authored facilities.");
                Facility dry = fixtures[0], wet = fixtures[1];
                actor.Stats.TryGetConditionValue(spec.Need, out float originalNeed);
                var readiness = new ControlledReadiness();
                var actionSet = ScriptableObject.CreateInstance<AIFacilityRoleAction>();
                actionSet.Role = spec.Role;
                var running = new AIAction(actionSet, AIActionPlan.AtDestination(wet));
                running.MarkStarted(services.Resolve<IGameClock>().Time);
                try
                {
                    foreach (Facility fixture in fixtures) Bind(fixture, readiness);
                    actor.transform.position = grid.GetWorldPos(wet.centerPos);
                    actor.stats[spec.Need] = 55f;
                    Check(actionSet.CanContinue(actor, running, out _)
                        && actionSet.SelectDestination(actor, new[] { dry }) == dry,
                        "Routine care lost its existing manual-supply waiting path.");
                    actor.stats[spec.Need] = 0f;
                    var waterDefinition = wet.BuildingData.GetAbility<BuildingWaterFixtureAbility>();
                    if (waterDefinition == null || waterDefinition.allowsDryFallback)
                    {
                        readiness.RejectRequest = true;
                        Check(actionSet.CanContinue(actor, running, out _)
                            && !AIBrainActionContinuationPolicy.ShouldStopForReplan(actor, running, 0f, out _),
                            "Authored care without a water requirement was interrupted.");
                        Check(actionSet.SelectDestination(actor, new[] { dry }) == dry
                            && Resolve(out BuildableObject usable, out _) && usable != null,
                            "Water-independent care was excluded from emergency selection.");
                        int before = dry.ActiveVisitReservationCount;
                        Check(actionSet.TryReserveDestination(actor, dry, out _),
                            "Water-independent care incorrectly requested water.");
                        actionSet.ReleaseDestinationReservation(actor, dry);
                        Check(dry.ActiveVisitReservationCount == before && readiness.Requests == 0,
                            "Water-independent care changed reservations or dispatched water.");
                        reports.Add(new { role = spec.Role.ToString(), fixtures = fixtures.Length,
                            waterRequired = false, authoredSelectionAndContinuationPreserved = true });
                        continue;
                    }
                    readiness.Ready.Add(wet);
                    Check(actionSet.SelectDestination(actor, new[] { dry, wet }) == wet
                        && Resolve(out BuildableObject selected, out _) && selected == wet,
                        "Emergency selection did not prefer its wet-ready facility.");
                    readiness.Ready.Clear();
                    bool continues = actionSet.CanContinue(actor, running, out string stopReason);
                    Check(!continues && stopReason.Contains("FluidManualWaterUnavailable"),
                        $"Unready emergency travel: role={spec.Role}; continues={continues}; reason={stopReason}; "
                        + $"need={actor.Stats.GetConditionValue(spec.Need)}; emergency={CharacterNeedAiThresholds.IsEmergency(actor, spec.Need)}; "
                        + $"started={running.HasStarted}; activeUser={wet.IsActiveUser(actor.BuildingCharacterId)}; "
                        + $"wetReady={wet.CanStartWaterDependentUse(out DomainFailure observedWaterFailure)}; failure={observedWaterFailure.Code}");
                    Check(AIBrainActionContinuationPolicy.ShouldStopForReplan(actor, running, 0f, out _),
                        "Self-care protection swallowed the unavailable emergency destination.");
                    Check(actionSet.SelectDestination(actor, new[] { dry, wet }) == null
                        && !Resolve(out BuildableObject unavailable, out AIActionFailure pendingSupply)
                        && unavailable == null && pendingSupply.Kind == AIActionFailureKind.ResourceUnavailable
                        && readiness.Requests > 0, "Pending supply became a fake destination or lost its delivery request.");
                    readiness.RejectRequest = true;
                    Check(!Resolve(out _, out AIActionFailure rejected)
                        && rejected.ToString().Contains("controlled-water-request-rejected"), "Supply rejection was hidden.");
                    int reservationsBefore = dry.ActiveVisitReservationCount;
                    Check(!actionSet.TryReserveDestination(actor, dry, out AIActionFailure reservationRejected)
                        && reservationRejected.ToString().Contains("controlled-water-request-rejected")
                        && dry.ActiveVisitReservationCount == reservationsBefore,
                        "Rejected water supply left a reservation or hid the original rejection.");
                    readiness.Ready.Add(wet);
                    Check(wet.TryBeginUse(actor, out string admissionFailure), admissionFailure);
                    readiness.Ready.Clear();
                    Check(actionSet.CanContinue(actor, running, out _)
                        && !AIBrainActionContinuationPolicy.ShouldStopForReplan(actor, running, 0f, out _),
                        "Already admitted care was cancelled after its water was consumed.");
                    wet.EndUse(actor);
                    readiness.RejectRequest = false;
                    readiness.Ready.Add(wet);
                    Check(actionSet.CanContinue(actor, running, out _)
                        && Resolve(out selected, out _) && selected == wet,
                        "Restored water availability did not permit retry.");
                    reports.Add(new { role = spec.Role.ToString(), fixtures = fixtures.Length, waterRequired = true,
                        routineWaitPreserved = true, readySelection = true, lostWaterReplans = true,
                        pendingRequests = readiness.Requests, rejectedRequestExposed = true,
                        admittedUseProtected = true, readyRetry = true });

                    bool Resolve(out BuildableObject destination, out AIActionFailure failure)
                    {
                        for (int attempt = 0; attempt < 128; attempt++)
                        {
                            bool found = actionSet.TryResolveDestinationWithFailure(actor, null, out destination, out failure);
                            if (found || !failure.IsDeferred) return found;
                        }
                        throw new InvalidOperationException("Prepared wet-visit nearest query did not finish.");
                    }
                }
                finally
                {
                    wet.EndUse(actor);
                    actor.stats[spec.Need] = originalNeed;
                    foreach (Facility fixture in fixtures) Bind(fixture, services.Resolve<IWaterFixtureUseRuntime>());
                    UnityEngine.Object.DestroyImmediate(actionSet);
                }
            }
        }
        finally
        {
            actor.transform.position = originalPosition;
            actor.Brain.RequestImmediateReplan(clearFailures: true);
            cache.Clear();
        }
        return JObject.FromObject(new { passed = true, checks, reports,
            scope = "Actual authored facilities/actor and public selection/continuation plus replan consumer. Water readiness/request outcome controlled; no physical water credited or consumed. Real providers restored and setup index discarded before normal300operation. Existing primitive relief rules not bypassed." });

        void Bind(Facility fixture, IWaterFixtureUseRuntime water) => fixture.ConstructFacility(
            services.Resolve<IRoomEnvironmentExperienceService>(), services.Resolve<IStockQuery>(),
            services.Resolve<IMealConsumptionRuntime>(), water, services.Resolve<IFluidWastewaterTransaction>(),
            services.Resolve<IServiceSessionRuntime>(), services.Resolve<IServiceRoomLinkRuntime>(),
            services.Resolve<IStockCategoryDefinitionCatalog>());
    }

    internal static JObject VerifyRoutinePrimitiveReadiness()
    {
        var reports = new List<JObject>();
        foreach (int washX in new[] { 8, 24 })
        {
            using var world = new CustomerAiDebugScenarios.CustomerAiScenarioWorld();
            var wash = (Facility)world.Place("H03_세면대", new Vector2Int(washX, 0));
            var toilet = (Facility)world.Place("H01_변기", new Vector2Int(4, 0));
            CharacterActor actor = world.CreateCustomer("Orc", new Vector2Int(2, 0), 90f, 90f, 90f, 90f);
            actor.gameObject.AddComponent<AbilityWork>();
            actor.characterType = CharacterType.NPC;
            actor.Identity.SetCharacterType(CharacterType.NPC);
            CharacterAiEditorTestDependencies.Inject(actor.gameObject);
            actor.RefreshAbilityCache();
            actor.stats[CharacterCondition.HYGIENE] = actor.Stats.GetNeedResponse(CharacterCondition.HYGIENE).routineStart - 1f;
            actor.stats[CharacterCondition.EXCRETION] = actor.Stats.GetNeedResponse(CharacterCondition.EXCRETION).routineStart - 1f;
            if (CharacterNeedAiThresholds.IsEmergencyOrImminentPhysicalHarm(actor, CharacterCondition.HYGIENE)
                || CharacterNeedAiThresholds.IsEmergencyOrImminentPhysicalHarm(actor, CharacterCondition.EXCRETION))
                throw new InvalidOperationException("Routine wet-care fixture entered emergency urgency.");
            var readiness = new ControlledReadiness();
            var field = typeof(Facility).GetField("waterFixtureUseRuntime",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                ?? throw new InvalidOperationException("Routine wet-care fixture has no readiness binding.");
            field.SetValue(wash, readiness);
            field.SetValue(toilet, readiness);
            if (wash.CanStartWaterDependentUse(out DomainFailure failure)
                || failure.Code != FailureCode.FluidManualWaterUnavailable
                || !toilet.BuildingData.GetAbility<BuildingWaterFixtureAbility>().allowsDryFallback)
                throw new InvalidOperationException("Routine wet-care fixture must await water and preserve authored dry toilet use.");
            GridPathSearchResult search = actor.Brain.GetPathSearch(actor)
                ?? throw new InvalidOperationException("Routine wet-care fixture has no published path search.");
            bool unpreparedInfrastructure = FacilityCandidateScorer.HasReachableQueueableCandidate(
                actor, search, FacilityRole.Hygiene);
            bool unpreparedEta = FacilityCandidateScorer.TryGetMinimumQueueableServiceEta(
                actor, search, FacilityRole.Hygiene, out _);
            bool unpreparedAllowsSelfCare = AIPrimitiveSurvivalAction.CanUsePrimitiveFallback(
                actor, FacilityRole.Hygiene, CharacterCondition.HYGIENE);
            JObject routineVisit = VerifyUnlatchedRoutineVisit(actor, wash, toilet, readiness);
            readiness.Ready.Add(wash);
            bool readyEta = FacilityCandidateScorer.TryGetMinimumQueueableServiceEta(
                actor, search, FacilityRole.Hygiene, out _);
            bool readyBlocksSelfCare = !AIPrimitiveSurvivalAction.CanUsePrimitiveFallback(
                actor, FacilityRole.Hygiene, CharacterCondition.HYGIENE);
            CharacterActor occupant = world.CreateCustomer("Orc", new Vector2Int(washX, 0), 90f, 90f, 90f, 90f);
            if (!wash.TryBeginUse(occupant.BuildingVisitor, out string admission))
                throw new InvalidOperationException("Routine wet-care fixture cannot occupy the prepared washstand: " + admission);
            bool occupiedEta = FacilityCandidateScorer.TryGetMinimumQueueableServiceEta(
                actor, search, FacilityRole.Hygiene, out _);
            bool occupiedBlocksSelfCare = !AIPrimitiveSurvivalAction.CanUsePrimitiveFallback(
                actor, FacilityRole.Hygiene, CharacterCondition.HYGIENE);
            wash.EndUse(occupant.BuildingVisitor);
            readiness.Ready.Clear();
            bool dryToiletEta = FacilityCandidateScorer.TryGetMinimumQueueableServiceEta(
                actor, search, FacilityRole.Toilet, out _);
            bool dryToiletBlocksSelfCare = !AIPrimitiveSurvivalAction.CanUsePrimitiveFallback(
                actor, FacilityRole.Toilet, CharacterCondition.EXCRETION);
            reports.Add(new JObject {
                ["passed"] = unpreparedInfrastructure && !unpreparedEta && unpreparedAllowsSelfCare
                    && readyEta && readyBlocksSelfCare && occupiedEta && occupiedBlocksSelfCare
                    && dryToiletEta && dryToiletBlocksSelfCare && (bool)routineVisit["passed"],
                ["routineVisit"] = routineVisit,
                ["washX"] = washX, ["unpreparedInfrastructure"] = unpreparedInfrastructure,
                ["unpreparedEta"] = unpreparedEta, ["unpreparedAllowsSelfCare"] = unpreparedAllowsSelfCare,
                ["readyEta"] = readyEta, ["readyBlocksSelfCare"] = readyBlocksSelfCare,
                ["occupiedEta"] = occupiedEta, ["occupiedBlocksSelfCare"] = occupiedBlocksSelfCare,
                ["dryToiletEta"] = dryToiletEta, ["dryToiletBlocksSelfCare"] = dryToiletBlocksSelfCare });
        }
        return new JObject { ["passed"] = reports.All(row => (bool)row["passed"]),
            ["cases"] = new JArray(reports),
            ["scope"] = "Authored washstand/toilet and real NPC/path/admission/fallback policy at2 distances; controlled water readiness only. No physical water, completion, population or FPS claim." };
    }

    private static JObject VerifyUnlatchedRoutineVisit(
        CharacterActor actor, Facility wash, Facility toilet, ControlledReadiness readiness)
    {
        var action = ScriptableObject.CreateInstance<AIFacilityRoleAction>();
        action.Role = FacilityRole.Hygiene;
        var running = new AIAction(action, AIActionPlan.AtDestination(wash));
        running.MarkStarted(0f);
        float initialHygiene = actor.stats[CharacterCondition.HYGIENE];
        try
        {
            bool unlatched = actor.TryGetAbility(out AbilityWork work)
                && !work.RequiresRoutineNeedRecovery(CharacterCondition.HYGIENE);
            bool routine = CharacterNeedAiThresholds.GetRoutineUtility(actor, CharacterCondition.HYGIENE) > 0f
                && !CharacterNeedAiThresholds.IsEmergency(actor, CharacterCondition.HYGIENE);
            bool rejectsUnprepared = action.SelectDestination(actor, new[] { wash }) == null;
            bool supplyLossStops = !action.CanContinue(actor, running, out _);
            readiness.Ready.Add(wash);
            bool preparedPreserved = action.SelectDestination(actor, new[] { wash }) == wash
                && action.CanContinue(actor, running, out _);
            readiness.Ready.Clear();
            actor.stats[CharacterCondition.HYGIENE] = actor.Stats.GetNeedResponse(CharacterCondition.HYGIENE).routineStart + 10f;
            bool nonRecoveryWaitPreserved = action.SelectDestination(actor, new[] { wash }) == wash
                && action.CanContinue(actor, running, out _);
            action.Role = FacilityRole.Toilet;
            var dryRunning = new AIAction(action, AIActionPlan.AtDestination(toilet));
            dryRunning.MarkStarted(0f);
            bool dryPreserved = action.SelectDestination(actor, new[] { toilet }) == toilet
                && action.CanContinue(actor, dryRunning, out _);
            return new JObject { ["passed"] = unlatched && routine && rejectsUnprepared && supplyLossStops
                    && preparedPreserved && nonRecoveryWaitPreserved && dryPreserved,
                ["unlatched"] = unlatched, ["routine"] = routine, ["rejectsUnprepared"] = rejectsUnprepared,
                ["supplyLossStops"] = supplyLossStops, ["preparedPreserved"] = preparedPreserved,
                ["nonRecoveryWaitPreserved"] = nonRecoveryWaitPreserved, ["dryPreserved"] = dryPreserved,
                ["scope"] = "Real unlatched NPC, authored fixtures and public selection/continuation; controlled water readiness. No movement, admission or water transaction claim." };
        }
        finally
        {
            readiness.Ready.Clear();
            actor.stats[CharacterCondition.HYGIENE] = initialHygiene;
            UnityEngine.Object.DestroyImmediate(action);
        }
    }

    internal sealed class ControlledReadiness : IWaterFixtureUseRuntime, IWaterFixtureUseQuery
    {
        internal readonly HashSet<BuildableObject> Ready = new();
        internal bool RejectRequest;
        internal int Requests;
        public bool CanBeginWetUse(BuildableObject fixture, out DomainFailure failure)
        {
            bool ready = Ready.Contains(fixture);
            failure = ready ? DomainFailure.None : new DomainFailure(FailureCode.FluidManualWaterUnavailable);
            return ready;
        }
        public bool CanBeginWetUse(BuildableObject fixture, int requiredManualUses, out DomainFailure failure) =>
            CanBeginWetUse(fixture, out failure);
        public bool TryRequestUseSupply(BuildableObject fixture, CharacterId actor, out DomainFailure failure)
        {
            Requests++;
            failure = RejectRequest ? new DomainFailure(FailureCode.FluidManualWaterUnavailable,
                "controlled-water-request-rejected") : DomainFailure.None;
            return !RejectRequest;
        }
        public bool TryBeginUse(BuildableObject fixture, CharacterId actor, out WaterFixtureUseTicket ticket,
            out DomainFailure failure) => throw new InvalidOperationException("Physical use is outside the readiness fixture.");
        public void CompleteUse(BuildableObject fixture, WaterFixtureUseTicket ticket) =>
            throw new InvalidOperationException("Physical completion is outside the readiness fixture.");
    }
}
#endif
