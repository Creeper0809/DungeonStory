using System;
using System.Collections.Generic;
using DungeonStory.Foundation;
using UnityEngine;

[CreateAssetMenu(menuName = "DungeonStory/AI/Action/Facility Role", order = 0)]
public class AIFacilityRoleAction : AIActionSet
{
    private static readonly CharacterAiActionDescriptor ToiletDescriptor = new CharacterAiActionDescriptor(
        CharacterAiBranch.Toilet,
        "용변",
        CharacterAiActionTags.SelfCare);
    private static readonly CharacterAiActionDescriptor HygieneDescriptor = new CharacterAiActionDescriptor(
        CharacterAiBranch.Hygiene,
        "위생",
        CharacterAiActionTags.SelfCare);
    private static readonly CharacterAiActionDescriptor GenericDescriptor = new CharacterAiActionDescriptor(
        CharacterAiBranch.LeisureVisit,
        "시설 이용",
        CharacterAiActionTags.SelfCare);

    [ContentIdentity, SerializeField] private FacilityRole role;

    public override CharacterAiActionDescriptor Descriptor => role switch
    {
        FacilityRole.Toilet => ToiletDescriptor,
        FacilityRole.Hygiene => HygieneDescriptor,
        _ => GenericDescriptor
    };

    public override bool IsContinuous => true;
    public override float MinimumDuration => 0.5f;

    public FacilityRole Role
    {
        get => role;
        set => role = value;
    }

    public override bool CanStart(CharacterActor actor)
    {
        return CanUseVisitorAction(actor);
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

        if (RequiresReadyWater(actor) && runningAction.destination is Facility facility
            && !facility.IsActiveUser(actor.BuildingCharacterId))
        {
            if (!FacilityCandidateScorer.HasImmediateUseResources(actor, facility, out DomainFailure waterFailure))
            {
                stopReason = "Recovery facility visit cannot await water: " + DescribeWaterFailure(waterFailure);
                return false;
            }

            // Started includes travel and the admission queue. Preserve actual
            // users, but let an unadmitted visit replan when the existing need
            // forecast already permits urgent primitive care. Pending paths
            // remain pending in that shared eligibility policy.
            CharacterCondition condition = role == FacilityRole.Toilet
                ? CharacterCondition.EXCRETION : CharacterCondition.HYGIENE;
            // Bucket washing needs eligible physical water as well as an
            // urgent deadline. Keep this ready visit when no such water exists.
            if (AIPrimitiveSurvivalAction.CanUsePrimitiveFallback(actor, role, condition)
                && (role != FacilityRole.Hygiene
                    || actor.DeprivationQuery?.NeedsPrimitiveWash(actor, out _) == true))
            {
                stopReason = "Recovery facility visit cannot meet the critical need deadline.";
                return false;
            }
        }
        return true;
    }

    public override IReadOnlyList<BuildableObject> GetDestinationCandidates(
        CharacterActor actor,
        GridPathSearchResult searchResult)
    {
        if (actor == null || role == FacilityRole.None)
        {
            return Array.Empty<BuildableObject>();
        }

        List<BuildableObject> candidates = FacilityCandidateScorer.GetCandidates(actor, searchResult, role);
        if (RequiresReadyWater(actor))
            candidates.RemoveAll(building => !FacilityCandidateScorer.HasImmediateUseResources(actor, building));
        return candidates;
    }

    public override BuildableObject SelectDestination(
        CharacterActor actor,
        IReadOnlyList<BuildableObject> candidates)
    {
        return FacilityCandidateScorer.SelectBest(
            actor,
            candidates,
            role,
            null,
            FacilityScoringContext.RequireFromActor(actor),
            RequiresReadyWater(actor) ? building => FacilityCandidateScorer.HasImmediateUseResources(actor, building) : null);
    }

    public override bool TryResolveDestinationWithFailure(
        CharacterActor actor,
        GridPathSearchResult searchResult,
        out BuildableObject destination,
        out AIActionFailure failure)
    {
        bool requiresReadyWater = RequiresReadyWater(actor);
        FacilityScoringContext scoringContext = FacilityScoringContext.RequireFromActor(actor);
        if (FacilityCandidateScorer.TrySelectBestIncremental(
            actor,
            searchResult,
            role,
            scoringContext,
            requiresReadyWater ? building => FacilityCandidateScorer.HasImmediateUseResources(actor, building) : null,
            out destination,
            out bool pending))
        {
            failure = AIActionFailure.None;
            return true;
        }

        // Owned recovery must not reserve an unbounded water wait, but the
        // authored facility still needs its normal physical delivery request.
        if (requiresReadyWater && !pending)
        {
            bool hasSupplyTarget = FacilityCandidateScorer.TrySelectBestIncremental(
                actor, searchResult, role, scoringContext, out BuildableObject supplyTarget, out bool supplyPending);
            if (hasSupplyTarget && supplyTarget is Facility fixture)
            {
                bool requested = fixture.TryRequestWaterDependentUseSupply(actor.BuildingCharacterId, out DomainFailure supplyFailure);
                failure = AIActionFailure.Create(AIActionFailureKind.ResourceUnavailable,
                    requested ? "Facility water delivery is pending." : DescribeWaterFailure(supplyFailure), fixture);
                return false;
            }
            pending = supplyPending;
        }

        DungeonStory.AI.AiActionDecision decision =
            DungeonStory.AI.AIFacilityRoleAction.ResolveDestination(
                false,
                pending);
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

        // Selection and commit must use the same manual stock budget. Keep
        // the actual supply request even when a newly contended visit is rejected.
        if (RequiresReadyWater(actor) && destination is Facility recoveryFixture
            && !FacilityCandidateScorer.HasImmediateUseResources(actor, destination, out DomainFailure waterFailure))
        {
            bool requested = recoveryFixture.TryRequestWaterDependentUseSupply(actor.BuildingCharacterId,
                out DomainFailure requestFailure);
            failure = AIActionFailure.Create(AIActionFailureKind.ResourceUnavailable,
                DescribeWaterFailure(requested ? waterFailure : requestFailure), destination);
            return false;
        }

        if (TryReserveVisitWithinQueueBudget(actor, destination, out string failureReason))
        {
            if (destination is Facility facility
                && !facility.TryRequestWaterDependentUseSupply(new CharacterId(actor?.Identity?.PersistentId),
                    out DomainFailure supplyFailure))
            {
                destination.ReleaseVisitReservation(actor);
                failure = AIActionFailure.Create(AIActionFailureKind.ResourceUnavailable,
                    DescribeWaterFailure(supplyFailure), destination);
                return false;
            }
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

    private bool CanUseVisitorAction(CharacterActor actor)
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
            facilityNeed: GetOnDutySelfCareNeed(actor, role));
        return DungeonStory.AI.AIFacilityRoleAction.CanStart(snapshot);
    }

    private static float GetOnDutySelfCareNeed(CharacterActor actor, FacilityRole role)
    {
        return CharacterNeedAiThresholds.GetFacilityRoutineUtility(actor, role);
    }

    private bool RequiresReadyWater(CharacterActor actor) => role switch
    {
        FacilityRole.Toilet => RequiresPreparedRecovery(actor, CharacterCondition.EXCRETION),
        FacilityRole.Hygiene => RequiresPreparedRecovery(actor, CharacterCondition.HYGIENE),
        _ => false
    };

    private static bool RequiresPreparedRecovery(CharacterActor actor, CharacterCondition condition) =>
        CharacterNeedAiThresholds.IsEmergency(actor, condition)
        // Routine need selection can precede a work-recovery latch. Reuse
        // the existing utility, which also retains an owned partial recovery.
        || CharacterWorkRoleUtility.TryGetWork(actor, out _)
            && CharacterNeedAiThresholds.GetRoutineUtility(actor, condition) > 0f;

    private static string DescribeWaterFailure(DomainFailure failure) => failure.Parameters.Length == 0
        ? failure.Code.ToString()
        : failure.Code + ": " + string.Join(", ", failure.Parameters.ToArray());
}
