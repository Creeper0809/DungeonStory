using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.Foundation;
using UnityEngine;
using VContainer.Unity;

public sealed class CharacterConsumablesApplicationPorts :
    ICharacterConsumablesWorldPort,
    ICharacterConsumablesWorldMembershipQuery,
    ICharacterConsumablesInventoryPort,
    ICharacterConsumablesEventPort,
    ICharacterConsumablesWorkforcePort,
    ICharacterRitualFastingMealPort,
    ICharacterConsumablesEffectTransactionPort
{
    private sealed class EffectTransactionSnapshot
    {
        internal CharacterMoodDeliveryTransactionSnapshot Stats;
        internal CharacterProgressionSnapshot Progression;
        internal DungeonCharacterBodyHealthSaveData Body;
    }
    private readonly IItemDefinitionCatalog catalog;
    private readonly IWorldItemStackRuntime items;
    private readonly ICharacterAiWorldRegistry world;
    private readonly IGameEventBus events;
    private readonly ICharacterCombatStanceQuery combatStance;
    private readonly ICharacterPerformanceQuery performance;
    private readonly ICharacterNarrativeQuery narratives;
    private readonly ICharacterNarrativeCatalog narrativeCatalog;
    private readonly ICharacterRitualFastingQuery ritualFastingQuery;
    private readonly ICharacterRitualFastingCommand ritualFastingCommand;
    private readonly ICharacterBodyHealthCommand bodyHealthCommands;
    private readonly ICharacterBodyHealthPersistence bodyHealthPersistence;
    private readonly IWorkforceReplanService workforce;
    private readonly CharacterConsumablesWorldReferences references;
    private readonly CharacterConsumablesPhysicalInventory physicalInventory;
    private readonly Dictionary<string, HashSet<string>> mealFacilitySlotOwners =
        new(StringComparer.Ordinal);
#if UNITY_EDITOR
    internal Func<CharacterMealEffectCommand, bool> DebugRejectMealEffects { get; set; }
    internal static Action<CharacterId, string> SupplyWakeObservedForDiagnostics { get; set; }
#endif

    public CharacterConsumablesApplicationPorts(
        IItemDefinitionCatalog catalog,
        IWorldItemStackRuntime items,
        ICharacterAiWorldRegistry world,
        IGameEventBus events,
        ICharacterCombatStanceQuery combatStance,
        ICharacterPerformanceQuery performance,
        ICharacterNarrativeQuery narratives = null,
        ICharacterNarrativeCatalog narrativeCatalog = null,
        ICharacterRitualFastingQuery ritualFastingQuery = null,
        ICharacterRitualFastingCommand ritualFastingCommand = null,
        IItemQuantityReservationService quantityReservations = null,
        IReservedItemTransferService reservedTransfers = null,
        IWorkforceReplanService workforce = null,
        IRestoreWorldCandidateQuery restoreWorldCandidates = null,
        IReservedPhysicalItemBatchDispositionService reservedBatchDispositions = null,
        IPhysicalItemBatchDispositionService batchDispositions = null,
        IPackagedLotTareDispositionService tareDispositions = null,
        ICharacterBodyHealthCommand bodyHealthCommands = null,
        ICharacterBodyHealthPersistence bodyHealthPersistence = null)
    {
        this.catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
        this.items = items ?? throw new ArgumentNullException(nameof(items));
        this.world = world ?? throw new ArgumentNullException(nameof(world));
        this.events = events ?? throw new ArgumentNullException(nameof(events));
        this.combatStance = combatStance
            ?? throw new ArgumentNullException(nameof(combatStance));
        this.performance = performance
            ?? throw new ArgumentNullException(nameof(performance));
        this.narratives = narratives;
        this.narrativeCatalog = narrativeCatalog;
        this.ritualFastingQuery = ritualFastingQuery;
        this.ritualFastingCommand = ritualFastingCommand;
        this.bodyHealthCommands = bodyHealthCommands;
        this.bodyHealthPersistence = bodyHealthPersistence;
        this.workforce = workforce;
        references = new CharacterConsumablesWorldReferences(world, restoreWorldCandidates);
        physicalInventory = new CharacterConsumablesPhysicalInventory(items, references,
            quantityReservations, reservedTransfers, reservedBatchDispositions,
            batchDispositions, tareDispositions);
    }

    public void RequestOneHaulerToReplan(CharacterId requestingCharacterId)
    {
        workforce?.RequestOneHaulerToReplan(
            clearFailures: true,
            // A newly authored meal/substance delivery must wake a worker even
            // when every eligible hauler is inside an ordinary non-work idle or
            // self-care action. The workforce service still refuses to replace
            // externally driven/system-owned actions, so this cannot steal a
            // visitor, captivity, rescue, or equivalent protected command.
            forceInterrupt: true,
            protectedCharacterId: requestingCharacterId);
#if UNITY_EDITOR
        SupplyWakeObservedForDiagnostics?.Invoke(requestingCharacterId,
            (workforce as DungeonWorkforceReplanService)?.LastHaulReplanDetail ?? "workforce-unavailable");
#endif
    }

    public IReadOnlyList<CharacterId> CharacterIds => GetReferenceCharacters()
        .Where(actor => actor != null)
        .Select(CharacterPersistentIdentity.Require)
        .OrderBy(id => id.Value, StringComparer.Ordinal)
        .ToArray();

    public IReadOnlyList<BuildingInstanceId> FacilityIds => GetReferenceBuildings()
        .Where(building => building != null)
        .Select(building => building.RequirePersistentInstanceId())
        .OrderBy(id => id.Value, StringComparer.Ordinal)
        .ToArray();

    public void CopyMembershipTo(ISet<CharacterId> characters, ISet<BuildingInstanceId> facilities)
    {
        if (characters == null) throw new ArgumentNullException(nameof(characters));
        if (facilities == null) throw new ArgumentNullException(nameof(facilities));
        characters.Clear(); facilities.Clear();
        IReadOnlyList<CharacterActor> actors = GetReferenceCharacters();
        for (int index = 0; index < actors.Count; index++)
        {
            CharacterActor actor = actors[index];
            if (actor == null) continue;
            CharacterId id = CharacterPersistentIdentity.Require(actor);
            if (id.IsValid) characters.Add(id);
        }
        IReadOnlyList<BuildableObject> buildings = GetReferenceBuildings();
        for (int index = 0; index < buildings.Count; index++)
        {
            BuildableObject building = buildings[index];
            if (building == null) continue;
            BuildingInstanceId id = building.RequirePersistentInstanceId();
            if (id.IsValid) facilities.Add(id);
        }
    }

    private IReadOnlyList<CharacterActor> GetReferenceCharacters() => references.GetCharacters();

    private IReadOnlyList<BuildableObject> GetReferenceBuildings() => references.GetBuildings();

    public bool TryGetActor(
        CharacterId id,
        out CharacterConsumablesActorSnapshot snapshot)
    {
        CharacterActor actor = FindActor(id);
        if (actor == null)
        {
            snapshot = default;
            return false;
        }
        snapshot = CreateActorSnapshot(actor, id);
        return true;
    }

    public IEnumerable<CharacterConsumablesActorSnapshot> EnumerateActorsById()
    {
        foreach (var entry in references.GetActorsById())
            yield return CreateActorSnapshot(entry.Actor, entry.Id);
    }

    private CharacterConsumablesActorSnapshot CreateActorSnapshot(CharacterActor actor, CharacterId id) =>
        new CharacterConsumablesActorSnapshot(
            id,
            actor.CanRunAi,
            actor.CurrentHealth,
            actor.MaxHealth,
            actor.Mood.Value,
            GetNeed(actor, CharacterCondition.HUNGER),
            combatStance.IsInCombatStance(actor),
            actor.GetNowXY(),
            actor.Identity?.DisplayName ?? id.Value,
            CharacterWorkRoleUtility.TryGetWork(actor, out AbilityWork work)
                && work.RequiresRoutineNeedRecovery(CharacterCondition.HUNGER),
            actor.DeprivationQuery?.HasActiveBreakdown(actor) == true
                && (actor.DeprivationQuery.HasBreakdownKind(actor, CharacterBreakdownKind.DesperateEat)
                    || CharacterNeedAiThresholds.GetEmergencyIntentKind(actor, CharacterCondition.HUNGER)
                        == CharacterActionIntentKind.EmergencyPhysicalCritical));

    public bool TryGetFacility(
        BuildingInstanceId id,
        out CharacterConsumablesFacilitySnapshot snapshot)
    {
        BuildableObject facility = FindFacility(id);
        if (facility == null)
        {
            snapshot = default;
            return false;
        }
        snapshot = CreateFacilitySnapshot(facility, id);
        return true;
    }

    public IEnumerable<CharacterConsumablesFacilitySnapshot> EnumerateMealFacilitiesById() =>
        GetReferenceBuildings()
            .Where(facility => facility != null)
            .Select(facility => CreateFacilitySnapshot(facility, facility.RequirePersistentInstanceId()))
            .Where(facility => facility.MealFacility)
            .OrderBy(facility => facility.Id.Value, StringComparer.Ordinal);

    private static CharacterConsumablesFacilitySnapshot CreateFacilitySnapshot(
        BuildableObject facility, BuildingInstanceId id) =>
        new CharacterConsumablesFacilitySnapshot(
            id,
            !facility.isDestroy && facility.SupportsFacilityRole(FacilityRole.Meal),
            !facility.isDestroy
                && facility.BuildingData?
                    .GetAbility<BuildingRecreationalSubstanceServiceAbility>()?
                    .IsValid == true,
            facility.centerPos);

    public CharacterCultureMealPreference GetCultureMealPreference(
        CharacterId characterId,
        ConsumableItemDefinitionId itemId)
    {
        if (narratives == null
            || narrativeCatalog == null
            || !characterId.IsValid
            || !itemId.IsValid
            || !narratives.TryGetCultureId(
                characterId,
                out SpeciesCultureId cultureId))
        {
            return CharacterCultureMealPreference.Neutral;
        }
        SpeciesCultureDefinitionSO culture = narrativeCatalog.Require(cultureId);
        if ((culture.forbiddenItemIds ?? new List<string>()).Contains(
                itemId.Value,
                StringComparer.Ordinal))
        {
            return CharacterCultureMealPreference.Forbidden;
        }
        return (culture.preferredItemIds ?? new List<string>()).Contains(
                itemId.Value,
                StringComparer.Ordinal)
            ? CharacterCultureMealPreference.Preferred
            : CharacterCultureMealPreference.Neutral;
    }

    public CharacterMealRouteStatus GetMealRouteStatus(
        CharacterId characterId,
        Vector2Int from,
        Vector2Int to,
        out float travelSeconds)
    {
        travelSeconds = 0f;
        CharacterActor actor = FindActor(characterId);
        if (actor == null
            || !world.TryGetGrid(out Grid grid)
            || grid == null)
        {
            return CharacterMealRouteStatus.Unreachable;
        }

        BuildableObject mealFacility = null;
        string mealFacilityId = null;
        foreach (BuildableObject building in world.Buildings)
        {
            if (building == null || building.isDestroy || building.centerPos != to
                || !building.SupportsFacilityRole(FacilityRole.Meal)) continue;
            string id = building.RequirePersistentInstanceId().Value;
            if (mealFacility == null || string.CompareOrdinal(id, mealFacilityId) < 0)
            { mealFacility = building; mealFacilityId = id; }
        }
        IReadOnlyList<Vector2Int> routeTargets = mealFacility != null
            ? BuildingWorkAccessRules.EnumerateCandidates(
                mealFacility.buildPoses,
                mealFacility.BuildingData?.IsGridMovement == true)
            : new[] { to };

        // Facility selection already owns a full-grid search rooted at the
        // actor. Reuse that shared authority when this is an actor-to-service
        // query. Starting one exact broker request per empty meal facility can
        // continually replace/defer the actor's current request and creates a
        // liveness cycle: no buffer -> no AIEat candidate -> no stable path ->
        // no delivery request. Food-stack routes still use the exact broker
        // below because their origin is not the actor.
        if (from == actor.GetNowXY())
        {
            GridPathSearchResult search = actor.Brain?.GetPathSearch(actor);
            if (search == null)
            {
                return CharacterMealRouteStatus.Pending;
            }
            if (mealFacility != null)
            {
                int facilityDistance = search.GetMoveDistanceTo(mealFacility);
                if (facilityDistance == int.MaxValue)
                {
                    return CharacterMealRouteStatus.Unreachable;
                }

                travelSeconds = facilityDistance;
                return CharacterMealRouteStatus.Reachable;
            }
            foreach (Vector2Int routeTarget in routeTargets
                         .Where(candidate => grid.IsValidGridPos(candidate)
                             && grid.IsWalkable(candidate))
                         .OrderBy(candidate => Mathf.Abs(candidate.x - from.x)
                             + Mathf.Abs(candidate.y - from.y) * 1000)
                         .ThenBy(candidate => candidate.y)
                         .ThenBy(candidate => candidate.x))
            {
                int distance = search.GetMoveDistanceTo(routeTarget);
                if (distance == int.MaxValue)
                {
                    continue;
                }

                travelSeconds = distance;
                return CharacterMealRouteStatus.Reachable;
            }
            return CharacterMealRouteStatus.Unreachable;
        }

        IGridPathSearchBroker broker = actor.PathSearchBroker;
        if (broker == null)
        {
            return CharacterMealRouteStatus.Unreachable;
        }
        bool pending = false;
        foreach (Vector2Int routeTarget in routeTargets
                     .Where(candidate => grid.IsValidGridPos(candidate)
                         && grid.IsWalkable(candidate))
                     .OrderBy(candidate => Mathf.Abs(candidate.x - from.x)
                         + Mathf.Abs(candidate.y - from.y) * 1000)
                     .ThenBy(candidate => candidate.y)
                     .ThenBy(candidate => candidate.x))
        {
            GridPathRequestStatus status = broker.RequestMovePathTo(
                grid,
                from,
                routeTarget,
                out Queue<GridMoveStep> path,
                GridPathSearchPriority.Normal);
            if (status == GridPathRequestStatus.Reachable)
            {
                travelSeconds = path?.Count ?? 0f;
                return CharacterMealRouteStatus.Reachable;
            }
            pending |= status == GridPathRequestStatus.Pending;
        }
        return pending
            ? CharacterMealRouteStatus.Pending
            : CharacterMealRouteStatus.Unreachable;
    }

    public float ProjectGameplayEffect(
        CharacterId characterId,
        string targetId,
        float baseValue)
    {
        CharacterActor actor = FindActor(characterId);
        if (actor != null
            && string.Equals(
                targetId,
                GameplayEffectTargetIds.FoodPoisoningChance,
                StringComparison.Ordinal))
        {
            return baseValue * CharacterPerformanceValueQueries.Evaluate(performance,
                actor,
                "performance:survival:food-poisoning").Value;
        }
        return actor != null
            ? actor.ProjectDetailedStat(targetId, baseValue).Value
            : baseValue;
    }

    public float GetBehaviorUtilityMultiplier(
        CharacterId characterId,
        IReadOnlyCollection<string> semanticTags)
    {
        CharacterActor actor = FindActor(characterId);
        CharacterRuntimeProfile profile = actor?.Progression != null
            ? actor.Progression.GetEffectiveRuntimeProfile()
            : actor?.Identity?.Profile;
        return profile?.GetBehaviorUtilityMultiplier(semanticTags) ?? 1f;
    }

    public float GetBaseMoodForMealChoice(CharacterId characterId) =>
        RequireActor(characterId).Stats.GetMoodWithoutFactor("meal:best-active");

    public bool TryReserveMealFacilitySlot(
        ConsumableOperationId operationId,
        CharacterId characterId,
        BuildingInstanceId facilityId)
    {
        if (!operationId.IsValid || !characterId.IsValid || !facilityId.IsValid)
            return false;
        BuildableObject building = FindFacility(facilityId);
        if (building == null)
            return false;
        string facility = facilityId.Value;
        if (!mealFacilitySlotOwners.TryGetValue(
                facility,
                out HashSet<string> owners))
        {
            owners = new HashSet<string>(StringComparer.Ordinal);
            mealFacilitySlotOwners.Add(facility, owners);
        }

        if (owners.Contains(operationId.Value))
            return true;

        int capacity = Mathf.Max(1, building.EffectiveCapacity);
        return owners.Count < capacity && owners.Add(operationId.Value);
    }

    public void ReleaseMealFacilitySlot(
        ConsumableOperationId operationId,
        BuildingInstanceId facilityId)
    {
        if (facilityId.IsValid
            && mealFacilitySlotOwners.TryGetValue(
                facilityId.Value,
                out HashSet<string> owners)
            && owners.Remove(operationId.Value)
            && owners.Count == 0)
        {
            mealFacilitySlotOwners.Remove(facilityId.Value);
        }
    }

    public void ApplyBestMealMood(
        CharacterId characterId,
        string label,
        float value,
        float durationSeconds)
    {
        CharacterActor actor = RequireActor(characterId);
        CharacterMoodFactorSnapshot active = actor.Stats.GetMoodSnapshot().Factors
            .FirstOrDefault(factor => factor != null
                && string.Equals(
                    factor.Id,
                    "meal:best-active",
                    StringComparison.Ordinal));
        if (active != null && active.Value > value)
            return;
        actor.ApplyMoodFactor(
            "meal:best-active",
            label,
            value,
            durationSeconds,
            1);
    }

    public bool IsRitualFasting(CharacterId characterId)
    {
        CharacterActor actor = FindActor(characterId);
        return actor != null
            && ritualFastingQuery?.GetStatus(actor).Phase
                == CharacterRitualFastPhase.Fasting;
    }

    public bool CanReceiveMealPostCommitObservers(CharacterId id)
    {
        CharacterActor actor = FindActor(id);
        // Paused or suspended living actors still own their persistent traits.
        // Despawned/dead actors and removed restore owners do not receive live notifications.
        return actor != null && !actor.IsDead;
    }

    public bool RecordMealConsumed(
        CharacterId characterId,
        bool directPlayerOrder,
        CharacterMealConsumedFact meal,
        string mealResultKey,
        out string failureReason)
    {
        CharacterActor actor = RequireActor(characterId);
        failureReason = string.Empty;
        if (ritualFastingCommand != null)
            return ritualFastingCommand.RecordMealConsumed(actor, directPlayerOrder,
                meal, mealResultKey, out failureReason);
        if (ritualFastingQuery?.GetStatus(actor).Available == true)
        {
            failureReason = "ritual-fasting-command-unavailable";
            return false;
        }
        return true;
    }

    public void RecoverHunger(CharacterId id, float amount)
    {
        CharacterActor actor = RequireActor(id);
        CharacterPerformanceSnapshot nutrition = CharacterPerformanceValueQueries.Evaluate(performance,
            actor,
            CharacterPerformanceFormulaIds.NutritionEfficiency);
        if (!nutrition.IsApplicable)
            throw new InvalidOperationException(
                nutrition.Failure?.Message ?? "Nutrition efficiency is unavailable.");
        float recovered = amount * nutrition.Value;
        actor.Stats?.RecoverNeed(
            CharacterCondition.HUNGER,
            recovered,
            CharacterNeedRecoverySource.Meal);
        CharacterPerformanceExecutionTrace.Record(
            CharacterPerformanceFormulaIds.NutritionEfficiency,
            "CharacterConsumablesApplicationPorts.RecoverHunger",
            amount,
            recovered,
            id.Value);
    }

    public void ApplyMood(
        CharacterId id,
        string sourceId,
        string label,
        float value,
        float durationSeconds) =>
        RequireActor(id).ApplyMoodFactor(
            sourceId,
            label,
            value,
            durationSeconds,
            1);

    public void ApplyDamage(CharacterId id, float amount, string reason) =>
        RequireActor(id).ApplyDamage(amount, reason);

    public void ApplyContaminatedMealDamage(
        CharacterId id,
        float amount,
        string reason)
    {
        CharacterActor actor = RequireActor(id);
        if (bodyHealthCommands == null)
        {
            actor.ApplyDamage(amount, reason);
            return;
        }

        // Ingested harm is systemic core damage. Route it through the canonical
        // localized body command so anatomy, aggregate vitals, Downed and death
        // are published in one synchronous authority boundary.
        bodyHealthCommands.ApplyLocalizedDamage(
            actor,
            CombatBodyPart.Torso,
            amount,
            reason,
            allowDeath: true);
    }

    public void RecordNeedNarrative(
        CharacterId id,
        string factId,
        string subjectId,
        string outcome,
        float value) =>
        RequireActor(id).Progression?.RecordNarrative(
            CharacterNarrativeDomain.Need,
            factId,
            subjectId,
            outcome,
            value);

    public bool TryApplyMealEffects(
        in CharacterMealEffectCommand command,
        out CharacterConsumablesEffectEvidence evidence,
        out string failureReason)
    {
#if UNITY_EDITOR
        if (DebugRejectMealEffects?.Invoke(command) == true)
        {
            evidence = default;
            failureReason = "qa-con03-meal-effects-rejected";
            return false;
        }
#endif
        CharacterActor actor = FindActor(command.CharacterId);
        if (actor == null || actor.Stats == null)
        {
            evidence = default;
            failureReason = "meal-effect-actor-missing";
            return false;
        }
        EffectTransactionSnapshot before = CaptureEffectTransaction(actor);
        try
        {
            RecoverHunger(command.CharacterId, command.Nutrition);
            if (command.PolicyViolation)
            {
                RecordNeedNarrative(
                    command.CharacterId,
                    "diet:emergency-violation",
                    command.ItemId,
                    "survived",
                    1f);
            }
            if (!Mathf.Approximately(command.Mood, 0f))
            {
                ApplyBestMealMood(
                    command.CharacterId,
                    $"Ate {command.DisplayName}",
                    command.Mood,
                    180f);
            }
            if (command.ApplyContaminationDamage)
            {
                ApplyContaminatedMealDamage(
                    command.CharacterId,
                    3f,
                    "contaminated meal");
            }
            evidence = new CharacterConsumablesEffectEvidence(
                GetSnapshotStat(before.Stats, CharacterCondition.HUNGER),
                actor.Stats.GetConditionValue(CharacterCondition.HUNGER),
                before.Stats.CurrentHealth,
                actor.Stats.CurrentHealth,
                GetSnapshotStat(before.Stats, CharacterCondition.MOOD),
                actor.Stats.Mood);
            failureReason = string.Empty;
            return true;
        }
        catch (Exception exception) when (
            exception is not OutOfMemoryException
            && exception is not StackOverflowException
            && exception is not AccessViolationException)
        {
            RestoreEffectTransaction(actor, before);
            evidence = default;
            failureReason = "meal-effect-transaction-rolled-back:"
                + exception.GetType().Name;
            return false;
        }
    }

    private static float GetSnapshotStat(
        CharacterMoodDeliveryTransactionSnapshot snapshot,
        CharacterCondition condition) =>
        snapshot != null
        && snapshot.Stats != null
        && snapshot.Stats.TryGetValue(condition, out float value)
            ? value
            : 0f;

    public bool TryApplySubstanceEffects(
        in CharacterSubstanceEffectCommand command,
        out string failureReason)
    {
        CharacterActor actor = FindActor(command.CharacterId);
        if (actor == null || actor.Stats == null)
        {
            failureReason = "substance-effect-actor-missing";
            return false;
        }
        EffectTransactionSnapshot before = CaptureEffectTransaction(actor);
        try
        {
            if (!Mathf.Approximately(command.Mood, 0f))
            {
                ApplyMood(
                    command.CharacterId,
                    $"substance:{command.ItemId}",
                    command.DisplayName,
                    command.Mood,
                    command.DurationSeconds);
            }
            RecordNeedNarrative(
                command.CharacterId,
                $"substance:{command.ItemId}",
                command.ItemId,
                command.Overdosed ? "overdose" : "consumed",
                command.Tolerance);
            if (command.Overdosed)
            {
                ApplyMood(
                    command.CharacterId,
                    $"substance:overdose:{command.ItemId}",
                    $"{command.DisplayName} overdose",
                    -12f,
                    300f);
                ApplyDamage(
                    command.CharacterId,
                    command.OverdoseDamage,
                    $"{command.DisplayName} overdose");
            }
            failureReason = string.Empty;
            return true;
        }
        catch (Exception exception) when (
            exception is not OutOfMemoryException
            && exception is not StackOverflowException
            && exception is not AccessViolationException)
        {
            RestoreEffectTransaction(actor, before);
            failureReason = "substance-effect-transaction-rolled-back:"
                + exception.GetType().Name;
            return false;
        }
    }

    private EffectTransactionSnapshot CaptureEffectTransaction(
        CharacterActor actor) => new()
    {
        Stats = actor.Stats.CaptureMoodDeliveryTransactionState(),
        Progression = actor.Progression?.CapturePersistentState(),
        Body = bodyHealthPersistence?.Capture()
    };

    private void RestoreEffectTransaction(
        CharacterActor actor,
        EffectTransactionSnapshot snapshot)
    {
        if (snapshot.Body != null && bodyHealthPersistence != null)
        {
            bodyHealthPersistence.PublishRestore(
                bodyHealthPersistence.PrepareRestore(snapshot.Body));
        }
        if (snapshot.Progression != null)
        {
            actor.Progression?.RestorePersistentState(snapshot.Progression);
        }
        actor.Stats.RestoreMoodDeliveryTransactionState(snapshot.Stats);
    }

    public IReadOnlyList<CharacterConsumablesStackSnapshot> GetAllStacks()
    {
        if (items is IWorldItemConsumableSnapshotQuery query)
            return query.GetConsumableSnapshots().Select(ToSnapshot)
                .OrderBy(stack => stack.StackId.Value, StringComparer.Ordinal).ToArray();
        return items.GetAllStacks()
            .Where(stack => stack != null)
            .Select(ToSnapshot)
            .OrderBy(stack => stack.StackId.Value, StringComparer.Ordinal)
            .ToArray();
    }

    public IReadOnlyList<CharacterConsumablesStackSnapshot> GetMealStacks(bool bufferOnly)
    {
        if (items is IWorldItemConsumableSnapshotQuery query)
            return query.GetConsumableSnapshots().Where(stack => IsMealStackCandidate(stack, bufferOnly))
                .Select(ToSnapshot).OrderBy(stack => stack.StackId.Value, StringComparer.Ordinal).ToArray();
        return GetAllStacks().Where(stack => (bufferOnly
                ? stack.State == CharacterConsumablesStackState.FacilityBuffer
                : stack.State is CharacterConsumablesStackState.Stored or CharacterConsumablesStackState.Loose)
            && stack.AvailableQuantity > 0 && !stack.Forbidden && TryGetMeal(stack.ItemId, out _)).ToArray();
    }

    public bool AnyMealStack(bool bufferOnly, Func<CharacterConsumablesStackSnapshot, bool> matches) =>
        items is IWorldItemConsumableSnapshotQuery query
            ? query.AnyConsumableSnapshot(stack => IsMealStackCandidate(stack, bufferOnly) && matches(ToSnapshot(stack)))
            : GetMealStacks(bufferOnly).Any(matches);

    private bool IsMealStackCandidate(WorldItemConsumableSnapshot stack, bool bufferOnly) =>
        (bufferOnly ? stack.State == WorldItemStackState.FacilityBuffer
            : stack.State is WorldItemStackState.Stored or WorldItemStackState.Loose)
        && stack.Quantity > stack.ReservedQuantity && !stack.Forbidden
        && catalog.TryGet((ItemDefinitionId)stack.ItemId, out ItemDefinitionSO item)
        && item is ResourceItemDefinitionSO resource && resource.TryGetFeature(out FoodItemFeature _);

    public bool AnyStack(Func<CharacterConsumablesStackSnapshot, bool> matches) =>
        items is IWorldItemConsumableSnapshotQuery query
            ? query.AnyConsumableSnapshot(stack => matches(ToSnapshot(stack)))
            : GetAllStacks().Any(matches);

    public bool AnyStack(ConsumableItemDefinitionId itemId, Func<CharacterConsumablesStackSnapshot, bool> matches) =>
        items is IWorldItemConsumableSnapshotQuery query
            ? query.AnyConsumableSnapshot(itemId.Value, stack => matches(ToSnapshot(stack)))
            : AnyStack(stack => stack.ItemId.Equals(itemId) && matches(stack));

    public IReadOnlyList<CharacterConsumablesSubstanceDefinitionSnapshot> GetSubstances() =>
        catalog.All
            .Where(item => item != null && item.TryGetFeature(out SubstanceItemFeature _))
            .Select(ToSubstanceSnapshot)
            .OrderBy(item => item.Id.Value, StringComparer.Ordinal)
            .ToArray();

    public IReadOnlyList<CharacterDetoxMedicineDefinitionSnapshot> GetDetoxMedicines() =>
        catalog.All
            .Where(item => item != null
                && item.TryGetFeature(out MedicineItemFeature medicine)
                && IsFinitePositive(medicine.detoxReduction))
            .Select(item =>
            {
                item.TryGetFeature(out MedicineItemFeature medicine);
                return new CharacterDetoxMedicineDefinitionSnapshot(
                    (ConsumableItemDefinitionId)item.ItemId,
                    item.DisplayName,
                    medicine.detoxReduction);
            })
            .OrderBy(item => item.Id.Value, StringComparer.Ordinal)
            .ToArray();

    public bool TryGetMeal(
        ConsumableItemDefinitionId id,
        out CharacterConsumablesMealDefinitionSnapshot meal)
    {
        if (id.IsValid
            && catalog.TryGet((ItemDefinitionId)id.Value, out ItemDefinitionSO item)
            && item is ResourceItemDefinitionSO resource
            && resource.TryGetFeature(out FoodItemFeature food))
        {
            meal = ToMealSnapshot(resource, food);
            return true;
        }
        meal = default;
        return false;
    }

    public bool TryResolveSubstance(
        string substanceOrItemId,
        out CharacterConsumablesSubstanceDefinitionSnapshot substance)
    {
        string normalized = substanceOrItemId?.Trim() ?? string.Empty;
        ItemDefinitionId itemId = (ItemDefinitionId)normalized;
        if (itemId.IsValid
            && TryResolveSubstance((ConsumableItemDefinitionId)itemId.Value, out substance))
        {
            return true;
        }
        foreach (ItemDefinitionSO item in catalog.All)
        {
            if (item != null
                && item.TryGetFeature(out SubstanceItemFeature feature)
                && string.Equals(feature.substanceId, normalized, StringComparison.Ordinal))
            {
                substance = ToSubstanceSnapshot(item, feature);
                return true;
            }
        }
        substance = default;
        return false;
    }

    public bool TryResolveDetoxMedicine(
        ConsumableItemDefinitionId id,
        out CharacterDetoxMedicineDefinitionSnapshot medicine)
    {
        if (id.IsValid
            && catalog.TryGet((ItemDefinitionId)id.Value, out ItemDefinitionSO item)
            && item != null
            && item.TryGetFeature(out MedicineItemFeature feature)
            && IsFinitePositive(feature.detoxReduction))
        {
            medicine = new CharacterDetoxMedicineDefinitionSnapshot(
                id,
                item.DisplayName,
                feature.detoxReduction);
            return true;
        }
        medicine = default;
        return false;
    }

    public bool TryResolveSubstance(
        ConsumableItemDefinitionId id,
        out CharacterConsumablesSubstanceDefinitionSnapshot substance)
    {
        if (id.IsValid
            && catalog.TryGet((ItemDefinitionId)id.Value, out ItemDefinitionSO item)
            && item != null
            && item.TryGetFeature(out SubstanceItemFeature feature)
            && !string.IsNullOrWhiteSpace(feature.substanceId))
        {
            substance = ToSubstanceSnapshot(item, feature);
            return true;
        }
        substance = default;
        return false;
    }

    public bool TryConsume(ItemStackId stackId, int quantity) =>
        physicalInventory.TryConsume(stackId, quantity);

    public bool TryConsumeForCharacter(
        CharacterId characterId,
        ItemStackId stackId,
        int quantity) =>
        physicalInventory.TryConsumeForCharacter(characterId, stackId, quantity);

    public bool TryReserveMealQuantity(
        ConsumableOperationId operationId,
        CharacterId characterId,
        BuildingInstanceId facilityId,
        ItemStackId stackId,
        out string leaseId) =>
        physicalInventory.TryReserveMealQuantity(operationId, characterId, facilityId, stackId, out leaseId);

    public bool RevalidateMealQuantity(string leaseId, ItemStackId stackId) =>
        physicalInventory.RevalidateMealQuantity(leaseId, stackId);

    public bool TryResolveMealQuantityStack(
        string leaseId,
        out ItemStackId stackId) =>
        physicalInventory.TryResolveMealQuantityStack(leaseId, out stackId);

    public bool TryRebindMealQuantityLease(
        ConsumableOperationId operationId,
        out string leaseId,
        out ItemStackId stackId) =>
        physicalInventory.TryRebindMealQuantityLease(operationId, out leaseId, out stackId);

    public bool TryConsumeReservedMealQuantity(
        string leaseId,
        ItemStackId stackId,
        int quantity) =>
        physicalInventory.TryConsumeReservedMealQuantity(leaseId, stackId, quantity);

    public bool TryCommitReservedMealQuantityPending(
        ConsumableOperationId operationId,
        string leaseId,
        int quantity,
        out CharacterMealPhysicalCommitSnapshot commit,
        out string failureReason) =>
        physicalInventory.TryCommitReservedMealQuantityPending(operationId, leaseId, quantity, out commit, out failureReason);

    public bool TryGetPendingMealConsumption(
        ConsumableOperationId operationId,
        out CharacterMealPhysicalCommitSnapshot commit) =>
        physicalInventory.TryGetPendingMealConsumption(operationId, out commit);

    public bool TryAcknowledgeMealConsumption(
        string commitId,
        out string failureReason) =>
        physicalInventory.TryAcknowledgeMealConsumption(commitId, out failureReason);

    public bool TryAcknowledgeMealConsumption(
        CharacterId characterId,
        ConsumableItemDefinitionId itemId,
        int quantity,
        string commitId,
        out string failureReason) =>
        physicalInventory.TryAcknowledgeMealConsumption(characterId, itemId, quantity, commitId, out failureReason);

    public bool TryAcknowledgeMealConsumption(
        CharacterId characterId,
        ConsumableItemDefinitionId itemId,
        int quantity,
        string commitId,
        Vector2Int consumptionPosition,
        out string failureReason) =>
        physicalInventory.TryAcknowledgeMealConsumption(characterId, itemId, quantity, commitId, consumptionPosition, out failureReason);

    public bool TryCommitSubstanceConsumptionPending(
        ConsumableOperationId operationId,
        CharacterId characterId,
        ItemStackId stackId,
        out CharacterSubstancePhysicalCommitSnapshot commit,
        out string failureReason) =>
        physicalInventory.TryCommitSubstanceConsumptionPending(operationId, characterId, stackId, out commit, out failureReason);

    public bool TryGetPendingSubstanceConsumption(
        ConsumableOperationId operationId,
        out CharacterSubstancePhysicalCommitSnapshot commit) =>
        physicalInventory.TryGetPendingSubstanceConsumption(operationId, out commit);

    public bool TryAcknowledgeSubstanceConsumption(
        string commitId,
        out string failureReason) =>
        physicalInventory.TryAcknowledgeSubstanceConsumption(commitId, out failureReason);

    public bool TryAcknowledgeSubstanceConsumption(
        CharacterId characterId,
        ConsumableItemDefinitionId itemId,
        int quantity,
        string commitId,
        out string failureReason) =>
        physicalInventory.TryAcknowledgeSubstanceConsumption(characterId, itemId, quantity, commitId, out failureReason);

    public bool TryCommitDetoxConsumptionPending(
        ConsumableOperationId operationId,
        ItemStackId stackId,
        out CharacterDetoxPhysicalCommitSnapshot commit,
        out string failureReason) =>
        physicalInventory.TryCommitDetoxConsumptionPending(operationId, stackId, out commit, out failureReason);

    public bool TryGetPendingDetoxConsumption(
        ConsumableOperationId operationId,
        out CharacterDetoxPhysicalCommitSnapshot commit) =>
        physicalInventory.TryGetPendingDetoxConsumption(operationId, out commit);

    public bool TryAcknowledgeDetoxConsumption(
        CharacterId characterId,
        ConsumableItemDefinitionId itemId,
        int quantity,
        string commitId,
        out string failureReason) =>
        physicalInventory.TryAcknowledgeDetoxConsumption(characterId, itemId, quantity, commitId, out failureReason);

    private static bool IsFinitePositive(float value) =>
        !float.IsNaN(value) && !float.IsInfinity(value) && value > 0f;

    public void ReleaseMealQuantity(ConsumableOperationId operationId) =>
        physicalInventory.ReleaseMealQuantity(operationId);

    public bool TryRequestDelivery(
        ConsumableItemDefinitionId itemId,
        int quantity,
        Vector2Int position,
        string destinationId,
        out int requested,
        out string failureReason) =>
        items.TryRequestItemDelivery(
            itemId.Value,
            quantity,
            position,
            destinationId,
            out requested,
            out failureReason);

    public void Publish(CharacterConsumablesMealConsumedEvent consumedEvent)
    {
        CharacterActor actor = RequireActor(consumedEvent.CharacterId);
        BuildableObject facility = string.Equals(
                consumedEvent.FacilityId.Value,
                CharacterConsumablesRuntime.FieldMealFacilityId,
                StringComparison.Ordinal)
            ? null
            : FindFacility(consumedEvent.FacilityId)
                ?? throw new InvalidOperationException(
                    $"Consumables facility '{consumedEvent.FacilityId.Value}' vanished before event publication.");
        events.Publish(new PhysicalMealConsumedEvent(
            consumedEvent.OperationId,
            actor,
            facility,
            MealConsumptionResult.FromCore(consumedEvent.Result),
            consumedEvent.FacilityId));
    }

    internal static CharacterConsumablesMealDefinitionSnapshot ToMealSnapshot(
        ResourceItemDefinitionSO resource)
    {
        if (resource == null || !resource.TryGetFeature(out FoodItemFeature food))
        {
            return default;
        }
        return ToMealSnapshot(resource, food);
    }

    private static CharacterConsumablesMealDefinitionSnapshot ToMealSnapshot(
        ResourceItemDefinitionSO resource,
        FoodItemFeature food) =>
        new(
            (ConsumableItemDefinitionId)resource.ItemId,
            resource.DisplayName,
            resource.MealDietClass,
            food.quality,
            food.nutrition,
            food.mood,
            resource.UnitPrice,
            (resource.IngredientTags & ResourceIngredientTag.Forbidden) != 0,
            (resource.IngredientTags & ResourceIngredientTag.Sweet) != 0,
            (resource.IngredientTags & ResourceIngredientTag.Salted) != 0,
            food.qualityBand,
            food.servingRole);

    private CharacterActor FindActor(CharacterId id) => references.FindActor(id);

    private CharacterActor RequireActor(CharacterId id) => references.RequireActor(id);

    private BuildableObject FindFacility(BuildingInstanceId id) => references.FindFacility(id);

    private CharacterConsumablesStackSnapshot ToSnapshot(
        WorldItemStackSnapshot stack)
    {
        float remaining = 0f;
        float lifetime = 1f;
        bool preserved = false;
        if (catalog.TryGet((ItemDefinitionId)stack.ItemId, out ItemDefinitionSO item)
            && item != null
            && item.TryGetFeature(out FoodItemFeature food))
        {
            remaining = Mathf.Max(0f, food.freshnessSeconds);
            lifetime = Mathf.Max(1f, food.freshnessSeconds);
            preserved = food.preserved;
        }
        ItemInstanceComponentSaveData component = stack.Components?.FirstOrDefault(value =>
            value != null && string.Equals(
                value.componentTypeId,
                ItemInstanceComponentIds.Freshness,
                StringComparison.Ordinal));
        if (component != null)
        {
            ItemStateValueSaveData remainingValue = component.values?.FirstOrDefault(value =>
                value != null && value.key == "remaining-seconds");
            ItemStateValueSaveData preservedValue = component.values?.FirstOrDefault(value =>
                value != null && value.key == "preserved");
            if (remainingValue?.kind == ItemStateValueKind.Decimal)
            {
                remaining = Mathf.Max(0f, (float)remainingValue.decimalValue);
            }
            if (preservedValue?.kind == ItemStateValueKind.Boolean)
            {
                preserved = preservedValue.booleanValue;
            }
        }
        return new CharacterConsumablesStackSnapshot(
            (ItemStackId)stack.StackId,
            (ConsumableItemDefinitionId)stack.ItemId,
            stack.Quantity,
            ToStackState(stack.State),
            stack.DestinationId,
            stack.Forbidden,
            stack.ReservedQuantity,
            stack.Contamination,
            remaining / Mathf.Max(1f, lifetime),
            remaining,
            preserved,
            stack.Position);
    }

    private CharacterConsumablesStackSnapshot ToSnapshot(WorldItemConsumableSnapshot stack)
    {
        float remaining = 0f;
        float lifetime = 1f;
        bool preserved = false;
        if (catalog.TryGet((ItemDefinitionId)stack.ItemId, out ItemDefinitionSO item)
            && item != null && item.TryGetFeature(out FoodItemFeature food))
        {
            remaining = Mathf.Max(0f, food.freshnessSeconds);
            lifetime = Mathf.Max(1f, food.freshnessSeconds);
            preserved = food.preserved;
        }
        if (stack.RemainingSecondsOverride.HasValue)
            remaining = Mathf.Max(0f, (float)stack.RemainingSecondsOverride.Value);
        if (stack.PreservedOverride.HasValue) preserved = stack.PreservedOverride.Value;
        return new CharacterConsumablesStackSnapshot(
            (ItemStackId)stack.StackId, (ConsumableItemDefinitionId)stack.ItemId, stack.Quantity,
            ToStackState(stack.State), stack.DestinationId, stack.Forbidden, stack.ReservedQuantity,
            stack.Contamination, remaining / Mathf.Max(1f, lifetime), remaining, preserved, stack.Position);
    }

    private CharacterConsumablesSubstanceDefinitionSnapshot ToSubstanceSnapshot(
        ItemDefinitionSO item)
    {
        if (!item.TryGetFeature(out SubstanceItemFeature feature))
        {
            throw new InvalidOperationException(
                $"Item '{item.ItemId}' has no substance feature.");
        }
        return ToSubstanceSnapshot(item, feature);
    }

    private static CharacterConsumablesSubstanceDefinitionSnapshot ToSubstanceSnapshot(
        ItemDefinitionSO item,
        SubstanceItemFeature feature) =>
        new(
            (ConsumableItemDefinitionId)item.ItemId,
            new SubstanceDefinitionView(
                feature.substanceId,
                item.ItemId,
                item.DisplayName,
                feature.useClass,
                feature.addictionChance,
                feature.overdoseChance,
                feature.toleranceGain,
                feature.withdrawalPerHour,
                feature.moodEffect,
                feature.workSpeedEffect,
                feature.combatEffect,
                feature.fatigueAccumulationReduction,
                feature.researchSpeedEffect,
                feature.suppressesPerceivedPain,
                feature.durationSeconds,
                (item as ResourceItemDefinitionSO)?.RequiredResearchId
                    ?? string.Empty));

    private static CharacterConsumablesStackState ToStackState(WorldItemStackState state) =>
        state switch
        {
            WorldItemStackState.Loose => CharacterConsumablesStackState.Loose,
            WorldItemStackState.Stored => CharacterConsumablesStackState.Stored,
            WorldItemStackState.Carried => CharacterConsumablesStackState.Carried,
            WorldItemStackState.FacilityBuffer => CharacterConsumablesStackState.FacilityBuffer,
            _ => CharacterConsumablesStackState.Other
        };

    private static float GetNeed(CharacterActor actor, CharacterCondition condition) =>
        actor?.Stats?.Stats != null
        && actor.Stats.Stats.TryGetValue(condition, out float value)
            ? value
            : 100f;
}

public sealed class CharacterConsumablesCompatibilityAdapter :
    ICharacterConsumablesQuery,
    ICharacterConsumablesCommand,
    IFieldMealConsumptionCommand,
    ICharacterBreakdownMealCommand,
    IPrimitiveFieldMealConsumptionCommand,
    ICharacterDietPolicyRuntime,
    IMealConsumptionRuntime,
    ICharacterMealOperationCancellation,
    ICharacterSubstanceRuntime,
    ITickable
{
    private readonly CharacterConsumablesRuntime runtime;
#if UNITY_EDITOR
    public static Action<CharacterActor, BuildableObject, MealConsumptionResult> MealAttemptObservedForDiagnostics { get; set; }
#endif

    public CharacterConsumablesCompatibilityAdapter(CharacterConsumablesRuntime runtime)
    {
        this.runtime = runtime ?? throw new ArgumentNullException(nameof(runtime));
    }

    public CharacterDietPolicyKind GetPolicy(CharacterActor actor) =>
        runtime.GetDietPolicy(GetCharacterId(actor));

    public CharacterConsumablesPolicyChangeResult SetPolicy(
        CharacterActor actor,
        CharacterDietPolicyKind policy) =>
        runtime.SetDietPolicy(
            GetCharacterId(actor),
            policy,
            "character-summary-ui");

    public CharacterMealQualityLimit GetMealQualityLimit(CharacterActor actor) =>
        runtime.GetMealQualityLimit(GetCharacterId(actor));

    [GameplayEntryPoint("CharacterSummaryHealthPresenter.CycleMealQualityLimit; WimMealQualityPlayModeVerifier")]
    public CharacterConsumablesPolicyChangeResult SetMealQualityLimit(
        CharacterActor actor,
        CharacterMealQualityLimit qualityLimit) =>
        runtime.SetMealQualityLimit(
            GetCharacterId(actor),
            qualityLimit,
            "character-summary-ui");

    public bool IsAllowed(CharacterActor actor, ResourceItemDefinitionSO meal) =>
        meal != null && runtime.IsMealAllowed(
            GetCharacterId(actor),
            CharacterConsumablesApplicationPorts.ToMealSnapshot(meal));

    public bool HasMealAvailable(
        CharacterActor actor,
        BuildableObject facility,
        out CharacterConsumablesFailure failure,
        bool includeDeliveryPending = true,
        int requiredPreparedServings = 1) =>
        runtime.HasMealAvailable(
            GetCharacterId(actor),
            GetFacilityId(facility),
            out failure,
            includeDeliveryPending,
            requiredPreparedServings);

    public bool CanBeginMealUse(CharacterId characterId, BuildingInstanceId facilityId,
        out CharacterConsumablesFailure failure) => runtime.CanBeginMealUse(characterId, facilityId, out failure);

    public bool TryRequestMealUseSupply(CharacterId characterId, BuildingInstanceId facilityId,
        out CharacterConsumablesFailure failure) => runtime.TryRequestMealUseSupply(characterId, facilityId, out failure);

    public bool TryConsumeMeal(
        CharacterActor actor,
        BuildableObject facility,
        out MealConsumptionResult result)
    {
        bool success = runtime.TryConsumeMeal(
            GetCharacterId(actor),
            GetFacilityId(facility),
            out CharacterConsumablesMealResult coreResult);
        result = MealConsumptionResult.FromCore(coreResult);
#if UNITY_EDITOR
        MealAttemptObservedForDiagnostics?.Invoke(actor, facility, result);
#endif
        return success;
    }

    public int CancelActiveMealOperations(CharacterActor actor, string reason) =>
        runtime.CancelActiveMealOperations(
            GetCharacterId(actor),
            reason);

    public bool HasFieldMeal(CharacterActor actor, out CharacterConsumablesFailure failure) =>
        runtime.HasFieldMeal(GetCharacterId(actor), out failure);

    public bool TryFindFieldMeal(
        CharacterActor actor,
        out ItemStackId stackId,
        out Vector2Int position,
        out CharacterConsumablesFailure failure) =>
        runtime.TryFindFieldMeal(
            GetCharacterId(actor),
            out stackId,
            out position,
            out failure);

    public bool TryConsumeFieldMeal(
        CharacterActor actor,
        ItemStackId stackId,
        out MealConsumptionResult result)
    {
        bool success = runtime.TryConsumeFieldMeal(
            GetCharacterId(actor),
            stackId,
            out CharacterConsumablesMealResult coreResult);
        result = MealConsumptionResult.FromCore(coreResult);
        return success;
    }

    public bool TryFindBreakdownFieldMeal(
        CharacterActor actor,
        out ItemStackId stackId,
        out Vector2Int position,
        out CharacterConsumablesFailure failure) =>
        runtime.TryFindBreakdownFieldMeal(
            GetCharacterId(actor),
            out stackId,
            out position,
            out failure);

    public bool TryConsumeBreakdownFieldMeal(
        CharacterActor actor,
        ItemStackId stackId,
        out MealConsumptionResult result)
    {
        bool success = runtime.TryConsumeBreakdownFieldMeal(
            GetCharacterId(actor),
            stackId,
            out CharacterConsumablesMealResult coreResult);
        result = MealConsumptionResult.FromCore(coreResult);
        return success;
    }

    public bool TryConsumePrimitiveFieldMeal(
        CharacterActor actor,
        ItemStackId stackId,
        out MealConsumptionResult result)
    {
        bool success = runtime.TryConsumePrimitiveFieldMeal(
            GetCharacterId(actor),
            stackId,
            out CharacterConsumablesMealResult coreResult);
        result = MealConsumptionResult.FromCore(coreResult);
        return success;
    }

    public bool TryGetMealOperationResult(
        ConsumableOperationId operationId,
        out MealConsumptionResult result)
    {
        bool found = runtime.TryGetMealOperationResult(
            operationId,
            out CharacterConsumablesMealResult coreResult);
        result = MealConsumptionResult.FromCore(coreResult);
        return found;
    }

    public bool TryConsumeMeal(
        ConsumeMealCommand command,
        out MealConsumptionResult result)
    {
        bool success = runtime.TryConsumeMeal(command, out CharacterConsumablesMealResult coreResult);
        result = MealConsumptionResult.FromCore(coreResult);
        return success;
    }

    public CharacterSubstancePolicyState GetPolicy(
        CharacterActor actor,
        string substanceId) =>
        runtime.GetSubstancePolicy(GetCharacterId(actor), substanceId);

    public CharacterConsumablesPolicyChangeResult SetPolicy(
        CharacterActor actor,
        string substanceId,
        SubstancePolicyMode mode,
        float moodThreshold = 30f,
        int scheduledHour = 20) =>
        runtime.SetSubstancePolicy(
            GetCharacterId(actor),
            substanceId,
            mode,
            moodThreshold,
            scheduledHour,
            "character-summary-ui");

    public CharacterSubstanceState GetState(
        CharacterActor actor,
        string substanceId) =>
        runtime.GetSubstanceState(GetCharacterId(actor), substanceId);

    public bool TryConsume(
        CharacterActor actor,
        string substanceId,
        bool medicalContext,
        bool combatContext,
        out SubstanceUseResult result)
    {
        bool success = runtime.TryConsumeSubstance(
            GetCharacterId(actor),
            substanceId,
            medicalContext,
            combatContext,
            out CharacterConsumablesSubstanceResult coreResult);
        result = SubstanceUseResult.FromCore(coreResult);
        return success;
    }

    public bool TryConsumeAtFacility(
        CharacterActor actor,
        BuildableObject facility,
        out SubstanceUseResult result)
    {
        bool success = runtime.TryConsumeRecreationalSubstance(
            GetCharacterId(actor),
            GetFacilityId(facility),
            out CharacterConsumablesSubstanceResult coreResult);
        result = SubstanceUseResult.FromCore(coreResult);
        return success;
    }

    public bool TryConsume(
        ConsumeSubstanceCommand command,
        out SubstanceUseResult result)
    {
        bool success = runtime.TryConsumeSubstance(
            new ConsumeSubstanceByIdCommand(
                command.OperationId,
                command.CharacterId,
                (ConsumableItemDefinitionId)command.ItemDefinitionId.Value,
                command.ItemStackId,
                command.MedicalContext,
                command.CombatContext),
            out CharacterConsumablesSubstanceResult coreResult);
        result = SubstanceUseResult.FromCore(coreResult);
        return success;
    }

    public bool TryGetAutomaticUseRequest(
        CharacterActor actor,
        out CharacterSubstanceUseRequest request)
    {
        if (!runtime.TryGetAutomaticUseRequest(
                GetCharacterId(actor),
                out CharacterConsumablesUseRequest coreRequest))
        {
            request = default;
            return false;
        }
        request = new CharacterSubstanceUseRequest(
            coreRequest.Substance.Definition.SubstanceId,
            (ItemDefinitionId)coreRequest.Substance.Id.Value,
            coreRequest.Substance.Definition.DisplayName,
            coreRequest.Substance.Definition.UseClass,
            coreRequest.Urgency,
            coreRequest.MedicalContext,
            coreRequest.CombatContext,
            coreRequest.Reason);
        return true;
    }

    public float GetWorkSpeedMultiplier(CharacterActor actor) =>
        runtime.GetWorkSpeedMultiplier(GetCharacterId(actor));
    public float GetCombatMultiplier(CharacterActor actor) =>
        runtime.GetCombatMultiplier(GetCharacterId(actor));
    public float GetFatigueAccumulationMultiplier(CharacterActor actor) =>
        runtime.GetFatigueAccumulationMultiplier(GetCharacterId(actor));
    public float GetResearchSpeedMultiplier(CharacterActor actor) =>
        runtime.GetResearchSpeedMultiplier(GetCharacterId(actor));
    public bool SuppressesPerceivedPain(CharacterActor actor) =>
        runtime.SuppressesPerceivedPain(GetCharacterId(actor));
    public CharacterToxicityStatus GetToxicityStatus(CharacterActor actor) =>
        runtime.GetToxicityStatus(GetCharacterId(actor));
    public void Tick() => runtime.Tick();

    private static CharacterId GetCharacterId(CharacterActor actor) =>
        actor == null ? default : CharacterPersistentIdentity.Require(actor);
    private static BuildingInstanceId GetFacilityId(BuildableObject facility) =>
        facility == null ? default : facility.RequirePersistentInstanceId();
}
