using System;
using System.Collections.Generic;
using DungeonStory.Foundation;
using UnityEngine;

public sealed class WorkOrderExecutionServices
{
    public WorkOrderExecutionServices(
        IWorkforceReplanService workforce,
        IGameClock gameClock,
        IUiClock uiClock,
        IDungeonDebugRuleQuery debugRules)
    {
        Workforce = workforce ?? throw new ArgumentNullException(nameof(workforce));
        GameClock = gameClock ?? throw new ArgumentNullException(nameof(gameClock));
        UiClock = uiClock ?? throw new ArgumentNullException(nameof(uiClock));
        DebugRules = debugRules ?? throw new ArgumentNullException(nameof(debugRules));
    }

    public IWorkforceReplanService Workforce { get; }
    public IGameClock GameClock { get; }
    public IUiClock UiClock { get; }
    public IDungeonDebugRuleQuery DebugRules { get; }
}

public interface IWorkforceReplanService : IBuildingWorkforceReplanPort
{
    void RequestOneWorkerToReplanFor(
        WorkTypeId workTypeId,
        bool clearFailures = true,
        bool forceInterrupt = false);
    void RequestOneHaulerToReplan(
        bool clearFailures = true,
        bool forceInterrupt = false,
        CharacterId protectedCharacterId = default,
        bool forcePriorityWakeFanout = false);
}

public sealed class DungeonWorkforceReplanService : IWorkforceReplanService
{
    private static readonly Unity.Profiling.ProfilerMarker HaulWakeMarker = new("Workforce.HaulWake.Request");
    private readonly ICharacterWorldQuery characterWorld;
    private readonly IFacilityCandidateCache facilityCandidateCache;
    private readonly IWorldItemHaulPlanningService haulPlanningService;

    public string LastHaulReplanDetail { get; private set; } = "not-requested";

    public DungeonWorkforceReplanService(
        ICharacterWorldQuery characterWorld,
        IFacilityCandidateCache facilityCandidateCache,
        IWorldItemHaulPlanningService haulPlanningService)
    {
        this.characterWorld = characterWorld
            ?? throw new ArgumentNullException(nameof(characterWorld));
        this.facilityCandidateCache = facilityCandidateCache;
        this.haulPlanningService = haulPlanningService;
    }

    public void RequestIdleWorkersToReplan(bool clearFailures = true)
    {
        if (!Application.isPlaying)
        {
            return;
        }

        foreach (CharacterActor actor in characterWorld.Characters)
        {
            if (actor == null
                || actor.Brain == null
                || !actor.CanRunAi
                || !CharacterWorkRoleUtility.TryGetWork(
                    actor,
                    out AbilityWork work))
            {
                continue;
            }

            AIBrain brain = work.WorkerActor?.Brain;
            if (brain?.IsExternallyDrivenActionActive == true)
            {
                continue;
            }

            if (work.isWorking)
            {
                brain?.InvalidateQueuedActionForNextDecision();
                continue;
            }

            if (ShouldPreserveRunningNonWorkAction(work, brain, forceInterrupt: false))
            {
                brain.InvalidateQueuedActionForNextDecision();
                continue;
            }

            brain?.RequestWorkAvailabilityRefresh(clearFailures);
        }
    }

    public void RequestOneWorkerToReplanFor(
        WorkTypeId workTypeId,
        bool clearFailures = true,
        bool forceInterrupt = false)
    {
        if (!Application.isPlaying
            || !WorkTypeCatalog.TryGet(workTypeId, out WorkTypeDefinition requestedDefinition))
        {
            return;
        }

        WorkTypeId requestedWorkTypeId = requestedDefinition.WorkTypeId;
        facilityCandidateCache?.MarkDynamicStateDirty();
        AbilityWork selectedWork = null;
        WorkTargetCandidate selectedCandidate = default;
        foreach (CharacterActor actor in characterWorld.Characters)
        {
            if (!CharacterWorkRoleUtility.TryGetWork(actor, out AbilityWork work)
                || actor == null
                || actor.Brain == null
                || !actor.CanRunAi)
            {
                continue;
            }

            if (actor.Brain.IsExternallyDrivenActionActive)
            {
                continue;
            }

            if (ShouldPreserveRunningNonWorkAction(work, actor.Brain, forceInterrupt))
            {
                continue;
            }

            WorkTypeId assignedWorkTypeId = work.AssignedWorkTypeId;
            if (work.IsOffDuty
                || !work.WorkPriorities.IsEnabled(requestedWorkTypeId))
            {
                continue;
            }

            if (assignedWorkTypeId == requestedWorkTypeId && work.isWorking)
            {
                continue;
            }

            if (!work.CanStartWorkAction(requestedWorkTypeId, null)
                || !work.TryGetBestWorkCandidate(
                    requestedWorkTypeId,
                    null,
                    out WorkTargetCandidate candidate))
            {
                continue;
            }

            WorkPriorityLevel requestedPriority =
                work.WorkPriorities.GetPriority(requestedWorkTypeId);
            WorkPriorityLevel currentPriority = assignedWorkTypeId.IsValid
                ? work.WorkPriorities.GetPriority(assignedWorkTypeId)
                : WorkPriorityLevel.Off;
            bool canReplaceCurrent = forceInterrupt
                || !work.isWorking
                || currentPriority == WorkPriorityLevel.Off
                || requestedPriority <= currentPriority;
            if (!canReplaceCurrent)
            {
                continue;
            }

            if (selectedWork == null
                || (selectedWork.isWorking && !work.isWorking)
                || (selectedWork.isWorking == work.isWorking
                    && candidate.Score > selectedCandidate.Score))
            {
                selectedWork = work;
                selectedCandidate = candidate;
            }
        }

        if (selectedWork == null)
        {
            return;
        }

        AIBrain selectedBrain = selectedWork.WorkerActor.Brain;
        selectedBrain.PreferWorkActionOnNextDecision(
            requestedWorkTypeId,
            persistenceSeconds: 600f);
        if (selectedBrain.HasRunningAction)
        {
            selectedBrain.StopCurrentActionForReplan(
                $"{requestedDefinition.DisplayName} 작업 시작");
        }

        selectedBrain.RequestImmediateReplan(clearFailures);
    }

    public void RequestOneHaulerToReplan(
        bool clearFailures = true,
        bool forceInterrupt = false,
        CharacterId protectedCharacterId = default,
        bool forcePriorityWakeFanout = false)
    {
        using var profile = HaulWakeMarker.Auto();
        RequestOneHaulerToReplanCore(clearFailures, forceInterrupt,
            protectedCharacterId, forcePriorityWakeFanout,
            allowPriorityPreviewDeferral: true);
    }

    private void RequestOneHaulerToReplanCore(
        bool clearFailures,
        bool forceInterrupt,
        CharacterId protectedCharacterId,
        bool forcePriorityWakeFanout,
        bool allowPriorityPreviewDeferral)
    {
        LastHaulReplanDetail =
            $"requested:playing={Application.isPlaying}:forceInterrupt={forceInterrupt}:"
            + $"clearFailures={clearFailures}:protected={protectedCharacterId.Value}:"
            + $"priorityWakeFanout={forcePriorityWakeFanout}";
        if (!Application.isPlaying)
        {
            LastHaulReplanDetail += ":result=not-playing";
            return;
        }

        // Successful forced fanout uses the eligible cohort, not the ranked
        // path previews. Compute those only if no actor accepts the fanout.
        bool deferPriorityPreviews = allowPriorityPreviewDeferral
            && forcePriorityWakeFanout
            && haulPlanningService?.HasPendingPriorityWork == true;
        LastHaulReplanDetail += $":priorityPreviewDeferred={deferPriorityPreviews}";
        AbilityWork selectedWork = null;
        bool selectedCanInterrupt = false;
        bool selectedIsProtected = true;
        bool selectedHasUrgentSurvivalNeed = true;
        bool selectedHasPriorityPlan = false;
        string selectedPriorityDestination = string.Empty;
        List<(AbilityWork Work, bool CanInterrupt)> priorityWakeCandidates = new();
        int observedActors = 0;
        int eligibleActors = 0;
        int priorityPreviews = 0;
        int missingWorkOrBrain = 0;
        int cannotRunAi = 0;
        int externalOwners = 0;
        int preservedActions = 0;
        int offDuty = 0;
        int haulDisabled = 0;
        foreach (CharacterActor actor in characterWorld.Characters)
        {
            observedActors++;
            if (actor == null
                || !CharacterWorkRoleUtility.TryGetWork(actor, out AbilityWork work)
                || actor.Brain == null)
            {
                missingWorkOrBrain++;
                continue;
            }
            if (!actor.CanRunAi)
            {
                cannotRunAi++;
                continue;
            }
            if (actor.Brain.IsExternallyDrivenActionActive)
            {
                externalOwners++;
                continue;
            }
            // Finish admitted self-care and routes already supplying a facility.
            // Approaching visits and generic warehouse collection may still yield;
            // exact commands and emergency staffing retain interruption authority.
            if (actor.Brain.HasRunningAction
                && ((actor.Brain.bestAction?.actionset is AIHaul
                        && actor.GetComponent<AbilityHaul>()?.IsExecutingFacilityDelivery == true)
                    || (actor.Brain.bestAction?.actionset?.HasSemanticTag(
                            CharacterAiActionTags.SelfCare) == true
                        && actor.Brain.bestAction.destination is Facility careFacility
                        && careFacility.IsActiveUser(actor.BuildingCharacterId)))
                && !work.HasPrioritySuppressTarget && work.PriorityWorkTarget == null
                && !work.HasEmergencyResponseWorkGateForDiagnostics)
            {
                preservedActions++;
                continue;
            }
            if (ShouldPreserveRunningNonWorkAction(work, actor.Brain, forceInterrupt))
            {
                preservedActions++;
                continue;
            }
            if (work.IsOffDuty)
            {
                offDuty++;
                continue;
            }
            if (!work.WorkPriorities.IsEnabled(BuiltInWorkTypeIds.Haul))
            {
                haulDisabled++;
                continue;
            }

            WorkPriorityLevel requestedPriority =
                work.WorkPriorities.GetPriority(BuiltInWorkTypeIds.Haul);
            WorkTypeId assignedWorkTypeId = work.AssignedWorkTypeId;
            WorkPriorityLevel currentPriority = assignedWorkTypeId.IsValid
                ? work.WorkPriorities.GetPriority(assignedWorkTypeId)
                : WorkPriorityLevel.Off;
            bool canInterrupt = forceInterrupt
                || !work.isWorking
                || currentPriority == WorkPriorityLevel.Off
                || requestedPriority <= currentPriority;
            bool isProtected = protectedCharacterId.IsValid
                && CharacterPersistentIdentity.Require(actor).Equals(
                    protectedCharacterId);
            if (deferPriorityPreviews)
            {
                // Forced fanout consumes at most three accepted workers. Defer
                // the expensive recovery query until each candidate is needed;
                // the ranked retry below still checks the full eligible set.
                if (canInterrupt && !isProtected)
                    priorityWakeCandidates.Add((work, canInterrupt));
                continue;
            }

            // A supply hint cannot start fresh hauling while the same action
            // policy defers recovery or awaits its facility index. Keep pending
            // selection or approach intact. Existing cargo keeps its resume path.
            if (actor.GetComponent<AbilityHaul>()?.HasBoundDeliveryIntent != true
                && AIHaul.ShouldDeferForRoutineRecovery(actor))
            {
                preservedActions++;
                continue;
            }

            eligibleActors++;
            bool hasUrgentSurvivalNeed = HasUrgentSurvivalNeed(actor);
            string priorityDestination = string.Empty;
            bool hasPriorityPlan = false;
            if (haulPlanningService != null && !deferPriorityPreviews)
            {
                priorityPreviews++;
                hasPriorityPlan = haulPlanningService.TryPreviewPriorityDestination(actor, out priorityDestination);
            }
            if (!hasUrgentSurvivalNeed && !isProtected)
            {
                priorityWakeCandidates.Add((work, canInterrupt));
            }
            if (selectedWork == null
                || (hasPriorityPlan && !selectedHasPriorityPlan)
                || (hasPriorityPlan == selectedHasPriorityPlan
                    && ((!isProtected && selectedIsProtected)
                        || (isProtected == selectedIsProtected
                            && !hasUrgentSurvivalNeed
                            && selectedHasUrgentSurvivalNeed)
                        || (isProtected == selectedIsProtected
                            && hasUrgentSurvivalNeed == selectedHasUrgentSurvivalNeed
                            && canInterrupt && !selectedCanInterrupt)
                        || (isProtected == selectedIsProtected
                            && hasUrgentSurvivalNeed == selectedHasUrgentSurvivalNeed
                            && canInterrupt == selectedCanInterrupt
                            && selectedWork.isWorking && !work.isWorking)
                        || (isProtected == selectedIsProtected
                            && hasUrgentSurvivalNeed == selectedHasUrgentSurvivalNeed
                            && canInterrupt == selectedCanInterrupt
                            && selectedWork.isWorking == work.isWorking
                            && requestedPriority
                                < selectedWork.WorkPriorities.GetPriority(
                                    BuiltInWorkTypeIds.Haul)))))
            {
                selectedWork = work;
                selectedCanInterrupt = canInterrupt;
                selectedIsProtected = isProtected;
                selectedHasUrgentSurvivalNeed = hasUrgentSurvivalNeed;
                selectedHasPriorityPlan = hasPriorityPlan;
                selectedPriorityDestination = priorityDestination;
                // This is the maximum rank in the comparison above. Equal
                // later candidates retain the first selection; no further
                // preview can improve it. Forced fanout still needs its cohort.
                if (!forcePriorityWakeFanout && hasPriorityPlan
                    && !isProtected && !hasUrgentSurvivalNeed && !work.isWorking
                    && requestedPriority == WorkPriorityLevel.Priority1)
                    break;
            }
        }
        LastHaulReplanDetail += $":priorityPreviews={priorityPreviews}";

        // The path broker may defer every read-only preview in the exact frame
        // that a newly routed priority stack wakes the workforce. It can also
        // publish the priority preview for only the hungry/thirsty consumer
        // while the non-urgent haulers are still deferred. Selecting that actor
        // makes survival arbitration correctly beat hauling, while unrelated
        // workers remain asleep. Wake the bounded non-urgent cohort in either
        // boundary; the first actor whose path snapshot completes reserves the
        // exact stack and the others naturally observe it as unavailable.
        if (haulPlanningService?.HasPendingPriorityWork == true
            && (forcePriorityWakeFanout
                || !selectedHasPriorityPlan
                || selectedHasUrgentSurvivalNeed
                || selectedIsProtected))
        {
            int dispatched = 0;
            List<string> dispatchedIds = new();
            foreach ((AbilityWork work, bool canInterrupt) in priorityWakeCandidates)
            {
                // Liveness-critical physical deliveries may wake a bounded
                // cohort. Quantity reservation remains the single pickup
                // authority, while independent path searches prevent one
                // deferred broker continuation from stalling the service.
                if (forcePriorityWakeFanout && dispatched >= 3)
                {
                    break;
                }
                if (!canInterrupt || work?.WorkerActor?.Brain == null)
                {
                    continue;
                }

                if (deferPriorityPreviews)
                {
                    CharacterActor actor = work.WorkerActor;
                    if (HasUrgentSurvivalNeed(actor))
                        continue;
                    if (actor.GetComponent<AbilityHaul>()?.HasBoundDeliveryIntent != true
                        && AIHaul.ShouldDeferForRoutineRecovery(actor))
                    {
                        preservedActions++;
                        continue;
                    }
                    eligibleActors++;
                }

                AIBrain brain = work.WorkerActor.Brain;
                if (!brain.PreferActionOnNextDecision<AIHaul>(
                        persistenceSeconds: 600f))
                {
                    brain.UseStaffWorkActions();
                    if (!brain.PreferActionOnNextDecision<AIHaul>(
                            persistenceSeconds: 600f))
                    {
                        continue;
                    }
                }
                if (!TryYieldGenericCargoForPrioritySupply(work, forceInterrupt, out string yieldFailure))
                {
                    LastHaulReplanDetail += ":generic-cargo-yield-failed=" + yieldFailure;
                    continue;
                }
                if (brain.HasRunningAction)
                {
                    brain.StopCurrentActionForReplan("우선 운반 경로 준비");
                }
                brain.RequestImmediateReplan(clearFailures);
                dispatched++;
                dispatchedIds.Add(
                    CharacterPersistentIdentity.Require(work.WorkerActor).Value);
            }

            if (dispatched > 0)
            {
                LastHaulReplanDetail +=
                    $":observed={observedActors}:eligible={eligibleActors}:"
                    + $"priorityPathFanout={dispatched}:"
                    + $"actors={string.Join(",", dispatchedIds)}:"
                    + "result=priority-path-deferred-dispatched";
                return;
            }
        }

        if (deferPriorityPreviews)
        {
            // Preserve the original ranked behavior when fanout cannot dispatch.
            // Disabling deferral bounds this retry to one additional scan.
            RequestOneHaulerToReplanCore(clearFailures, forceInterrupt,
                protectedCharacterId, forcePriorityWakeFanout,
                allowPriorityPreviewDeferral: false);
            LastHaulReplanDetail += ":previewDeferralRetry=true";
            return;
        }

        if (selectedWork == null)
        {
            LastHaulReplanDetail +=
                $":observed={observedActors}:eligible={eligibleActors}:"
                + $"missingWorkOrBrain={missingWorkOrBrain}:cannotRunAi={cannotRunAi}:"
                + $"external={externalOwners}:preserved={preservedActions}:"
                + $"offDuty={offDuty}:haulDisabled={haulDisabled}:result=no-candidate";
            return;
        }

        AIBrain selectedBrain = selectedWork.WorkerActor.Brain;
        if (!selectedBrain.PreferActionOnNextDecision<AIHaul>(
                persistenceSeconds: 600f))
        {
            selectedBrain.UseStaffWorkActions();
            if (!selectedBrain.PreferActionOnNextDecision<AIHaul>(
                    persistenceSeconds: 600f))
            {
                LastHaulReplanDetail +=
                    $":observed={observedActors}:eligible={eligibleActors}:"
                    + $"selected={CharacterPersistentIdentity.Require(selectedWork.WorkerActor).Value}:"
                    + $"protected={selectedIsProtected}:"
                    + $"urgentSurvival={selectedHasUrgentSurvivalNeed}:"
                    + "result=aihaul-action-missing";
                return;
            }
        }

        if (!selectedCanInterrupt)
        {
            LastHaulReplanDetail +=
                $":observed={observedActors}:eligible={eligibleActors}:"
                + $"selected={CharacterPersistentIdentity.Require(selectedWork.WorkerActor).Value}:"
                + $"protected={selectedIsProtected}:"
                + $"urgentSurvival={selectedHasUrgentSurvivalNeed}:"
                + $"running={selectedBrain.HasRunningAction}:result=not-interruptible";
            return;
        }

        if (!TryYieldGenericCargoForPrioritySupply(selectedWork, forceInterrupt, out string selectedYieldFailure))
        {
            LastHaulReplanDetail += ":result=generic-cargo-yield-failed:" + selectedYieldFailure;
            return;
        }
        if (selectedBrain.HasRunningAction)
        {
            selectedBrain.StopCurrentActionForReplan("공사 자재 운반 시작");
        }

        selectedBrain.RequestImmediateReplan(clearFailures);
        LastHaulReplanDetail +=
            $":observed={observedActors}:eligible={eligibleActors}:"
            + $"selected={CharacterPersistentIdentity.Require(selectedWork.WorkerActor).Value}:"
            + $"protected={selectedIsProtected}:"
            + $"urgentSurvival={selectedHasUrgentSurvivalNeed}:"
            + $"priorityPlan={selectedHasPriorityPlan}:"
            + $"destination={selectedPriorityDestination}:"
            + $"running={selectedBrain.HasRunningAction}:"
            + $"preferred={selectedBrain.IsActionPreferredForNextDecision<AIHaul>()}:"
            + "result=dispatched";
    }

    private bool TryYieldGenericCargoForPrioritySupply(
        AbilityWork work, bool forceInterrupt, out string failureReason)
    {
        failureReason = string.Empty;
        if (!forceInterrupt || haulPlanningService?.HasPendingPriorityWork != true
            || work == null || work.HasPrioritySuppressTarget || work.PriorityWorkTarget != null
            || work.HasEmergencyResponseWorkGateForDiagnostics
            || work.WorkerActor?.Brain?.bestAction?.actionset is not AIHaul)
            return true;

        AbilityHaul haul = work.WorkerActor.GetComponent<AbilityHaul>();
        if (haul?.IsExecutingNonPriorityWarehouseDelivery != true)
            return true;

        // Retaining this plan would immediately resume the superseded warehouse
        // delivery ahead of the new supply. Use the existing atomic recovery
        // drop; a failure leaves its authority intact and is reported above.
        return haul.TryStopHauling("우선 물자 공급으로 창고 운반 양보",
            HaulInterruptionDisposition.ReleaseUnpickedAndDropCarriedAtActor, out failureReason);
    }

    private static bool HasUrgentSurvivalNeed(CharacterActor actor)
    {
        return CharacterNeedAiThresholds.IsEmergencyOrImminentPhysicalHarm(
                actor,
                CharacterCondition.HUNGER)
            || CharacterNeedAiThresholds.IsEmergencyOrImminentPhysicalHarm(
                actor,
                CharacterCondition.THIRST)
            || CharacterNeedAiThresholds.IsEmergency(
                actor,
                CharacterCondition.SLEEP)
            || CharacterNeedAiThresholds.IsEmergency(
                actor,
                CharacterCondition.EXCRETION)
            || CharacterNeedAiThresholds.IsEmergency(
                actor,
                CharacterCondition.HYGIENE);
    }

    public static bool ShouldPreserveRunningNonWorkAction(
        AbilityWork work,
        AIBrain brain,
        bool forceInterrupt)
    {
        // A non-forced workforce notification is a wake-up hint, never an
        // interruption authority. This also protects the one-frame work
        // finalization boundary where AbilityWork.isWorking has cleared but
        // the current AI action has not yet completed. Only callers that
        // explicitly opt into forceInterrupt may replace a running action.
        return !forceInterrupt
            && work != null
            && brain?.HasRunningAction == true;
    }
}
