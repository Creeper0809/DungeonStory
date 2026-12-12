#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using Unity.Profiling;
using UnityEngine;
using DungeonStory.Foundation;

internal sealed class ArchiveWorldQueryB59Reference : IWorldItemQueryService
{
    private static readonly ProfilerMarker SingleUnitMarker = new("WorldItems.SingleUnitSnapshot");
    private static readonly ProfilerMarker AllStacksMarker = new("WorldItems.Snapshot.All");
    private static readonly ProfilerMarker ConsumableValuesMarker = new("WorldItems.Snapshot.ConsumableValues");
    private readonly IDungeonItemCatalogProvider catalogProvider;
    private readonly IPhysicalItemMassQuery massQuery;
    private readonly WorldItemRepository repository;
    private readonly IItemMarkerPresenter markerPresenter;
    private bool storedItemMarkersVisible;
    private int allStacksCacheVersion = -1;
    private IReadOnlyList<WorldItemStackSnapshot> allStacksCache =
        Array.Empty<WorldItemStackSnapshot>();

    public ArchiveWorldQueryB59Reference(
        IDungeonItemCatalogProvider catalogProvider,
        IPhysicalItemMassQuery massQuery,
        WorldItemRepository repository,
        IItemMarkerPresenter markerPresenter)
    {
        this.catalogProvider = catalogProvider
            ?? throw new ArgumentNullException(nameof(catalogProvider));
        this.massQuery = massQuery
            ?? throw new ArgumentNullException(nameof(massQuery));
        this.repository = repository
            ?? throw new ArgumentNullException(nameof(repository));
        this.markerPresenter = markerPresenter
            ?? throw new ArgumentNullException(nameof(markerPresenter));
    }

    public bool StoredItemMarkersVisible => storedItemMarkersVisible;

    public void SetStoredItemMarkersVisible(bool visible)
    {
        if (storedItemMarkersVisible == visible)
        {
            return;
        }

        storedItemMarkersVisible = visible;
        markerPresenter.RefreshAll(repository.Records
            .Where(stack => stack != null)
            .Select(stack => stack.position)
            .Distinct()
            .ToArray());
    }

    public bool TryGetPileAt(
        Vector2Int position,
        out WorldItemPileSnapshot pile)
    {
        IReadOnlyList<WorldItemStackSnapshot> snapshots = GetStacksAt(
            position,
            storedItemMarkersVisible);
        if (snapshots.Count == 0)
        {
            pile = null;
            return false;
        }

        pile = new WorldItemPileSnapshot
        {
            Position = position,
            Stacks = snapshots,
            Representative = SelectRepresentative(snapshots)
        };
        return true;
    }

    public bool TryGetPileTargetAt(
        Vector2Int position,
        out ItemPileInfoTarget target,
        out UnityEngine.Object markerObject)
    {
        target = null;
        markerObject = null;
        if (!TryGetPileAt(position, out _))
        {
            return false;
        }

        target = new ItemPileInfoTarget(position);
        markerPresenter.TryGetMarkerAt(position, out markerObject);
        return true;
    }

    public IReadOnlyList<WorldItemStackSnapshot> GetStacksAt(
        Vector2Int position,
        bool includeStored = false)
    {
        if (!repository.RecordsByPosition.TryGetValue(
                position,
                out List<WorldItemStackRecord> records)
            || records == null
            || records.Count == 0)
        {
            return Array.Empty<WorldItemStackSnapshot>();
        }

        return records
            .Where(stack => stack != null
                && stack.quantity > 0
                && IsVisibleState(stack.state, includeStored))
            .Select(CreateSnapshot)
            .OrderBy(GetStateSortOrder)
            .ThenBy(stack => stack.IsFullyReserved ? 1 : 0)
            .ThenByDescending(stack => stack.TotalValue)
            .ThenBy(stack => stack.DisplayName, StringComparer.Ordinal)
            .ToArray();
    }

    public IReadOnlyList<WorldItemStackSnapshot> GetAllStacks()
    {
        using var observation = AllStacksMarker.Auto();
        return CloneStacks(GetAllStackSnapshots());
    }

    internal bool TryFindFirstSingleUnit(string itemId, string destinationId, out WorldItemStackSnapshot stack)
    {
        using var observation = SingleUnitMarker.Auto();
        // Build/validate the whole cache before filtering, as GetAllStacks does.
        IReadOnlyList<WorldItemStackSnapshot> snapshots = GetAllStackSnapshots();
        WorldItemStackSnapshot best = null;
        for (int index = 0; index < snapshots.Count; index++)
        {
            WorldItemStackSnapshot candidate = snapshots[index];
            if (candidate == null || candidate.Quantity != 1
                || !string.Equals(candidate.ItemId, itemId, StringComparison.Ordinal)
                || !string.Equals(candidate.DestinationId, destinationId, StringComparison.Ordinal))
                continue;
            // A strict comparison preserves the original first item on an ordinal tie.
            if (best == null || StringComparer.Ordinal.Compare(candidate.ItemInstanceId, best.ItemInstanceId) < 0)
                best = candidate;
        }
        stack = best?.Clone();
        return stack != null;
    }

    internal IReadOnlyList<WorldItemConsumableSnapshot> GetConsumableSnapshots()
    {
        using var observation = ConsumableValuesMarker.Auto();
        // Keep the original complete cache build/validation before projecting.
        // All values are captured before the consumer's catalog callbacks run.
        return GetAllStackSnapshots().Where(stack => stack != null)
            .Select(stack => new WorldItemConsumableSnapshot(stack)).ToArray();
    }

    private IReadOnlyList<WorldItemStackSnapshot> GetAllStackSnapshots()
    {
        int version = repository.ItemStackVersion;
        if (allStacksCacheVersion == version)
        {
            return allStacksCache;
        }

        List<WorldItemStackRecord> records = repository.Records;
        List<WorldItemStackSnapshot> snapshots =
            new List<WorldItemStackSnapshot>(records.Count);
        for (int index = 0; index < records.Count; index++)
        {
            WorldItemStackRecord record = records[index];
            if (record != null && record.quantity > 0)
            {
                snapshots.Add(CreateSnapshot(record));
            }
        }

        allStacksCache = snapshots.Count > 0
            ? snapshots.ToArray()
            : Array.Empty<WorldItemStackSnapshot>();
        allStacksCacheVersion = version;
        return allStacksCache;
    }

    private static IReadOnlyList<WorldItemStackSnapshot> CloneStacks(
        IReadOnlyList<WorldItemStackSnapshot> source)
    {
        if (source == null || source.Count == 0)
        {
            return Array.Empty<WorldItemStackSnapshot>();
        }

        WorldItemStackSnapshot[] result =
            new WorldItemStackSnapshot[source.Count];
        for (int index = 0; index < source.Count; index++)
        {
            result[index] = source[index]?.Clone();
        }

        return result;
    }

    public bool TryFindNearestAvailableStock(
        Vector2Int origin,
        StockCategory category,
        bool preferStored,
        out WorldItemStackSnapshot stack)
    {
        WorldItemStackRecord best = null;
        int bestStateRank = int.MaxValue;
        int bestDistance = int.MaxValue;
        List<WorldItemStackRecord> records = repository.Records;
        for (int index = 0; index < records.Count; index++)
        {
            WorldItemStackRecord candidate = records[index];
            if (!IsConsumableStock(candidate)
                || catalogProvider.GetDefinition(candidate.itemId).StockCategory
                    != category)
            {
                continue;
            }

            int stateRank = preferStored
                && candidate.state == WorldItemStackState.Stored
                    ? 0
                    : 1;
            int distance = Manhattan(origin, candidate.position);
            if (stateRank > bestStateRank
                || (stateRank == bestStateRank && distance >= bestDistance))
            {
                continue;
            }

            best = candidate;
            bestStateRank = stateRank;
            bestDistance = distance;
        }

        stack = best != null ? CreateSnapshot(best) : null;
        return stack != null;
    }

    public void CopyAvailableStockCandidates(
        StockCategory category,
        List<WorldItemStockCandidate> destination)
    {
        if (destination == null)
        {
            throw new ArgumentNullException(nameof(destination));
        }

        destination.Clear();
        List<WorldItemStackRecord> records = repository.Records;
        for (int index = 0; index < records.Count; index++)
        {
            WorldItemStackRecord candidate = records[index];
            if (!IsConsumableStock(candidate)
                || catalogProvider.GetDefinition(candidate.itemId).StockCategory
                    != category)
            {
                continue;
            }

            destination.Add(new WorldItemStockCandidate(
                candidate.stackId,
                candidate.position,
                candidate.state,
                candidate.quantity));
        }
    }

    public bool TryFindBestAvailableStack(
        Vector2Int origin,
        Func<string, int> rankSelector,
        out WorldItemStackSnapshot stack)
    {
        if (rankSelector == null)
        {
            throw new ArgumentNullException(nameof(rankSelector));
        }

        WorldItemStackRecord best = null;
        int bestRank = int.MaxValue;
        int bestDistance = int.MaxValue;
        List<WorldItemStackRecord> records = repository.Records;
        for (int index = 0; index < records.Count; index++)
        {
            WorldItemStackRecord candidate = records[index];
            if (!IsConsumableStock(candidate))
            {
                continue;
            }

            int rank = rankSelector(candidate.itemId);
            if (rank == int.MaxValue)
            {
                continue;
            }

            int distance = Manhattan(origin, candidate.position);
            if (rank > bestRank
                || (rank == bestRank && distance >= bestDistance))
            {
                continue;
            }

            best = candidate;
            bestRank = rank;
            bestDistance = distance;
        }

        stack = best != null ? CreateSnapshot(best) : null;
        return stack != null;
    }

    private static bool IsAvailable(WorldItemStackRecord stack)
    {
        return stack != null
            && stack.quantity > 0
            && !stack.forbidden
            && stack.quantity - stack.reservedQuantity > 0;
    }

    private static bool IsConsumableStock(WorldItemStackRecord stack)
    {
        if (!IsAvailable(stack))
        {
            return false;
        }

        if (stack.state == WorldItemStackState.Loose)
        {
            return string.IsNullOrWhiteSpace(stack.destinationId);
        }

        if (stack.state != WorldItemStackState.Stored)
        {
            return false;
        }

        return string.IsNullOrWhiteSpace(stack.destinationId)
            || stack.destinationId.StartsWith(
                WorldItemStackRuntime.WarehouseStorageDestinationPrefix,
                StringComparison.Ordinal);
    }

    private static int Manhattan(Vector2Int left, Vector2Int right)
    {
        return Mathf.Abs(left.x - right.x) + Mathf.Abs(left.y - right.y);
    }

    internal WorldItemStackSnapshot CreateSnapshot(
        WorldItemStackRecord stack)
    {
        DungeonItemDefinition definition =
            catalogProvider.GetDefinition(stack.itemId);
        return new WorldItemStackSnapshot
        {
            StackId = stack.stackId,
            ContentRevision = repository.ItemStackVersion,
            ReservationRevision = stack.reservationRevision,
            ItemInstanceId = stack.itemInstanceId,
            ItemId = stack.itemId,
            DisplayName = definition.DisplayName,
            Description = definition.Description,
            StockCategory = definition.StockCategory,
            Quantity = Mathf.Max(0, stack.quantity),
            ReservedQuantity = Mathf.Clamp(
                stack.reservedQuantity,
                0,
                Mathf.Max(0, stack.quantity)),
            UnitPrice = definition.UnitPrice,
            UnitWeight = massQuery
                .GetDefinitionUnitMass((ItemDefinitionId)stack.itemId)
                .Value / 1000f,
            Sprite = definition.Sprite,
            State = stack.state,
            Position = stack.position,
            ReservedByPersistentId =
                stack.reservedByPersistentId ?? string.Empty,
            DestinationId = stack.destinationId ?? string.Empty,
            AggregationCohortId = stack.aggregationCohortId ?? string.Empty,
            SourceStorageDestinationId =
                stack.sourceStorageDestinationId ?? string.Empty,
            HasDestinationPosition = stack.hasDestinationPosition,
            DestinationPosition = stack.destinationPosition,
            Forbidden = stack.forbidden,
            SourceCharacterId = stack.sourceCharacterId ?? string.Empty,
            SourceDisplayName = stack.sourceDisplayName ?? string.Empty,
            SourceSpeciesTag = stack.sourceSpeciesTag ?? string.Empty,
            SourceDeathReason = stack.sourceDeathReason ?? string.Empty,
            EmergencyButcheryAllowed = stack.emergencyButcheryAllowed,
            WasteOrigin = stack.wasteOrigin,
            Contamination = Mathf.Clamp(stack.contamination, 0f, 100f),
            DropDisposition = stack.dropDisposition,
            RecoveryOwnerOperationId = stack.recoveryOwnerOperationId ?? string.Empty,
            RecoverySourceStackId = stack.recoverySourceStackId ?? string.Empty,
            RecoveryCarrierPersistentId = stack.recoveryCarrierPersistentId ?? string.Empty,
            RecoveryInterruptionKind = stack.recoveryInterruptionKind,
            DroppedAtGameTime = stack.droppedAtGameTime,
            RecoveryDeadlineGameTime = stack.recoveryDeadlineGameTime,
            Components = (stack.components ?? new List<ItemInstanceComponentSaveData>())
                .Where(component => component != null)
                .Select(component => component.Clone())
                .ToArray()
        };
    }

    private static bool IsVisibleState(
        WorldItemStackState state,
        bool includeStored)
    {
        return state == WorldItemStackState.Loose
            || state == WorldItemStackState.FacilityBuffer
            || state == WorldItemStackState.FacilityOutputBuffer
            || state == WorldItemStackState.ExpeditionPacked
            || (includeStored && state == WorldItemStackState.Stored);
    }

    private static int GetStateSortOrder(WorldItemStackSnapshot stack)
    {
        return stack.State switch
        {
            WorldItemStackState.Loose => 0,
            WorldItemStackState.FacilityOutputBuffer => 1,
            WorldItemStackState.FacilityBuffer => 2,
            WorldItemStackState.ExpeditionPacked => 3,
            WorldItemStackState.Stored => 4,
            _ => 4
        };
    }

    private static WorldItemStackSnapshot SelectRepresentative(
        IReadOnlyList<WorldItemStackSnapshot> stacks)
    {
        return stacks
            .OrderBy(GetStateSortOrder)
            .ThenByDescending(stack => stack.TotalValue)
            .ThenBy(stack => stack.DisplayName, StringComparer.Ordinal)
            .FirstOrDefault();
    }
}


internal sealed class ResearchArchiveB59Reference
{
    private readonly IWorldItemStackRuntime itemStackRuntime;
    private readonly IResearchProjectCatalog projectCatalog;
    private readonly IResearchBlueprintArchiveQuery blueprintArchiveQuery;
    private readonly IWorkforceReplanService workforceReplanService;
    private readonly Action reconcile;
    internal ResearchArchiveB59Reference(IWorldItemStackRuntime items,IResearchProjectCatalog projects,IResearchBlueprintArchiveQuery archive,IWorkforceReplanService workforce,Action reconcile) { itemStackRuntime=items;projectCatalog=projects;blueprintArchiveQuery=archive;workforceReplanService=workforce;this.reconcile=reconcile; }
    internal void Run() => RequestBlueprintArchiveDeliveries();
    private void ReconcileArchiveDestinationClaims() => reconcile();
    private void RequestBlueprintArchiveDeliveries()
    {
        if (itemStackRuntime == null)
        {
            return;
        }

        ReconcileArchiveDestinationClaims();

        bool dispatchRequired = false;
        foreach (ResearchProjectSO project in projectCatalog.Projects
                     .Where(candidate => candidate?.Blueprint != null))
        {
            ResearchBlueprintArchiveStatus status =
                blueprintArchiveQuery.GetStatus(project.Blueprint);
            if (status.IsArchived
                || !blueprintArchiveQuery.TryGetPreferredArchive(
                    project.Blueprint,
                    out BuildableObject archive,
                    out string destinationId))
            {
                continue;
            }

            WorldItemStackSnapshot[] assignedStacks = itemStackRuntime
                .GetAllStacks()
                .Where(stack => stack != null
                    && stack.Quantity > 0
                    && string.Equals(
                        stack.ItemId,
                        project.Blueprint.PhysicalItemId,
                        StringComparison.Ordinal)
                    && string.Equals(
                        stack.DestinationId,
                        destinationId,
                        StringComparison.Ordinal))
                .ToArray();
            bool alreadyAssigned = assignedStacks.Length > 0;
            if (!alreadyAssigned)
            {
                itemStackRuntime.TryRequestItemDelivery(
                    project.Blueprint.PhysicalItemId,
                    1,
                    archive.centerPos,
                    destinationId,
                    out int requestedQuantity,
                    out _);
                dispatchRequired |= requestedQuantity > 0;
                continue;
            }

            bool owned = assignedStacks.Any(stack => stack.HasReservations)
                || itemStackRuntime.GetCommittedHaulDeliveryQuantity(
                    destinationId,
                    project.Blueprint.PhysicalItemId) > 0;
            dispatchRequired |= !owned;
        }

        if (dispatchRequired)
        {
            // Delivery creation already marks the exact destination stacks as
            // priority. A non-forced wake can legitimately find every worker
            // busy, so retry only while the delivery has no reservation or
            // pickup commitment. Ownership stops the periodic dispatch.
            workforceReplanService?.RequestOneHaulerToReplan(
                clearFailures: true,
                forceInterrupt: false);
        }
    }
}
internal sealed class ArchiveStatusQueryB59Reference : IResearchBlueprintArchiveQuery
{
    private readonly IBuildingWorldQuery buildingWorld;
    private readonly ICharacterWorldQuery characterWorld;
    private readonly IRoomLayoutCache roomLayoutCache;
    private readonly IWorldItemStackRuntime itemRuntime;
    private readonly IFacilityShopCatalog facilityCatalog;
    private readonly IPhysicalItemMassQuery massQuery;
    private readonly IFacilityBufferPhysicalOccupancyQuery occupancy;
    private readonly IFacilityBufferMassCapacityQuery capacities;

    public ArchiveStatusQueryB59Reference(
        IBuildingWorldQuery buildingWorld,
        ICharacterWorldQuery characterWorld,
        IRoomLayoutCache roomLayoutCache,
        IWorldItemStackRuntime itemRuntime,
        IFacilityShopCatalog facilityCatalog,
        IPhysicalItemMassQuery massQuery,
        IFacilityBufferPhysicalOccupancyQuery occupancy,
        IFacilityBufferMassCapacityQuery capacities)
    {
        this.buildingWorld = buildingWorld
            ?? throw new ArgumentNullException(nameof(buildingWorld));
        this.characterWorld = characterWorld
            ?? throw new ArgumentNullException(nameof(characterWorld));
        this.roomLayoutCache = roomLayoutCache
            ?? throw new ArgumentNullException(nameof(roomLayoutCache));
        this.itemRuntime = itemRuntime
            ?? throw new ArgumentNullException(nameof(itemRuntime));
        this.facilityCatalog = facilityCatalog
            ?? throw new ArgumentNullException(nameof(facilityCatalog));
        this.massQuery = massQuery
            ?? throw new ArgumentNullException(nameof(massQuery));
        this.occupancy = occupancy
            ?? throw new ArgumentNullException(nameof(occupancy));
        this.capacities = capacities
            ?? throw new ArgumentNullException(nameof(capacities));
    }

    public int Version
    {
        get
        {
            unchecked
            {
                return buildingWorld.BuildingVersion * 397
                    ^ itemRuntime.ItemStackVersion * 31
                    ^ capacities.Revision.GetHashCode();
            }
        }
    }

    public ResearchBlueprintArchiveStatus GetStatus(FacilityBlueprintSO blueprint)
    {
        if (blueprint == null)
        {
            return new ResearchBlueprintArchiveStatus(
                false,
                false,
                string.Empty,
                "필요한 설계도 정의가 없습니다.");
        }

        string itemId = blueprint.PhysicalItemId;
        foreach (BuildableObject archive in GetValidArchives())
        {
            string destinationId = GetDestinationId(archive);
            bool archived = itemRuntime.GetAllStacks().Any(stack =>
                stack != null
                && stack.Quantity > 0
                && string.Equals(stack.ItemId, itemId, StringComparison.Ordinal)
                && stack.State == WorldItemStackState.FacilityBuffer
                && string.Equals(stack.DestinationId, destinationId, StringComparison.Ordinal));
            if (archived)
            {
                return new ResearchBlueprintArchiveStatus(
                    true,
                    false,
                    GetArchiveName(archive),
                    string.Empty);
            }
        }

        WorldItemStackSnapshot transit = itemRuntime.GetAllStacks().FirstOrDefault(stack =>
            stack != null
            && stack.Quantity > 0
            && string.Equals(stack.ItemId, itemId, StringComparison.Ordinal));
        if (transit != null)
        {
            string message = GetValidArchives().Count == 0
                ? "사용 가능한 연구실 보관대가 없습니다."
                : "설계도를 연구실 보관대로 운반 중입니다.";
            return new ResearchBlueprintArchiveStatus(
                false,
                true,
                $"격자 ({transit.Position.x}, {transit.Position.y})",
                message);
        }

        CharacterActor carrier = characterWorld.Characters.FirstOrDefault(actor =>
            actor != null
            && !actor.IsDead
            && actor.GetComponent<CharacterCarryInventory>()?.CountItem(itemId) > 0);
        if (carrier != null)
        {
            string carrierName = carrier.Identity?.DisplayName;
            if (string.IsNullOrWhiteSpace(carrierName))
            {
                carrierName = carrier.name;
            }

            return new ResearchBlueprintArchiveStatus(
                false,
                true,
                $"{carrierName} 운반 중",
                GetValidArchives().Count == 0
                    ? "사용 가능한 연구실 보관대가 없습니다."
                    : "설계도를 연구실 보관대로 운반 중입니다.");
        }

        return new ResearchBlueprintArchiveStatus(
            false,
            false,
            string.Empty,
            "물리 설계도를 보유하지 않았습니다.");
    }

    public IReadOnlyList<BuildableObject> GetValidArchives()
    {
        return buildingWorld.Buildings
            .Where(IsValidArchive)
            .OrderBy(building => building.centerPos.y)
            .ThenBy(building => building.centerPos.x)
            .ToArray();
    }

    public bool TryGetPreferredArchive(
        FacilityBlueprintSO blueprint,
        out BuildableObject archive,
        out string destinationId)
    {
        archive = GetValidArchives().FirstOrDefault(candidate =>
        {
            if (!IsCatalogBlueprint(blueprint))
            {
                return false;
            }

            string candidateDestination = GetDestinationId(candidate);
            if (!capacities.TryGetCapacity(
                    candidateDestination,
                    candidate.centerPos,
                    out FacilityBufferMassCapacitySnapshot capacity))
            {
                return false;
            }

            long requestedMass = massQuery.GetDefinitionUnitMass(
                (ItemDefinitionId)blueprint.PhysicalItemId).Value;
            FacilityBufferPhysicalOccupancySnapshot used =
                occupancy.Capture(candidateDestination);
            return checked(
                used.TotalMassGrams
                + capacity.ReservedMassGrams
                + requestedMass) <= capacity.Profile.MaxMassGrams;
        });
        destinationId = archive != null ? GetDestinationId(archive) : string.Empty;
        return archive != null;
    }

    private bool IsCatalogBlueprint(FacilityBlueprintSO blueprint) =>
        blueprint != null
        && facilityCatalog.Blueprints.Any(candidate =>
            candidate != null
            && candidate.id == blueprint.id
            && string.Equals(
                candidate.PhysicalItemId,
                blueprint.PhysicalItemId,
                StringComparison.Ordinal));

    public static string GetDestinationId(BuildableObject archive)
    {
        if (archive == null)
        {
            return string.Empty;
        }

        return ResearchBlueprintArchiveDestinationAuthority.BuildDestinationId(
            archive.RequirePersistentInstanceId().Value);
    }

    private bool IsValidArchive(BuildableObject building)
    {
        if (building == null
            || !building.isActiveAndEnabled
            || !ResearchBlueprintArchiveDestinationAuthority
                .IsAuthoredArchiveFacility(building)
            || !TryGetContainingRoom(building, out RoomInstance room))
        {
            return false;
        }

        return ResearchBlueprintArchiveDestinationAuthority.IsEligibleRoom(room);
    }

    private bool TryGetContainingRoom(
        BuildableObject building,
        out RoomInstance room)
    {
        room = null;
        if (building == null || building.Grid == null)
        {
            return false;
        }

        if (roomLayoutCache.TryGetRoom(building, out room))
        {
            return true;
        }

        IReadOnlyList<Vector2Int> occupiedCells = building.buildPoses;
        if (occupiedCells != null)
        {
            foreach (Vector2Int cell in occupiedCells)
            {
                if (roomLayoutCache.TryGetRoom(building.Grid, cell, out room))
                {
                    return true;
                }
            }
        }

        return roomLayoutCache.TryGetRoom(
            building.Grid,
            building.centerPos,
            out room);
    }

    private static string GetArchiveName(BuildableObject archive)
    {
        string name = archive?.BuildingData?.objectName;
        return string.IsNullOrWhiteSpace(name) ? "연구용책장" : name;
    }
}
#endif
