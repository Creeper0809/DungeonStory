using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.Foundation;
using UnityEngine;
using VContainer;

public class BuildableObject : MonoBehaviour,
    IGridOccupant,
    IGridBuildingOccupant,
    IGridMovementOccupant,
    IGridBuildingOccupantCapability,
    IBuildingWorldEntryPort
{
    private const float DefaultAiReservationSeconds = 12f;
    private readonly List<Vector2Int> mutableBuildPoses = new List<Vector2Int>();
    private IReadOnlyList<Vector2Int> buildPosesView;
    public int id { get; private set; }
    public Vector2Int centerPos { get; protected set; }
    public IReadOnlyList<Vector2Int> buildPoses =>
        buildPosesView ??= ReadOnlyView.List(mutableBuildPoses);
    public BuildingSO BuildingData { get; private set; }
    public BuildingCraftsmanshipStateModule Craftsmanship =>
        craftsmanshipState ??= new BuildingCraftsmanshipStateModule(
            MarkFacilityDynamicStateDirty);

    protected Grid grid;
    public BuildingCategory category { get; private set; }

    public event Action OnBuildingDestroyed;
    public event Action<BuildableObject> OnBuildingClicked;
    public bool isDestroy;
    [SerializeField] private bool isDamaged;
    [SerializeField] private int facilityLevel = 1;
    [SerializeField] private string persistentInstanceId = string.Empty;
    [SerializeField] private FacilityRuntimeState facilityState = new FacilityRuntimeState();
    private BuildingCraftsmanshipStateModule craftsmanshipState;
    private BuildingOccupancy occupancy;
    private BuildingAssignment assignment;
    private BuildableObjectStateAndCapabilityController stateAndCapabilities;
    private BuildableObjectSpatialQuery spatialQuery;
    private IBuildingResearchWorkPort blueprintResearchWorkService;
    private IBuildingFacilityStateChangePort facilityCandidateCache;
    private IBuildingRoomPolicyPort roomFacilityPolicy;
    private IBuildingEquipmentCraftingRuntimePort combatEquipmentRuntime;
    private IBuildingWorldRegistryPort worldRegistry;
    private IBuildingItemStackPort worldItemStackRuntime;
    private IBuildingAbilityRuntimeDispatcher abilityRuntimeDispatcher;
    private IBuildingPaidFacilityContractPort paidFacilityContracts;
    private IBuildingCoverDurabilityPort coverDurabilityRegistry;
    private IBuildingEvolutionStatePort evolutionState;
    private IBuildingPresentationSettingsPort userSettings;
    private IGameClock gameClock;
    private IGameEventBus gameEventBus;
    private IBuildingVisitEventPort visitEvents;
    private IBuildingInfoPresentationPort infoPresentation;
    private IBuildingDamageRulePort debugRules;
    private bool registeredWithWorldRegistry;
    private bool detachedRestoreCandidate;
    private bool synchronizedWithPaidContracts;
    private bool runtimeTeardownCompleted;
    private bool destructionInProgress;
    private bool destructionEventPublished;
    private bool facilityUseObservationActive;

    public int GridId => id;
    public bool IsGridDestroyed => isDestroy;
    public bool IsGridVisitable => isVisitable();
    public bool IsGridMovement => category == BuildingCategory.Movement;
    public virtual GridMoveType GridMoveType => IsGridMovement ? GridMoveType.Instant : GridMoveType.Walk;
    public bool BlocksGridMovement
    {
        get
        {
            if (isDestroy)
            {
                return false;
            }

            bool isDoor = this is Door || BuildingData?.IsDoor == true;
            bool isStructuralWall = BuildingData != null
                ? BuildingData.IsStructuralWall
                : category == BuildingCategory.Wall;
            return isStructuralWall && !isDoor;
        }
    }
    public bool AllowsInteriorWalkability =>
        !isDestroy
        && (this is Door
            || BuildingData?.IsDoor == true
            || Facility?.IsVisitorFacility == true);
    public Grid Grid => grid;
    public FacilityData Facility => BuildingData != null ? BuildingData.Facility : null;
    public bool IsDamaged => isDamaged;
    public int FacilityLevel => facilityLevel;
    public bool IsDetachedRestoreCandidate => detachedRestoreCandidate;
    internal bool IsRuntimeTeardownCompleted => runtimeTeardownCompleted;
    public BuildingInstanceId PersistentInstanceId =>
        (BuildingInstanceId)persistentInstanceId;
    public BuildingInstanceId BuildingInstanceId => PersistentInstanceId;
    public bool IsBuildingDestroyed => isDestroy;

    public BuildingInstanceId RequirePersistentInstanceId()
    {
        BuildingInstanceId value = PersistentInstanceId;
        return value.IsValid
            ? value
            : throw new InvalidOperationException(
                $"Building '{name}' has no persistent BuildingInstanceId.");
    }
    private BuildingOccupancy Occupancy =>
        occupancy ??= new BuildingOccupancy(this);
    private BuildingAssignment Assignment =>
        assignment ??= new BuildingAssignment(this);
    private BuildableObjectStateAndCapabilityController StateAndCapabilities =>
        stateAndCapabilities ??= new BuildableObjectStateAndCapabilityController(
            this,
            MarkFacilityDynamicStateDirty);
    private BuildableObjectSpatialQuery SpatialQuery =>
        spatialQuery ??= new BuildableObjectSpatialQuery(transform, this);
    public int CurrentUserCount => Occupancy.CurrentUserCount;
    public FacilityRuntimeState FacilityState =>
        (facilityState ?? new FacilityRuntimeState()).Clone();
    protected FacilityRuntimeState OwnedFacilityState => facilityState ??= new FacilityRuntimeState();
    public long SynthesisOutcomeRevision => OwnedFacilityState.synthesisOutcomeRevision;
    internal long NextVandalismOperationSequence =>
        OwnedFacilityState.nextVandalismOperationSequence;
    internal FacilityVandalismCommitState LastVandalism =>
        OwnedFacilityState.lastVandalism?.Clone()
        ?? new FacilityVandalismCommitState();
    internal IBuildingWorldRegistryPort WorldRegistry => worldRegistry;
    internal IBuildingItemStackPort WorldItemStackRuntime => worldItemStackRuntime;
    internal IBuildingAbilityRuntimeDispatcher AbilityRuntimeDispatcher =>
        abilityRuntimeDispatcher;
    public IEnumerable<TCapability> GetRuntimeAbilities<TCapability>() where TCapability : class =>
        StateAndCapabilities.GetAbilityRuntimes<TCapability>(BuildingData?.AbilityModules, abilityRuntimeDispatcher);
    public int EffectiveCapacity => ResolveRoomFacilityPolicy().GetEffectiveCapacity(this);

    public int ActiveVisitReservationCount =>
        Occupancy.ActiveVisitReservationCount;
    public int ArrivedVisitReservationCount =>
        Occupancy.ArrivedVisitReservationCount;
    public IReadOnlyList<CharacterId> CaptureVisitReservationIdsForDiagnostics() =>
        Occupancy.CaptureVisitReservationIdsForDiagnostics();
    public bool IsActiveUser(CharacterId characterId) =>
        Occupancy.IsActiveUser(characterId);
    public IBuildingCharacterPort WorkerReservation =>
        this is IParallelWorkerReservationFacility parallel
            ? parallel.PrimaryWorkerReservation
            : Assignment.WorkerReservation;

    public virtual void Start()
    {
    }

    [Inject]
    public void ConstructPersistentIdentity(IPersistentIdGenerator persistentIds)
    {
        if (PersistentInstanceId.IsValid)
        {
            return;
        }

        persistentInstanceId = (persistentIds
            ?? throw new ArgumentNullException(nameof(persistentIds)))
            .NewBuildingInstanceId()
            .Value;
    }

    public void RestorePersistentIdentity(BuildingInstanceId value)
    {
        if (!value.IsValid)
        {
            throw new ArgumentException(
                "A valid BuildingInstanceId is required.",
                nameof(value));
        }

        persistentInstanceId = value.Value;
    }

    protected virtual void OnDestroy()
    {
        isDestroy = true;
        TeardownRuntimeState(markDynamicStateDirty: false);
    }

    public void PrepareForDetachedRestore()
    {
        if (BuildingData != null || registeredWithWorldRegistry)
        {
            throw new InvalidOperationException(
                "Detached restore mode must be selected before building initialization.");
        }

        detachedRestoreCandidate = true;
    }

    public void PublishDetachedRestore()
    {
        if (!detachedRestoreCandidate)
        {
            throw new InvalidOperationException(
                "Only a detached restore candidate can be published.");
        }

        detachedRestoreCandidate = false;
        RegisterWithWorldRegistryIfReady();
        SynchronizePaidFacilityContractIfReady();
    }

    public void DiscardDetachedRestore()
    {
        if (!detachedRestoreCandidate)
        {
            throw new InvalidOperationException(
                "Only a detached restore candidate can be discarded.");
        }

        isDestroy = true;
        DetachFromGridIfStillRegistered();
        grid = null;
        DestroyImmediate(gameObject);
    }

    internal bool CanTransferWorldRegistryRegistrationTo(
        BuildableObject replacement)
    {
        return replacement != null
            && !ReferenceEquals(this, replacement)
            && registeredWithWorldRegistry
            && !replacement.registeredWithWorldRegistry
            && !detachedRestoreCandidate
            && replacement.detachedRestoreCandidate
            && worldRegistry != null
            && ReferenceEquals(worldRegistry, replacement.worldRegistry)
            && !isDestroy
            && !replacement.isDestroy
            && PersistentInstanceId.IsValid
            && PersistentInstanceId.Equals(replacement.PersistentInstanceId);
    }

    internal void TransferWorldRegistryRegistrationTo(
        BuildableObject replacement)
    {
        if (!CanTransferWorldRegistryRegistrationTo(replacement))
        {
            throw new InvalidOperationException(
                "Building world-registry registration transfer was not preflighted.");
        }

        registeredWithWorldRegistry = false;
        replacement.registeredWithWorldRegistry = true;
    }

    internal bool CanRollbackWorldRegistryRegistrationTo(
        BuildableObject original)
    {
        return original != null
            && !ReferenceEquals(this, original)
            && registeredWithWorldRegistry
            && !original.registeredWithWorldRegistry
            && !original.detachedRestoreCandidate
            && worldRegistry != null
            && ReferenceEquals(worldRegistry, original.worldRegistry)
            && !isDestroy
            && !original.isDestroy
            && PersistentInstanceId.IsValid
            && PersistentInstanceId.Equals(original.PersistentInstanceId);
    }

    internal void RollbackWorldRegistryRegistrationTo(
        BuildableObject original)
    {
        if (!CanRollbackWorldRegistryRegistrationTo(original))
        {
            throw new InvalidOperationException(
                "Building world-registry registration rollback was not preflighted.");
        }

        registeredWithWorldRegistry = false;
        original.registeredWithWorldRegistry = true;
    }

    [Inject]
    public void ConstructBuildableObject(
        IBuildingResearchWorkPort blueprintResearchWorkService,
        IBuildingFacilityStateChangePort facilityCandidateCache,
        IBuildingRoomPolicyPort roomFacilityPolicy,
        IBuildingEquipmentCraftingRuntimePort combatEquipmentRuntime,
        IBuildingWorldRegistryPort worldRegistry,
        IBuildingItemStackPort worldItemStackRuntime,
        IBuildingAbilityRuntimeDispatcher abilityRuntimeDispatcher,
        IGameClock gameClock,
        IBuildingPaidFacilityContractPort paidFacilityContracts,
        IBuildingEvolutionStatePort evolutionState)
    {
        this.blueprintResearchWorkService = blueprintResearchWorkService
            ?? throw new ArgumentNullException(nameof(blueprintResearchWorkService));
        this.facilityCandidateCache = facilityCandidateCache
            ?? throw new ArgumentNullException(nameof(facilityCandidateCache));
        this.roomFacilityPolicy = roomFacilityPolicy
            ?? throw new ArgumentNullException(nameof(roomFacilityPolicy));
        this.worldRegistry = worldRegistry;
        this.combatEquipmentRuntime = combatEquipmentRuntime;
        this.worldItemStackRuntime = worldItemStackRuntime;
        this.abilityRuntimeDispatcher = abilityRuntimeDispatcher;
        this.gameClock = gameClock;
        this.paidFacilityContracts = paidFacilityContracts;
        this.evolutionState = evolutionState
            ?? throw new ArgumentNullException(nameof(evolutionState));
        RegisterWithWorldRegistryIfReady();
        SynchronizePaidFacilityContractIfReady();
    }

    [Inject]
    public void ConstructBuildableObjectEventBus(
        IGameEventBus gameEventBus,
        IBuildingVisitEventPort visitEvents,
        IBuildingInfoPresentationPort infoPresentation)
    {
        this.gameEventBus = gameEventBus
            ?? throw new ArgumentNullException(nameof(gameEventBus));
        this.visitEvents = visitEvents
            ?? throw new ArgumentNullException(nameof(visitEvents));
        this.infoPresentation = infoPresentation
            ?? throw new ArgumentNullException(nameof(infoPresentation));
    }

    [Inject]
    public void ConstructDebugRules(IBuildingDamageRulePort debugRules)
    {
        this.debugRules = debugRules ?? throw new ArgumentNullException(nameof(debugRules));
    }

    [Inject]
    public void ConstructCoverDurabilityRegistry(
        IBuildingCoverDurabilityPort coverDurabilityRegistry,
        IBuildingPresentationSettingsPort userSettings)
    {
        this.coverDurabilityRegistry = coverDurabilityRegistry
            ?? throw new ArgumentNullException(nameof(coverDurabilityRegistry));
        this.userSettings = userSettings
            ?? throw new ArgumentNullException(nameof(userSettings));
    }

    internal IBuildingCoverDurabilityPort RequireCoverDurabilityRegistry()
    {
        return coverDurabilityRegistry
            ?? throw new InvalidOperationException(
                $"{nameof(BuildableObject)} requires {nameof(IBuildingCoverDurabilityPort)} injection.");
    }

    internal bool ReducedMotion => userSettings?.ReducedMotion == true;

    public virtual void SetGrid(Grid grid)
    {
        this.grid = grid;
    }

    public void SetRuntimeGridPosition(Vector2Int position)
    {
        centerPos = position;
        mutableBuildPoses.Clear();
        if (BuildingData != null)
        {
            mutableBuildPoses.AddRange(
                BuildingData.GetGridPosList(position));
        }

        if (grid != null)
        {
            Vector3 worldPosition = grid.GetWorldPos(position);
            if (BuildingData != null
                && BuildingData.Placement.HasEvenWidth)
            {
                worldPosition.x += 0.5f;
            }

            transform.position = worldPosition;
        }

        MarkFacilityDynamicStateDirty();
    }

    public virtual void Initialization(BuildingSO buildingSO, Vector2Int buildPos)
    {
        if (buildingSO == null)
        {
            throw new ArgumentNullException(nameof(buildingSO));
        }

        buildingSO.ValidateAbilitiesOrThrow();
        IReadOnlyList<object> abilityRuntimes = (abilityRuntimeDispatcher
            ?? throw new InvalidOperationException($"{nameof(BuildableObject)} requires {nameof(IBuildingAbilityRuntimeDispatcher)} injection."))
            .BindRuntimeAbilities(buildingSO.Abilities)
            ?? throw new InvalidOperationException("Building ability dispatcher returned null runtime bindings.");
        BuildingData = buildingSO;
        StateAndCapabilities.SetAbilityRuntimes(buildingSO.AbilityModules, abilityRuntimes, abilityRuntimeDispatcher);
        GridBuildingPlacement placement = buildingSO.Placement;
        id = buildingSO.id;
        isDestroy = false;
        isDamaged = false;
        facilityLevel = 1;
        Occupancy.Reset();
        Assignment.Reset();
        facilityState ??= new FacilityRuntimeState();
        facilityState.CopyFrom(null);
        StateAndCapabilities.ResetStateModules();
        RegisterStateModule(new FacilityRuntimeStateModule(this));
        craftsmanshipState = new BuildingCraftsmanshipStateModule(
            MarkFacilityDynamicStateDirty);
        RegisterStateModule(craftsmanshipState);
        (evolutionState ?? throw new InvalidOperationException(
                $"{nameof(BuildableObject)} requires {nameof(IBuildingEvolutionStatePort)} injection."))
            .EnsureInitialized(this);
        foreach (IBuildingRuntimeStateAbility stateAbility in GetRuntimeAbilities<IBuildingRuntimeStateAbility>())
        {
            RegisterStateModule(stateAbility.CreateStateModule(this));
        }
        if (buildingSO.GetAbility<BuildingStructuralIntegrityAbility>() == null
            && BuildingStructuralIntegrityDefaults.TryCreate(
                buildingSO,
                out BuildingStructuralIntegrityAbility structuralAbility))
        {
            RegisterStateModule(
                BuildingStructuralIntegrity.Ensure(this, structuralAbility));
        }
        centerPos = buildPos;
        category = placement.Category;
        mutableBuildPoses.Clear();
        mutableBuildPoses.AddRange(placement.GetGridPosList(buildPos));
        ModularFacilityRuntimeEffects.ConfigureVisual(this);
        RegisterWithWorldRegistryIfReady();
        SynchronizePaidFacilityContractIfReady();
    }

    public virtual Vector3 GetMovementWorldPosition(Vector2Int gridPosition)
    {
        if (grid == null)
        {
            return transform.position;
        }

        Vector3 anchor = grid.GetWorldPos(gridPosition);
        if (BuildingData != null)
        {
            anchor += (Vector3)BuildingData.movementAnchorOffset;
        }

        return anchor;
    }

    public bool TryGetFacilityOccupiedWorldPosition(Vector3 fromWorld, out Vector3 worldPosition)
    {
        worldPosition = fromWorld;
        if (grid == null || buildPoses == null || buildPoses.Count == 0)
        {
            return false;
        }

        if (TryFindNearestFacilityCell(fromWorld, requireRegisteredOccupant: true, out Vector2Int facilityCell)
            || TryFindNearestFacilityCell(fromWorld, requireRegisteredOccupant: false, out facilityCell))
        {
            worldPosition = grid.GetWorldPos(facilityCell);
            return true;
        }

        return false;
    }

    public bool ContainsGridPosition(Vector2Int gridPosition)
    {
        return buildPoses != null && buildPoses.Contains(gridPosition);
    }

    public bool TryGetNearestWorkAccessGridPosition(
        Grid targetGrid,
        Vector2Int origin,
        out Vector2Int result)
    {
        result = default;
        if (targetGrid == null || buildPoses == null || buildPoses.Count == 0)
        {
            return false;
        }

        bool walkThroughTarget = BuildingData?.IsGridMovement == true;
        bool found = false;
        int bestCost = int.MaxValue;
        Vector2Int bestResult = default;
        IReadOnlyList<Vector2Int> candidates =
            BuildingWorkAccessRules.EnumerateCandidates(
                buildPoses,
                walkThroughTarget);
        for (int index = 0; index < candidates.Count; index++)
        {
            Consider(candidates[index]);
        }

        result = bestResult;
        return found;

        void Consider(Vector2Int candidate)
        {
            if (!targetGrid.IsValidGridPos(candidate)
                || !targetGrid.IsWalkable(candidate))
            {
                return;
            }

            int cost = Mathf.Abs(candidate.x - origin.x)
                + Mathf.Abs(candidate.y - origin.y) * 1000;
            if (found && cost >= bestCost)
            {
                return;
            }

            found = true;
            bestCost = cost;
            bestResult = candidate;
        }
    }

    public bool IsWorkAccessGridPosition(Grid targetGrid, Vector2Int position)
    {
        if (targetGrid == null || buildPoses == null || buildPoses.Count == 0)
        {
            return false;
        }

        if (!targetGrid.IsValidGridPos(position)
            || !targetGrid.IsWalkable(position))
        {
            return false;
        }

        IReadOnlyList<Vector2Int> candidates =
            BuildingWorkAccessRules.EnumerateCandidates(
                buildPoses,
                BuildingData?.IsGridMovement == true);
        for (int index = 0; index < candidates.Count; index++)
        {
            if (candidates[index] == position)
            {
                return true;
            }
        }

        return false;
    }

    public Vector3 GetFacilityAnchorWorldPosition(string purposeId, Vector3 fromWorld)
    {
        return TryGetFacilityAnchorWorldPosition(purposeId, fromWorld, out Vector3 worldPosition)
            ? worldPosition
            : transform.position;
    }

    public bool TryGetFacilityAnchorWorldPosition(
        string purposeId,
        Vector3 fromWorld,
        out Vector3 worldPosition)
    {
        worldPosition = transform.position;
        if (grid == null || buildPoses == null || buildPoses.Count == 0)
        {
            return false;
        }

        if (TryGetConfiguredFacilityAnchorWorldPosition(purposeId, fromWorld, out worldPosition))
        {
            return true;
        }

        if (FacilityAnchorPurposeCatalog.TryGet(purposeId, out FacilityAnchorPurposeDefinition definition))
        {
            return definition.FallbackResolver(this, fromWorld, out worldPosition);
        }

        return TryGetFacilityOccupiedWorldPosition(fromWorld, out worldPosition)
            || TryGetHorizontalFootprintAnchorWorldPosition(0.5f, out worldPosition);
    }

    private bool TryFindNearestFacilityCell(
        Vector3 fromWorld,
        bool requireRegisteredOccupant,
        out Vector2Int result)
    {
        return SpatialQuery.TryFindNearestFacilityCell(
            grid,
            buildPoses,
            centerPos,
            fromWorld,
            requireRegisteredOccupant,
            out result);
    }

    private bool TryGetConfiguredFacilityAnchorWorldPosition(
        string purposeId,
        Vector3 fromWorld,
        out Vector3 worldPosition)
    {
        return SpatialQuery.TryGetConfiguredFacilityAnchorWorldPosition(
            grid,
            BuildingData,
            centerPos,
            purposeId,
            fromWorld,
            out worldPosition);
    }

    public bool TryGetHorizontalFootprintAnchorWorldPosition(
        float normalizedX,
        out Vector3 worldPosition)
    {
        return SpatialQuery.TryGetHorizontalFootprintAnchorWorldPosition(
            grid,
            buildPoses,
            centerPos,
            normalizedX,
            out worldPosition);
    }

    public float GetWorkUrgency(WorkTypeId workTypeId)
    {
        return workTypeId.IsValid
            && WorkTypeCatalog.TryGet(
                workTypeId,
                out WorkTypeDefinition definition)
            ? GetLegacyWorkUrgency(
                FacilityWorkTypeMap.GetRequired(definition))
            : 0f;
    }

    internal virtual float GetLegacyWorkUrgency(FacilityWorkType workType)
    {
        return Assignment.GetLegacyWorkUrgency(workType);
    }

    public virtual bool isVisitable()
    {
        // Grid reachability represents structural access, not a momentary
        // vacancy. If current capacity feeds this property, a full facility
        // disappears from every actor's path-search result and AI misclassifies
        // "occupied" as "missing/unreachable". Candidate commitment obtains a
        // FIFO visit reservation; actual admission still calls CanVisit(actor),
        // where capacity and queue order remain authoritative.
        return CanQueueVisit((IBuildingCharacterPort)null, out _);
    }

    public void TriggerWorldInfoClick()
    {
        if (OnBuildingClicked != null)
        {
            OnBuildingClicked.Invoke(this);
            return;
        }

        (infoPresentation
            ?? throw new InvalidOperationException(
                $"{nameof(BuildableObject)} requires {nameof(IBuildingInfoPresentationPort)} injection."))
            .ShowBuildingInfo(this);
    }

    public void DestroySelf()
    {
        if (runtimeTeardownCompleted || destructionInProgress)
        {
            return;
        }

        string buildingLabel = name;
        isDestroy = true;
        destructionInProgress = true;
        try
        {
            List<Exception> failures = PublishDestroyedEventSafely();
            try
            {
                TeardownRuntimeState(markDynamicStateDirty: true);
            }
            catch (Exception exception)
            {
                failures ??= new List<Exception>();
                failures.Add(exception);
            }

            // Keep a failed teardown alive for an explicit retry. A subscriber
            // can also have destroyed the Unity object synchronously already.
            if (runtimeTeardownCompleted && this != null)
            {
                if (Application.isPlaying)
                {
                    Destroy(gameObject);
                }
                else
                {
                    DestroyImmediate(gameObject);
                }
            }

            if (failures != null)
            {
                throw new AggregateException(
                    runtimeTeardownCompleted
                        ? $"{buildingLabel} destruction completed, but one or more destruction subscribers failed."
                        : $"{buildingLabel} runtime teardown failed; destruction remains incomplete.",
                    failures);
            }
        }
        finally
        {
            destructionInProgress = false;
        }
    }

    internal void RetireForWorldReplacement()
    {
        isDestroy = true;
        TeardownRuntimeState(markDynamicStateDirty: true);
        DestroyImmediate(gameObject);
    }

    private List<Exception> PublishDestroyedEventSafely()
    {
        if (destructionEventPublished)
        {
            return null;
        }

        destructionEventPublished = true;
        Delegate[] subscribers = OnBuildingDestroyed?.GetInvocationList();
        if (subscribers == null || subscribers.Length == 0)
        {
            return null;
        }

        List<Exception> failures = null;
        for (int index = 0; index < subscribers.Length; index++)
        {
            try
            {
                ((Action)subscribers[index]).Invoke();
            }
            catch (Exception exception)
            {
                failures ??= new List<Exception>();
                failures.Add(exception);
            }
        }

        return failures;
    }

    private void TeardownRuntimeState(bool markDynamicStateDirty)
    {
        if (runtimeTeardownCompleted)
        {
            return;
        }

        RemovePaidFacilityContractIfNeeded();
        ClearRuntimeOccupancyAndAssignments();
        UnregisterFromWorldRegistry();
        DetachFromGridIfStillRegistered();
        if (markDynamicStateDirty && facilityCandidateCache != null)
        {
            facilityCandidateCache.MarkDynamicStateDirty();
        }
        runtimeTeardownCompleted = true;
    }

    private void ClearRuntimeOccupancyAndAssignments()
    {
        Occupancy.Reset();
        Assignment.Reset();
        // A detached/editor fixture can be destroyed before dependency
        // injection. Teardown still has to clear its local ownership without
        // resolving an unavailable candidate-cache service.
        if (facilityCandidateCache != null)
        {
            NotifyOccupancyOrAssignmentChanged();
        }
    }

    private void RemovePaidFacilityContractIfNeeded()
    {
        if (!synchronizedWithPaidContracts)
        {
            return;
        }

        paidFacilityContracts?.RemoveFacility(this);
        synchronizedWithPaidContracts = false;
    }

    private void SynchronizePaidFacilityContractIfReady()
    {
        if (synchronizedWithPaidContracts
            || detachedRestoreCandidate
            || paidFacilityContracts == null
            || BuildingData == null
            || isDestroy)
        {
            return;
        }

        paidFacilityContracts.SynchronizeFacility(this);
        synchronizedWithPaidContracts = true;
    }

    private void RegisterWithWorldRegistryIfReady()
    {
        if (registeredWithWorldRegistry
            || detachedRestoreCandidate
            || worldRegistry == null
            || BuildingData == null
            || isDestroy)
        {
            return;
        }

        worldRegistry.RegisterBuilding(this);
        registeredWithWorldRegistry = true;
    }

    private void UnregisterFromWorldRegistry()
    {
        if (!registeredWithWorldRegistry)
        {
            return;
        }

        worldRegistry?.UntrackAllTransientCharacterOwnership(this);
        worldRegistry?.UnregisterBuilding(this);
        registeredWithWorldRegistry = false;
    }

    private void DetachFromGridIfStillRegistered()
    {
        if (grid == null || BuildingData == null || buildPoses == null || buildPoses.Count == 0)
        {
            return;
        }

        GridBuildingPlacement placement = BuildingData.Placement;
        GridLayer registeredLayer = placement.Layer;
        bool disconnectPositions = placement.IsMovement;
        for (int i = 0; i < buildPoses.Count; i++)
        {
            GridCell cell = grid.GetGridCell(buildPoses[i]);
            if (ReferenceEquals(cell?.GetOccupant(GridLayer.Construction), this))
            {
                registeredLayer = GridLayer.Construction;
                disconnectPositions = false;
                break;
            }
        }

        grid.RemoveOccupant(this, registeredLayer, buildPoses, disconnectPositions);
    }

    protected void MarkFacilityDynamicStateDirty() =>
        ResolveFacilityCandidateCache().MarkDynamicStateDirty();

    public void NotifyStructuralStateChanged() =>
        MarkFacilityDynamicStateDirty();

    public BuildingRoomOperationalSnapshot GetRoomOperationalProfile() =>
        ResolveRoomFacilityPolicy().GetOperationalProfile(this);

    public void RestoreFacilityState(FacilityRuntimeState state)
    {
        RequireFacilityUseObservationIdle();
        StateAndCapabilities.RestoreFacilityState(OwnedFacilityState, state);
    }

    internal void CommitVandalismState(
        FacilityVandalismCommitState committed)
    {
        committed = committed
            ?? throw new ArgumentNullException(nameof(committed));
        if (committed.facilityId != RequirePersistentInstanceId().Value
            || committed.operationSequence != NextVandalismOperationSequence)
            throw new InvalidOperationException("Facility vandalism receipt belongs to another owner or sequence.");
        FacilityRuntimeState candidate = OwnedFacilityState.Clone();
        candidate.nextVandalismOperationSequence = checked(
            committed.operationSequence + 1L);
        candidate.lastVandalism = committed.Clone();
        if (!candidate.IsValid(out string error))
        {
            throw new InvalidOperationException(
                "Facility vandalism state mutation rejected: " + error);
        }
        RestoreFacilityState(candidate);
    }

    public void SetSynthesisOutcomeRevision(long revision) =>
        StateAndCapabilities.SetSynthesisOutcomeRevision(
            OwnedFacilityState,
            revision);

    public void RecordCompletedWorkCycle() =>
        StateAndCapabilities.RecordCompletedWorkCycle(OwnedFacilityState);

    public void SetCleanliness(float value) =>
        StateAndCapabilities.SetCleanliness(OwnedFacilityState, value);

    public bool HasFacilityFuelSupply =>
        OwnedFacilityState.remainingFuelGameSeconds > 0f;

    internal void ReplaceFacilityFuelState(
        float remainingFuelGameSeconds,
        int nextFuelOperationSequence,
        FacilityFuelCommitState pendingFuel)
    {
        FacilityRuntimeState candidate = StateAndCapabilities.ReplaceFuelState(
            OwnedFacilityState,
            remainingFuelGameSeconds,
            nextFuelOperationSequence,
            pendingFuel);
        facilityState = candidate;
        MarkFacilityDynamicStateDirty();
    }

    internal float ConsumeFacilityFuelGameSeconds(float requestedSeconds) =>
        StateAndCapabilities.ConsumeFuelGameSeconds(
            OwnedFacilityState,
            requestedSeconds);

    public IReadOnlyList<IBuildingStateModule> GetStateModules() =>
        StateAndCapabilities.GetStateModules();

    protected void RegisterStateModule(IBuildingStateModule module) =>
        StateAndCapabilities.RegisterStateModule(module);

    public bool TryGetStateModule<TModule>(
        string moduleId,
        out TModule module)
        where TModule : class, IBuildingStateModule
        => StateAndCapabilities.TryGetStateModule(moduleId, out module);

    public TModule RequireStateModule<TModule>(string moduleId)
        where TModule : class, IBuildingStateModule
        => StateAndCapabilities.RequireStateModule<TModule>(moduleId);

    private IBuildingFacilityStateChangePort ResolveFacilityCandidateCache()
        => StateAndCapabilities.RequireDependency(facilityCandidateCache);

    internal IBuildingRoomPolicyPort ResolveRoomFacilityPolicy()
        => StateAndCapabilities.RequireDependency(roomFacilityPolicy);

    internal IBuildingResearchWorkPort ResolveBlueprintResearchWorkService()
        => StateAndCapabilities.RequireDependency(blueprintResearchWorkService);

    public bool TryGetCombatEquipmentRuntime(
        out IBuildingEquipmentCraftingRuntimePort runtime)
    {
        return (runtime = combatEquipmentRuntime) != null;
    }

    public bool HasPendingEquipmentCraftWork() =>
        BuildableObjectStateAndCapabilityController.HasPendingEquipmentCraftWork(
            BuildingData,
            combatEquipmentRuntime);

    public bool CanApplyDamageRules => debugRules != null;

    public void SetDamaged(bool value)
    {
        if ((debugRules ?? throw new InvalidOperationException(
                $"{nameof(BuildableObject)} requires {nameof(IBuildingDamageRulePort)} injection."))
            .ShouldBlockFacilityDamage(value))
        {
            return;
        }

        if (isDamaged == value)
        {
            return;
        }

        isDamaged = value;
        MarkFacilityDynamicStateDirty();
    }

    public void SetFacilityLevel(int value)
    {
        int nextLevel = Mathf.Max(1, value);
        if (facilityLevel == nextLevel)
        {
            return;
        }

        facilityLevel = nextLevel;
        MarkFacilityDynamicStateDirty();
    }

    public bool SupportsFacilityRole(FacilityRole role) =>
        Facility != null && Facility.SupportsRole(role);

    public bool SupportsWork(WorkTypeId workTypeId) =>
        Facility != null && Facility.SupportsWork(workTypeId);

    internal bool SupportsWork(FacilityWorkType workType) =>
        Facility != null && Facility.SupportsWork(workType);

    public bool CanVisit(IBuildingCharacterPort visitor, out string failureReason) =>
        Occupancy.CanVisit(visitor, out failureReason);

    public bool CanQueueVisit(
        IBuildingCharacterPort visitor,
        out string failureReason) =>
        Occupancy.CanQueueVisit(visitor, out failureReason);

    public bool TryBeginUse(IBuildingCharacterPort visitor, out string failureReason)
    {
        bool began = Occupancy.TryBeginUse(visitor, out failureReason);
        if (began)
        {
            UntrackTransientOwnership(
                visitor,
                BuildingTransientOwnershipKind.VisitReservation);
            TrackTransientOwnership(
                visitor,
                BuildingTransientOwnershipKind.ActiveUse);
        }
        return began;
    }

    public bool CompleteUse(IBuildingCharacterPort visitor)
    {
        bool completed = Occupancy.CompleteUse(visitor);
        if (completed)
        {
            UntrackTransientOwnership(
                visitor,
                BuildingTransientOwnershipKind.ActiveUse);
        }
        return completed;
    }

    internal bool TryRestoreActiveUse(IBuildingCharacterPort visitor, out string failureReason)
    {
        if (!Occupancy.TryRestoreActiveUse(visitor, out failureReason)) return false;
        TrackTransientOwnership(visitor, BuildingTransientOwnershipKind.ActiveUse);
        return true;
    }

    public bool CompleteUse(
        IBuildingCharacterPort visitor,
        CharacterFacilityUseOutcomeReceipt receipt,
        out FacilityVisitCommitResult commitResult)
    {
        bool completed = Occupancy.CompleteUse(
            visitor,
            receipt,
            out commitResult);
        if (completed)
        {
            UntrackTransientOwnership(
                visitor,
                BuildingTransientOwnershipKind.ActiveUse);
        }
        return completed;
    }

    protected void PublishGameEvent<TEvent>(TEvent gameEvent)
    {
        GameEventBus.Publish(gameEvent);
    }

    protected IGameEventBus GameEventBus =>
        gameEventBus
        ?? throw new InvalidOperationException(
            $"{GetType().Name} requires {nameof(IGameEventBus)} injection.");

    public void EndUse(IBuildingCharacterPort visitor)
    {
        Occupancy.EndUse(visitor);
        UntrackTransientOwnership(
            visitor,
            BuildingTransientOwnershipKind.ActiveUse);
    }

    public bool TryReserveVisit(
        IBuildingCharacterPort visitor,
        out string failureReason,
        float seconds = DefaultAiReservationSeconds,
        bool approaching = false)
    {
        bool reserved = Occupancy.TryReserveVisit(
            visitor,
            out failureReason,
            seconds,
            approaching);
        if (reserved)
        {
            TrackTransientOwnership(
                visitor,
                BuildingTransientOwnershipKind.VisitReservation);
        }
        return reserved;
    }

    public void RefreshVisitReservation(
        IBuildingCharacterPort visitor,
        float seconds = DefaultAiReservationSeconds)
    {
        Occupancy.RefreshVisitReservation(visitor, seconds);
    }

    public void ReleaseVisitReservation(IBuildingCharacterPort visitor)
    {
        Occupancy.ReleaseVisitReservation(visitor);
        UntrackTransientOwnership(
            visitor,
            BuildingTransientOwnershipKind.VisitReservation);
    }

    internal bool HasVisitReservation(IBuildingCharacterPort visitor) =>
        Occupancy.HasVisitReservation(visitor);

    public int GetVisitQueuePosition(IBuildingCharacterPort visitor) =>
        Occupancy.GetVisitQueuePosition(visitor);

    internal static float CalculateQueuePatienceMultiplier(IBuildingVisitorPort visitor)
    {
        // The snapshot is used synchronously, outside the queue coroutine's lifetime.
        BuildingVisitorSnapshot snapshot = visitor.VisitorSnapshot;
        return Mathf.Max(0.25f, snapshot.PersonalityPatience * snapshot.ModelPatience);
    }

    internal static float GetVisitQueueTimeout(IBuildingVisitorPort visitor) =>
        Mathf.Clamp(20f * CalculateQueuePatienceMultiplier(visitor), 8f, 60f);

    public System.Collections.IEnumerator WaitForVisitAdmission(
        IBuildingVisitorPort visitor,
        object expectedAction,
        string facilityLabel,
        float timeoutSeconds = 0f)
    {
        if (visitor == null)
        {
            yield break;
        }

        string displayName = string.IsNullOrWhiteSpace(facilityLabel)
            ? "Facility"
            : facilityLabel;

        float timeout = timeoutSeconds > 0f
            ? timeoutSeconds
            : GetVisitQueueTimeout(visitor);
        float startedAt = GameTime;
        int lastReportedPosition = int.MinValue;
        bool arrivalRecorded = false;
        while (visitor.IsCurrentAction(expectedAction)
            && !visitor.IsCurrentActionEnded)
        {
            if (this == null || isDestroy || runtimeTeardownCompleted)
            {
                visitor.RecordActivity(null, new BuildingActivitySnapshot(
                    BuildingActivityKinds.FacilityUse,
                    BuildingActivityOutcomes.Failed,
                    $"{displayName} queue unavailable: facility destroyed",
                    actionId: "facility:queue",
                    reasonCode: "facility-destroyed"));
                yield break;
            }

            if (!CanQueueVisit(visitor, out string queueFailure))
            {
                visitor.RecordActivity(this, new BuildingActivitySnapshot(
                    BuildingActivityKinds.FacilityUse,
                    BuildingActivityOutcomes.Failed,
                    $"{GetVisitDisplayName()} 대기 중 이용 불가: {queueFailure}",
                    actionId: "facility:queue",
                    reasonCode: "queue-invalidated"));
                yield break;
            }

            if (!arrivalRecorded)
            {
                if (!TryReserveVisit(visitor, out string arrivalFailure, 12f))
                {
                    visitor.RecordActivity(this, new BuildingActivitySnapshot(
                        BuildingActivityKinds.FacilityUse, BuildingActivityOutcomes.Failed,
                        $"{GetVisitDisplayName()} 도착 대기 등록 실패: {arrivalFailure}",
                        actionId: "facility:queue", reasonCode: "queue-arrival-rejected"));
                    yield break;
                }
                arrivalRecorded = true;
            }

            if (CanVisit(visitor, out _))
            {
                yield break;
            }

            int queuePosition = GetVisitQueuePosition(visitor);
            if (queuePosition != lastReportedPosition)
            {
                bool enteringQueue = lastReportedPosition == int.MinValue;
                lastReportedPosition = queuePosition;
                visitor.SetActionPhase(
                    "시설 대기",
                    this,
                    queuePosition > 0
                        ? $"{queuePosition}번째"
                        : "입장 확인 중");
                visitor.RecordActivity(this, new BuildingActivitySnapshot(
                    BuildingActivityKinds.FacilityUse,
                    enteringQueue
                        ? BuildingActivityOutcomes.Blocked
                        : BuildingActivityOutcomes.Progress,
                    $"{GetVisitDisplayName()} {Mathf.Max(1, queuePosition)}번째 대기",
                    actionId: "facility:queue",
                    reasonCode: "capacity-queue",
                    value: queuePosition));
            }

            RefreshVisitReservation(visitor, 12f);
            visitor.NotifyFacilityQueueHeartbeat(queuePosition);
            if (GameTime - startedAt >= timeout)
            {
                visitor.RecordActivity(this, new BuildingActivitySnapshot(
                    BuildingActivityKinds.FacilityUse,
                    BuildingActivityOutcomes.Cancelled,
                    $"{GetVisitDisplayName()} 대기 한계 초과",
                    actionId: "facility:queue",
                    reasonCode: "queue-timeout",
                    value: GameTime - startedAt));
                yield break;
            }

            yield return null;
        }
    }

    public int WaitingVisitReservationCount =>
        Occupancy.WaitingVisitReservationCount;

    private string GetVisitDisplayName() =>
        BuildingData != null && !string.IsNullOrWhiteSpace(BuildingData.objectName)
            ? BuildingData.objectName
            : name;

    public bool TryReserveWorker(
        IBuildingCharacterPort worker,
        out FacilityAssignmentStatus status,
        float seconds = DefaultAiReservationSeconds)
    {
        bool reserved = this is IParallelWorkerReservationFacility parallel
            ? parallel.TryReserveParallelWorker(worker, out status, seconds)
            : Assignment.TryReserveWorker(worker, out status, seconds);
        if (reserved)
        {
            TrackTransientOwnership(
                worker,
                BuildingTransientOwnershipKind.WorkerReservation);
        }
        return reserved;
    }

    public void RefreshWorkerReservation(
        IBuildingCharacterPort worker,
        float seconds = DefaultAiReservationSeconds)
    {
        if (this is IParallelWorkerReservationFacility parallel)
        {
            parallel.RefreshParallelWorkerReservation(worker, seconds);
            return;
        }
        Assignment.RefreshWorkerReservation(worker, seconds);
    }

    public bool HasWorkerReservationForOther(IBuildingCharacterPort worker) =>
        this is IParallelWorkerReservationFacility parallel
            ? parallel.HasParallelWorkerReservationForOther(worker)
            : Assignment.HasWorkerReservationForOther(worker);

    public void ReleaseWorkerReservation(IBuildingCharacterPort worker)
    {
        if (this is IParallelWorkerReservationFacility parallel)
        {
            parallel.ReleaseParallelWorkerReservation(worker);
        }
        else
        {
            Assignment.ReleaseWorkerReservation(worker);
        }
        UntrackTransientOwnership(
            worker,
            BuildingTransientOwnershipKind.WorkerReservation);
    }

    protected void TrackAllocatedWorkerOwnership(IBuildingCharacterPort worker) =>
        TrackTransientOwnership(
            worker,
            BuildingTransientOwnershipKind.AllocatedWorker);

    protected void UntrackAllocatedWorkerOwnership(IBuildingCharacterPort worker) =>
        UntrackTransientOwnership(
            worker,
            BuildingTransientOwnershipKind.AllocatedWorker);

    /// <summary>
    /// Releases every transient ownership edge held by one character. This is
    /// deliberately broader than an action reservation: lifecycle faults can
    /// stop Unity coroutines before their normal interaction epilogue runs.
    /// Implementations must remain idempotent because OnDisable and OnDestroy
    /// can both observe the same character.
    /// </summary>
    public virtual void ReleaseTransientCharacterOwnership(
        IBuildingVisitorPort visitor,
        string reason)
    {
        if (visitor == null)
        {
            return;
        }

        EndUse(visitor);
        ReleaseVisitReservation(visitor);
        ReleaseWorkerReservation(visitor);
        if (this is IWorkableFacility workable)
        {
            workable.DeallocateWorker(visitor);
        }
        UntrackTransientOwnership(
            visitor,
            BuildingTransientOwnershipKind.ActiveUse
            | BuildingTransientOwnershipKind.VisitReservation
            | BuildingTransientOwnershipKind.WorkerReservation
            | BuildingTransientOwnershipKind.AllocatedWorker);
    }

    private void TrackTransientOwnership(
        IBuildingCharacterPort character,
        BuildingTransientOwnershipKind kind)
    {
        CharacterId characterId = character?.BuildingCharacterId ?? default;
        if (characterId.IsValid)
        {
            worldRegistry?.TrackTransientCharacterOwnership(this, characterId, kind);
        }
    }

    private void UntrackTransientOwnership(
        IBuildingCharacterPort character,
        BuildingTransientOwnershipKind kind)
    {
        CharacterId characterId = character?.BuildingCharacterId ?? default;
        UntrackTransientOwnership(characterId, kind);
    }

    internal void UntrackTransientOwnership(
        CharacterId characterId,
        BuildingTransientOwnershipKind kind)
    {
        if (characterId.IsValid)
        {
            worldRegistry?.UntrackTransientCharacterOwnership(this, characterId, kind);
        }
    }

    public bool CanAssignWork(
        WorkTypeId workTypeId,
        out string failureReason)
    {
        FacilityAssignmentStatus status =
            Assignment.GetWorkAssignmentStatus(workTypeId);
        failureReason = status.Reason;
        return status.IsAllowed;
    }

    internal bool CanAssignWork(
        FacilityWorkType workType,
        out string failureReason)
    {
        FacilityAssignmentStatus status =
            Assignment.GetWorkAssignmentStatus(workType);
        failureReason = status.Reason;
        return status.IsAllowed;
    }

    public FacilityAssignmentStatus GetWorkAssignmentStatus(
        WorkTypeId workTypeId) => Assignment.GetWorkAssignmentStatus(workTypeId);

    internal FacilityAssignmentStatus GetWorkAssignmentStatus(
        FacilityWorkType workType) => Assignment.GetWorkAssignmentStatus(workType);

    internal IBuildingPaidFacilityContractPort PaidFacilityContracts =>
        paidFacilityContracts;
    internal float OccupancyAndAssignmentTime => GameTime;

    internal void NotifyOccupancyOrAssignmentChanged()
    {
        MarkFacilityDynamicStateDirty();
    }

    internal void RecordFacilityUse(IBuildingCharacterPort visitor)
    {
        (visitEvents ?? throw new InvalidOperationException(
                $"{nameof(BuildableObject)} requires {nameof(IBuildingVisitEventPort)} injection."))
            .CommitVisit(visitor, this);
    }

    internal FacilityVisitCommitResult RecordFacilityUse(
        IBuildingCharacterPort visitor,
        CharacterFacilityUseOutcomeReceipt receipt) =>
        (visitEvents ?? throw new InvalidOperationException(
                $"{nameof(BuildableObject)} requires {nameof(IBuildingVisitEventPort)} injection."))
            .CommitVisit(visitor, this, receipt);

    internal FacilityVisitCommitResult ReconcilePendingFacilityUse() =>
        (visitEvents ?? throw new InvalidOperationException(
                $"{nameof(BuildableObject)} requires {nameof(IBuildingVisitEventPort)} injection."))
            .ReconcilePendingVisit(this);

    internal long AllocateFacilityUseOperationSequence()
    {
        RequireFacilityUseObservationIdle();
        if (OwnedFacilityState.nextUseOperationSequence == long.MaxValue)
        {
            throw new InvalidOperationException(
                $"Facility '{RequirePersistentInstanceId().Value}' exhausted use operation identities.");
        }
        long allocated = OwnedFacilityState.nextUseOperationSequence;
        OwnedFacilityState.nextUseOperationSequence = checked(allocated + 1L);
        MarkFacilityDynamicStateDirty();
        return allocated;
    }

    internal void SavePendingFacilityUse(
        FacilityUseCommitState pending,
        bool applyCompletionMutation = false)
    {
        if (pending == null)
            throw new ArgumentNullException(nameof(pending));
        FacilityRuntimeState candidate = OwnedFacilityState.Clone();
        if (candidate.IsUseAcknowledged(pending.operationSequence))
            throw new InvalidOperationException("Facility use was already acknowledged.");
        int index = candidate.pendingUses.FindIndex(value =>
            value != null && value.operationSequence == pending.operationSequence);
        candidate.activeUses.RemoveAll(value =>
            value.operationSequence == pending.operationSequence);
        if (applyCompletionMutation && index < 0)
        {
            if (candidate.completedUses == int.MaxValue)
                throw new InvalidOperationException(
                    $"Facility '{RequirePersistentInstanceId().Value}' cannot record more visits.");
            candidate.completedUses = checked(candidate.completedUses + 1);
            candidate.cleanliness = Mathf.Clamp(
                candidate.cleanliness - 1.5f,
                0f,
                100f);
        }
        if (index >= 0)
            candidate.pendingUses[index] = pending.Clone();
        else
            candidate.pendingUses.Add(pending.Clone());
        candidate.pendingUses.Sort((left, right) =>
            left.operationSequence.CompareTo(right.operationSequence));
        if (!candidate.IsValid(out string error))
            throw new InvalidOperationException(
                "Facility use pending mutation rejected: " + error);
        facilityState = candidate;
        MarkFacilityDynamicStateDirty();
    }

    internal void AcknowledgeFacilityUse(long operationSequence)
    {
        FacilityRuntimeState candidate = OwnedFacilityState.Clone();
        if (candidate.pendingUses.RemoveAll(value =>
                value != null && value.operationSequence == operationSequence) == 0)
            return;
        candidate.acknowledgedUseRanges.Add(new FacilityUseAcknowledgementRange { first = operationSequence, last = operationSequence });
        candidate.acknowledgedUseRanges.Sort((left, right) => left.first.CompareTo(right.first));
        for (int index = candidate.acknowledgedUseRanges.Count - 1; index > 0; index--)
        {
            var current = candidate.acknowledgedUseRanges[index];
            var previous = candidate.acknowledgedUseRanges[index - 1];
            if (current.first > previous.last + 1) continue;
            previous.last = Math.Max(previous.last, current.last);
            candidate.acknowledgedUseRanges.RemoveAt(index);
        }
        if (!candidate.IsValid(out string error))
            throw new InvalidOperationException(
                "Facility use acknowledgement rejected: " + error);
        facilityState = candidate;
        MarkFacilityDynamicStateDirty();
    }

    internal void RequireFacilityUseObservationIdle()
    {
        if (facilityUseObservationActive) throw new InvalidOperationException("facility-use-observation-active");
    }
    internal void BeginFacilityUseObservation()
    { RequireFacilityUseObservationIdle(); facilityUseObservationActive = true; }
    internal void EndFacilityUseObservation() => facilityUseObservationActive = false;

    internal void ApplyFacilityUseMutation()
    {
        if (OwnedFacilityState.completedUses == int.MaxValue)
        {
            throw new InvalidOperationException(
                $"Facility '{RequirePersistentInstanceId().Value}' cannot record more visits.");
        }

        OwnedFacilityState.completedUses = checked(OwnedFacilityState.completedUses + 1);
        OwnedFacilityState.cleanliness = Mathf.Clamp(
            OwnedFacilityState.cleanliness - 1.5f,
            0f,
            100f);
        MarkFacilityDynamicStateDirty();
    }

    protected IGameClock GameClock => gameClock
        ?? throw new InvalidOperationException(
            $"{nameof(BuildableObject)} requires {nameof(IGameClock)} injection.");
    public bool HasInjectedGameClock => gameClock != null;
    protected float GameTime => GameClock.Time;
    protected float GameDeltaTime => GameClock.DeltaTime;
    protected int GameFrameCount => GameClock.FrameCount;

}
