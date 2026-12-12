using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

[CreateAssetMenu(menuName = "DungeonStory/AI/Action/Wait", order = 0)]
public class AIWait : AIActionSet
{
    private static readonly CharacterAiActionDescriptor ActionDescriptor = new CharacterAiActionDescriptor(
        CharacterAiBranch.Wait,
        "대기",
        CharacterAiActionTags.Patience);

    public override CharacterAiActionDescriptor Descriptor => ActionDescriptor;
    [SerializeField] private float minDuration = 0.5f;
    [SerializeField] private float maxDuration = 1.2f;
    [SerializeField, Range(0f, 1f)] private float onDutyWorkAvailableScore = 0.15f;
    [SerializeField, Range(0f, 1f)] private float offDutyVisitAvailableScore = 0.1f;

    public override bool RequiresDestination => false;
    public override bool IsContinuous => true;

    public override bool CanContinue(
        CharacterActor actor,
        AIAction runningAction,
        out string stopReason)
    {
        stopReason = string.Empty;
        if (actor != null
            && actor.TryGetAbility(out AbilityMove move)
            && move.HasActiveMovementRoutineForDiagnostics)
        {
            return true;
        }

        stopReason = "The wait movement or timer is no longer active.";
        return false;
    }

    public override bool CanInterrupt(
        CharacterActor actor,
        AIAction runningAction,
        out string interruptReason)
    {
        // Idle movement may outlast the short wait timer while a path is
        // deferred. Ordinary self-care must not wait for a crisis to replace it.
        if (IdleBehaviorRunner.RequiresEnvironmentalShelter(actor))
        {
            bool sheltering = actor.TryGetAbility(out AbilityMove shelterMove)
                && shelterMove.IsEnvironmentalShelterMovement;
            interruptReason = sheltering ? string.Empty : "환경 위험으로 대기를 중단하고 피난합니다.";
            return !sheltering;
        }
        if (CharacterNeedAiThresholds.TryGetMostUrgentSurvivalRoutineNeed(
                actor, out CharacterCondition condition, out _, out _, out _))
        {
            interruptReason = $"Routine {condition} interrupts idle waiting.";
            return true;
        }
        if (CharacterNeedAiThresholds.GetRoutineUtility(actor, CharacterCondition.FUN) > 0f)
        {
            interruptReason = "Routine FUN interrupts idle waiting.";
            return true;
        }
        interruptReason = string.Empty;
        return false;
    }

    public override IReadOnlyCollection<string> GetSemanticTags(
        CharacterActor actor)
    {
        HashSet<string> tags = new(
            base.GetSemanticTags(actor),
            StringComparer.Ordinal);
        if (actor?.InjurySeverity > 0.001f)
            tags.Add("medical:rest-treatment");
        if (actor != null
            && actor.WorldRegistry != null
            && !actor.WorldRegistry.Characters.Any(other =>
                other != null
                && other != actor
                && !other.IsDead
                && Vector2Int.Distance(
                    actor.GetNowXY(),
                    other.GetNowXY()) <= 2f))
            tags.Add("rest:private");
        return tags;
    }

    public override void PrepareScoreContext(
        CharacterActor actor,
        in CharacterAiDecisionContext context)
    {
        if (actor != null && actor.TryGetAbility(out AbilityWork work))
        {
            work.SeedDecisionContext(in context);
        }
    }

    public override float AdjustScore(CharacterActor actor, float baseScore)
    {
        bool hasWork = CharacterWorkRoleUtility.TryGetWork(
            actor,
            out AbilityWork work);
        DungeonStory.AI.AiCharacterDecisionSnapshot snapshot = new(
            AiDecisionSceneSnapshotFactory.CaptureId(actor),
            actor != null,
            hasWorkRole: hasWork,
            isOffDuty: hasWork && work.IsOffDuty,
            workUtility: hasWork && !work.IsOffDuty
                ? work.GetAnyWorkUtilityScore(null)
                : 0f,
            hasOffDutyVisitCandidate: hasWork
                && work.IsOffDuty
                && HasOffDutyVisitCandidate(actor, null));
        return DungeonStory.AI.AIWait.AdjustScore(
            snapshot,
            baseScore,
            onDutyWorkAvailableScore,
            offDutyVisitAvailableScore);
    }

    public override bool CanStart(CharacterActor actor)
    {
        DungeonStory.AI.AiCharacterDecisionSnapshot snapshot =
            AiDecisionSceneSnapshotFactory.CaptureBase(actor);
        return DungeonStory.AI.AIWait.CanStart(snapshot);
    }

    public override void Execute(CharacterActor actor)
    {
        if (CharacterWorkRoleUtility.TryGetWork(actor, out AbilityWork work)
            && (work.IsOffDuty || work.ShouldUseRestProtection()))
        {
            float recovery = Mathf.Max(0f, work.RestRecoveryOnWait);
            work.RecoverOffDuty(recovery, recovery, recovery, 0f);
        }

        float minimumWait = Mathf.Max(0.75f, minDuration);
        float maximumWait = Mathf.Max(minimumWait, maxDuration);
        float duration = actor?.Brain != null
            ? actor.Brain.NextRandom(minimumWait, maximumWait)
            : minimumWait;
        bool shelterNeeded = IdleBehaviorRunner.RequiresEnvironmentalShelter(actor);
        bool survivalNeedDue = CharacterNeedAiThresholds
            .TryGetMostUrgentSurvivalRoutineNeed(
                actor,
                out CharacterCondition survivalCondition,
                out float survivalUtility,
                out float survivalValue,
                out float survivalThreshold);
        survivalNeedDue &= !shelterNeeded;
        string behaviorName;
        string failureReason;
        bool ranIdleBehavior = survivalNeedDue
            ? IdleBehaviorRunner.TryRunStatic(
                actor,
                duration,
                out behaviorName,
                out failureReason)
            : IdleBehaviorRunner.TryRunDefault(
                actor,
                duration,
                true,
                out behaviorName,
                out failureReason);
        if (!ranIdleBehavior
            && !shelterNeeded
            && !IdleBehaviorRunner.IsEnvironmentalShelterSelected(actor)
            && actor != null
            && actor.TryGetAbility(out AbilityMove deferredMove)
            && deferredMove.StartIdleWanderWithDeferredRecovery(
                duration,
                minDistance: 1,
                maxDistance: 6))
        {
            actor.Brain?.SetActionPhase(
                "Path search deferred",
                detail: "wait idle movement is using bounded deferred recovery");
            return;
        }
        if (ranIdleBehavior)
        {
            if (survivalNeedDue)
            {
                actor?.Brain?.SetActionPhase(
                    "생존 욕구 시설 대기",
                    detail: $"{survivalCondition}={survivalValue:0.###}/{survivalThreshold:0.###}; utility={survivalUtility:0.###}");
                return;
            }

            string phaseDetail = CharacterMoodImpulseUtility.ShouldPreferAutonomousIdle(actor, out string moodReason)
                ? moodReason
                : "다음 행동을 찾으며 움직이는 중";
            actor?.Brain?.SetActionPhase(behaviorName, detail: phaseDetail);
            return;
        }

        PublishDiagnostic(
            actor,
            CharacterAiDiagnosticTransition.IdleMovementUnavailable,
            "idle-movement-unavailable",
            failureReason);
        string idleFailure = failureReason;
        if (IdleBehaviorRunner.TryRunStatic(
            actor,
            duration,
            out behaviorName,
            out failureReason))
        {
            actor?.Brain?.SetActionPhase(shelterNeeded ? "피난 경로 없음" : "갈 곳 찾는 중",
                detail: shelterNeeded ? idleFailure : "이동 가능한 칸을 다시 확인하는 중");
            return;
        }

        PublishDiagnostic(
            actor,
            CharacterAiDiagnosticTransition.IdleBehaviorFailed,
            "idle-behavior-failed",
            failureReason);

        if (actor != null && actor.Brain != null)
        {
            AIBrain brain = actor.Brain;
            AIAction failedAction = brain.bestAction;
            brain.ReportRuntimeActionFailure(
                AIActionFailure.Create(
                    AIActionFailureKind.CannotStart,
                    $"idle-behavior-failed: {failureReason}",
                    failedAction?.destination),
                requestImmediateReplan: false);
            brain.EndExpectedAction(
                failedAction,
                CharacterAiActionTerminalKind.Failed,
                clearFailures: false);
        }
    }

    private static void PublishDiagnostic(
        CharacterActor actor,
        CharacterAiDiagnosticTransition transition,
        string reasonCode,
        string detail)
    {
        if (actor == null)
        {
            return;
        }

        actor.PublishAiDiagnostic(new CharacterAiDiagnosticEvent(
            actor,
            transition,
            reasonCode,
            detail));
    }

    private static bool HasOffDutyVisitCandidate(CharacterActor actor, GridPathSearchResult searchResult)
    {
        if (actor == null)
        {
            return false;
        }

        FacilityRole interestRoles = actor.TryGetAbility(out AbilityShopping shopping)
            ? shopping.GetInterestRoles()
            : CharacterVisitPolicy.CustomerInterestRoles;
        return FacilityCandidateScorer.HasCandidate(actor, searchResult, FacilityRole.Meal)
            || FacilityCandidateScorer.HasCandidate(actor, searchResult, FacilityRole.Rest)
            || FacilityCandidateScorer.HasCandidate(actor, searchResult, interestRoles);
    }
}
