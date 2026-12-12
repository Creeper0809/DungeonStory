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

internal static class WetQueueSupplyPlayVerifier
{
    internal static IEnumerator Run(IObjectResolver services, string output, Grid grid,
        CharacterActor blocker, CharacterActor actor, Facility fixture, Vector2Int pickup)
    {
        var speed = services.Resolve<IGameSpeedController>();
        var items = services.Resolve<IWorldItemStackRuntime>();
        var manual = services.Resolve<IManualWaterAvailabilityQuery>();
        var uses = services.Resolve<IWaterFixtureUseRuntime>();
        var readiness = services.Resolve<IWaterFixtureUseQuery>();
        var persistence = services.Resolve<IFluidInfrastructurePersistence>();
        var ability = fixture.BuildingData.GetAbility<BuildingWaterFixtureAbility>();
        float perUse = services.Resolve<ICharacterNeedBalanceRuntime>()
            .ApplyPersonalContinuousWaterMultiplier(ability.cleanWaterPerUse);
        Require(perUse > 0f && ability.allowsManualWaterFallback && !ability.allowsDryFallback,
            "Wet queue control requires positive manual water demand without dry fallback.");
        string nodeId = IndustrialInfrastructureIdentity.GetNodeId(fixture);
        string destination = "plumbing:manual-water:" + nodeId;
        int Delivered() => items.GetAllStacks().Where(s => s.ItemId == "resource:clean-water"
            && s.State == WorldItemStackState.FacilityBuffer && s.DestinationId == destination).Sum(s => s.Quantity);
        int TotalWater() => items.GetAllStacks().Where(s => s.ItemId == "resource:clean-water").Sum(s => s.Quantity);
        float Reserve() => persistence.Capture().nodes.Single(n => n.buildingInstanceId == nodeId).manualWaterReserve;
        var rows = new List<object>();
        bool passed = false;
        string stage = "normal-delivery";
        int consumedSetupUses = 0, beforeWater = -1;
        float beforeReserve = -1f;
        var action = ScriptableObject.CreateInstance<AIFacilityRoleAction>();
        action.Role = FacilityRole.Hygiene;
        Vector3 actorPosition = actor.transform.position, blockerPosition = blocker.transform.position;
        float actorHygiene = actor.stats[CharacterCondition.HYGIENE];
        float blockerHygiene = blocker.stats[CharacterCondition.HYGIENE];
        bool actorPaused = actor.IsAiPaused();
        void Save() => File.WriteAllText(Path.Combine(output, "wet-queue-supply.json"),
            JsonConvert.SerializeObject(new { passed, stage, perUse, consumedSetupUses, beforeWater,
                afterWater = TotalWater(), beforeReserve, afterReserve = Reserve(), checks = rows,
                scope = "Actual manual-water fixture and normal AI delivery. Real water-use commands prepare a one-use remainder; these setup commands do not simulate NPC washing or need recovery. Paused real facility selection/reservation/FIFO checks preserve physical stock and fractional reserve. Full operating population and rendered FPS are separate." }, Formatting.Indented));
        try
        {
            Require(fixture.CurrentUserCount == 0 && fixture.ActiveVisitReservationCount == 0,
                "Wet queue control requires empty initial occupancy.");
            Require(fixture.TryRequestWaterDependentUseSupply(blocker.BuildingCharacterId, out var requested), requested.ToString());
            actor.transform.position = grid.GetWorldPos(pickup);
            actor.SetAiPaused(false);
            actor.Brain.RequestImmediateReplan(clearFailures: true);
            services.Resolve<IGameCalendar>().Start();
            speed.SetSpeed(1); speed.SetPaused(false);
            double until = Time.realtimeSinceStartupAsDouble + 25d;
            AbilityHaul haul = AbilityHaul.Ensure(actor);
            while ((Delivered() == 0 || haul.HasBoundDeliveryIntent || haul.IsHauling)
                && Time.realtimeSinceStartupAsDouble < until) yield return null;
            speed.SetPaused(true); actor.SetAiPaused(true);
            Require(Delivered() > 0 && !haul.HasBoundDeliveryIntent && !haul.IsHauling,
                "Normal AI did not complete physical manual-water delivery: " + haul.LastFailureReason);
            rows.Add(new { label = stage, delivered = Delivered(), reserve = Reserve(), haul.LastTerminalDiagnostics });
            stage = "prepare-one-usable-wash";
            int maximumUses = Mathf.CeilToInt((TotalWater() + Reserve()) / perUse) + 1;
            while (manual.CanConsumeManualContainer(fixture, destination, 2f * perUse, out _))
            {
                Require(consumedSetupUses < maximumUses, "Water preparation exceeded its finite physical supply.");
                Require(uses.TryBeginUse(fixture, blocker.BuildingCharacterId, out var ticket, out var useFailure), useFailure.ToString());
                Require(ticket.SupplyKind == WaterFixtureSupplyKind.ManualContainer, "Wet queue control unexpectedly used piped water.");
                uses.CompleteUse(fixture, ticket);
                consumedSetupUses++;
            }
            Require(manual.CanConsumeManualContainer(fixture, destination, perUse, out _)
                && readiness.CanBeginWetUse(fixture, out _), "Prepared remainder cannot support one real wash.");
            beforeWater = TotalWater(); beforeReserve = Reserve();
            stage = "queue-selection-and-reservation";
            foreach (CharacterActor visitor in new[] { actor, blocker })
            {
                visitor.transform.position = grid.GetWorldPos(fixture.centerPos);
                visitor.ChangesStat(CharacterCondition.HYGIENE,
                    visitor.Stats.GetNeedResponse(CharacterCondition.HYGIENE).routineStart - 1f - visitor.stats[CharacterCondition.HYGIENE]);
            }
            bool Selects(CharacterActor visitor) => action.SelectDestination(visitor, new BuildableObject[] { fixture }) == fixture;
            bool initialSelected = Selects(actor);
            bool firstReserved = action.TryReserveDestination(actor, fixture, out _);
            bool ownRenewed = action.TryReserveDestination(actor, fixture, out _);
            bool ownSelected = Selects(actor);
            bool firstPassed = initialSelected && firstReserved && ownRenewed && ownSelected
                && fixture.ActiveVisitReservationCount == 1;
            rows.Add(new { label = "single-use-and-own-renewal", passed = firstPassed,
                initialSelected, firstReserved, ownRenewed, ownSelected, reservations = fixture.ActiveVisitReservationCount });
            fixture.ReleaseVisitReservation(actor);

            Require(fixture.TryReserveVisit(blocker, out string approachFailure, approaching: true), approachFailure);
            int beforeReservations = fixture.ActiveVisitReservationCount;
            bool singleReady = readiness.CanBeginWetUse(fixture, out _);
            bool twoUsesReady = manual.CanConsumeManualContainer(fixture, destination, 2f * perUse, out _);
            bool contendedSelected = Selects(actor);
            bool contendedReserved = action.TryReserveDestination(actor, fixture, out var commitFailure);
            int afterReservations = fixture.ActiveVisitReservationCount;
            bool contendedPassed = singleReady && !twoUsesReady && !contendedSelected && !contendedReserved
                && afterReservations == beforeReservations;
            rows.Add(new { label = "manual-water-already-promised-to-another-approach", passed = contendedPassed,
                singleReady, twoUsesReady, contendedSelected, contendedReserved, commitFailure = commitFailure.ToString(),
                beforeReservations, afterReservations });
            fixture.ReleaseVisitReservation(actor); fixture.ReleaseVisitReservation(blocker);

            Require(fixture.TryReserveVisit(actor, out string headFailure, approaching: false), headFailure);
            Require(fixture.TryReserveVisit(blocker, out string tailFailure, approaching: false), tailFailure);
            bool headSelected = Selects(actor), tailSelected = Selects(blocker);
            bool fifoPassed = fixture.GetVisitQueuePosition(actor) == 1 && fixture.GetVisitQueuePosition(blocker) == 2
                && headSelected && !tailSelected;
            rows.Add(new { label = "arrived-head-retains-single-use", passed = fifoPassed, headSelected, tailSelected,
                headPosition = fixture.GetVisitQueuePosition(actor), tailPosition = fixture.GetVisitQueuePosition(blocker) });
            bool conserved = TotalWater() == beforeWater && Mathf.Approximately(Reserve(), beforeReserve);
            rows.Add(new { label = "queries-and-reservations-preserve-water", passed = conserved });
            passed = firstPassed && contendedPassed && fifoPassed && conserved;
            stage = "complete";
        }
        finally
        {
            speed.SetPaused(true); actor.SetAiPaused(actorPaused);
            fixture.ReleaseVisitReservation(actor); fixture.ReleaseVisitReservation(blocker);
            actor.transform.position = actorPosition; blocker.transform.position = blockerPosition;
            actor.ChangesStat(CharacterCondition.HYGIENE, actorHygiene - actor.stats[CharacterCondition.HYGIENE]);
            blocker.ChangesStat(CharacterCondition.HYGIENE, blockerHygiene - blocker.stats[CharacterCondition.HYGIENE]);
            Save();
            UnityEngine.Object.Destroy(action);
        }
        Require(passed, "WET_QUEUE_SUPPLY_MISMATCH; inspect wet-queue-supply.json.");
        Debug.Log("WET_QUEUE_SUPPLY=PASS; actual delivery; fractional single-use stock; own renewal; contended selection/commit rejection; FIFO head; water conserved");
    }

    private static void Require(bool condition, string detail)
    { if (!condition) throw new InvalidOperationException(detail); }
}
#endif
