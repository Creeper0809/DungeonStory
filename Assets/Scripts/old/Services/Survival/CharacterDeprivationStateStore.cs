using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.Foundation;
using DungeonStory.Foundation.Facts;
using UnityEngine;
using VContainer;

/// <summary>
/// The sole mutable owner of per-character deprivation state. The dictionary is
/// keyed by the persistent <see cref="CharacterId"/> value type; serialized strings
/// are accepted only at the persistence boundary after strict validation.
/// </summary>
internal sealed class CharacterDeprivationAggregateState
{
    private readonly Dictionary<CharacterId, CharacterDeprivationState> states =
        new Dictionary<CharacterId, CharacterDeprivationState>(512);

    internal IReadOnlyDictionary<CharacterId, CharacterDeprivationState> States =>
        states;
    // Completed physical effects can outlive a character's active deprivation state.
    internal Dictionary<string, CharacterCorpseConsumptionPublicationData> PendingCorpsePublications { get; } = new(StringComparer.Ordinal);
    internal Dictionary<string, CharacterWaterPublicationData> PendingWaterPublications { get; } = new(StringComparer.Ordinal);
    internal Dictionary<string, PrimitiveSurvivalPendingSaveData> PendingPrimitivePublications { get; } = new(StringComparer.Ordinal);

    internal bool TryGet(
        CharacterId characterId,
        out CharacterDeprivationState state) =>
        states.TryGetValue(characterId, out state);

    internal void Set(
        CharacterId characterId,
        CharacterDeprivationState state)
    {
        CharacterDeprivationStateStore.RequireCharacterId(characterId);
        if (state == null)
        {
            throw new ArgumentNullException(nameof(state));
        }

        state.characterId = characterId.Value;
        states[characterId] = state;
    }

    internal bool Remove(CharacterId characterId) => states.Remove(characterId);

    internal CharacterDeprivationAggregateState Clone()
    {
        CharacterDeprivationAggregateState clone =
            new CharacterDeprivationAggregateState();
        foreach (KeyValuePair<CharacterId, CharacterDeprivationState> pair in states)
        {
            clone.Set(
                pair.Key,
                CharacterDeprivationStateStore.CloneState(
                    pair.Value,
                    clearTransientTarget: false));
        }

        foreach (var pair in PendingCorpsePublications)
            clone.PendingCorpsePublications.Add(pair.Key, pair.Value.Clone());
        foreach (var pair in PendingWaterPublications)
            clone.PendingWaterPublications.Add(pair.Key, pair.Value.Clone());
        foreach (var pair in PendingPrimitivePublications)
            clone.PendingPrimitivePublications.Add(pair.Key, pair.Value.Clone());
        return clone;
    }
}

public sealed class CharacterDeprivationWorldDependencies
{
    public CharacterDeprivationWorldDependencies(
        IGridSystemProvider gridSystemProvider,
        IWorldItemStackRuntime itemStackRuntime,
        IWorldFilthQuery filthQuery,
        IWorldWaterQuery waterQuery,
        IRoomLayoutCache roomLayoutCache,
        ICharacterAiWorldRegistry worldRegistry,
        ICharacterLifetimeQuery characterLifetime,
        IFacilityCandidateCache facilityCandidateCache,
        ISurvivalFoodQuery survivalFoodRuntime,
        IEnvironmentWorkPolicy environmentWorkPolicy,
        IRoomEnvironmentExperienceService roomExperience = null,
        IIdleSocialInteractionCommand socialInteractions = null)
    {
        GridSystemProvider = gridSystemProvider
            ?? throw new ArgumentNullException(nameof(gridSystemProvider));
        ItemStackRuntime = itemStackRuntime
            ?? throw new ArgumentNullException(nameof(itemStackRuntime));
        FilthQuery = filthQuery
            ?? throw new ArgumentNullException(nameof(filthQuery));
        WaterQuery = waterQuery
            ?? throw new ArgumentNullException(nameof(waterQuery));
        RoomLayoutCache = roomLayoutCache
            ?? throw new ArgumentNullException(nameof(roomLayoutCache));
        WorldRegistry = worldRegistry
            ?? throw new ArgumentNullException(nameof(worldRegistry));
        CharacterLifetime = characterLifetime
            ?? throw new ArgumentNullException(nameof(characterLifetime));
        FacilityCandidateCache = facilityCandidateCache
            ?? throw new ArgumentNullException(nameof(facilityCandidateCache));
        SurvivalFoodRuntime = survivalFoodRuntime
            ?? throw new ArgumentNullException(nameof(survivalFoodRuntime));
        EnvironmentWorkPolicy = environmentWorkPolicy
            ?? throw new ArgumentNullException(nameof(environmentWorkPolicy));
        RoomExperience = roomExperience;
        SocialInteractions = socialInteractions;
    }

    public IGridSystemProvider GridSystemProvider { get; }
    public IWorldItemStackRuntime ItemStackRuntime { get; }
    public IWorldFilthQuery FilthQuery { get; }
    public IWorldWaterQuery WaterQuery { get; }
    public IRoomLayoutCache RoomLayoutCache { get; }
    public ICharacterAiWorldRegistry WorldRegistry { get; }
    public ICharacterLifetimeQuery CharacterLifetime { get; }
    public IFacilityCandidateCache FacilityCandidateCache { get; }
    public ISurvivalFoodQuery SurvivalFoodRuntime { get; }
    public IEnvironmentWorkPolicy EnvironmentWorkPolicy { get; }
    public IRoomEnvironmentExperienceService RoomExperience { get; }
    public IIdleSocialInteractionCommand SocialInteractions { get; }
}

public sealed class CharacterDeprivationSystemDependencies
{
    public CharacterDeprivationSystemDependencies(
        IGameEventBus gameEventBus,
        IGameClock gameClock,
        IDynamicFrameWorkBudget frameWorkBudget,
        IRandomStreamProvider randomStreamProvider,
        IUiClock uiClock,
        IDoorAccessQuery doorAccessQuery,
        ICharacterNeedBalanceRuntime needBalanceRuntime,
        IDungeonDebugRuleQuery debugRules,
        IHeritableTraitEffectQuery heritableTraits,
        IReproductionService reproduction)
    {
        GameEventBus = gameEventBus
            ?? throw new ArgumentNullException(nameof(gameEventBus));
        GameClock = gameClock
            ?? throw new ArgumentNullException(nameof(gameClock));
        FrameWorkBudget = frameWorkBudget
            ?? throw new ArgumentNullException(nameof(frameWorkBudget));
        RandomStreamProvider = randomStreamProvider
            ?? throw new ArgumentNullException(nameof(randomStreamProvider));
        UiClock = uiClock
            ?? throw new ArgumentNullException(nameof(uiClock));
        DoorAccessQuery = doorAccessQuery
            ?? throw new ArgumentNullException(nameof(doorAccessQuery));
        NeedBalanceRuntime = needBalanceRuntime
            ?? throw new ArgumentNullException(nameof(needBalanceRuntime));
        DebugRules = debugRules
            ?? throw new ArgumentNullException(nameof(debugRules));
        HeritableTraits = heritableTraits
            ?? throw new ArgumentNullException(nameof(heritableTraits));
        Reproduction = reproduction
            ?? throw new ArgumentNullException(nameof(reproduction));
    }

    public IGameEventBus GameEventBus { get; }
    public IGameClock GameClock { get; }
    public IDynamicFrameWorkBudget FrameWorkBudget { get; }
    public IRandomStreamProvider RandomStreamProvider { get; }
    public IUiClock UiClock { get; }
    public IDoorAccessQuery DoorAccessQuery { get; }
    public ICharacterNeedBalanceRuntime NeedBalanceRuntime { get; }
    public IDungeonDebugRuleQuery DebugRules { get; }
    public IHeritableTraitEffectQuery HeritableTraits { get; }
    public IReproductionService Reproduction { get; }
}

public sealed class CharacterDeprivationAuthorityDependencies
{
    public CharacterDeprivationAuthorityDependencies(
        IItemDefinitionCatalog itemCatalog,
        CharacterDeprivationStateStore stateStore,
        ICharacterBodyHealthCommand bodyHealthCommands,
        ICharacterPerformanceQuery performance,
        CharacterPrimitiveSurvivalDependencies primitiveSurvival,
        ICharacterVandalismCommand vandalismCommands = null,
        IPhysicalItemBatchDispositionService batchDispositions = null,
        IDomainFactStagingPublisher facts = null,
        IDomainFactRecoveryPublisher recovery = null,
        IDomainFactPublisher notifications = null)
    {
        ItemCatalog = itemCatalog
            ?? throw new ArgumentNullException(nameof(itemCatalog));
        StateStore = stateStore
            ?? throw new ArgumentNullException(nameof(stateStore));
        BodyHealthCommands = bodyHealthCommands
            ?? throw new ArgumentNullException(nameof(bodyHealthCommands));
        Performance = performance
            ?? throw new ArgumentNullException(nameof(performance));
        PrimitiveSurvival = primitiveSurvival
            ?? throw new ArgumentNullException(nameof(primitiveSurvival));
        VandalismCommands = vandalismCommands;
        BatchDispositions = batchDispositions;
        Facts = facts;
        Recovery = recovery;
        Notifications = notifications;
    }

    public IItemDefinitionCatalog ItemCatalog { get; }
    public CharacterDeprivationStateStore StateStore { get; }
    public ICharacterBodyHealthCommand BodyHealthCommands { get; }
    public ICharacterPerformanceQuery Performance { get; }
    public CharacterPrimitiveSurvivalDependencies PrimitiveSurvival { get; }
    public ICharacterVandalismCommand VandalismCommands { get; }
    internal IPhysicalItemBatchDispositionService BatchDispositions { get; }
    internal IDomainFactStagingPublisher Facts { get; }
    internal IDomainFactRecoveryPublisher Recovery { get; }
    internal IDomainFactPublisher Notifications { get; }

    internal CharacterBreakdownActionRunner CreateBreakdownActionRunner(
        CharacterBreakdownWorld world,
        IRandomStream breakdownRandom,
        ICharacterNeedBalanceRuntime needBalanceRuntime,
        CharacterSafeDrinkPlanner safeDrinkPlanner,
        CharacterEmergencyMovement emergencyMovement,
        CharacterDeprivationDiagnostics diagnostics,
        CharacterDeprivationConsequences consequences,
        CharacterWaterPublicationOutbox waterPublications,
        CharacterPrimitiveSurvivalRunner primitiveSurvivalRunner = null)
    {
        return new CharacterBreakdownActionRunner(
            world,
            new CharacterBreakdownActionPolicyDependencies(
                breakdownRandom,
                needBalanceRuntime,
                ItemCatalog,
                BodyHealthCommands,
                Performance),
            new CharacterBreakdownActionExecutionDependencies(
                StateStore,
                safeDrinkPlanner,
                emergencyMovement,
                diagnostics,
                consequences,
                PrimitiveSurvival.FieldMeals,
                PrimitiveSurvival.Calendar,
                waterPublications,
                VandalismCommands),
            primitiveSurvivalRunner);
    }
}

public sealed class CharacterPrimitiveSurvivalDependencies
{
    [Inject]
    public CharacterPrimitiveSurvivalDependencies(
        IFieldMealConsumptionCommand fieldMeals,
        IItemQuantityReservationService quantityReservations,
        IReservedItemTransferService reservedTransfers,
        IGameCalendar calendar,
        IDomainFactPublisher primitiveFacts)
        : this(
            fieldMeals,
            quantityReservations,
            reservedTransfers,
            calendar,
            primitiveFacts,
            null)
    {
    }

    public CharacterPrimitiveSurvivalDependencies(
        IFieldMealConsumptionCommand fieldMeals,
        IItemQuantityReservationService quantityReservations,
        IReservedItemTransferService reservedTransfers,
        IGameCalendar calendar,
        IDomainFactPublisher primitiveFacts,
        ICharacterPrimitiveSurvivalCoroutineScheduler coroutineScheduler)
    {
        FieldMeals = fieldMeals ?? throw new ArgumentNullException(nameof(fieldMeals));
        QuantityReservations = quantityReservations
            ?? throw new ArgumentNullException(nameof(quantityReservations));
        ReservedTransfers = reservedTransfers
            ?? throw new ArgumentNullException(nameof(reservedTransfers));
        Calendar = calendar ?? throw new ArgumentNullException(nameof(calendar));
        PrimitiveFacts = primitiveFacts
            ?? throw new ArgumentNullException(nameof(primitiveFacts));
        if (primitiveFacts is not IDomainFactRecoveryPublisher)
            throw new ArgumentException("Primitive survival requires durable fact replay.", nameof(primitiveFacts));
        CoroutineScheduler = coroutineScheduler
            ?? UnityCharacterPrimitiveSurvivalCoroutineScheduler.Instance;
    }

    public IFieldMealConsumptionCommand FieldMeals { get; }
    public IItemQuantityReservationService QuantityReservations { get; }
    public IReservedItemTransferService ReservedTransfers { get; }
    public IGameCalendar Calendar { get; }
    public IDomainFactPublisher PrimitiveFacts { get; }
    public ICharacterPrimitiveSurvivalCoroutineScheduler CoroutineScheduler { get; }
}

public interface ICharacterPrimitiveSurvivalCoroutineScheduler
{
    void Start(CharacterActor owner, IEnumerator routine);
}

internal sealed class UnityCharacterPrimitiveSurvivalCoroutineScheduler :
    ICharacterPrimitiveSurvivalCoroutineScheduler
{
    internal static readonly UnityCharacterPrimitiveSurvivalCoroutineScheduler Instance =
        new();

    private UnityCharacterPrimitiveSurvivalCoroutineScheduler()
    {
    }

    public void Start(CharacterActor owner, IEnumerator routine)
    {
        if (owner == null)
            throw new ArgumentNullException(nameof(owner));
        if (routine == null)
            throw new ArgumentNullException(nameof(routine));
        owner.StartCoroutine(routine);
    }
}

public sealed class CharacterDeprivationStateStore
{
    internal const int BurdenKindCount = 6;

    private static readonly string[] ForeignPersistentIdPrefixes =
    {
        "item-instance:",
        "stack:",
        "building:",
        "wildlife-habitat:",
        "filth:",
        "water:"
    };

    private readonly DungeonRuntimeAggregateRootStore aggregateRootStore;

    public CharacterDeprivationStateStore(
        DungeonRuntimeAggregateRootStore aggregateRootStore)
    {
        this.aggregateRootStore = aggregateRootStore
            ?? throw new ArgumentNullException(nameof(aggregateRootStore));
    }

    internal int PublishedRestoreRevision =>
        aggregateRootStore.PublishedRestoreRevision;

    internal bool IsRestoreStaging => aggregateRootStore.IsRestoreStaging;

    private CharacterDeprivationAggregateState ReadState =>
        aggregateRootStore.GetOrCreate(
            () => new CharacterDeprivationAggregateState());

    private CharacterDeprivationAggregateState WriteState =>
        aggregateRootStore.GetOrCreateWritable(
            () => new CharacterDeprivationAggregateState(),
            source => source.Clone());

    internal IEnumerable<KeyValuePair<CharacterId, CharacterDeprivationState>> Entries =>
        ReadState.States;

    internal CharacterDeprivationState Ensure(CharacterActor actor) =>
        Ensure(CharacterPersistentIdentity.Require(actor));

    internal CharacterDeprivationState Ensure(CharacterId characterId)
    {
        RequireCharacterId(characterId);
        CharacterDeprivationAggregateState aggregate = WriteState;
        if (!aggregate.TryGet(characterId, out CharacterDeprivationState state))
        {
            state = CreateState(characterId);
            aggregate.Set(characterId, state);
        }

        EnsureNormalized(state);
        return state;
    }

    internal bool TryGet(
        CharacterActor actor,
        out CharacterDeprivationState state)
    {
        state = null;
        return CharacterPersistentIdentity.TryGet(actor, out CharacterId characterId)
            && ReadState.TryGet(characterId, out state);
    }

    internal bool TryGet(
        CharacterId characterId,
        out CharacterDeprivationState state)
    {
        state = null;
        return characterId.IsValid && ReadState.TryGet(characterId, out state);
    }

    internal bool TryGetWritable(
        CharacterActor actor,
        out CharacterDeprivationState state)
    {
        state = null;
        return CharacterPersistentIdentity.TryGet(actor, out CharacterId characterId)
            && TryGetWritable(characterId, out state);
    }

    internal bool TryGetWritable(
        CharacterId characterId,
        out CharacterDeprivationState state)
    {
        state = null;
        return characterId.IsValid && WriteState.TryGet(characterId, out state);
    }

    internal void Remove(CharacterId characterId)
    {
        RequireCharacterId(characterId);
        if (WriteState.TryGet(characterId, out var state) && state.primitiveSurvivalPending?.IsPending == true)
        {
            var pending = state.primitiveSurvivalPending;
            ValidatePrimitiveSurvivalPending(pending, characterId);
            if (!WriteState.PendingPrimitivePublications.TryAdd(pending.operationId, pending.Clone()))
                throw Invalid(characterId, "primitive publication already retired");
        }
        WriteState.Remove(characterId);
    }

    internal List<PrimitiveSurvivalPendingSaveData> CaptureRetiredPrimitivePublications() =>
        ReadState.PendingPrimitivePublications.OrderBy(pair => pair.Key, StringComparer.Ordinal)
            .Select(pair => pair.Value.Clone()).ToList();

    internal void ClearRetiredPrimitivePublication(string operationId, string publicationKey)
    {
        if (!WriteState.PendingPrimitivePublications.TryGetValue(operationId, out var row)
            || row.publicationKey != publicationKey)
            throw new InvalidOperationException("primitive-retired-publication-ack-conflict");
        WriteState.PendingPrimitivePublications.Remove(operationId);
    }

    internal static void RestoreRetiredPrimitivePublications(CharacterDeprivationAggregateState target,
        IReadOnlyList<PrimitiveSurvivalPendingSaveData> saved)
    {
        if (saved == null || saved.Count > 16384)
            throw new InvalidOperationException("primitive-retired-publications-invalid");
        var operations = new HashSet<string>(target.States.Values
            .Where(state => state.primitiveSurvivalPending.IsPending)
            .Select(state => state.primitiveSurvivalPending.operationId), StringComparer.Ordinal);
        var keys = new HashSet<string>(target.States.Values
            .Where(state => state.primitiveSurvivalPending.IsPending)
            .Select(state => state.primitiveSurvivalPending.publicationKey), StringComparer.Ordinal);
        string previous = string.Empty;
        foreach (var pending in saved)
        {
            PrimitiveSurvivalCompletedFact.ValidateSaved(pending, pending?.characterId);
            if (!pending.IsPending || !operations.Add(pending.operationId) || !keys.Add(pending.publicationKey)
                || previous.Length > 0 && string.CompareOrdinal(previous, pending.operationId) >= 0)
                throw new InvalidOperationException("primitive-retired-publication-duplicate-or-order");
            target.PendingPrimitivePublications.Add(pending.operationId, pending.Clone());
            previous = pending.operationId;
        }
    }

    internal bool TryGetPrimitiveSurvivalPending(
        CharacterId characterId,
        out PrimitiveSurvivalPendingSaveData pending)
    {
        pending = null;
        if (!characterId.IsValid
            || !ReadState.TryGet(characterId, out CharacterDeprivationState state)
            || state?.primitiveSurvivalPending?.IsPending != true)
        {
            var retired = ReadState.PendingPrimitivePublications.Values
                .FirstOrDefault(row => row.characterId == characterId.Value);
            pending = retired?.Clone();
            return pending != null;
        }

        pending = ClonePrimitiveSurvivalPending(state.primitiveSurvivalPending);
        return true;
    }

    internal void RecordPrimitiveSurvivalPending(
        CharacterId characterId,
        PrimitiveSurvivalPendingSaveData pending)
    {
        RequireCharacterId(characterId);
        ValidatePrimitiveSurvivalPending(pending, characterId);
        CharacterDeprivationState state = Ensure(characterId);
        if (state.primitiveSurvivalPending?.IsPending == true
            || WriteState.PendingPrimitivePublications.Values.Any(row => row.characterId == characterId.Value))
        {
            throw Invalid(
                characterId,
                "already contains a primitive-survival pending receipt");
        }
        state.primitiveSurvivalPending = ClonePrimitiveSurvivalPending(pending);
    }

    internal void ClearPrimitiveSurvivalPending(
        CharacterId characterId,
        string expectedParentOperationId)
    {
        RequireCharacterId(characterId);
        string expected = expectedParentOperationId ?? string.Empty;
        if (WriteState.PendingPrimitivePublications.TryGetValue(expected, out var retired)
            && retired.characterId == characterId.Value)
        {
            WriteState.PendingPrimitivePublications.Remove(expected);
            return;
        }
        if (!TryGetWritable(characterId, out CharacterDeprivationState state)
            || state?.primitiveSurvivalPending?.IsPending != true
            || !string.Equals(
                state.primitiveSurvivalPending.operationId,
                expected,
                StringComparison.Ordinal))
        {
            throw Invalid(
                characterId,
                "does not contain the expected primitive-survival pending receipt");
        }
        state.primitiveSurvivalPending = new PrimitiveSurvivalPendingSaveData();
    }

    internal void BlockPrimitiveSurvivalRecovery(CharacterId characterId, string operationId, string failure)
    {
        if (!TryGetWritable(characterId, out CharacterDeprivationState state)
            || state.primitiveSurvivalPending?.operationId != operationId)
            throw Invalid(characterId, "cannot mark an unknown primitive operation rollback failure");
        state.primitiveSurvivalPending.rollbackBlocked = true;
        state.primitiveSurvivalPending.rollbackFailure = string.IsNullOrEmpty(failure) ? "primitive-rollback-failed" : failure;
    }

    internal List<CharacterDeprivationState> Capture()
    {
        return ReadState.States
            .OrderBy(pair => pair.Key.Value, StringComparer.Ordinal)
            .Select(pair => CloneState(pair.Value, clearTransientTarget: true))
            .ToList();
    }

    internal List<CharacterCorpseConsumptionPublicationData> CaptureCorpsePublications() =>
        ReadState.PendingCorpsePublications.OrderBy(pair => pair.Key, StringComparer.Ordinal)
            .Select(pair => pair.Value.Clone()).ToList();

    internal List<CharacterWaterPublicationData> CaptureWaterPublications() =>
        ReadState.PendingWaterPublications.OrderBy(pair => pair.Key, StringComparer.Ordinal)
            .Select(pair => pair.Value.Clone()).ToList();

    internal bool TryGetWaterPublication(string characterId, out CharacterWaterPublicationData pending)
    {
        bool found = ReadState.PendingWaterPublications.TryGetValue(characterId, out var value);
        pending = found ? value.Clone() : null; return found;
    }
    internal void RecordWaterPublication(CharacterWaterPublicationData pending)
    {
        var fact = RequireWaterPublication(pending);
        if (!WriteState.PendingWaterPublications.TryAdd(fact.Data.characterId, pending.Clone()))
            throw new InvalidOperationException("water-publication-owner-already-pending");
    }
    internal void MarkWaterNotificationDispatched(string characterId, string publicationKey)
    {
        if (!WriteState.PendingWaterPublications.TryGetValue(characterId, out var pending)
            || pending.publicationKey != publicationKey)
            throw new InvalidOperationException("water-notification-owner-conflict");
        pending.notificationDispatched = true;
    }
    internal void ClearWaterPublication(string characterId, string publicationKey)
    {
        if (!WriteState.PendingWaterPublications.TryGetValue(characterId, out var pending)
            || pending.publicationKey != publicationKey)
            throw new InvalidOperationException("water-publication-owner-ack-conflict");
        WriteState.PendingWaterPublications.Remove(characterId);
    }
    internal static void RestoreWaterPublications(CharacterDeprivationAggregateState target,
        IReadOnlyList<CharacterWaterPublicationData> saved)
    {
        if (saved == null || saved.Count > 16384) throw new InvalidOperationException("water-publication-list-invalid");
        string previous = string.Empty;
        foreach (var pending in saved)
        {
            string characterId = RequireWaterPublication(pending).Data.characterId;
            if (previous.Length > 0 && string.CompareOrdinal(previous, characterId) >= 0
                || !target.PendingWaterPublications.TryAdd(characterId, pending.Clone()))
                throw new InvalidOperationException("water-publication-order-or-duplicate-invalid");
            previous = characterId;
        }
    }
    private static CharacterWaterConsumedFact RequireWaterPublication(CharacterWaterPublicationData pending)
    {
        if (pending == null || !DomainFactValueSyntax.IsText(pending.publicationKey, 2048, false)
            || pending.publicationKey != pending.publicationKey.Trim())
            throw new InvalidOperationException("water-publication-reference-invalid");
        return new CharacterWaterConsumedFact(pending.fact);
    }

    internal bool TryGetCorpsePublication(string operation, out CharacterCorpseConsumptionPublicationData pending)
    {
        bool found = ReadState.PendingCorpsePublications.TryGetValue(operation, out var value);
        pending = found ? value.Clone() : null; return found;
    }

    internal void RecordCorpsePublication(CharacterCorpseConsumptionPublicationData pending)
    {
        var fact = RequireCorpsePublication(pending);
        if (!WriteState.PendingCorpsePublications.TryAdd(fact.Physical.Receipt.OperationId, pending.Clone()))
            throw new InvalidOperationException("corpse-publication-owner-already-pending");
    }

    internal void ClearCorpsePublication(string operation, string publicationKey)
    {
        if (!WriteState.PendingCorpsePublications.TryGetValue(operation, out var pending)
            || pending.publicationKey != publicationKey)
            throw new InvalidOperationException("corpse-publication-owner-ack-conflict");
        WriteState.PendingCorpsePublications.Remove(operation);
    }

    internal static void RestoreCorpsePublications(CharacterDeprivationAggregateState target,
        IReadOnlyList<CharacterCorpseConsumptionPublicationData> saved)
    {
        if (saved == null || saved.Count > 16384) throw new InvalidOperationException("corpse-publication-list-invalid");
        string previous = string.Empty;
        foreach (var pending in saved)
        {
            string operation = RequireCorpsePublication(pending).Physical.Receipt.OperationId;
            if (previous.Length > 0 && string.CompareOrdinal(previous, operation) >= 0
                || !target.PendingCorpsePublications.TryAdd(operation, pending.Clone()))
                throw new InvalidOperationException("corpse-publication-order-or-duplicate-invalid");
            previous = operation;
        }
    }

    private static CharacterCorpseConsumedFact RequireCorpsePublication(CharacterCorpseConsumptionPublicationData pending)
    {
        if (pending == null || !DungeonStory.Foundation.Facts.DomainFactValueSyntax.IsText(pending.publicationKey, 2048, false)
            || pending.publicationKey != pending.publicationKey.Trim())
            throw new InvalidOperationException("corpse-publication-reference-invalid");
        return CharacterCorpseConsumedFact.FromSave(pending.fact);
    }

    internal CharacterDeprivationAggregateState CaptureTransactionState() =>
        ReadState.Clone();

    internal void RestoreTransactionState(
        CharacterDeprivationAggregateState snapshot) =>
        aggregateRootStore.Replace(
            snapshot ?? throw new ArgumentNullException(nameof(snapshot)));

    internal void Restore(
        IEnumerable<CharacterDeprivationState> savedStates,
        IReadOnlyCollection<CharacterId> knownCharacterIds)
    {
        CharacterDeprivationAggregateState restored =
            BuildValidatedAggregate(savedStates, knownCharacterIds);
        aggregateRootStore.Replace(restored);
    }

    internal void ReplaceValidatedAggregate(
        CharacterDeprivationAggregateState restored)
    {
        aggregateRootStore.Replace(
            restored ?? throw new ArgumentNullException(nameof(restored)));
    }

    internal static CharacterDeprivationAggregateState BuildValidatedAggregate(
        IEnumerable<CharacterDeprivationState> savedStates,
        IReadOnlyCollection<CharacterId> knownCharacterIds)
    {
        if (savedStates == null)
        {
            throw new InvalidOperationException(
                "Deprivation payload has no character collection.");
        }

        if (knownCharacterIds == null)
        {
            throw new ArgumentNullException(nameof(knownCharacterIds));
        }

        HashSet<CharacterId> known = new HashSet<CharacterId>();
        foreach (CharacterId characterId in knownCharacterIds)
        {
            RequireCharacterId(characterId);
            if (!known.Add(characterId))
            {
                throw new InvalidOperationException(
                    $"World state contains duplicate CharacterId '{characterId.Value}'.");
            }
        }

        CharacterDeprivationAggregateState restored =
            new CharacterDeprivationAggregateState();
        foreach (CharacterDeprivationState source in savedStates)
        {
            if (source == null)
            {
                throw new InvalidOperationException(
                    "Deprivation payload contains a null character state.");
            }

            CharacterId characterId = ParsePayloadCharacterId(source.characterId);
            if (!known.Contains(characterId))
            {
                throw new InvalidOperationException(
                    $"Deprivation payload references unknown CharacterId '{characterId.Value}'.");
            }

            if (restored.TryGet(characterId, out _))
            {
                throw new InvalidOperationException(
                    $"Deprivation payload contains duplicate CharacterId '{characterId.Value}'.");
            }

            ValidateState(source, characterId);
            restored.Set(
                characterId,
                CloneState(source, clearTransientTarget: true));
        }

        return restored;
    }

    internal bool TryBeginBreakdown(
        CharacterId characterId,
        DeprivationKind cause,
        CharacterBreakdownKind kind,
        float startedAt,
        float suppressionResistance,
        string reason,
        out CharacterDeprivationState state,
        out int generation)
    {
        state = Ensure(characterId);
        generation = state.breakdownGeneration;
        if (state.breakdown.active)
        {
            return false;
        }

        checked
        {
            state.breakdownGeneration++;
        }
        generation = state.breakdownGeneration;
        state.breakdown = new CharacterBreakdownState
        {
            previousVariant = state.breakdown.variant,
            active = true,
            cause = cause,
            kind = kind,
            startedAt = Mathf.Max(0f, startedAt),
            suppressionResistance = Mathf.Max(0f, suppressionResistance),
            lastReplanReason = reason ?? string.Empty
        };
        return true;
    }

    internal bool TryClaimBreakdownSideEffects(
        CharacterId characterId,
        int generation)
    {
        if (generation <= 0
            || !TryGetWritable(characterId, out CharacterDeprivationState state)
            || state.breakdownGeneration != generation
            || state.dispatchedBreakdownGeneration >= generation)
        {
            return false;
        }

        state.dispatchedBreakdownGeneration = generation;
        return true;
    }

    internal static DeprivationBurdenSaveData GetBurden(
        CharacterDeprivationState state,
        DeprivationKind kind)
    {
        if (state == null)
        {
            throw new ArgumentNullException(nameof(state));
        }

        int index = (int)kind;
        if (index < 0 || index >= BurdenKindCount)
        {
            throw new ArgumentOutOfRangeException(
                nameof(kind),
                kind,
                "Unsupported deprivation kind.");
        }

        EnsureNormalized(state);
        return state.burdens[index];
    }

    internal static CharacterBreakdownState CloneBreakdown(
        CharacterBreakdownState state,
        bool clearTransientTarget = false)
    {
        state ??= new CharacterBreakdownState();
        return new CharacterBreakdownState
        {
            active = state.active,
            kind = state.kind,
            cause = state.cause,
            targetId = clearTransientTarget
                ? string.Empty
                : state.targetId ?? string.Empty,
            targetGridX = clearTransientTarget ? 0 : state.targetGridX,
            targetGridY = clearTransientTarget ? 0 : state.targetGridY,
            startedAt = state.startedAt,
            suppressionResistance = state.suppressionResistance,
            lastReplanReason = state.lastReplanReason ?? string.Empty,
            variant = state.variant,
            previousVariant = state.previousVariant,
            phase = state.phase,
            progress = state.progress,
            remainingSeconds = state.remainingSeconds,
            timerInitialized = state.timerInitialized,
            hadAccident = state.hadAccident,
            controlRecoveryRequested = state.controlRecoveryRequested,
            focusId = state.focusId ?? string.Empty,
            pendingOperationId = state.pendingOperationId ?? string.Empty
        };
    }

    internal static CharacterDeprivationState CloneState(
        CharacterDeprivationState state,
        bool clearTransientTarget)
    {
        if (state == null)
        {
            throw new ArgumentNullException(nameof(state));
        }

        CharacterDeprivationState clone = new CharacterDeprivationState
        {
            characterId = state.characterId ?? string.Empty,
            burdens = (state.burdens ?? new List<DeprivationBurdenSaveData>())
                .Where(entry => entry != null)
                .Select(entry => new DeprivationBurdenSaveData
                {
                    kind = entry.kind,
                    burden = entry.burden,
                    maximumHeldSeconds = entry.maximumHeldSeconds,
                    nextBreakdownCheckAt = entry.nextBreakdownCheckAt,
                    nextDamageAt = entry.nextDamageAt
                }).ToList(),
            breakdown = CloneBreakdown(state.breakdown, clearTransientTarget),
            tabooMemories = new List<string>(
                state.tabooMemories ?? new List<string>()),
            infectionBurden = state.infectionBurden,
            lastUpdatedAt = state.lastUpdatedAt,
            nextSafeReliefAttemptAt = state.nextSafeReliefAttemptAt,
            breakdownGeneration = state.breakdownGeneration,
            dispatchedBreakdownGeneration = state.dispatchedBreakdownGeneration,
            primitiveSurvivalPending = ClonePrimitiveSurvivalPending(
                state.primitiveSurvivalPending)
        };
        EnsureNormalized(clone);
        return clone;
    }

    internal static void RequireCharacterId(CharacterId characterId)
    {
        if (!characterId.IsValid || IsForeignPersistentId(characterId.Value))
        {
            throw new ArgumentException(
                $"'{characterId.Value}' is not a valid CharacterId for deprivation state.",
                nameof(characterId));
        }
    }

    private static CharacterId ParsePayloadCharacterId(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)
            || !string.Equals(raw, raw.Trim(), StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                "Deprivation payload contains an empty or non-canonical CharacterId.");
        }

        CharacterId characterId = (CharacterId)raw;
        try
        {
            RequireCharacterId(characterId);
        }
        catch (ArgumentException exception)
        {
            throw new InvalidOperationException(
                $"Deprivation payload contains invalid CharacterId '{raw}'.",
                exception);
        }
        return characterId;
    }

    private static bool IsForeignPersistentId(string value)
    {
        for (int i = 0; i < ForeignPersistentIdPrefixes.Length; i++)
        {
            if (value.StartsWith(
                    ForeignPersistentIdPrefixes[i],
                    StringComparison.Ordinal))
            {
                return true;
            }
        }
        return false;
    }

    private static CharacterDeprivationState CreateState(CharacterId characterId)
    {
        CharacterDeprivationState state = new CharacterDeprivationState
        {
            characterId = characterId.Value
        };
        EnsureNormalized(state);
        return state;
    }

    private static void EnsureNormalized(CharacterDeprivationState state)
    {
        state.burdens ??= new List<DeprivationBurdenSaveData>();
        state.breakdown ??= new CharacterBreakdownState();
        state.tabooMemories ??= new List<string>();
        state.primitiveSurvivalPending ??= new PrimitiveSurvivalPendingSaveData();
        NormalizeBurdens(state.burdens);
    }

    private static void NormalizeBurdens(
        List<DeprivationBurdenSaveData> burdens)
    {
        bool normalized = burdens.Count == BurdenKindCount;
        if (normalized)
        {
            for (int index = 0; index < BurdenKindCount; index++)
            {
                DeprivationBurdenSaveData burden = burdens[index];
                if (burden == null || (int)burden.kind != index)
                {
                    normalized = false;
                    break;
                }
            }
        }
        if (normalized)
        {
            return;
        }

        DeprivationBurdenSaveData[] byKind =
            new DeprivationBurdenSaveData[BurdenKindCount];
        foreach (DeprivationBurdenSaveData burden in burdens)
        {
            int index = burden != null ? (int)burden.kind : -1;
            if (index >= 0 && index < BurdenKindCount && byKind[index] == null)
            {
                byKind[index] = burden;
            }
        }

        burdens.Clear();
        for (int index = 0; index < BurdenKindCount; index++)
        {
            burdens.Add(
                byKind[index]
                ?? new DeprivationBurdenSaveData
                {
                    kind = (DeprivationKind)index
                });
        }
    }

    private static void ValidateState(
        CharacterDeprivationState state,
        CharacterId characterId)
    {
        if (state.burdens == null
            || state.burdens.Count != BurdenKindCount)
        {
            throw Invalid(characterId, "must contain exactly six burdens");
        }

        bool[] seen = new bool[BurdenKindCount];
        for (int index = 0; index < state.burdens.Count; index++)
        {
            DeprivationBurdenSaveData burden = state.burdens[index];
            int kindIndex = burden != null ? (int)burden.kind : -1;
            if (kindIndex < 0
                || kindIndex >= BurdenKindCount
                || seen[kindIndex]
                || kindIndex != index)
            {
                throw Invalid(characterId, "contains missing, duplicate, or unordered burdens");
            }

            seen[kindIndex] = true;
            RequireFiniteRange(burden.burden, 0f, 100f, characterId, "burden");
            RequireFiniteRange(
                burden.maximumHeldSeconds,
                0f,
                float.MaxValue,
                characterId,
                "maximum-held time");
            RequireFiniteRange(
                burden.nextBreakdownCheckAt,
                0f,
                float.MaxValue,
                characterId,
                "breakdown cooldown");
            RequireFiniteRange(
                burden.nextDamageAt,
                0f,
                float.MaxValue,
                characterId,
                "damage cooldown");
        }

        if (state.breakdown == null)
        {
            throw Invalid(characterId, "has no breakdown state");
        }
        if (!Enum.IsDefined(typeof(DeprivationKind), state.breakdown.cause)
            || !Enum.IsDefined(typeof(CharacterBreakdownKind), state.breakdown.kind)
            || (state.breakdown.active
                && state.breakdown.kind == CharacterBreakdownKind.None))
        {
            throw Invalid(characterId, "contains an invalid breakdown kind or cause");
        }
        if (!string.IsNullOrEmpty(state.breakdown.targetId)
            || state.breakdown.targetGridX != 0
            || state.breakdown.targetGridY != 0)
        {
            throw Invalid(
                characterId,
                "contains a transient breakdown target; routing caches are not persistent");
        }

        if (!Enum.IsDefined(typeof(CharacterBreakdownVariant), state.breakdown.variant)
            || !Enum.IsDefined(typeof(CharacterBreakdownVariant), state.breakdown.previousVariant)
            || state.breakdown.variant != CharacterBreakdownVariant.None
                && (!CharacterBreakdownVariantCatalog.TryGet(state.breakdown.variant, out var variant)
                    || variant.Cause != state.breakdown.cause)
            || state.breakdown.phase < 0 || state.breakdown.phase > 32
            || state.breakdown.progress < 0
            || state.breakdown.focusId == null || state.breakdown.pendingOperationId == null)
            throw Invalid(characterId, "contains invalid breakdown episode progress");
        RequireFiniteRange(state.breakdown.remainingSeconds, 0f, float.MaxValue,
            characterId, "breakdown remaining time");

        RequireFiniteRange(
            state.breakdown.startedAt,
            0f,
            float.MaxValue,
            characterId,
            "breakdown start time");
        RequireFiniteRange(
            state.breakdown.suppressionResistance,
            0f,
            float.MaxValue,
            characterId,
            "suppression resistance");
        RequireFiniteRange(
            state.infectionBurden,
            0f,
            100f,
            characterId,
            "infection burden");
        RequireFiniteRange(
            state.lastUpdatedAt,
            0f,
            float.MaxValue,
            characterId,
            "last update time");
        RequireFiniteRange(
            state.nextSafeReliefAttemptAt,
            0f,
            float.MaxValue,
            characterId,
            "safe-relief cooldown");
        if (state.breakdownGeneration < 0
            || state.dispatchedBreakdownGeneration < 0
            || state.dispatchedBreakdownGeneration > state.breakdownGeneration
            || (state.breakdown.active
                && (state.breakdownGeneration <= 0
                    || state.dispatchedBreakdownGeneration
                        != state.breakdownGeneration)))
        {
            throw Invalid(characterId, "contains an invalid breakdown generation");
        }
        if (state.tabooMemories == null
            || state.tabooMemories.Count > 24
            || state.tabooMemories.Any(memory => string.IsNullOrWhiteSpace(memory)))
        {
            throw Invalid(characterId, "contains invalid taboo memories");
        }
        ValidatePrimitiveSurvivalPending(
            state.primitiveSurvivalPending,
            characterId);
    }

    private static PrimitiveSurvivalPendingSaveData ClonePrimitiveSurvivalPending(PrimitiveSurvivalPendingSaveData source) =>
        source?.Clone() ?? new PrimitiveSurvivalPendingSaveData();

    private static void ValidatePrimitiveSurvivalPending(PrimitiveSurvivalPendingSaveData pending, CharacterId characterId) =>
        PrimitiveSurvivalCompletedFact.ValidateSaved(pending, characterId.Value);

    private static bool IsCanonicalKindId(string value, string kind) =>
        !string.IsNullOrWhiteSpace(value)
        && string.Equals(value, value.Trim(), StringComparison.Ordinal)
        && value.StartsWith(kind + ":", StringComparison.Ordinal)
        && value.Length > kind.Length + 1;

    private static void RequireFiniteRange(
        float value,
        float minimum,
        float maximum,
        CharacterId characterId,
        string field)
    {
        if (float.IsNaN(value)
            || float.IsInfinity(value)
            || value < minimum
            || value > maximum)
        {
            throw Invalid(characterId, $"contains invalid {field}");
        }
    }

    private static InvalidOperationException Invalid(
        CharacterId characterId,
        string detail) =>
        new InvalidOperationException(
            $"Deprivation state '{characterId.Value}' {detail}.");
}

public sealed class DarkSurvivalRestoreCandidate
{
    internal DarkSurvivalRestoreCandidate(
        CharacterDeprivationAggregateState characters,
        WorldFilthRestoreCandidate filth,
        WorldWaterRestoreCandidate water)
    {
        Characters = characters ?? throw new ArgumentNullException(nameof(characters));
        Filth = filth ?? throw new ArgumentNullException(nameof(filth));
        Water = water ?? throw new ArgumentNullException(nameof(water));
    }

    internal CharacterDeprivationAggregateState Characters { get; }
    internal WorldFilthRestoreCandidate Filth { get; }
    internal WorldWaterRestoreCandidate Water { get; }
}

internal sealed class CharacterDeprivationPersistenceCoordinator
{
    private readonly CharacterDeprivationStateStore stateStore;
    private readonly ICharacterAiWorldRegistry worldRegistry;
    private readonly ICharacterLifetimeQuery characterLifetime;
    private readonly IWorldFilthQuery filthQuery;
    private readonly IWorldWaterQuery waterQuery;

    internal CharacterDeprivationPersistenceCoordinator(
        CharacterDeprivationStateStore stateStore,
        ICharacterAiWorldRegistry worldRegistry,
        ICharacterLifetimeQuery characterLifetime,
        IWorldFilthQuery filthQuery,
        IWorldWaterQuery waterQuery)
    {
        this.stateStore = stateStore
            ?? throw new ArgumentNullException(nameof(stateStore));
        this.worldRegistry = worldRegistry
            ?? throw new ArgumentNullException(nameof(worldRegistry));
        this.characterLifetime = characterLifetime
            ?? throw new ArgumentNullException(nameof(characterLifetime));
        this.filthQuery = filthQuery
            ?? throw new ArgumentNullException(nameof(filthQuery));
        this.waterQuery = waterQuery
            ?? throw new ArgumentNullException(nameof(waterQuery));
    }

    internal DungeonDarkSurvivalSaveData Capture()
    {
        HashSet<CharacterId> persistentIds = new HashSet<CharacterId>(
            (characterLifetime.AllCharacters ?? Array.Empty<CharacterActor>())
                .Where(CharacterWorldPersistenceRules.IsPersistentActor)
                .Select(actor => actor.BuildingCharacterId));
        List<WorldFilthSaveData> capturedFilth = filthQuery.CaptureFilth()
            .Select(CloneFilth)
            .ToList();
        foreach (WorldFilthSaveData filth in capturedFilth)
        {
            if (!string.IsNullOrWhiteSpace(filth.sourceCharacterId)
                && !persistentIds.Contains(
                    new CharacterId(filth.sourceCharacterId)))
            {
                filth.sourceCharacterId = string.Empty;
            }
        }

        return new DungeonDarkSurvivalSaveData
        {
            version = DungeonDarkSurvivalSaveData.CurrentVersion,
            nextFilthSequence = filthQuery.NextFilthSequence,
            nextWaterSequence = waterQuery.NextWaterSequence,
            characters = stateStore.Capture()
                .Where(state => state != null
                    && persistentIds.Contains(
                        new CharacterId(state.characterId)))
                .ToList(),
            filth = capturedFilth,
            waterSources = waterQuery.CaptureWaterSources(),
            pendingCorpsePublications = stateStore.CaptureCorpsePublications(),
            pendingWaterPublications = stateStore.CaptureWaterPublications(),
            pendingPrimitivePublications = stateStore.CaptureRetiredPrimitivePublications()
                .Concat(stateStore.Capture().Where(state => !persistentIds.Contains(new CharacterId(state.characterId))
                    && state.primitiveSurvivalPending.IsPending).Select(state => state.primitiveSurvivalPending.Clone()))
                .OrderBy(row => row.operationId, StringComparer.Ordinal).ToList()
        };
    }

    internal DarkSurvivalRestoreCandidate BuildRestoreCandidate(
        DungeonDarkSurvivalSaveData saveData)
    {
        DungeonDarkSurvivalSaveData source = RequireCurrent(saveData);
        IReadOnlyCollection<CharacterId> knownCharacterIds =
            CaptureKnownCharacterIds();
        CharacterDeprivationAggregateState restoredCharacters =
            CharacterDeprivationStateStore.BuildValidatedAggregate(
                source.characters,
                knownCharacterIds);
        CharacterDeprivationStateStore.RestoreCorpsePublications(restoredCharacters, source.pendingCorpsePublications);
        CharacterDeprivationStateStore.RestoreWaterPublications(restoredCharacters, source.pendingWaterPublications);
        CharacterDeprivationStateStore.RestoreRetiredPrimitivePublications(restoredCharacters, source.pendingPrimitivePublications);
        ValidateWorldPayload(
            source,
            knownCharacterIds,
            requireKnownFilthSources: true);

        IWorldFilthRestoreCandidatePort filthRestore = filthQuery
            as IWorldFilthRestoreCandidatePort
            ?? throw new InvalidOperationException(
                "World filth runtime has no strict restore candidate port.");
        IWorldWaterRestoreCandidatePort waterRestore = waterQuery
            as IWorldWaterRestoreCandidatePort
            ?? throw new InvalidOperationException(
                "World water runtime has no strict restore candidate port.");

        return new DarkSurvivalRestoreCandidate(
            restoredCharacters,
            filthRestore.BuildRestoreCandidate(
                source.filth.Select(CloneFilth).ToArray(),
                source.nextFilthSequence),
            waterRestore.BuildRestoreCandidate(
                source.waterSources.Select(CloneWater).ToArray(),
                source.nextWaterSequence));
    }

    internal static void ValidatePayloadShape(
        DungeonDarkSurvivalSaveData saveData)
    {
        DungeonDarkSurvivalSaveData source = RequireCurrent(saveData);
        if (source.characters == null)
        {
            throw new InvalidOperationException(
                "Dark-survival payload is missing character states.");
        }

        HashSet<CharacterId> payloadCharacterIds = new HashSet<CharacterId>();
        foreach (CharacterDeprivationState state in source.characters)
        {
            CharacterId characterId = new CharacterId(state?.characterId);
            CharacterDeprivationStateStore.RequireCharacterId(characterId);
            payloadCharacterIds.Add(characterId);
        }

        // Preflight is intentionally independent of the current live world.
        // Exact cross-section ownership is checked again while staging, after
        // characters.world has published its detached candidate view.
        var validated = CharacterDeprivationStateStore.BuildValidatedAggregate(
            source.characters,
            payloadCharacterIds);
        CharacterDeprivationStateStore.RestoreCorpsePublications(validated, source.pendingCorpsePublications);
        CharacterDeprivationStateStore.RestoreWaterPublications(validated, source.pendingWaterPublications);
        CharacterDeprivationStateStore.RestoreRetiredPrimitivePublications(validated, source.pendingPrimitivePublications);
        ValidateWorldPayload(
            source,
            payloadCharacterIds,
            requireKnownFilthSources: false);
    }

    internal void PublishRestoreCandidate(DarkSurvivalRestoreCandidate candidate)
    {
        if (candidate == null)
        {
            throw new ArgumentNullException(nameof(candidate));
        }
        stateStore.ReplaceValidatedAggregate(candidate.Characters);
        ((IWorldFilthRestoreCandidatePort)filthQuery)
            .PublishRestoreCandidate(candidate.Filth);
        ((IWorldWaterRestoreCandidatePort)waterQuery)
            .PublishRestoreCandidate(candidate.Water);
    }

    private IReadOnlyCollection<CharacterId> CaptureKnownCharacterIds()
    {
        HashSet<CharacterId> known = new HashSet<CharacterId>();
        IReadOnlyList<CharacterActor> actors = worldRegistry.Characters;
        for (int index = 0; index < actors.Count; index++)
        {
            CharacterActor actor = actors[index];
            if (actor == null)
            {
                continue;
            }

            CharacterId characterId = CharacterPersistentIdentity.Require(actor);
            CharacterDeprivationStateStore.RequireCharacterId(characterId);
            if (!known.Add(characterId))
            {
                throw new InvalidOperationException(
                    $"World state contains duplicate CharacterId '{characterId.Value}'.");
            }
        }

        return known;
    }

    private static DungeonDarkSurvivalSaveData RequireCurrent(
        DungeonDarkSurvivalSaveData saveData)
    {
        DungeonDarkSurvivalSaveData source = saveData
            ?? throw new ArgumentNullException(nameof(saveData));
        if (source.version != DungeonDarkSurvivalSaveData.CurrentVersion)
        {
            throw new InvalidOperationException(
                $"Unsupported dark survival save version {source.version}.");
        }
        return source;
    }

    internal static void ValidateWorldPayload(
        DungeonDarkSurvivalSaveData source,
        IReadOnlyCollection<CharacterId> knownCharacterIds,
        bool requireKnownFilthSources)
    {
        if (source.nextFilthSequence < 1 || source.nextWaterSequence < 1)
        {
            throw new InvalidOperationException(
                "Dark-survival payload contains an invalid world sequence.");
        }
        if (source.filth == null || source.waterSources == null)
        {
            throw new InvalidOperationException(
                "Dark-survival payload is missing world-state collections.");
        }

        HashSet<CharacterId> known = new HashSet<CharacterId>(knownCharacterIds);
        HashSet<string> filthIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (WorldFilthSaveData filth in source.filth)
        {
            if (filth == null
                || !IsCanonicalKindId(filth.filthId, "filth")
                || !filthIds.Add(filth.filthId)
                || !Enum.IsDefined(typeof(WorldFilthType), filth.type)
                || !IsFiniteInRange(filth.amount, float.Epsilon, float.MaxValue)
                || !IsFiniteInRange(filth.infectionRisk, 0f, 1f))
            {
                throw new InvalidOperationException(
                    "Dark-survival payload contains invalid or duplicate filth state.");
            }

            if (!string.IsNullOrEmpty(filth.sourceCharacterId))
            {
                if (!IsCanonicalId(filth.sourceCharacterId))
                {
                    throw new InvalidOperationException(
                        "Filth state contains a non-canonical source CharacterId.");
                }

                CharacterId sourceId = (CharacterId)filth.sourceCharacterId;
                CharacterDeprivationStateStore.RequireCharacterId(sourceId);
                if (requireKnownFilthSources && !known.Contains(sourceId))
                {
                    throw new InvalidOperationException(
                        $"Filth state references unknown CharacterId '{sourceId.Value}'.");
                }
            }
        }

        HashSet<string> waterIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (WorldWaterSourceSaveData water in source.waterSources)
        {
            if (water == null
                || !IsCanonicalKindId(water.sourceId, "water")
                || !waterIds.Add(water.sourceId)
                || !Enum.IsDefined(typeof(GridCellTerrainType), water.terrainType)
                || !Enum.IsDefined(typeof(WorldWaterQuality), water.quality)
                || !IsFiniteInRange(water.capacity, float.Epsilon, float.MaxValue)
                || !IsFiniteInRange(water.remaining, 0f, water.capacity)
                || !IsFiniteInRange(
                    water.regenerationPerSecond,
                    0f,
                    float.MaxValue)
                || water.pathogenDiseaseId == null)
            {
                throw new InvalidOperationException(
                    "Dark-survival payload contains invalid or duplicate water-source state.");
            }
        }
    }

    private static bool IsCanonicalKindId(string value, string kind) =>
        IsCanonicalId(value)
        && value.StartsWith(kind + ":", StringComparison.Ordinal)
        && value.Length > kind.Length + 1;

    private static bool IsCanonicalId(string value) =>
        !string.IsNullOrWhiteSpace(value)
        && string.Equals(value, value.Trim(), StringComparison.Ordinal);

    private static bool IsFiniteInRange(
        float value,
        float minimum,
        float maximum) =>
        !float.IsNaN(value)
        && !float.IsInfinity(value)
        && value >= minimum
        && value <= maximum;

    private static WorldFilthSaveData CloneFilth(WorldFilthSaveData source) =>
        new WorldFilthSaveData
        {
            filthId = source.filthId,
            type = source.type,
            gridX = source.gridX,
            gridY = source.gridY,
            amount = source.amount,
            infectionRisk = source.infectionRisk,
            sourceCharacterId = source.sourceCharacterId,
            wallStain = source.wallStain
        };

    private static WorldWaterSourceSaveData CloneWater(
        WorldWaterSourceSaveData source) =>
        new WorldWaterSourceSaveData
        {
            sourceId = source.sourceId,
            gridX = source.gridX,
            gridY = source.gridY,
            terrainType = source.terrainType,
            quality = source.quality,
            capacity = source.capacity,
            remaining = source.remaining,
            regenerationPerSecond = source.regenerationPerSecond,
            pathogenDiseaseId = source.pathogenDiseaseId ?? string.Empty
        };
}

public static class CharacterDeprivationAuthorityDebugScenarios
{
    public static List<string> RunAll()
    {
        List<string> errors = new List<string>();
        Run("typed_v2_round_trip", VerifyTypedRoundTrip, errors);
        Run("invalid_payload_no_mutation", VerifyInvalidPayloadNoMutation, errors);
        Run("typed_id_collision_rejected", VerifyTypedIdCollisionRejected, errors);
        Run("duplicate_character_id_rejected", VerifyDuplicateCharacterIdRejected, errors);
        Run("unknown_world_reference_rejected", VerifyUnknownWorldReference, errors);
        Run("breakdown_side_effect_once", VerifyBreakdownSideEffectOnce, errors);
        Run("consecutive_run_scope_isolation", VerifyConsecutiveRunScopeIsolation, errors);
        Run("rollback_free_contract", VerifyRollbackFreeContract, errors);
        return errors;
    }

    private static void VerifyTypedRoundTrip()
    {
        CharacterId owner = CharacterId.Owner;
        CharacterDeprivationStateStore source = CreateStore();
        CharacterDeprivationState state = source.Ensure(owner);
        Get(state, DeprivationKind.Thirst).burden = 74f;
        Get(state, DeprivationKind.Thirst).nextDamageAt = 91f;
        state.infectionBurden = 27f;
        state.nextSafeReliefAttemptAt = 14f;
        state.breakdown.targetId = "water:transient";

        DungeonDarkSurvivalSaveData envelope = new DungeonDarkSurvivalSaveData
        {
            characters = source.Capture()
        };
        string json = JsonUtility.ToJson(envelope);
        DungeonDarkSurvivalSaveData roundTrip =
            JsonUtility.FromJson<DungeonDarkSurvivalSaveData>(json);
        CharacterDeprivationStateStore restored = CreateStore();
        restored.Restore(roundTrip.characters, new[] { owner });

        Require(restored.TryGet(owner, out CharacterDeprivationState result),
            "typed CharacterId did not restore");
        Require(Mathf.Approximately(Get(result, DeprivationKind.Thirst).burden, 74f),
            "burden did not round-trip");
        Require(Mathf.Approximately(result.nextSafeReliefAttemptAt, 14f),
            "safe-relief cooldown did not round-trip");
        Require(string.IsNullOrEmpty(result.breakdown.targetId),
            "transient breakdown routing target was persisted");
    }

    private static void VerifyInvalidPayloadNoMutation()
    {
        CharacterId owner = CharacterId.Owner;
        CharacterDeprivationStateStore store = CreateStore();
        CharacterDeprivationState live = store.Ensure(owner);
        Get(live, DeprivationKind.Hunger).burden = 33f;
        string before = JsonUtility.ToJson(new DungeonDarkSurvivalSaveData
        {
            characters = store.Capture()
        });

        CharacterDeprivationState unknown = CreatePayloadState("unknown-character");
        RequireThrows(() => store.Restore(
            new[] { unknown },
            new[] { owner }));
        string after = JsonUtility.ToJson(new DungeonDarkSurvivalSaveData
        {
            characters = store.Capture()
        });
        Require(string.Equals(before, after, StringComparison.Ordinal),
            "invalid restore mutated the live deprivation aggregate");
    }

    private static void VerifyTypedIdCollisionRejected()
    {
        CharacterDeprivationStateStore store = CreateStore();
        RequireThrows(() => store.Restore(
            new[] { CreatePayloadState("stack:owner") },
            new[] { (CharacterId)"stack:owner" }));
        RequireThrows(() => store.Restore(
            new[] { CreatePayloadState(" owner ") },
            new[] { CharacterId.Owner }));
    }

    private static void VerifyDuplicateCharacterIdRejected()
    {
        CharacterId owner = CharacterId.Owner;
        CharacterDeprivationStateStore store = CreateStore();
        RequireThrows(() => store.Restore(
            Array.Empty<CharacterDeprivationState>(),
            new[] { owner, owner }));
    }

    private static void VerifyUnknownWorldReference()
    {
        DungeonDarkSurvivalSaveData payload = new DungeonDarkSurvivalSaveData();
        payload.filth.Add(new WorldFilthSaveData
        {
            filthId = "filth:00000001",
            type = WorldFilthType.Waste,
            amount = 1f,
            infectionRisk = 0.2f,
            sourceCharacterId = "unknown-character"
        });
        RequireThrows(() =>
            CharacterDeprivationPersistenceCoordinator.ValidateWorldPayload(
                payload,
                new[] { CharacterId.Owner },
                requireKnownFilthSources: true));

        payload.filth.Clear();
        payload.waterSources.Add(new WorldWaterSourceSaveData
        {
            sourceId = "not-a-water-id",
            capacity = 1f,
            remaining = 1f
        });
        RequireThrows(() =>
            CharacterDeprivationPersistenceCoordinator.ValidateWorldPayload(
                payload,
                new[] { CharacterId.Owner },
                requireKnownFilthSources: true));
    }

    private static void VerifyBreakdownSideEffectOnce()
    {
        CharacterId owner = CharacterId.Owner;
        CharacterDeprivationStateStore store = CreateStore();
        bool began = store.TryBeginBreakdown(
            owner,
            DeprivationKind.Thirst,
            CharacterBreakdownKind.DesperateDrink,
            10f,
            25f,
            "fixture",
            out _,
            out int generation);
        int effects = store.TryClaimBreakdownSideEffects(owner, generation) ? 1 : 0;
        bool duplicate = store.TryBeginBreakdown(
            owner,
            DeprivationKind.Thirst,
            CharacterBreakdownKind.DesperateDrink,
            11f,
            25f,
            "duplicate",
            out _,
            out int duplicateGeneration);
        if (store.TryClaimBreakdownSideEffects(owner, duplicateGeneration))
        {
            effects++;
        }

        CharacterDeprivationStateStore restored = CreateStore();
        restored.Restore(store.Capture(), new[] { owner });
        if (restored.TryClaimBreakdownSideEffects(owner, generation))
        {
            effects++;
        }

        Require(began && !duplicate, "breakdown transition was not idempotent");
        Require(effects == 1, "breakdown side effects were not claimed exactly once");
    }

    private static void VerifyConsecutiveRunScopeIsolation()
    {
        CharacterId shared = (CharacterId)"character:shared-fixture";
        CharacterId firstOnly = (CharacterId)"character:first-run-only";
        CharacterId secondOnly = (CharacterId)"character:second-run-only";
        DungeonRuntimeAggregateRootStore firstRoot = new();
        CharacterDeprivationStateStore first = new(firstRoot);
        Get(first.Ensure(shared), DeprivationKind.Hunger).burden = 63f;
        first.Ensure(firstOnly);
        Require(first.TryBeginBreakdown(shared, DeprivationKind.Hunger, CharacterBreakdownKind.DesperateEat, 12f, 30f, "first-run", out _, out int firstGeneration), "first run did not begin its breakdown");
        Require(first.TryClaimBreakdownSideEffects(shared, firstGeneration) && !first.TryClaimBreakdownSideEffects(shared, firstGeneration), "first-run exactly-once claim failed");
        DungeonRuntimeAggregateRootStore secondRoot = new();
        CharacterDeprivationStateStore second = new(secondRoot);
        Require(!second.TryGet(shared, out _) && !second.TryGet(firstOnly, out _) && secondRoot.PublishedRestoreRevision == 0, "state or restore revision leaked into the next run scope");
        CharacterDeprivationState secondState = second.Ensure(shared);
        Require(Mathf.Approximately(Get(secondState, DeprivationKind.Hunger).burden, 0f) && secondState.breakdownGeneration == 0 && secondState.dispatchedBreakdownGeneration == 0, "shared state or exactly-once ledger leaked across runs");
        second.Ensure(secondOnly);
        Require(second.TryBeginBreakdown(shared, DeprivationKind.Hunger, CharacterBreakdownKind.DesperateEat, 4f, 20f, "second-run", out _, out int secondGeneration) && secondGeneration == 1, "second run did not begin with generation one");
        Require(second.TryClaimBreakdownSideEffects(shared, secondGeneration) && !second.TryClaimBreakdownSideEffects(shared, secondGeneration), "second-run exactly-once claim failed");
        Require(!first.TryGet(secondOnly, out _) && first.TryGet(shared, out CharacterDeprivationState retained) && Mathf.Approximately(Get(retained, DeprivationKind.Hunger).burden, 63f), "the second run mutated the first run aggregate");
    }

    private static void VerifyRollbackFreeContract()
    {
        Require(DungeonDarkSurvivalSaveData.CurrentVersion == 7,
            "dark-survival payload is not exact V7");
        DungeonDarkSurvivalSaveData payload = JsonUtility.FromJson<DungeonDarkSurvivalSaveData>(
            JsonUtility.ToJson(new DungeonDarkSurvivalSaveData()));
        CharacterDeprivationPersistenceCoordinator.ValidatePayloadShape(payload);
        foreach (int unsupportedVersion in new[] { 6, 8 })
        {
            payload.version = unsupportedVersion;
            string before = JsonUtility.ToJson(payload);
            bool rejected = false;
            try { CharacterDeprivationPersistenceCoordinator.ValidatePayloadShape(payload); }
            catch (InvalidOperationException exception)
            {
                rejected = exception.Message ==
                    $"Unsupported dark survival save version {unsupportedVersion}.";
            }
            Require(rejected && before == JsonUtility.ToJson(payload),
                "unsupported dark-survival version was not rejected without mutation");
        }
        Require(typeof(IDungeonRollbackFreeSaveSection).IsAssignableFrom(
                typeof(DarkSurvivalSaveSection)),
            "dark-survival save section is not rollback-free");
        Require(typeof(IDungeonStagedSaveSection).IsAssignableFrom(
                typeof(DarkSurvivalSaveSection))
            && typeof(ICharacterDeprivationPersistence).GetMethod(
                    nameof(ICharacterDeprivationPersistence.BuildRestoreCandidate))
                ?.ReturnType == typeof(DarkSurvivalRestoreCandidate),
            "deprivation runtime has no detached strict restore candidate");
    }

    private static CharacterDeprivationStateStore CreateStore() =>
        new CharacterDeprivationStateStore(
            new DungeonRuntimeAggregateRootStore());

    private static CharacterDeprivationState CreatePayloadState(string characterId)
    {
        CharacterDeprivationState state = new CharacterDeprivationState
        {
            characterId = characterId,
            burdens = new List<DeprivationBurdenSaveData>()
        };
        for (int index = 0;
             index < CharacterDeprivationStateStore.BurdenKindCount;
             index++)
        {
            state.burdens.Add(new DeprivationBurdenSaveData
            {
                kind = (DeprivationKind)index
            });
        }
        return state;
    }

    private static DeprivationBurdenSaveData Get(
        CharacterDeprivationState state,
        DeprivationKind kind) =>
        CharacterDeprivationStateStore.GetBurden(state, kind);

    private static void Run(
        string name,
        Action scenario,
        ICollection<string> errors)
    {
        try
        {
            scenario();
        }
        catch (Exception exception)
        {
            errors.Add($"{name}: {exception.Message}");
        }
    }

    private static void RequireThrows(Action action)
    {
        try
        {
            action();
        }
        catch (InvalidOperationException)
        {
            return;
        }
        catch (ArgumentException)
        {
            return;
        }
        throw new InvalidOperationException("expected validation failure was not raised");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
