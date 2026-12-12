using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.Foundation;
using UnityEngine;

internal sealed class CharacterBuildingVisitorAdapter : IBuildingVisitorPort
{
#if UNITY_EDITOR
    internal static Action<CharacterActor, BuildableObject> FacilityUseCompletedObservedForDiagnostics;
#endif
    private readonly CharacterActor actor;
    private readonly CharacterActionIntentLease externalIntentLease;
    private readonly BuildingExternalActionToken externalActionToken;
    private readonly Func<Vector2Int, IEnumerator> externalGridMovement;
    private readonly Func<Vector3, float, IEnumerator> externalWorldMovement;
    private IBuildingShoppingVisitorPort buildingShoppingVisitorPort;
    private object workerPoseOwner;
    private int workerPoseLayerRevision;
    private int workerPoseMovementVersion;

    public CharacterBuildingVisitorAdapter(CharacterActor actor)
    {
        this.actor = actor ?? throw new ArgumentNullException(nameof(actor));
    }

    public CharacterBuildingVisitorAdapter(
        CharacterActor actor,
        CharacterActionIntentLease lease,
        int generation,
        CharacterBreakdownVariant variant,
        CharacterAiBranch branch,
        float serviceDurationMultiplier = 1f,
        Func<Vector2Int, IEnumerator> externalGridMovement = null,
        Func<Vector3, float, IEnumerator> externalWorldMovement = null)
        : this(actor)
    {
        if (!lease.IsValid)
            throw new ArgumentException("A valid external action lease is required.", nameof(lease));

        externalIntentLease = lease;
        this.externalGridMovement = externalGridMovement;
        this.externalWorldMovement = externalWorldMovement;
        externalActionToken = new BuildingExternalActionToken(
            lease.OwnerId,
            generation,
            (int)variant,
            "survival:breakdown:facility",
            (int)branch,
            serviceDurationMultiplier);
    }

    internal CharacterActor Actor => actor;

    public bool IsRuntimeActive => gameObject != null
        && gameObject.scene.IsValid() && gameObject.activeInHierarchy;
    public bool CanMove => GetAbility<AbilityMove>() != null;
    public Vector3 Position => transform.position;

    CharacterId IBuildingCharacterPort.BuildingCharacterId =>
        actor.BuildingCharacterId;
    string IBuildingCharacterPort.BuildingDisplayName =>
        actor.BuildingDisplayName;
    bool IBuildingCharacterPort.IsBuildingInteractionAvailable =>
        actor.IsBuildingInteractionAvailable;

    internal static bool TryResolve(
        object runtimeObject,
        out IBuildingVisitorPort visitor)
    {
        switch (runtimeObject)
        {
            case CharacterActor character:
                visitor = character.BuildingVisitor;
                return true;
            case IBuildingVisitorPort existing:
                visitor = existing;
                return true;
            default:
                visitor = null;
                return false;
        }
    }

    internal static bool TryGetActor(
        IBuildingCharacterPort visitor,
        out CharacterActor actor)
    {
        actor = visitor switch
        {
            CharacterActor character => character,
            CharacterBuildingVisitorAdapter adapter => adapter.Actor,
            _ => null
        };
        return actor != null;
    }

    internal static CharacterActor GetActorOrNull(
        IBuildingCharacterPort visitor) =>
        TryGetActor(visitor, out CharacterActor actor) ? actor : null;

    private CharacterIdentity Identity => actor.Identity;
    private CharacterStats Stats => actor.Stats;
    private CharacterLifecycle Lifecycle => actor.Lifecycle;
    private CharacterProgression Progression => actor.Progression;
    private CharacterSocialMemory SocialMemory => actor.SocialMemory;
    private AIBrain Brain => actor.Brain;
    private Transform transform => actor.transform;
    private GameObject gameObject => actor.gameObject;
    private IWorldItemStackRuntime WorldItemStackRuntime =>
        actor.WorldItemStackRuntime;

    private T GetAbility<T>() where T : CharacterAbility =>
        actor.GetAbility<T>();

    private bool TryGetAbility<T>(out T ability) where T : CharacterAbility =>
        actor.TryGetAbility(out ability);

    private float GetCrimeRiskMultiplier() => actor.GetCrimeRiskMultiplier();
    private void HideForTraversal(float delay) => actor.HideForTraversal(delay);
    private void RestoreTraversalVisibility() =>
        actor.RestoreTraversalVisibility();
    private void ChangeLayer(string layerName) => actor.ChangeLayer(layerName);
    private void Flip(CharacterFacing facing) => actor.Flip(facing);
    private void ApplyMoodFactor(
        string sourceId,
        string description,
        float amount,
        float duration,
        int stackLimit) =>
        actor.ApplyMoodFactor(
            sourceId,
            description,
            amount,
            duration,
            stackLimit);
    private void AddActivity(CharacterActivityEvent activity, int absoluteDay = 0) =>
        actor.AddActivity(activity, absoluteDay);
    private void ChangesStat(CharacterCondition condition, float amount) =>
        actor.ChangesStat(condition, amount);

    BuildingVisitorSnapshot IBuildingVisitorPort.VisitorSnapshot
    {
        get
        {
            bool internalStaff = CharacterWorkRoleUtility.TryGetWork(actor, out _);
            CharacterAiPersonality personality = Identity?.Data?.aiPersonality;
            TryGetAbility(out AbilityWork work);
            IReadOnlyList<string> activeConditionIds =
                work?.GetActiveGameplayEffectConditionIds()
                ?? System.Array.Empty<string>();
            return new BuildingVisitorSnapshot(
                Identity?.PersistentId ?? string.Empty,
                actor.BuildingDisplayName,
                Position,
                IsRuntimeActive,
                internalStaff,
                CanMove,
                Stats?.GetStayDurationMultiplier() ?? 1f,
                CharacterSkillRuntimeEffects.GetRevenueMultiplier(actor),
                personality?.patience ?? 1f,
                Stats?.GetWaitPatienceMultiplier() ?? 1f,
                GetCrimeRiskMultiplier(),
                CharacterSkillRuntimeEffects.GetProductionOutputMultiplier(actor),
                CharacterSkillRuntimeEffects.GetStockProductionBonus(actor),
                Lifecycle?.ExpeditionRecovery.stress ?? 0f,
                GetNeed(CharacterCondition.MOOD, 50f),
                GetNeed(CharacterCondition.HUNGER, 50f),
                GetNeed(CharacterCondition.FUN, 50f),
                GetNeed(CharacterCondition.SLEEP, 50f),
                GetNeed(CharacterCondition.EXCRETION, 50f),
                GetNeed(CharacterCondition.HYGIENE, 50f),
                Stats?.CurrentHealth ?? 0f,
                Stats?.MaxHealth ?? 0f,
                Stats?.InjurySeverity ?? 0f,
                activeConditionIds
                    .Where(value => !string.IsNullOrWhiteSpace(value))
                    .Select(value => value.Trim())
                    .Distinct(StringComparer.Ordinal)
                    .OrderBy(value => value, StringComparer.Ordinal)
                    .ToArray());
        }
    }

    IBuildingShoppingVisitorPort IBuildingVisitorPort.Shopping =>
        GetAbility<AbilityShopping>() == null
            ? null
            : buildingShoppingVisitorPort ??= new ShoppingVisitorPort(actor);

    object IBuildingVisitorPort.CurrentActionToken =>
        (object)externalActionToken ?? Brain?.bestAction;
    bool IBuildingVisitorPort.IsCurrentActionEnded => IsCurrentActionEnded;

    bool IBuildingVisitorPort.IsCurrentAction(object expectedAction) =>
        IsCurrentAction(expectedAction);

    private bool IsCurrentActionEnded => externalActionToken != null
        ? actor == null || !actor.IsBuildingInteractionAvailable
            || Brain == null || !Brain.IsExternalIntentCurrent(externalIntentLease)
        : Brain == null || Brain.isBestActionEnd;

    private bool IsCurrentAction(object expectedAction) => externalActionToken != null
        ? !IsCurrentActionEnded
            && (expectedAction == null || ReferenceEquals(externalActionToken, expectedAction))
        : expectedAction == null || ReferenceEquals(Brain?.bestAction, expectedAction);

    void IBuildingVisitorPort.SetActionPhase(
        string phase,
        IBuildingWorldEntryPort destination,
        string detail)
    {
        Brain?.SetActionPhase(phase, destination as BuildableObject, detail);
    }

    void IBuildingVisitorPort.NotifyFacilityQueueHeartbeat(int queuePosition)
    {
        Brain?.NotifyFacilityQueueHeartbeat(queuePosition);
    }

    void IBuildingVisitorPort.NotifyFacilityServiceHeartbeat()
    {
        Brain?.NotifyFacilityServiceHeartbeat();
    }

    void IBuildingVisitorPort.ReportInteractionFailure(
        BuildingInteractionFailureKind failureKind,
        string detail,
        IBuildingWorldEntryPort destination)
    {
        AIActionFailureKind aiFailureKind = failureKind switch
        {
            BuildingInteractionFailureKind.FacilityDestroyed =>
                AIActionFailureKind.Destroyed,
            BuildingInteractionFailureKind.ActorUnavailable =>
                AIActionFailureKind.CannotStart,
            BuildingInteractionFailureKind.ActionReplaced =>
                AIActionFailureKind.CannotStart,
            BuildingInteractionFailureKind.AdmissionRejected =>
                AIActionFailureKind.FacilityAdmissionRejected,
            BuildingInteractionFailureKind.ServiceUnavailable =>
                AIActionFailureKind.FacilityServiceUnavailable,
            BuildingInteractionFailureKind.ResourceUnavailable =>
                AIActionFailureKind.ResourceUnavailable,
            BuildingInteractionFailureKind.ConsumptionFailed =>
                AIActionFailureKind.ConsumptionFailed,
            _ => AIActionFailureKind.Unknown
        };
        Brain?.ReportRuntimeActionFailure(
            AIActionFailure.Create(
                aiFailureKind,
                detail,
                destination as BuildableObject),
            requestImmediateReplan: true);
    }

    void IBuildingVisitorPort.ReportInteractionCancellation(
        BuildingInteractionFailureKind failureKind,
        string detail,
        IBuildingWorldEntryPort destination)
    {
        if (failureKind == BuildingInteractionFailureKind.ActionReplaced)
        {
            Brain?.NotifyInteractionActionReplaced(
                detail,
                destination as BuildableObject);
        }
    }

    IEnumerator IBuildingVisitorPort.MoveTo(
        Vector3 position,
        float speed,
        object expectedAction)
    {
        if (externalWorldMovement != null)
            return externalWorldMovement(position, speed);

        AbilityMove movement = GetAbility<AbilityMove>();
        return movement != null
            ? movement.Move2PosBySpeed(
                position,
                speed,
                expectedAction as AIAction)
            : EmptyBuildingPortRoutine();
    }

    IEnumerator IBuildingVisitorPort.MoveToGrid(Vector2Int position)
    {
        if (externalGridMovement != null)
            return externalGridMovement(position);

        AbilityMove movement = GetAbility<AbilityMove>();
        return movement != null
            ? movement.Move2GridPosition(position)
            : EmptyBuildingPortRoutine();
    }

    IEnumerator IBuildingVisitorPort.MoveToWithResult(
        Vector3 position, float speed, object expectedAction, Action<string> completed)
    {
        if (completed == null)
            throw new ArgumentNullException(nameof(completed));
        if (externalActionToken != null && !IsCurrentAction(expectedAction))
        {
            completed(actor == null || !actor.IsBuildingInteractionAvailable
                ? "worker-actor-unavailable"
                : "worker-action-replaced");
            yield break;
        }
        AbilityMove movement = GetAbility<AbilityMove>();
        if (movement == null)
        {
            completed("worker-movement-unavailable");
            yield break;
        }
        int version = movement.MovementOperationVersionForDiagnostics;
        yield return externalWorldMovement != null
            ? externalWorldMovement(position, speed)
            : movement.Move2PosBySpeed(position, speed, expectedAction as AIAction);
        string failure = actor == null || !actor.IsBuildingInteractionAvailable
            ? "worker-actor-unavailable"
            : version != movement.MovementOperationVersionForDiagnostics
                ? "worker-movement-replaced"
                : (externalActionToken != null || expectedAction != null)
                    && (!IsCurrentAction(expectedAction) || IsCurrentActionEnded)
                    ? "worker-action-replaced"
                    : movement.LastGridMoveFailureReason != GridMoveFailureReason.None
                        ? "worker-movement-" + movement.LastGridMoveFailureReason
                        : transform.position != position
                            ? "worker-movement-endpoint-not-reached"
                            : string.Empty;
        completed(failure);
    }

    void IBuildingVisitorPort.BeginWorkerPose(object allocation)
    {
        if (allocation == null)
            throw new ArgumentNullException(nameof(allocation));
        if (actor.VisualLayerRevision < 0)
            throw new InvalidOperationException("worker-pose-visual-unavailable");
        ChangeLayer("DungeonMiddleObject");
        workerPoseLayerRevision = actor.VisualLayerRevision;
        workerPoseMovementVersion = GetAbility<AbilityMove>()?.MovementOperationVersionForDiagnostics ?? -1;
        workerPoseOwner = allocation;
    }

    void IBuildingVisitorPort.EndWorkerPose(object allocation, Vector3? restoredPosition)
    {
        if (!ReferenceEquals(workerPoseOwner, allocation))
            return;
        workerPoseOwner = null;
        if (actor == null || actor.VisualLayerRevision != workerPoseLayerRevision)
            return;
        if (restoredPosition.HasValue
            && (GetAbility<AbilityMove>()?.MovementOperationVersionForDiagnostics ?? -1)
                == workerPoseMovementVersion)
            transform.position = restoredPosition.Value;
        ChangeLayer("Default");
    }

    void IBuildingVisitorPort.SetWorldPosition(Vector3 position)
    {
        workerPoseOwner = null;
        transform.position = position;
    }

    void IBuildingVisitorPort.HideForTraversal(float failSafeDelay) =>
        HideForTraversal(failSafeDelay);

    void IBuildingVisitorPort.RestoreTraversalVisibility() =>
        RestoreTraversalVisibility();

    void IBuildingVisitorPort.ChangeLayer(string layerName)
    {
        workerPoseOwner = null;
        ChangeLayer(layerName);
    }

    void IBuildingVisitorPort.FaceRight() => Flip(CharacterFacing.RIGHT);

    void IBuildingVisitorPort.ApplyMoodFactor(
        string sourceId,
        string description,
        float amount,
        float duration,
        int stackLimit) =>
        ApplyMoodFactor(sourceId, description, amount, duration, stackLimit);

    void IBuildingVisitorPort.RecordActivity(
        IBuildingWorldEntryPort facility,
        BuildingActivitySnapshot activity)
    {
        if (string.Equals(
                activity.KindId,
                BuildingActivityKinds.Work,
                StringComparison.Ordinal))
        {
            AddActivity(CharacterActivityEvent.Work(
                new WorkTypeId(activity.WorkTypeId),
                activity.OutcomeId,
                activity.FactText,
                facility as BuildableObject,
                reasonCode: activity.ReasonCode,
                value: activity.Value,
                quantity: activity.Quantity,
                bubbleEligible: activity.BubbleEligible), activity.AbsoluteDay);
            return;
        }

        AddActivity(CharacterActivityEvent.Facility(
            activity.KindId,
            activity.OutcomeId,
            activity.FactText,
            facility as BuildableObject,
            actionId: activity.ActionId,
            reasonCode: activity.ReasonCode,
            value: activity.Value,
            quantity: activity.Quantity,
            bubbleEligible: activity.BubbleEligible), activity.AbsoluteDay);
    }

    void IBuildingVisitorPort.RememberFacilityExperience(
        IBuildingWorldEntryPort facility,
        float sentiment,
        string detail)
    {
        SocialMemory?.RememberFacilityExperience(
            facility as BuildableObject,
            sentiment,
            detail);
    }

    void IBuildingVisitorPort.ApplyNeedRecovery(
        BuildingNeedRecoverySnapshot recovery)
    {
        ApplyNeedRecovery(recovery);
    }

    BuildingNeedRecoveryResult IBuildingVisitorPort.ApplyNeedRecoveryDetailed(
        BuildingNeedRecoverySnapshot recovery)
    {
        string beforeRestKey = Stats?.LastRestOutcomeResultKey ?? string.Empty;
        ApplyNeedRecovery(recovery);
        string afterRestKey = Stats?.LastRestOutcomeResultKey ?? string.Empty;
        return new BuildingNeedRecoveryResult(
            !string.IsNullOrWhiteSpace(afterRestKey)
            && !string.Equals(beforeRestKey, afterRestKey, StringComparison.Ordinal)
                ? new[] { afterRestKey }
                : System.Array.Empty<string>());
    }

    private void ApplyNeedRecovery(
        BuildingNeedRecoverySnapshot recovery)
    {
        if (recovery.Mood != 0f)
        {
            ApplyMoodFactor(
                recovery.SourceId,
                recovery.SourceName,
                recovery.Mood,
                180f,
                2);
        }

        if (TryGetAbility(out AbilityWork work))
        {
            work.RecoverOffDuty(
                recovery.Sleep,
                0f,
                recovery.Fun,
                recovery.Hunger,
                recovery.Excretion,
                recovery.Hygiene,
                recovery.ActiveConditionIds);
            return;
        }

        if (recovery.Sleep != 0f)
        {
            Stats?.RecoverNeed(
                CharacterCondition.SLEEP,
                recovery.Sleep,
                CharacterNeedRecoverySource.Rest,
                recovery.ActiveConditionIds);
        }
        if (recovery.Fun != 0f)
        {
            ChangesStat(CharacterCondition.FUN, recovery.Fun);
        }
        if (recovery.Hunger != 0f)
        {
            Stats?.RecoverNeed(
                CharacterCondition.HUNGER,
                recovery.Hunger,
                CharacterNeedRecoverySource.Meal);
        }
        if (recovery.Excretion != 0f)
        {
            Stats?.RecoverNeed(
                CharacterCondition.EXCRETION,
                recovery.Excretion,
                CharacterNeedRecoverySource.Toilet);
        }
        if (recovery.Hygiene != 0f)
        {
            Stats?.RecoverNeed(
                CharacterCondition.HYGIENE,
                recovery.Hygiene,
                CharacterNeedRecoverySource.Hygiene);
        }
    }

    bool IBuildingVisitorPort.TryConsumeMeal(
        object mealRuntime,
        IBuildingWorldEntryPort facility,
        out BuildingMealUseSnapshot result)
    {
        if (mealRuntime is IMealConsumptionRuntime runtime
            && facility is BuildableObject building)
        {
            bool consumed = runtime.TryConsumeMeal(
                actor,
                building,
                out MealConsumptionResult meal);
            result = new BuildingMealUseSnapshot(
                consumed,
                consumed ? string.Empty : meal.FailureCode.ToString(),
                meal.DisplayName,
                meal.UnitPrice,
                meal.IsAcceptedPending,
                meal.OperationId.Value,
                string.Join(",", meal.Parameters),
                IsBenignSatisfiedMealResult(meal),
                IsRetryableUnavailableMealResult(meal),
                meal.OutcomeResultKey);
            return consumed;
        }

        string failureCode = mealRuntime == null
            ? CharacterConsumablesFailureCode.InvalidCommand.ToString()
            : "meal-consumption-failed";
        result = new BuildingMealUseSnapshot(false, failureCode, string.Empty, 0);
        return false;
    }

    bool IBuildingVisitorPort.TryGetMealConsumptionResult(
        object mealRuntime,
        string operationId,
        out BuildingMealUseSnapshot result)
    {
        if (mealRuntime is IMealConsumptionRuntime runtime)
        {
            bool resolvedSuccessfully = runtime.TryGetMealOperationResult(
                new ConsumableOperationId(operationId),
                out MealConsumptionResult meal);
            result = new BuildingMealUseSnapshot(
                meal.Success,
                meal.Success ? string.Empty : meal.FailureCode.ToString(),
                meal.DisplayName,
                meal.UnitPrice,
                meal.IsAcceptedPending,
                meal.OperationId.Value,
                string.Join(",", meal.Parameters),
                IsBenignSatisfiedMealResult(meal),
                IsRetryableUnavailableMealResult(meal),
                meal.OutcomeResultKey);
            // A false return is a resolved operation failure, not a missing
            // result. Preserve its typed parameters so the facility, AI
            // blackboard, and activity trace expose the actual commit cause.
            return resolvedSuccessfully;
        }

        result = new BuildingMealUseSnapshot(
            false,
            CharacterConsumablesFailureCode.PhysicalConsumptionFailed.ToString(),
            string.Empty,
            0);
        return false;
    }

    private static bool IsBenignSatisfiedMealResult(MealConsumptionResult meal)
    {
        if (meal.Success
            || meal.FailureCode != CharacterConsumablesFailureCode.PolicyForbidden)
        {
            return false;
        }

        IReadOnlyList<string> parameters = meal.Parameters;
        for (int index = 0; index < parameters.Count; index++)
        {
            string parameter = parameters[index];
            if (string.Equals(parameter, "not-hungry", StringComparison.Ordinal)
                || string.Equals(
                    parameter,
                    "meal-followup-cooldown",
                    StringComparison.Ordinal))
            {
                return true;
            }
        }
        return false;
    }

    private static bool IsRetryableUnavailableMealResult(
        MealConsumptionResult meal) =>
        !meal.Success
        && !meal.IsAcceptedPending
        && meal.FailureCode == CharacterConsumablesFailureCode.DeliveryPending;

    bool IBuildingVisitorPort.TryConsumeRecreationalSubstance(
        IBuildingWorldEntryPort facility,
        out BuildingRecreationalSubstanceUseSnapshot result)
    {
        ICharacterSubstanceRuntime runtime = actor.SubstanceRuntime;
        if (runtime != null && facility is BuildableObject building)
        {
            bool consumed = runtime.TryConsumeAtFacility(
                actor,
                building,
                out SubstanceUseResult substance);
            result = new BuildingRecreationalSubstanceUseSnapshot(
                consumed,
                consumed ? string.Empty : substance.FailureCode.ToString(),
                substance.DisplayName,
                substance.BecameAddicted,
                substance.Overdosed,
                substance.OutcomeResultKey);
            return consumed;
        }

        result = new BuildingRecreationalSubstanceUseSnapshot(
            false,
            CharacterConsumablesFailureCode.InvalidCommand.ToString(),
            string.Empty,
            false,
            false);
        return false;
    }

    void IBuildingVisitorPort.ApplyRoomExperience(
        object roomExperienceRuntime,
        IBuildingWorldEntryPort facility,
        string activityId)
    {
        _ = ApplyRoomExperienceDetailed(
            roomExperienceRuntime,
            facility,
            activityId);
    }

    BuildingRoomExperienceResult IBuildingVisitorPort.ApplyRoomExperienceDetailed(
        object roomExperienceRuntime,
        IBuildingWorldEntryPort facility,
        string activityId) =>
        ApplyRoomExperienceDetailed(roomExperienceRuntime, facility, activityId);

    private BuildingRoomExperienceResult ApplyRoomExperienceDetailed(
        object roomExperienceRuntime,
        IBuildingWorldEntryPort facility,
        string activityId)
    {
        if (roomExperienceRuntime is not IRoomEnvironmentExperienceService runtime
            || facility is not BuildableObject building)
        {
            return new BuildingRoomExperienceResult(
                false,
                System.Array.Empty<string>());
        }

        RoomExperienceActivity activity = string.Equals(
            activityId,
            "shopping",
            StringComparison.Ordinal)
                ? RoomExperienceActivity.Shopping
                : RoomExperienceActivity.FacilityUse;
        RoomEnvironmentExperienceApplyResult result = runtime.ApplyDetailed(
            new RoomEnvironmentExperienceEvent(actor, building, activity));
        return new BuildingRoomExperienceResult(
            result.Applied,
            string.IsNullOrWhiteSpace(result.OutcomeResultKey)
                ? System.Array.Empty<string>()
                : new[] { result.OutcomeResultKey });
    }

    void IBuildingVisitorPort.ApplyFacilityUseCompleted(
        IBuildingWorldEntryPort facility)
    {
        if (facility is BuildableObject building)
        {
            ModularFacilityRuntimeEffects.ApplyUseCompleted(this, building);
#if UNITY_EDITOR
            FacilityUseCompletedObservedForDiagnostics?.Invoke(actor, building);
#endif
            if (actor.TryGetAbility(out AbilityWork work))
            {
                work.AwardCompletedCombatTraining(building);
                if (building is Facility fixture
                    && ((building.SupportsFacilityRole(FacilityRole.Hygiene)
                            && work.RequiresRoutineNeedRecovery(CharacterCondition.HYGIENE))
                        || (building.SupportsFacilityRole(FacilityRole.Toilet)
                            && work.RequiresRoutineNeedRecovery(CharacterCondition.EXCRETION))))
                {
                    if (!fixture.TryRequestWaterDependentUseSupply(actor.BuildingCharacterId, out DomainFailure failure))
                        AddActivity(CharacterActivityEvent.InternalAi(CharacterActivityOutcomes.Failed,
                            "routine-care-supply-request-failed", failure.Code + ": "
                            + string.Join(", ", failure.Parameters.ToArray())));
                }
                work.NotifyRoutineNeedServiceCompleted();
            }
        }
    }

    void IBuildingVisitorPort.ApplyExpeditionRecovery(
        float healthHealRatio,
        float injuryReduction,
        float stressRecovery)
    {
        Lifecycle?.ApplyExpeditionRecovery(
            healthHealRatio,
            injuryReduction,
            stressRecovery);
    }

    void IBuildingVisitorPort.AddExperience(int amount)
    {
        Progression?.AddExperience(Mathf.Max(0, amount));
    }

    void IBuildingVisitorPort.ApplyNeedDelta(string needId, float amount)
    {
        ICharacterNeedDefinitionCatalog needCatalog = Stats?.NeedDefinitionCatalog
            ?? throw new InvalidOperationException(
                "Building purchase effect requires the authored character-need catalog.");
        if (!needCatalog.TryGet(needId, out CharacterNeedDefinition definition))
        {
            throw new InvalidOperationException(
                $"Building purchase effect targets unknown character need '{needId}'.");
        }

        ChangesStat(definition.Condition, amount);
    }

    void IBuildingVisitorPort.AddCarriedItem(
        string sourceId,
        string itemDefinitionId,
        int quantity)
    {
        CharacterCarryInventory inventory = CharacterCarryInventory.Ensure(actor);
        IWorldItemStackRuntime itemRuntime = WorldItemStackRuntime;
        if (inventory == null || itemRuntime == null || quantity <= 0)
        {
            return;
        }

        ItemDefinitionId itemId = new(itemDefinitionId);
        if (!itemId.IsValid
            || !itemRuntime.CatalogProvider.TryGetDefinition(
                itemId.Value,
                out DungeonItemDefinition definition))
        {
            throw new InvalidOperationException(
                $"Building visitor received unknown physical item '{itemDefinitionId}'.");
        }

        // Building interactions with external visitors end at the dungeon
        // economy boundary. A MaxStack-one/stateful item needs a real instance
        // and component payload; a definition-only transient carry entry would
        // mint an invalid equipment/apparel identity. Exact-instance retail and
        // theft handoff is deliberately deferred to the typed disposition slice.
        if (definition.MaxStack == 1
            || PhysicalItemIds.TryGetEquipmentDefinitionId(
                itemId.Value,
                out _))
        {
            return;
        }

        inventory.TryAdd(
            sourceId,
            itemId.Value,
            quantity,
            itemRuntime.CatalogProvider,
            itemRuntime.HaulingSettingsProvider,
            out _);
    }

    private float GetNeed(CharacterCondition condition, float defaultValue)
    {
        return Stats != null
            && Stats.Stats.TryGetValue(condition, out float value)
                ? Mathf.Clamp(value, 0f, 100f)
                : defaultValue;
    }

    private static IEnumerator EmptyBuildingPortRoutine()
    {
        yield break;
    }

    private sealed class ShoppingVisitorPort : IBuildingShoppingVisitorPort
    {
        private readonly CharacterActor actor;

        public ShoppingVisitorPort(CharacterActor actor)
        {
            this.actor = actor ?? throw new ArgumentNullException(nameof(actor));
        }

        private AbilityShopping Shopping => actor.GetAbility<AbilityShopping>();

        public BuildingVisitOutcome LastVisitOutcome =>
            (BuildingVisitOutcome)(Shopping?.LastVisitOutcome
                ?? ShoppingVisitOutcome.None);

        public int GetShoppingCount() => Shopping?.GetShoppingCount() ?? 0;

        public int SelectOffer(IReadOnlyList<BuildingRetailOfferSnapshot> offers)
        {
            if (Shopping == null || offers == null)
            {
                return -1;
            }

            List<Stock> stocks = new List<Stock>(offers.Count);
            for (int index = 0; index < offers.Count; index++)
            {
                stocks.Add(new Stock(offers[index].ItemId, offers[index].Cost));
            }
            return Shopping.DetermineBuyingItem(stocks).id;
        }

        public bool CanPay(int amount) => Shopping?.CanPayAmount(amount) == true;

        public IEnumerator Purchase(
            object stockToken,
            int cost,
            object expectedAction,
            IBuildingWorldEntryPort expectedFacility,
            BuildingRetailPurchaseCommitResult commitResult) =>
            stockToken is RemainStock stock && Shopping != null
                ? Shopping.BuyItem(
                    stock,
                    cost,
                    expectedAction as AIAction,
                    expectedFacility as BuildableObject,
                    commitResult)
                : RejectPurchase(commitResult, "shopping-port-unavailable");

        private static IEnumerator RejectPurchase(
            BuildingRetailPurchaseCommitResult commitResult,
            string failureCode)
        {
            commitResult?.Reject(failureCode);
            yield break;
        }

        public IEnumerator PayForService(
            int amount,
            object expectedAction,
            IBuildingWorldEntryPort expectedFacility) =>
            Shopping?.PayForService(
                amount,
                expectedAction as AIAction,
                expectedFacility as BuildableObject)
            ?? EmptyBuildingPortRoutine();

        public void SetVisitOutcome(
            IBuildingWorldEntryPort building,
            BuildingVisitOutcome outcome)
        {
            Shopping?.SetVisitOutcome(
                building as BuildableObject,
                (ShoppingVisitOutcome)outcome);
        }
    }
}
