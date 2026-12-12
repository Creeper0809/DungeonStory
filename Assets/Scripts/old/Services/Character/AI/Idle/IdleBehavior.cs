using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.Foundation;
using UnityEngine;

public interface IIdleBehavior
{
    string DisplayName { get; }
    bool UsesMovement { get; }
    bool CanRun(CharacterActor actor);
    bool TryRun(CharacterActor actor, float duration, out string failureReason);
}

public sealed class StaffWanderIdleBehavior : IIdleBehavior
{
    public string DisplayName => "주변 배회";
    public bool UsesMovement => true;

    public bool CanRun(CharacterActor actor)
    {
        return actor != null && actor.TryGetAbility(out AbilityMove _);
    }

    public bool TryRun(CharacterActor actor, float duration, out string failureReason)
    {
        failureReason = string.Empty;
        if (!CanRun(actor))
        {
            failureReason = "던전 배회 조건 불만족";
            return false;
        }

        AbilityMove move = actor.GetAbility<AbilityMove>();
        if (move != null && move.StartIdleWanderWithDeferredRecovery(duration))
        {
            return true;
        }

        failureReason = "던전 배회 위치 없음";
        return false;
    }
}

public sealed class StaticWaitIdleBehavior : IIdleBehavior
{
    public string DisplayName => "제자리 대기";
    public bool UsesMovement => false;

    public bool CanRun(CharacterActor actor)
    {
        return actor != null && actor.TryGetAbility(out AbilityMove _);
    }

    public bool TryRun(CharacterActor actor, float duration, out string failureReason)
    {
        failureReason = string.Empty;
        if (!CanRun(actor))
        {
            failureReason = "이동 능력 없음";
            return false;
        }

        actor.GetAbility<AbilityMove>().StartWait(duration);
        return true;
    }
}

public sealed class QueueWaitIdleBehavior : IIdleBehavior
{
    public string DisplayName => "줄 서는 중";
    public bool UsesMovement => false;

    public bool CanRun(CharacterActor actor)
    {
        return actor != null && actor.TryGetAbility(out AbilityMove _);
    }

    public bool TryRun(CharacterActor actor, float duration, out string failureReason)
    {
        failureReason = string.Empty;
        if (!CanRun(actor))
        {
            failureReason = "줄 서기 조건 불만족";
            return false;
        }

        actor.GetAbility<AbilityMove>().StartWait(Mathf.Clamp(duration, 0.5f, 1.6f));
        return true;
    }
}

public sealed class InspectFacilityIdleBehavior : IIdleBehavior
{
    public string DisplayName => "주변 살피기";
    public bool UsesMovement => true;

    public bool CanRun(CharacterActor actor)
    {
        return actor != null && actor.TryGetAbility(out AbilityMove _);
    }

    public bool TryRun(CharacterActor actor, float duration, out string failureReason)
    {
        failureReason = string.Empty;
        if (!CanRun(actor))
        {
            failureReason = "살펴볼 여유 없음";
            return false;
        }

        AbilityMove move = actor.GetAbility<AbilityMove>();
        if (move != null && move.StartIdleWanderWithDeferredRecovery(
                Mathf.Clamp(duration, 0.6f, 1.4f),
                1,
                3))
        {
            return true;
        }

        failureReason = "살펴볼 수 있는 주변 칸 없음";
        return false;
    }
}

public sealed class ShortChatIdleBehavior : IIdleBehavior
{
    public string DisplayName => "짧은 대화";
    public bool UsesMovement => false;

    internal static bool HasPreferredIdentitySocialBehavior(
        CharacterActor actor) =>
        HasBehavior(actor, "social:reconcile")
        || HasBehavior(actor, "social:encourage")
        || HasBehavior(actor, "social:formal-etiquette");

    public bool CanRun(CharacterActor actor)
    {
        CharacterAiWorldSignalSnapshot signals = actor?.WorldSignalQuery?.Capture(
                actor,
                CharacterAiBranch.Idle)
            ?? CharacterAiWorldSignalSnapshot.Neutral;
        return actor != null
            && signals.NearbyCharacters > 0
            && actor.TryGetAbility(out AbilityMove _);
    }

    public bool TryRun(CharacterActor actor, float duration, out string failureReason)
    {
        failureReason = string.Empty;
        if (!CanRun(actor))
        {
            failureReason = "대화할 상대 없음";
            return false;
        }

        CharacterActor target = SelectTarget(actor);
        if (target == null)
        {
            failureReason = "대화할 실제 상대 없음";
            return false;
        }

        bool reconcile = HasBehavior(actor, "social:reconcile")
            && (actor.SocialMemory?.GetRelationshipSentiment(target) ?? 0f) < 0f;
        bool encourage = !reconcile
            && HasBehavior(actor, "social:encourage")
            && (target.Stats?.Mood ?? 100f) < 55f;
        bool formal = !reconcile
            && !encourage
            && HasBehavior(actor, "social:formal-etiquette")
            && target.Identity?.IsOwner == true;

        if (reconcile)
        {
            if (!TryRunInteraction(
                    actor,
                    target,
                    "social:reconcile",
                    out failureReason))
                return false;
        }
        else if (encourage)
        {
            if (!TryRunInteraction(
                    actor,
                    target,
                    "social:encourage",
                    out failureReason))
                return false;
        }
        else if (formal)
        {
            if (!TryRunInteraction(
                    actor,
                    target,
                    "social:formal-etiquette",
                    out failureReason))
                return false;
        }

        actor.GetAbility<AbilityMove>().StartWait(Mathf.Clamp(duration, 0.7f, 1.8f));
        return true;
    }

    internal static bool TryRunInteraction(
        CharacterActor actor,
        CharacterActor target,
        string behaviorId,
        out string failureReason)
    {
        IIdleSocialInteractionCommand command =
            actor?.IdleSocialInteractionCommand;
        if (command == null)
        {
            failureReason = "자율 사회 행동 원장 서비스가 없습니다.";
            return false;
        }
        return command.TryExecute(
            actor,
            target,
            behaviorId,
            out failureReason);
    }

    private static CharacterActor SelectTarget(CharacterActor actor)
    {
        if (actor?.WorldRegistry == null)
            return null;

        CharacterActor[] nearby = actor.WorldRegistry.Characters
            .Where(candidate => candidate != null
                && candidate != actor
                && !candidate.IsDead
                && Vector2Int.Distance(
                    actor.GetNowXY(),
                    candidate.GetNowXY()) <= 3f)
            .OrderBy(candidate => candidate.Identity?.PersistentId,
                StringComparer.Ordinal)
            .ToArray();
        if (nearby.Length == 0)
            return null;

        if (HasBehavior(actor, "social:reconcile"))
        {
            CharacterActor strained = nearby
                .Where(candidate => (actor.SocialMemory?
                    .GetRelationshipSentiment(candidate) ?? 0f) < 0f)
                .OrderBy(candidate => actor.SocialMemory?
                    .GetRelationshipSentiment(candidate) ?? 0f)
                .FirstOrDefault();
            if (strained != null)
                return strained;
        }
        if (HasBehavior(actor, "social:encourage"))
        {
            CharacterActor discouraged = nearby
                .Where(candidate => (candidate.Stats?.Mood ?? 100f) < 55f)
                .OrderBy(candidate => candidate.Stats?.Mood ?? 100f)
                .FirstOrDefault();
            if (discouraged != null)
                return discouraged;
        }
        if (HasBehavior(actor, "social:formal-etiquette"))
        {
            CharacterActor owner = nearby
                .FirstOrDefault(candidate => candidate.Identity?.IsOwner == true);
            if (owner != null)
                return owner;
        }
        return nearby[0];
    }

    private static bool HasBehavior(CharacterActor actor, string behaviorTag) =>
        (actor?.Progression?.ResolveSelectedTraits()
            ?? Array.Empty<CharacterTraitSO>())
        .Where(trait => trait != null)
        .SelectMany(trait => trait.identityRules
            ?? new List<CharacterIdentityRule>())
        .OfType<BehaviorUtilityRule>()
        .Any(rule => string.Equals(
            rule.behaviorTag,
            behaviorTag,
            StringComparison.Ordinal));
}

public sealed class ShelterFromWeatherIdleBehavior : IIdleBehavior
{
    public string DisplayName => "날씨 피하기";
    public bool UsesMovement => true;

    public bool CanRun(CharacterActor actor)
    {
        CharacterAiWorldSignalSnapshot signals = actor?.WorldSignalQuery?.Capture(
                actor,
                CharacterAiBranch.Idle)
            ?? CharacterAiWorldSignalSnapshot.Neutral;
        return actor != null
            && (IdleBehaviorRunner.RequiresEnvironmentalShelter(actor)
                || signals.WeatherPressure >= CharacterAiNaturalnessSettingsResolver.Require(actor).ShelterWeatherThreshold)
            && actor.TryGetAbility(out AbilityMove _);
    }

    public bool TryRun(CharacterActor actor, float duration, out string failureReason)
    {
        failureReason = string.Empty;
        if (!CanRun(actor))
        {
            failureReason = "피할 날씨 아님";
            return false;
        }

        if (actor.EnvironmentWorkPolicy == null || !actor.TryGetGrid(out Grid grid))
        {
            failureReason = "피난 환경 조회 또는 그리드가 없습니다.";
            return false;
        }
        if (!actor.EnvironmentWorkPolicy.TryFindEvacuationCell(actor, grid,
                out Vector2Int destination, out bool fullySafe, out DomainFailure failure))
        {
            failureReason = failure.ToString();
            return false;
        }
        if (!fullySafe && destination == actor.GetNowXY())
        {
            failureReason = "도달 가능한 안전 지점이나 현재보다 위험이 낮은 피난 지점이 없습니다.";
            return false;
        }
        return actor.GetAbility<AbilityMove>().TryStartEnvironmentalShelterMove(
            destination, Mathf.Clamp(duration, 0.8f, 2f), out failureReason);
    }
}

public sealed class StepAsideIdleBehavior : IIdleBehavior
{
    public string DisplayName => "길 비켜주기";
    public bool UsesMovement => true;

    public bool CanRun(CharacterActor actor)
    {
        return actor != null && actor.TryGetAbility(out AbilityMove _);
    }

    public bool TryRun(CharacterActor actor, float duration, out string failureReason)
    {
        failureReason = string.Empty;
        if (!CanRun(actor))
        {
            failureReason = "비켜설 수 없음";
            return false;
        }

        AbilityMove move = actor.GetAbility<AbilityMove>();
        if (move != null && move.StartIdleWanderWithDeferredRecovery(
                Mathf.Clamp(duration, 0.5f, 1.2f),
                minDistance: 1,
                maxDistance: 3))
        {
            // A deferred path request owns this action until bounded recovery
            // succeeds or emits PathSearchStarved.  Starting a wait here as
            // well would orphan that retry lifecycle outside the Wait action.
            return true;
        }

        move?.StartWait(Mathf.Clamp(duration, 0.35f, 0.8f));
        return true;
    }
}

public sealed class MoodDrivenWanderIdleBehavior : IIdleBehavior
{
    public string DisplayName => "기분 내키는 대로 배회";
    public bool UsesMovement => true;

    public bool CanRun(CharacterActor actor)
    {
        return CharacterMoodImpulseUtility.ShouldPreferAutonomousIdle(actor, out _)
            && actor.TryGetAbility(out AbilityMove _);
    }

    public bool TryRun(CharacterActor actor, float duration, out string failureReason)
    {
        failureReason = string.Empty;
        if (!CanRun(actor))
        {
            failureReason = "자율 행동 조건 불만족";
            return false;
        }

        AbilityMove move = actor.GetAbility<AbilityMove>();
        if (move != null && move.StartIdleWanderWithDeferredRecovery(
                Mathf.Clamp(duration, 0.5f, 1.2f),
                2,
                7))
        {
            return true;
        }

        failureReason = "자율 행동으로 이동할 칸 없음";
        return false;
    }
}

public static class IdleBehaviorRunner
{
    public static bool RequiresEnvironmentalShelter(CharacterActor actor)
    {
        if (actor == null || actor.IsDead || actor.EnvironmentWorkPolicy == null) return false;
        EnvironmentExposureProjection risk = actor.EnvironmentWorkPolicy.Assess(
            actor, actor.GetNowXY(), 1f, EnvironmentalWorkKind.General, forced: false).Projection;
        bool accumulating = risk.Cold.RouteHighestRate > 0f || risk.Heat.RouteHighestRate > 0f
            || risk.Air.RouteHighestRate > 0f;
        return risk.HasLethalChannel || (accumulating && risk.WorstBand >= EnvironmentalExposureBand.Impaired);
    }

    private static readonly IIdleBehavior StaffWander = new StaffWanderIdleBehavior();
    private static readonly IIdleBehavior StaticWait = new StaticWaitIdleBehavior();
    private static readonly IIdleBehavior QueueWait = new QueueWaitIdleBehavior();
    private static readonly IIdleBehavior InspectFacility = new InspectFacilityIdleBehavior();
    private static readonly IIdleBehavior ShortChat = new ShortChatIdleBehavior();
    private static readonly IIdleBehavior ShelterFromWeather = new ShelterFromWeatherIdleBehavior();
    private static readonly IIdleBehavior StepAside = new StepAsideIdleBehavior();
    private static readonly IIdleBehavior MoodDrivenWander = new MoodDrivenWanderIdleBehavior();
#if UNITY_EDITOR
    private static bool deterministicStaticIdleForDiagnostics;

    public static void ConfigureDeterministicStaticIdleForDiagnostics(bool enabled)
    {
        if (!Application.isEditor)
        {
            throw new System.InvalidOperationException(
                "Deterministic idle selection is editor-only.");
        }

        deterministicStaticIdleForDiagnostics = enabled;
    }
#endif

    public static bool TryRunDefault(
        CharacterActor actor,
        float duration,
        bool allowMovement,
        out string behaviorName,
        out string failureReason)
    {
        behaviorName = string.Empty;
        failureReason = string.Empty;

        IIdleBehavior behavior = SelectBehavior(actor, allowMovement);
        if (behavior == null)
        {
            failureReason = "No idle behavior configured for current state.";
            return false;
        }

        if (!behavior.CanRun(actor))
        {
            failureReason = $"{behavior.DisplayName} cannot run.";
            return false;
        }

        if (!behavior.TryRun(actor, duration, out failureReason))
        {
            if (ReferenceEquals(behavior, ShelterFromWeather)) return false;
            string movementFailure = string.Empty;
            if (!allowMovement
                || ReferenceEquals(behavior, StaffWander)
                || !StaffWander.CanRun(actor)
                || !StaffWander.TryRun(actor, duration, out movementFailure))
            {
                if (!string.IsNullOrWhiteSpace(movementFailure))
                {
                    failureReason = string.IsNullOrWhiteSpace(failureReason)
                        ? movementFailure
                        : $"{failureReason}; {movementFailure}";
                }
                return false;
            }

            behavior = StaffWander;
        }

        behaviorName = behavior.DisplayName;
        return true;
    }

    public static bool TryRunStatic(
        CharacterActor actor,
        float duration,
        out string behaviorName,
        out string failureReason)
    {
        behaviorName = string.Empty;
        failureReason = string.Empty;
        if (!StaticWait.TryRun(actor, duration, out failureReason))
        {
            return false;
        }

        behaviorName = StaticWait.DisplayName;
        return true;
    }

    public static string GetSelectedBehaviorTypeNameForDebug(CharacterActor actor, bool allowMovement)
    {
        IIdleBehavior behavior = SelectBehavior(actor, allowMovement);
        return behavior != null ? behavior.GetType().Name : string.Empty;
    }

    internal static bool IsEnvironmentalShelterSelected(CharacterActor actor) =>
        ReferenceEquals(SelectBehavior(actor, true), ShelterFromWeather);

    public static bool IsSelectedBehaviorMovementBasedForDebug(CharacterActor actor, bool allowMovement)
    {
        IIdleBehavior behavior = SelectBehavior(actor, allowMovement);
        return behavior != null && behavior.UsesMovement;
    }

    private static IIdleBehavior SelectBehavior(CharacterActor actor, bool allowMovement)
    {
#if UNITY_EDITOR
        // Counterfactual logistics runs need the production decision pipeline,
        // but ambient wander is outside the measured causal cone. Two actors
        // sharing a restored cell can otherwise race for the same idle move and
        // advance different actor-scoped RNG streams before the intervention.
        if (deterministicStaticIdleForDiagnostics)
        {
            return StaticWait;
        }
#endif
        if (!allowMovement)
        {
            return StaticWait;
        }

        if (RequiresEnvironmentalShelter(actor)) return ShelterFromWeather;

        CharacterAiWorldSignalSnapshot signals = actor?.WorldSignalQuery?.Capture(
                actor,
                CharacterAiBranch.Idle)
            ?? CharacterAiWorldSignalSnapshot.Neutral;
        CharacterAiNaturalnessSettingsSO settings =
            CharacterAiNaturalnessSettingsResolver.Require(actor);
        if (CharacterMoodImpulseUtility.ShouldPreferAutonomousIdle(actor, out _))
        {
            return MoodDrivenWander;
        }

        if (signals.RecentFailurePressure >= settings.StepAsideFailureThreshold)
        {
            return StepAside;
        }

        if (signals.QueuePressure >= settings.QueueWaitThreshold)
        {
            return QueueWait;
        }

        if (signals.WeatherPressure >= settings.ShelterWeatherThreshold)
        {
            return ShelterFromWeather;
        }

        if (signals.NearbyCharacters > 0
            && (signals.SocialOpportunity >= 0.25f
                || ShortChatIdleBehavior
                    .HasPreferredIdentitySocialBehavior(actor)))
        {
            return ShortChat;
        }

        if (CharacterWorkRoleUtility.TryGetWork(actor, out _))
        {
            return signals.RecentMovementPressure > 0.55f ? InspectFacility : StaffWander;
        }

        return signals.SocialOpportunity > 0.1f ? InspectFacility : StaffWander;
    }
}
