using UnityEngine;

public sealed class AIHaul : AIActionSet
{
    private static readonly CharacterAiActionDescriptor ActionDescriptor = new CharacterAiActionDescriptor(
        CharacterAiBranch.Work,
        "운반",
        CharacterAiActionTags.Work,
        "work:haul",
        "work:heavy-haul");

    public override CharacterAiActionDescriptor Descriptor => ActionDescriptor;
    public override bool RequiresDestination => false;
    public override bool IsContinuous => true;
    public override float MinimumDuration => 0.25f;
    public override int InterruptPriority => 42;

    public override float AdjustScore(CharacterActor actor, float baseScore)
    {
        CharacterAiDecisionContext context =
            CharacterAiDecisionContext.Capture(actor, CharacterAiBranch.Work);
        return AdjustScore(actor, in context, baseScore);
    }

    public override float AdjustScore(
        CharacterActor actor,
        in CharacterAiDecisionContext context,
        float baseScore)
    {
        AbilityHaul haul = AbilityHaul.Ensure(actor);
        if (haul == null)
        {
            return 0f;
        }

        // A restored pickup-committed delivery is already owned physical work.
        // It is resumed by the ordinary Brain -> AIHaul path after restore,
        // independent of whether autonomous hauling is currently enabled.
        if (haul.HasBoundDeliveryIntent)
        {
            if (!haul.CanStartHauling(out _))
            {
                return 0f;
            }
            return Mathf.Clamp01(Mathf.Max(baseScore, 0.98f));
        }

        bool autonomousEnabled = TryGetEnabledPriority(actor, out WorkPriorityLevel priority);
        if (!autonomousEnabled
            && !TryGetActiveEmergencySupportPriority(actor, haul, out priority))
            return 0f;

        // Disabled autonomous work cannot compete with recovery. Check its
        // priority before querying every reachable care facility.
        if (ShouldDeferForRoutineRecovery(actor))
            return 0f;
        if (autonomousEnabled && !haul.CanStartHauling(out _))
            return 0f;

        return ScorePriority(in context, baseScore, priority);
    }

    internal override float AdjustPreparedScore(CharacterActor actor, bool hasDecisionContext,
        in CharacterAiDecisionContext context, float baseScore)
    {
        AbilityHaul haul = actor != null ? actor.GetComponent<AbilityHaul>() : null;
        if (haul == null) return 0f;
        if (haul.HasBoundDeliveryIntent) return Mathf.Clamp01(Mathf.Max(baseScore, 0.98f));
        if (!CharacterWorkRoleUtility.TryGetWork(actor, out AbilityWork work) || work.WorkPriorities == null)
            return 0f;
        CharacterAiDecisionContext scoreContext = hasDecisionContext ? context
            : CharacterAiDecisionContext.Capture(actor, CharacterAiBranch.Work);
        return ScorePriority(in scoreContext, baseScore, work.WorkPriorities.GetPriority(BuiltInWorkTypeIds.Haul));
    }

    private static float ScorePriority(in CharacterAiDecisionContext context, float baseScore, WorkPriorityLevel priority)
    {
        float priorityWeight = priority switch
        {
            WorkPriorityLevel.Priority1 => 1f,
            WorkPriorityLevel.Priority2 => 0.78f,
            WorkPriorityLevel.Priority3 => 0.48f,
            _ => 0f
        };
        float loadWindow = Mathf.Lerp(1f, 0.72f, context.CarryLoad);
        float pressureBoost = Mathf.Lerp(1f, 1.24f, Mathf.Max(context.FoodStockPressure, context.WaterStockPressure));
        float pathStability = Mathf.Lerp(0.86f, 1.08f, context.PathConfidence);
        float failureDrag = Mathf.Lerp(1f, 0.78f, context.RecentFailurePressure);
        return Mathf.Clamp01(baseScore * priorityWeight * loadWindow * pressureBoost * pathStability * failureDrag);
    }

    public override bool CanStart(CharacterActor actor)
    {
        AbilityHaul haul = AbilityHaul.Ensure(actor);
        if (haul == null)
        {
            return false;
        }
        if (haul.HasBoundDeliveryIntent)
        {
            return haul.CanStartHauling(out _);
        }
        bool autonomousEnabled = TryGetEnabledPriority(actor, out _);
        if (!autonomousEnabled && !TryGetActiveEmergencySupportPriority(actor, haul, out _))
            return false;
        if (ShouldDeferForRoutineRecovery(actor))
            return false;
        return !autonomousEnabled || haul.CanStartHauling(out _);
    }

    public override bool CanContinue(CharacterActor actor, AIAction runningAction, out string stopReason)
    {
        stopReason = string.Empty;
        AbilityHaul haul = actor != null ? actor.GetComponent<AbilityHaul>() : null;
        return haul != null && haul.IsHauling;
    }

    public override bool CanInterrupt(CharacterActor actor, AIAction runningAction, out string interruptReason)
    {
        interruptReason = string.Empty;
        return false;
    }

    public override void Execute(CharacterActor actor)
    {
        AbilityHaul haul = AbilityHaul.Ensure(actor);
        if (haul == null)
        {
            return;
        }
        if (!haul.HasBoundDeliveryIntent && ShouldDeferForRoutineRecovery(actor))
        {
            actor.Brain?.RequestImmediateReplan(clearFailures: true);
            return;
        }
        if (haul.HasBoundDeliveryIntent
            || TryGetEnabledPriority(actor, out _))
        {
            haul.StartHauling();
            return;
        }

        haul.StartActiveEmergencySupportHauling(
            BuiltInWorkTypeIds.ThreatMitigation);
    }

    public override void OnStop(CharacterActor actor, AIAction runningAction, string reason)
    {
        actor?.GetComponent<AbilityHaul>()?.StopHaulingForReplan(reason);
    }

    internal static bool ShouldDeferForRoutineRecovery(CharacterActor actor)
    {
        if (!CharacterWorkRoleUtility.TryGetWork(actor, out AbilityWork work)
            || work.HasPrioritySuppressTarget || work.PriorityWorkTarget != null
            || work.HasEmergencyResponseWorkGateForDiagnostics)
            return false;

        // Read the same need and priority as ordinary work admission without
        // creating its recovery latch. An existing partial recovery stays first.
        if (!work.TryGetRoutineNeedForAdmission(out CharacterCondition condition))
            return false;
        FacilityRole role = condition switch {
            CharacterCondition.EXCRETION => FacilityRole.Toilet,
            CharacterCondition.HYGIENE => FacilityRole.Hygiene,
            CharacterCondition.HUNGER => FacilityRole.Meal,
            CharacterCondition.SLEEP => FacilityRole.Rest,
            _ => FacilityRole.None };
        if (role == FacilityRole.None) return false;

        // An incomplete index cannot establish that recovery is unavailable.
        // Let the scheduler publish it before committing new autonomous work.
        if (actor.Brain?.RequireFacilityCandidateCache().HasPendingIndexBuild == true)
            return true;

        // New autonomous work can wait for actual prepared recovery. Missing
        // supplies remain haulable, and existing delivery intents return first.
        return FacilityCandidateScorer.HasImmediateCandidate(actor, actor.Brain?.GetPathSearch(actor), role);
    }

    private static bool TryGetEnabledPriority(CharacterActor actor, out WorkPriorityLevel priority)
    {
        priority = WorkPriorityLevel.Off;
        if (actor == null
            || !actor.TryGetAbility(out AbilityWork work)
            || work.WorkPriorities == null)
        {
            return false;
        }

        // Emergency-response staffing suppresses only autonomous hauling.
        // Bound delivery intents return before this query and remain resumable.
        if (!work.IsWorkTypeAllowedByEmergencyResponseGate(BuiltInWorkTypeIds.Haul))
        {
            return false;
        }

        // A priority-work target is an explicit player command. AIHaul is a
        // separate autonomous work branch and must not become the score-based
        // fallback while the commanded AIWork candidate is waiting for its
        // path-search budget. Urgency still controls need/duty interruption;
        // it does not weaken ownership of the exact work command.
        if (work.PriorityWorkTarget != null)
        {
            return false;
        }

        priority = work.WorkPriorities.GetPriority(BuiltInWorkTypeIds.Haul);
        return priority != WorkPriorityLevel.Off;
    }

    private static bool TryGetActiveEmergencySupportPriority(
        CharacterActor actor,
        AbilityHaul haul,
        out WorkPriorityLevel priority)
    {
        priority = WorkPriorityLevel.Off;
        if (actor == null
            || haul == null
            || !actor.TryGetAbility(out AbilityWork work)
            || work.WorkPriorities == null
            || !work.HasEmergencyResponseWorkGateForDiagnostics
            || work.EmergencyResponseOnlyWorkTypeForDiagnostics
                != BuiltInWorkTypeIds.ThreatMitigation)
        {
            return false;
        }

        priority = work.WorkPriorities.GetPriority(BuiltInWorkTypeIds.Haul);
        return priority != WorkPriorityLevel.Off
            && haul.CanStartActiveEmergencySupportHauling(
                BuiltInWorkTypeIds.ThreatMitigation,
                out _);
    }
}
