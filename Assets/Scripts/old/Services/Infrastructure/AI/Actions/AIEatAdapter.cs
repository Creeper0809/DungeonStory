using System;
using System.Collections.Generic;
using UnityEngine;

[CreateAssetMenu(menuName = "DungeonStory/AI/Action/Eat", order = 0)]
public class AIEat : AIActionSet
{
    private static readonly CharacterAiActionDescriptor ActionDescriptor = new CharacterAiActionDescriptor(
        CharacterAiBranch.Eat,
        "식사",
        CharacterAiActionTags.SelfCare,
        "work:eat");

    public override CharacterAiActionDescriptor Descriptor => ActionDescriptor;
    public override bool IsContinuous => true;
    public override float MinimumDuration => 0.5f;
    public override bool CanStart(CharacterActor actor)
    {
        return CanUseVisitorAction(actor);
    }

    public override bool CanStart(
        CharacterActor actor,
        in CharacterAiDecisionContext context)
    {
        return CanStart(actor);
    }

    public override void Execute(CharacterActor actor)
    {
        actor?.GetAbility<AbilityShopping>()?.StartSopping();
    }

    public override bool CanContinue(
        CharacterActor actor,
        AIAction runningAction,
        out string stopReason)
    {
        stopReason = string.Empty;
        if (actor == null || runningAction == null || !runningAction.HasStarted
            || !actor.TryGetAbility(out AbilityShopping _)) return false;

        BuildableObject destination = runningAction.destination;
        if (destination != null && !destination.IsActiveUser(actor.BuildingCharacterId)
            && CharacterWorkRoleUtility.TryGetWork(actor, out _))
        {
            // The meal authority distinguishes needed supply from benign
            // retirement, independent of which need interrupted this worker.
            var failure = new CharacterConsumablesFailure(CharacterConsumablesFailureCode.InvalidCommand);
            bool canBegin = destination switch {
                Facility facility => facility.CanStartPhysicalMealUse(actor.BuildingCharacterId, out failure),
                Shop shop => shop.CanStartPhysicalMealUse(actor.BuildingCharacterId, out failure),
                _ => false
            };
            if (!canBegin)
            {
                stopReason = "Meal visit cannot await physical supply: " + failure.Code;
                return false;
            }
        }
        if (destination != null && !destination.IsActiveUser(actor.BuildingCharacterId)
            && CharacterNeedAiThresholds.IsEmergencyOrImminentPhysicalHarm(actor, CharacterCondition.HUNGER)
            && actor.Stats.TryGetConditionValue(CharacterCondition.HUNGER, out float hunger))
        {
            GridPathSearchResult search = actor.Brain?.GetPathSearch(actor);
            if (search == null) return true;
            bool ownEtaKnown = FacilityCandidateScorer.TryGetMinimumQueueableServiceEta(
                actor, search, FacilityRole.Meal, out float ownEta, destination);
            if (!ownEtaKnown && actor.Brain.RequireFacilityCandidateCache().HasPendingIndexBuild) return true;
            float floor = AIPrimitiveSurvivalAction.PrimitiveFallbackCriticalNeedFloor;
            if (!ownEtaKnown || hunger - actor.Stats.GetExpectedTimedNeedLoss(CharacterCondition.HUNGER, ownEta) <= floor)
            {
                bool alternative = actor.DeprivationQuery?.NeedsPrimitiveMeal(actor, out _) == true;
                if (!alternative && FacilityCandidateScorer.TryGetMinimumQueueableServiceEta(
                        actor, search, FacilityRole.Meal, out float bestEta))
                    alternative = hunger - actor.Stats.GetExpectedTimedNeedLoss(CharacterCondition.HUNGER, bestEta) > floor;
                if (alternative)
                {
                    stopReason = "Current meal destination cannot meet the critical need deadline.";
                    return false;
                }
            }
        }
        return true;
    }

    public override IReadOnlyList<BuildableObject> GetDestinationCandidates(
        CharacterActor actor,
        GridPathSearchResult searchResult)
    {
        if (actor == null) return Array.Empty<BuildableObject>();

        return FacilityCandidateScorer.GetCandidates(
            actor,
            searchResult,
            FacilityRole.Meal);
    }

    public override BuildableObject SelectDestination(
        CharacterActor actor,
        IReadOnlyList<BuildableObject> candidates)
    {
        return FacilityCandidateScorer.SelectBest(
            actor,
            candidates,
            FacilityRole.Meal,
            null,
            FacilityScoringContext.RequireFromActor(actor));
    }

    public override bool TryResolveDestinationWithFailure(
        CharacterActor actor,
        GridPathSearchResult searchResult,
        out BuildableObject destination,
        out AIActionFailure failure)
    {
        if (FacilityCandidateScorer.TrySelectBestIncremental(
            actor,
            searchResult,
            FacilityRole.Meal,
            FacilityScoringContext.RequireFromActor(actor),
            out destination,
            out bool pending))
        {
            failure = AIActionFailure.None;
            return true;
        }

        DungeonStory.AI.AiActionDecision decision =
            DungeonStory.AI.AIEat.ResolveDestination(false, pending);
        failure = AIActionFailure.Create(decision.FailureKind, decision.Detail);
        return false;
    }

    public override bool TryReserveDestination(
        CharacterActor actor,
        BuildableObject destination,
        out AIActionFailure failure)
    {
        failure = AIActionFailure.None;
        if (destination == null)
        {
            return true;
        }

        // Selection can span scheduler slices. Recheck the physical servings
        // promised to earlier visitors before creating this approach reservation.
        if (CharacterWorkRoleUtility.TryGetWork(actor, out _)
            && !FacilityCandidateScorer.HasPhysicalMealAvailable(actor, destination, out string foodFailureReason))
        {
            failure = AIActionFailure.Create(AIActionFailureKind.ResourceUnavailable,
                foodFailureReason, destination);
            return false;
        }

        if (TryReserveVisitWithinQueueBudget(actor, destination, out string failureReason))
        {
            return true;
        }

        failure = AIActionFailure.Create(
            AIActionFailureKind.DestinationOccupied,
            failureReason,
            destination);
        return false;
    }

    public override void RefreshDestinationReservation(CharacterActor actor, BuildableObject destination)
    {
        destination?.RefreshVisitReservation(actor);
    }

    public override void ReleaseDestinationReservation(CharacterActor actor, BuildableObject destination)
    {
        destination?.ReleaseVisitReservation(actor);
    }

    public override void OnStop(CharacterActor actor, AIAction runningAction, string reason)
    {
        if (actor != null && actor.TryGetAbility(out AbilityShopping shopping))
        {
            shopping.StopShopping(reason);
        }
    }

    private static bool CanUseVisitorAction(CharacterActor actor)
    {
        bool hasShopping = actor != null
            && actor.TryGetAbility(out AbilityShopping _);
        bool hasWork = CharacterWorkRoleUtility.TryGetWork(
            actor,
            out AbilityWork work);
        DungeonStory.AI.AiCharacterDecisionSnapshot snapshot = new(
            AiDecisionSceneSnapshotFactory.CaptureId(actor),
            actor != null,
            hasShopping: hasShopping,
            hasWorkRole: hasWork,
            isOffDuty: hasWork && work.IsOffDuty,
            hungerUtility: actor != null
                ? CharacterNeedAiThresholds.GetRoutineUtility(
                    actor,
                    CharacterCondition.HUNGER)
                : 0f);
        return DungeonStory.AI.AIEat.CanStart(snapshot);
    }
}
