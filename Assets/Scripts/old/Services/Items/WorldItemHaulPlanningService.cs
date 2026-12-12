using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

public interface IWorldItemHaulPlanningService
{
    bool HasPendingPriorityWork { get; }
    bool HasAvailablePlan(CharacterActor actor);
    bool TryPreviewBestPlan(
        CharacterActor actor,
        out WorldItemHaulPlan plan,
        out string failureReason);
    bool TryPreviewPriorityDestination(CharacterActor actor, out string destinationId);
    bool TryReserveBestPlan(
        CharacterActor actor,
        out WorldItemHaulPlan plan,
        out string failureReason);
    bool TryReserveBestJob(
        CharacterActor actor,
        out WorldItemHaulJob job,
        out string failureReason);
    bool TryPreviewActiveEmergencySupportPlan(
        CharacterActor actor,
        out WorldItemHaulPlan plan,
        out string failureReason);
    bool TryReserveActiveEmergencySupportPlan(
        CharacterActor actor,
        out WorldItemHaulPlan plan,
        out string failureReason);
}

public interface IActiveEmergencySupportHaulPlanRuntime
{
    bool TryPreviewActiveEmergencySupportHaulPlan(
        CharacterActor actor,
        out WorldItemHaulPlan plan,
        out string failureReason);
    bool TryReserveActiveEmergencySupportHaulPlan(
        CharacterActor actor,
        out WorldItemHaulPlan plan,
        out string failureReason);
}

public enum WorldItemDeliveryReachabilityStatus
{
    Invalid = 0,
    Deferred = 1,
    Unreachable = 2,
    Reachable = 3
}

/// <summary>
/// Read-only preflight for an exact physical stack and destination pair. Domain
/// selectors use this before they mutate destination custody, so an unreachable
/// preferred lot cannot hide a reachable fallback behind a permanent pending
/// quantity.
/// </summary>
public interface IWorldItemDeliveryReachabilityQuery
{
    // This preflight is advisory until destination custody is committed.
    WorldItemDeliveryReachabilityStatus AssessExactStackDelivery(
        ItemStackId stackId,
        int quantity,
        Vector2Int destinationPosition,
        string destinationId,
        out string failureReason);
}

public sealed class WorldItemHaulPlanningService :
    IWorldItemHaulPlanningService,
    IWorldItemDeliveryReachabilityQuery
{
    private const int MaximumPickupLegs = 6;
    // These reads share one synchronous, pre-reservation planning operation.
    // Nothing is retained across calls or after quantity leases are acquired.
    private struct HaulPlanningRead
    {
        public WorldItemHaulDestinationAuthority.ReadContext Destinations;
        public Dictionary<BuildableObject, Vector2Int?> WarehouseDeliveryCells;
        public int? ActiveConsumers;
        public int? StoredFood;
        public int? StoredWater;
        public int? LooseFood;
        public int? LooseWater;
    }
    private static readonly Unity.Profiling.ProfilerMarker StacksMarker = new("WorldItems.HaulPlanning.Stacks");
    private static readonly Unity.Profiling.ProfilerMarker QuantityMarker = new("WorldItems.HaulPlanning.Quantity");
    private static readonly Unity.Profiling.ProfilerMarker EligibilityMarker = new("WorldItems.HaulPlanning.Eligibility");
    private static readonly Unity.Profiling.ProfilerMarker WarehouseMarker = new("WorldItems.HaulPlanning.Warehouse");
    private static readonly Unity.Profiling.ProfilerMarker WarehouseRegistryMarker = new("WorldItems.HaulPlanning.Warehouse.Registry");
    private static readonly Unity.Profiling.ProfilerMarker WarehouseCandidateMarker = new("WorldItems.HaulPlanning.Warehouse.Candidate");
    private static readonly Unity.Profiling.ProfilerMarker WarehouseAdmissionMarker = new("WorldItems.HaulPlanning.Warehouse.Admission");
    private static readonly Unity.Profiling.ProfilerMarker WarehouseDistancePrunedMarker = new("WorldItems.HaulPlanning.Warehouse.DistancePruned");
    private static readonly Unity.Profiling.ProfilerMarker WarehouseUtilizationMarker = new("WorldItems.HaulPlanning.Warehouse.Utilization");
    private static readonly Unity.Profiling.ProfilerMarker ReserveMarker = new("WorldItems.HaulPlanning.Reserve");

    private static readonly Unity.Profiling.ProfilerMarker AvailabilitySearchMarker = new("WorldItems.HaulAvailability.Search");
    private static readonly Unity.Profiling.ProfilerMarker AvailabilityCarryMarker = new("WorldItems.HaulAvailability.CarryInputs");
    private static readonly Unity.Profiling.ProfilerMarker AvailabilityCoreMarker = new("WorldItems.HaulAvailability.Core");
    private static readonly Unity.Profiling.ProfilerMarker AvailabilityHitMarker = new("WorldItems.HaulAvailability.CacheHit");
    private static readonly Unity.Profiling.ProfilerMarker QuantityCarryMarker = new("WorldItems.HaulAvailability.QuantityCarryInputs");


    private readonly IGridSystemProvider gridSystemProvider;
    private readonly IDungeonItemCatalogProvider catalogProvider;
    private readonly IPhysicalItemMassQuery massQuery;
    private readonly IItemHaulingSettingsProvider haulingSettingsProvider;
    private readonly ICharacterIdRegistry characterIdRegistry;
    private readonly IGridPathSearchBroker pathSearchBroker;
    private readonly ICharacterAiWorldRegistry worldRegistry;
    private readonly WorldItemRepository repository;
    private readonly IItemQuantityReservationService reservationService;
    private readonly IFacilityBufferDestinationClaimQuery destinationClaims;
    private readonly IWarehouseMassAdmissionService warehouseMassAdmission;
    private readonly IFacilityOutputExactRouteOutboxQuery exactRouteQuery;
    private readonly IProductionCapacityRoutingDrainQuery capacityDrains;
    private readonly IPreparedOutputExactDestinationAdmissionParticipant
        exactDestinationAdmission;
    // Transient dispatch cursors: previews and failed reservations do not
    // advance them. No per-destination history or saved world state is needed.
    private string lastCommittedDispatchDestination;
    private string lastMarkedCommittedDispatchDestination;
    private CharacterActor cachedAvailabilityActor;
    private Vector2Int cachedAvailabilityActorPosition;
    private int cachedAvailabilityHaulVersion = -1;
    private int cachedAvailabilityWarehouseVersion = -1;
    private int cachedAvailabilityTraversalVersion = -1;
    private long cachedAvailabilityDestinationClaimRevision = -1;
    private long cachedAvailabilityMassRevision = -1;
    private float cachedAvailabilityCurrentWeight;
    private float cachedAvailabilityMaxWeight;
    private bool cachedAvailability;

    public bool HasPendingPriorityWork => repository.PrioritizedHaulStackIds
        .Any(stackId => repository.RecordsById.TryGetValue(
                stackId,
                out WorldItemStackRecord record)
            && record != null
            && record.quantity > 0);

    public WorldItemHaulPlanningService(
        IGridSystemProvider gridSystemProvider,
        IDungeonItemCatalogProvider catalogProvider,
        IPhysicalItemMassQuery massQuery,
        IItemHaulingSettingsProvider haulingSettingsProvider,
        ICharacterIdRegistry characterIdRegistry,
        IGridPathSearchBroker pathSearchBroker,
        ICharacterAiWorldRegistry worldRegistry,
        WorldItemRepository repository,
        IItemQuantityReservationService reservationService,
        IFacilityBufferDestinationClaimQuery destinationClaims,
        IWarehouseMassAdmissionService warehouseMassAdmission = null,
        IFacilityOutputExactRouteOutboxQuery exactRouteQuery = null,
        IPreparedOutputExactDestinationAdmissionParticipant
            exactDestinationAdmission = null,
        IProductionCapacityRoutingDrainQuery capacityDrains = null)
    {
        this.gridSystemProvider = gridSystemProvider
            ?? throw new ArgumentNullException(nameof(gridSystemProvider));
        this.catalogProvider = catalogProvider
            ?? throw new ArgumentNullException(nameof(catalogProvider));
        this.massQuery = massQuery
            ?? throw new ArgumentNullException(nameof(massQuery));
        this.haulingSettingsProvider = haulingSettingsProvider
            ?? throw new ArgumentNullException(nameof(haulingSettingsProvider));
        this.characterIdRegistry = characterIdRegistry
            ?? throw new ArgumentNullException(nameof(characterIdRegistry));
        this.pathSearchBroker = pathSearchBroker
            ?? throw new ArgumentNullException(nameof(pathSearchBroker));
        this.worldRegistry = worldRegistry
            ?? throw new ArgumentNullException(nameof(worldRegistry));
        this.repository = repository
            ?? throw new ArgumentNullException(nameof(repository));
        this.reservationService = reservationService
            ?? throw new ArgumentNullException(nameof(reservationService));
        this.destinationClaims = destinationClaims
            ?? throw new ArgumentNullException(nameof(destinationClaims));
        this.warehouseMassAdmission = warehouseMassAdmission;
        this.exactRouteQuery = exactRouteQuery;
        this.exactDestinationAdmission = exactDestinationAdmission;
        this.capacityDrains = capacityDrains;
    }

    public bool HasAvailablePlan(CharacterActor actor)
    {
        if (actor == null || !gridSystemProvider.TryGetGrid(out Grid grid))
        {
            return false;
        }

        GridPathSearchResult reachable;
        bool searchAvailable;
        using (AvailabilitySearchMarker.Auto())
            searchAvailable = TryGetPlanningSearch(actor, grid, out reachable);
        if (!searchAvailable)
        {
            // A broker deferral is not authoritative NoWork.  Do not cache it;
            // the Brain will ask again after the shared path budget advances.
            return false;
        }

        int haulVersion = repository.HaulJobVersion;
        int warehouseVersion = worldRegistry.WarehouseVersion;
        int traversalVersion = grid.TraversalVersion;
        long destinationClaimRevision = destinationClaims.Revision;
        Vector2Int actorPosition = actor.GetNowXY();
        CharacterCarryInventory inventory = CharacterCarryInventory.Ensure(actor);
        if (inventory == null)
        {
            return false;
        }
        float currentWeight, maxWeight;
        using (AvailabilityCarryMarker.Auto())
        {
            currentWeight = inventory.GetCurrentWeight(catalogProvider);
            maxWeight = inventory.GetMaxAllowedWeight(haulingSettingsProvider);
        }
        long massRevision = massQuery.AuthorityRevision;
        if (ReferenceEquals(cachedAvailabilityActor, actor)
            && cachedAvailabilityActorPosition == actorPosition
            && cachedAvailabilityHaulVersion == haulVersion
            && cachedAvailabilityWarehouseVersion == warehouseVersion
            && cachedAvailabilityTraversalVersion == traversalVersion
            && cachedAvailabilityMassRevision == massRevision
            && cachedAvailabilityCurrentWeight == currentWeight
            && cachedAvailabilityMaxWeight == maxWeight
            && cachedAvailabilityDestinationClaimRevision
                == destinationClaimRevision)
        {
            using (AvailabilityHitMarker.Auto()) return cachedAvailability;
        }

        bool available;
        using (AvailabilityCoreMarker.Auto())
            available = HasAvailablePlanCore(actor, grid, reachable, inventory, (maxWeight, currentWeight));
        cachedAvailabilityActor = actor;
        cachedAvailabilityActorPosition = actorPosition;
        cachedAvailabilityHaulVersion = haulVersion;
        cachedAvailabilityWarehouseVersion = warehouseVersion;
        cachedAvailabilityTraversalVersion = traversalVersion;
        cachedAvailabilityDestinationClaimRevision = destinationClaimRevision;
        cachedAvailabilityMassRevision = massRevision;
        cachedAvailabilityCurrentWeight = currentWeight;
        cachedAvailabilityMaxWeight = maxWeight;
        cachedAvailability = available;
        return cachedAvailability;
    }

    public WorldItemDeliveryReachabilityStatus AssessExactStackDelivery(
        ItemStackId stackId,
        int quantity,
        Vector2Int destinationPosition,
        string destinationId,
        out string failureReason)
    {
        failureReason = string.Empty;
        string destination = destinationId ?? string.Empty;
        if (!stackId.IsValid
            || quantity <= 0
            || destination.Length == 0
            || !string.Equals(
                destination,
                destination.Trim(),
                StringComparison.Ordinal))
        {
            failureReason = "delivery-reachability-identity-invalid";
            return WorldItemDeliveryReachabilityStatus.Invalid;
        }
        if (!gridSystemProvider.TryGetGrid(out Grid grid))
        {
            failureReason = "delivery-reachability-grid-deferred";
            return WorldItemDeliveryReachabilityStatus.Deferred;
        }
        if (!repository.RecordsById.TryGetValue(
                stackId.Value,
                out WorldItemStackRecord stack)
            || stack == null
            || stack.quantity < quantity
            || stack.forbidden
            || stack.state is not (
                WorldItemStackState.Loose or WorldItemStackState.Stored))
        {
            failureReason = "delivery-reachability-stack-invalid";
            return WorldItemDeliveryReachabilityStatus.Invalid;
        }

        int available = reservationService.GetAvailableQuantity(stackId);
        if (available < quantity)
        {
            // A pre-pickup haul lease can temporarily own the exact slice. It is
            // not proof that the route is unreachable and must not be revoked by
            // a read-only selector.
            failureReason = "delivery-reachability-stack-leased";
            return WorldItemDeliveryReachabilityStatus.Deferred;
        }

        WorldItemHaulDestinationKind destinationKind =
            HaulRouteEligibilityRules.TryParseWarehouseId(destination, out _)
                ? WorldItemHaulDestinationKind.Warehouse
                : WorldItemHaulDestinationKind.FacilityBuffer;
        if (!WorldItemHaulDestinationAuthority.TryResolve(
                grid,
                worldRegistry,
                destinationClaims,
                destinationKind,
                destination,
                destinationPosition,
                out WorldItemHaulDestinationAuthority.Resolution resolved,
                out failureReason))
        {
            return WorldItemDeliveryReachabilityStatus.Invalid;
        }

        bool activeActorSeen = false;
        bool searchDeferred = false;
        IReadOnlyList<CharacterActor> characters = worldRegistry.Characters
            ?? Array.Empty<CharacterActor>();
        foreach (CharacterActor actor in characters
                     .Where(value => value != null)
                     .OrderBy(
                         value => value.BuildingCharacterId.Value,
                         StringComparer.Ordinal))
        {
            if (actor.CurrentLifecycleState != CharacterLifecycleState.Active)
                continue;
            activeActorSeen = true;
            CharacterCarryInventory inventory = actor.CarryInventory;
            if (inventory == null
                || GetAcceptableQuantity(
                    inventory,
                    stack,
                    quantity,
                    plannedWeight: 0f,
                    out _) < quantity)
            {
                continue;
            }
            if (!TryGetPlanningSearch(actor, grid, out GridPathSearchResult reachable))
            {
                searchDeferred = true;
                continue;
            }
            if (TryResolvePickupStandCell(
                    grid,
                    reachable,
                    stack.position,
                    out _)
                && reachable.GetMoveCostTo(resolved.DeliveryPosition)
                    != int.MaxValue)
            {
                failureReason = string.Empty;
                return WorldItemDeliveryReachabilityStatus.Reachable;
            }
        }

        if (!activeActorSeen || searchDeferred)
        {
            failureReason = !activeActorSeen
                ? "delivery-reachability-actor-deferred"
                : "delivery-reachability-search-deferred";
            return WorldItemDeliveryReachabilityStatus.Deferred;
        }
        failureReason = "delivery-reachability-no-actor-route";
        return WorldItemDeliveryReachabilityStatus.Unreachable;
    }

    public bool TryPreviewBestPlan(
        CharacterActor actor,
        out WorldItemHaulPlan plan,
        out string failureReason)
    {
        return TryBuildBestPlan(
            actor,
            reserve: false,
            activeEmergencySupportOnly: false,
            out plan,
            out failureReason);
    }

    public bool TryPreviewActiveEmergencySupportPlan(
        CharacterActor actor,
        out WorldItemHaulPlan plan,
        out string failureReason)
    {
        return TryBuildBestPlan(
            actor,
            reserve: false,
            activeEmergencySupportOnly: true,
            out plan,
            out failureReason);
    }

    public bool TryPreviewPriorityDestination(CharacterActor actor, out string destinationId)
    {
        destinationId = string.Empty;
        if (actor == null || !gridSystemProvider.TryGetGrid(out Grid grid))
            return false;
        CharacterCarryInventory inventory = CharacterCarryInventory.Ensure(actor);
        if (inventory == null)
            return false;
        string actorId = characterIdRegistry.GetOrAssignPersistentId(actor);
        if (!TryGetPlanningSearch(actor, grid, out GridPathSearchResult reachable))
            return false;

        // Wake selection needs the priority seed. Pickup legs, opportunistic
        // cargo and reservations belong to the actual haul plan.
        HaulPlanningRead transitRead = default;
        HaulCandidate seed = FindSeedCandidate(grid, reachable, actor, inventory, actorId,
            activeEmergencySupportOnly: false, ref transitRead, out _, out _, priorityOnly: true);
        if (seed == null)
            return false;
        destinationId = seed.DestinationId;
        return true;
    }

#if UNITY_EDITOR
    public object VerifyWarehouseDeliveryReadForEditorTest()
    {
        if (!gridSystemProvider.TryGetGrid(out Grid grid))
            throw new InvalidOperationException("Warehouse delivery-read grid missing.");
        var warehouses = worldRegistry.Warehouses.Where(IsUsableWarehouse).OfType<BuildableObject>()
            .Where(value => value != null && !value.isDestroy).Take(4).ToArray();
        if (warehouses.Length == 0) throw new InvalidOperationException("No actual warehouse delivery-read fixture.");
        HaulPlanningRead read = default;
        foreach (var warehouse in warehouses)
        {
            bool before = TryResolveDeliveryCell(grid, warehouse, out Vector2Int cold);
            bool after = TryResolveDeliveryCell(grid, warehouse, ref read, out Vector2Int shared);
            if (before != after || before && cold != shared)
                throw new InvalidOperationException("Shared warehouse delivery cell changed.");
        }
        int consumed = 0;
        double Measure(bool shared)
        {
            HaulPlanningRead pass = default;
            var watch = System.Diagnostics.Stopwatch.StartNew();
            for (int i = 0; i < 24; i++)
            foreach (var warehouse in warehouses)
            {
                Vector2Int cell;
                bool found = shared ? TryResolveDeliveryCell(grid, warehouse, ref pass, out cell)
                    : TryResolveDeliveryCell(grid, warehouse, out cell);
                if (found) consumed += cell.x + cell.y;
            }
            watch.Stop();
            return watch.Elapsed.TotalMilliseconds;
        }
        for (int i = 0; i < 2; i++) { Measure(false); Measure(true); }
        var beforeMs = new double[6]; var afterMs = new double[6];
        for (int i = 0; i < beforeMs.Length; i++)
        {
            if ((i & 1) == 0) { beforeMs[i] = Measure(false); afterMs[i] = Measure(true); }
            else { afterMs[i] = Measure(true); beforeMs[i] = Measure(false); }
        }
        return new { passed = true, warehouses = warehouses.Length, queriesPerSample = warehouses.Length * 24,
            beforeMs, afterMs, consumed,
            scope = "Actual warehouse delivery positions, one synchronous pass including dictionary creation. Full ranking/capacity/unreachable/cancel/retry use existing haul regressions; no mass admission result cached." };
    }

    public object VerifyDestinationReadForEditorTest()
    {
        if (!gridSystemProvider.TryGetGrid(out Grid grid))
            throw new InvalidOperationException("Destination-read grid missing.");
        var fixtures = worldRegistry.Buildings.Where(value => value != null && !value.isDestroy
                && value.Facility != null && value.BuildingData != null
                && value.BuildingData.id is 1057 or 1059)
            .GroupBy(value => value.centerPos).Select(group => group.First()).Take(4).ToArray();
        if (fixtures.Length != 4) throw new InvalidOperationException("Destination-read fixtures missing.");
        WorldItemHaulDestinationAuthority.ReadContext read = default;
        int checks = 0;
        foreach (var fixture in fixtures)
            Compare(fixture, fixture.centerPos, false, expected: true);
        int scansBeforeRepeats = read.SourceScans;
        for (int i = 0; i < 3; i++) Compare(fixtures[0], fixtures[0].centerPos, false, expected: true);
        int repeatSourceScans = read.SourceScans - scansBeforeRepeats;
        if (repeatSourceScans != 0) throw new InvalidOperationException("A repeated destination rescanned the building world.");
        Compare(fixtures[0], fixtures[0].centerPos, true, expected: false);
        Compare(fixtures[0], fixtures[0].centerPos + Vector2Int.right, false, expected: false);
        var removed = fixtures[0];
        worldRegistry.UnregisterBuilding(removed);
        try { Compare(removed, removed.centerPos, false, expected: false); }
        finally { worldRegistry.RegisterBuilding(removed); }
        Compare(removed, removed.centerPos, false, expected: true);
        return new { passed = true, checks, fixtures = fixtures.Length, repeatQueries = 3,
            repeatSourceScans, totalSourceScans = read.SourceScans, ownerRemovedAndRestored = true,
            scope = "Actual generated fixtures: cold/warm authority results, missing owner/position, real registry removal and re-registration; no asset or save changes." };

        void Compare(BuildableObject fixture, Vector2Int position, bool missingId, bool expected)
        {
            string destination = "plumbing:manual-water:" + fixture.RequirePersistentInstanceId().Value
                + (missingId ? ":missing" : string.Empty);
            bool cold = WorldItemHaulDestinationAuthority.TryResolve(grid, worldRegistry, destinationClaims,
                WorldItemHaulDestinationKind.FacilityBuffer, destination, position, out var before, out string beforeFailure);
            bool warm = WorldItemHaulDestinationAuthority.TryResolve(grid, worldRegistry, null, destinationClaims,
                WorldItemHaulDestinationKind.FacilityBuffer, destination, position, ref read, out var after, out string afterFailure);
            if (cold != expected || warm != cold || !string.Equals(beforeFailure, afterFailure, StringComparison.Ordinal)
                || warm && (before.Kind != after.Kind || before.DestinationId != after.DestinationId
                    || before.DeliveryPosition != after.DeliveryPosition || before.DropPosition != after.DropPosition
                    || !ReferenceEquals(before.Warehouse, after.Warehouse)))
                throw new InvalidOperationException("Destination-read authority result differs: " + destination
                    + "; cold=" + cold + "; warm=" + warm + "; " + beforeFailure + "; " + afterFailure);
            checks++;
        }
    }

    public bool TryExplainCandidateForEditorTest(
        CharacterActor actor,
        string stackId,
        out string failureReason)
    {
        failureReason = string.Empty;
        if (actor == null
            || string.IsNullOrWhiteSpace(stackId)
            || !gridSystemProvider.TryGetGrid(out Grid grid))
        {
            failureReason = "invalid planning context";
            return false;
        }
        if (!repository.RecordsById.TryGetValue(
                stackId,
                out WorldItemStackRecord stack)
            || stack == null)
        {
            failureReason = "stack missing";
            return false;
        }
        CharacterCarryInventory inventory = CharacterCarryInventory.Ensure(actor);
        if (inventory == null)
        {
            failureReason = "no carry inventory";
            return false;
        }
        if (stack.quantity <= 0)
            return FailEditorCandidate("quantity is not positive", out failureReason);
        if (stack.forbidden)
            return FailEditorCandidate("stack is forbidden", out failureReason);
        if (FacilityOutputExactRouteCustodyCodec.IsRouteBlocked(stack.components))
            return FailEditorCandidate("exact route custody is blocked", out failureReason);
        if (IsCapacityDrainBlocked(stack))
            return FailEditorCandidate("capacity drain is pending", out failureReason);
        if (repository.IsProductionInputDestinationDrainOpen(stack.destinationId))
            return FailEditorCandidate("production input drain is open", out failureReason);
        if (!HasConsistentRoutableCustody(stack))
            return FailEditorCandidate("routable custody is inconsistent", out failureReason);
        if (!HaulRouteEligibilityRules.IsExactRouteDeliveryCandidate(
                stack,
                exactRouteQuery,
                out FacilityOutputExactRouteFailure routeFailure,
                exactDestinationAdmission))
        {
            return FailEditorCandidate(
                routeFailure.IsFailure
                    ? $"exact route:{routeFailure.Code}:{routeFailure.Reason}"
                    : "exact route candidate rejected",
                out failureReason);
        }
        if (IsFacilityInputBuffer(stack))
            return FailEditorCandidate("stack is a facility input buffer", out failureReason);
        if (stack.state != WorldItemStackState.Loose
            && stack.state != WorldItemStackState.FacilityBuffer
            && !IsOutboundStoredStack(stack))
        {
            return FailEditorCandidate(
                $"state is not haulable:{stack.state}",
                out failureReason);
        }
        int available = reservationService.GetAvailableQuantity(
            new ItemStackId(stack.stackId));
        if (available <= 0)
        {
            failureReason = $"no available quantity:reserved={stack.reservedQuantity}:"
                + $"quantity={stack.quantity}";
            return false;
        }
        if (!TryGetPlanningSearch(actor, grid, out GridPathSearchResult reachable))
        {
            failureReason = "path search deferred";
            return false;
        }
        HaulPlanningRead transitRead = default;
        return TryBuildCandidate(
            grid,
            reachable,
            actor,
            inventory,
            stack,
            plannedWeight: 0f,
            out _,
            out failureReason,
            ref transitRead);
    }

    private static bool FailEditorCandidate(
        string reason,
        out string failureReason)
    {
        failureReason = reason;
        return false;
    }
#endif

    public bool TryReserveBestPlan(
        CharacterActor actor,
        out WorldItemHaulPlan plan,
        out string failureReason)
    {
        return TryBuildBestPlan(
            actor,
            reserve: true,
            activeEmergencySupportOnly: false,
            out plan,
            out failureReason);
    }

    public bool TryReserveActiveEmergencySupportPlan(
        CharacterActor actor,
        out WorldItemHaulPlan plan,
        out string failureReason)
    {
        return TryBuildBestPlan(
            actor,
            reserve: true,
            activeEmergencySupportOnly: true,
            out plan,
            out failureReason);
    }

    public bool TryReserveBestJob(
        CharacterActor actor,
        out WorldItemHaulJob job,
        out string failureReason)
    {
        job = default;
        if (!TryBuildBestPlan(
                actor,
                reserve: true,
                activeEmergencySupportOnly: false,
                out WorldItemHaulPlan plan,
                out failureReason))
        {
            return false;
        }

        WorldItemHaulPlanLeg leg = plan.PickupLegs[0];
        job = new WorldItemHaulJob(
            leg.Reservation.StackId,
            leg.ItemPosition,
            leg.PickupStandPosition,
            leg.Warehouse,
            leg.DeliveryPosition,
            leg.DestinationKind,
            leg.DestinationId,
            leg.DropPosition,
            useDropPosition: true,
            quantity: leg.Reservation.Quantity,
            leaseId: leg.Reservation.LeaseId,
            ownerOperationId: leg.Reservation.OwnerOperationId);
        return true;
    }

    private bool TryBuildBestPlan(
        CharacterActor actor,
        bool reserve,
        bool activeEmergencySupportOnly,
        out WorldItemHaulPlan plan,
        out string failureReason)
    {
        plan = null;
        failureReason = string.Empty;
        if (actor == null || !gridSystemProvider.TryGetGrid(out Grid grid))
        {
            failureReason = "no grid";
            return false;
        }

        CharacterCarryInventory inventory = CharacterCarryInventory.Ensure(actor);
        if (inventory == null)
        {
            failureReason = "no carry inventory";
            return false;
        }

        string actorId = characterIdRegistry.GetOrAssignPersistentId(actor);
        if (!TryGetPlanningSearch(actor, grid, out GridPathSearchResult reachable))
        {
            failureReason = "path search deferred";
            return false;
        }
        HaulPlanningRead transitRead = default;
        HaulCandidate seed = FindSeedCandidate(
            grid,
            reachable,
            actor,
            inventory,
            actorId,
            activeEmergencySupportOnly,
            ref transitRead,
            out string priorityFailureReason,
            out var carryCapacity);
        if (seed == null)
        {
            failureReason = string.IsNullOrWhiteSpace(priorityFailureReason)
                ? "no haulable stack"
                : priorityFailureReason;
            return false;
        }

        float plannedWeight;
        int expectedDetour;
        List<HaulCandidate> selected;
        if (seed.DestinationKind == WorldItemHaulDestinationKind.Warehouse)
        {
            // A gram-authoritative destination is admitted one exact lot per
            // haul operation. This keeps physical publication and the opaque
            // destination token one-to-one until the staged multi-lot
            // transaction coordinator replaces this conservative boundary.
            selected = new List<HaulCandidate> { seed };
            plannedWeight = seed.TotalWeight;
            expectedDetour = 0;
        }
        else
        {
            selected = SelectOpportunisticCandidates(
                grid,
                reachable,
                actor,
                inventory,
                actorId,
                seed,
                carryCapacity.Value,
                ref transitRead,
                out plannedWeight,
                out expectedDetour);
        }
        // A haul operation is one plan, never one actor-wide reusable owner.
        // Its durable identity is retained by the delivery intent across save.
        string ownerOperationId = reserve
            ? AllocateHaulOperationIdWithoutAdmissionHistory(
                actorId,
                selected)
            : string.Empty;
        Dictionary<string, ItemQuantityLease> leasesByStack =
            new(StringComparer.Ordinal);
        List<WarehouseHaulAdmissionSaveData> warehouseAdmissions = new();
        bool reserveExactWarehouseBeforeLease =
            HaulRouteEligibilityRules.RequiresExactWarehouseAdmissionsBeforeLease(
                selected.Select(candidate => candidate.Stack));
        if (reserve)
        {
            if (reserveExactWarehouseBeforeLease
                && !TryReserveWarehouseAdmissions(
                    ownerOperationId,
                    selected,
                    warehouseAdmissions,
                    out failureReason))
            {
                // No item lease, intent or physical mutation exists yet. A
                // stale capacity preflight is therefore a pure typed no-plan.
                return false;
            }
            ItemQuantityReservationRequest[] requests = selected
                .Select(candidate => new ItemQuantityReservationRequest(
                    new ItemStackId(candidate.Stack.stackId),
                    candidate.Quantity,
                    ItemReservationSignature.Create(
                        candidate.Stack.itemId,
                        candidate.Stack.components)))
                .ToArray();
            if (!reservationService.TryReserveBatch(
                    ownerOperationId,
                    actorId,
                    ItemReservationPurpose.Hauling,
                    $"haul:{seed.DestinationKind}:{seed.DestinationId}",
                    requests,
                    out IReadOnlyList<ItemQuantityLease> leases,
                    out _))
            {
                ReleaseWarehouseAdmissions(
                    warehouseAdmissions,
                    WarehouseMassAdmissionReleaseReason.TransactionRollback);
                failureReason = "reservation changed";
                return false;
            }
            foreach (ItemQuantityLease lease in leases)
            {
                if (lease?.slices == null || lease.slices.Count != 1)
                    continue;
                leasesByStack[lease.slices[0].stackId] = lease;
            }

            if (!reserveExactWarehouseBeforeLease
                && !TryReserveWarehouseAdmissions(
                    ownerOperationId,
                    selected,
                    warehouseAdmissions,
                    out failureReason))
            {
                reservationService.ReleaseByOwner(
                    ownerOperationId,
                    ItemReservationReleaseReason.Cancelled);
                return false;
            }
        }

        List<WorldItemHaulPlanLeg> pickupLegs =
            new List<WorldItemHaulPlanLeg>(selected.Count);
        List<WorldItemReservedStackQuantity> reservations =
            new List<WorldItemReservedStackQuantity>(selected.Count);
        foreach (HaulCandidate candidate in selected)
        {
            leasesByStack.TryGetValue(candidate.Stack.stackId, out ItemQuantityLease lease);
            WorldItemReservedStackQuantity itemReservation =
                new WorldItemReservedStackQuantity(
                    candidate.Stack.stackId,
                    candidate.Stack.itemId,
                    candidate.Quantity,
                    candidate.Stack.position,
                    candidate.DestinationKind,
                    candidate.DestinationId,
                    lease?.leaseId,
                    reserve ? ownerOperationId : string.Empty);
            reservations.Add(itemReservation);
            pickupLegs.Add(new WorldItemHaulPlanLeg(
                itemReservation,
                candidate.PickupStandPosition,
                candidate.Warehouse,
                candidate.DeliveryPosition,
                candidate.DropPosition));
        }

        if (reserve && !repository.HaulDeliveryIntents.TryRegisterPlan(
                ownerOperationId,
                actorId,
                seed.DestinationKind,
                seed.DestinationId,
                seed.DeliveryPosition,
                seed.DropPosition,
                warehouseAdmissions,
                out string intentFailure))
        {
            ReleaseWarehouseAdmissions(
                warehouseAdmissions,
                WarehouseMassAdmissionReleaseReason.TransactionRollback);
            reservationService.ReleaseByOwner(
                ownerOperationId,
                ItemReservationReleaseReason.Cancelled);
            failureReason = intentFailure;
            return false;
        }

        plan = new WorldItemHaulPlan(
            pickupLegs,
            new[]
            {
                new WorldItemHaulPlanLeg(
                    reservations[0],
                    seed.PickupStandPosition,
                    seed.Warehouse,
                    seed.DeliveryPosition,
                    seed.DropPosition)
            },
            reservations,
            plannedWeight,
            expectedDetour,
            seed.DestinationKind,
            seed.DestinationId,
            isPriority: seed.IsPriority);
        if (reserve)
        {
            if (seed.PriorityRank == 3)
                lastMarkedCommittedDispatchDestination = seed.DestinationId;
            else if (seed.PriorityRank == 2)
                lastCommittedDispatchDestination = seed.DestinationId;
        }
        return true;
    }

    private string AllocateHaulOperationIdWithoutAdmissionHistory(
        string actorId,
        IReadOnlyList<HaulCandidate> selected)
    {
        while (true)
        {
            string operationId =
                repository.AllocateHaulDeliveryOperationId(actorId);
            if (warehouseMassAdmission == null)
            {
                return operationId;
            }

            int admissionIndex = 0;
            bool conflicts = false;
            foreach (HaulCandidate candidate in
                     (selected ?? Array.Empty<HaulCandidate>())
                     .Where(candidate => candidate?.Warehouse?.Inventory != null
                         && candidate.DestinationKind
                            == WorldItemHaulDestinationKind.Warehouse
                         && candidate.Warehouse.Inventory.HasMassCapacityAuthority)
                     .OrderBy(candidate => candidate.Stack.stackId,
                         StringComparer.Ordinal))
            {
                string admissionOperationId =
                    $"{operationId}:warehouse-admission:{admissionIndex:D2}";
                if (warehouseMassAdmission.HasOwnerOperationHistory(
                        admissionOperationId))
                {
                    conflicts = true;
                    break;
                }
                admissionIndex++;
            }

            if (!conflicts)
            {
                return operationId;
            }
        }
    }

    private bool TryReserveWarehouseAdmissions(
        string haulOperationId,
        IReadOnlyList<HaulCandidate> selected,
        ICollection<WarehouseHaulAdmissionSaveData> admissions,
        out string failureReason)
    {
        failureReason = string.Empty;
        HaulCandidate[] warehouseLegs = (selected ?? Array.Empty<HaulCandidate>())
            .Where(candidate => candidate?.Warehouse?.Inventory != null
                && candidate.DestinationKind == WorldItemHaulDestinationKind.Warehouse
                && candidate.Warehouse.Inventory.HasMassCapacityAuthority)
            .OrderBy(candidate => candidate.Stack.stackId, StringComparer.Ordinal)
            .ToArray();
        if (warehouseLegs.Length == 0)
        {
            return true;
        }
        if (warehouseMassAdmission == null)
        {
            failureReason = "warehouse mass admission service unavailable";
            return false;
        }

        for (int index = 0; index < warehouseLegs.Length; index++)
        {
            HaulCandidate candidate = warehouseLegs[index];
            bool exactCustody = FacilityOutputExactRouteCustodyCodec.TryRead(
                candidate.Stack.components,
                out FacilityOutputExactRouteCustodyMetadata custody)
                && custody.Phase ==
                    FacilityOutputExactRouteCustodyPhase.Routable;
            if (exactCustody
                && (candidate.Quantity != candidate.Stack.quantity
                    || !string.Equals(
                        WarehouseStorageIdentity.RequireDestinationId(
                            candidate.Warehouse),
                        custody.CurrentTargetDestinationId,
                        StringComparison.Ordinal)))
            {
                ReleaseWarehouseAdmissions(
                    admissions,
                    WarehouseMassAdmissionReleaseReason.TransactionRollback);
                failureReason =
                    "exact warehouse admission target or quantity changed";
                return false;
            }
            string admissionOperationId =
                $"{haulOperationId}:warehouse-admission:{index:D2}";
            string lotFingerprint = ItemReservationSignature.Create(
                candidate.Stack.itemId,
                candidate.Stack.components);
            PhysicalItemMassSubject massSubject;
            try
            {
                massSubject = PhysicalItemMassSubjectAdapter.Create(
                    massQuery,
                    (ItemDefinitionId)candidate.Stack.itemId,
                    candidate.Stack.itemInstanceId,
                    candidate.Stack.components);
            }
            catch (Exception exception)
            {
                ReleaseWarehouseAdmissions(
                    admissions,
                    WarehouseMassAdmissionReleaseReason.TransactionRollback);
                failureReason =
                    $"warehouse mass subject invalid:{candidate.Stack.stackId}:{exception.Message}";
                return false;
            }
            WarehouseMassAdmissionRequest request = new(
                candidate.Warehouse.PersistentInstanceId,
                admissionOperationId,
                (ItemDefinitionId)candidate.Stack.itemId,
                candidate.Stack.itemInstanceId,
                lotFingerprint,
                candidate.Quantity,
                warehouseMassAdmission.GetWarehouseCapacityRevision(
                    candidate.Warehouse.PersistentInstanceId),
                warehouseMassAdmission.CatalogRevision,
                expectedSourceRevision: repository.ItemStackVersion,
                massSubject: massSubject);
            bool reserved = warehouseMassAdmission.TryReserve(
                request,
                out WarehouseMassAdmissionToken token,
                out DomainFailure failure);
            bool exactTokenMismatch = exactCustody
                && !ExactWarehouseAdmissionMatches(
                    candidate.Stack,
                    candidate.Quantity,
                    token);
            if (!reserved
                || token.AcceptedQuantity != candidate.Quantity
                || exactTokenMismatch)
            {
                // A service may return a partial reservation token with a
                // negative exact-lot result. It is not yet part of admissions,
                // so release it explicitly before rolling back older tokens.
                if (!string.IsNullOrEmpty(token.TokenId))
                {
                    warehouseMassAdmission.TryRelease(
                        token.TokenId,
                        WarehouseMassAdmissionReleaseReason.TransactionRollback,
                        out _);
                }
                ReleaseWarehouseAdmissions(
                    admissions,
                    WarehouseMassAdmissionReleaseReason.TransactionRollback);
                failureReason = !failure.IsFailure
                    ? "warehouse mass admission was partial"
                    : $"warehouse mass admission failed:{failure.Code}:"
                        + string.Join(",", failure.Parameters.ToArray());
                return false;
            }

            admissions.Add(CreateWarehouseAdmissionProjection(
                candidate.Stack,
                admissionOperationId,
                token));
        }
        return true;
    }

    internal static WarehouseHaulAdmissionSaveData
        CreateWarehouseAdmissionProjection(
            WorldItemStackRecord source,
            string admissionOperationId,
            WarehouseMassAdmissionToken token)
    {
        if (source == null)
            throw new ArgumentNullException(nameof(source));
        return new WarehouseHaulAdmissionSaveData
        {
            tokenId = token.TokenId,
            ownerAdmissionOperationId = admissionOperationId ?? string.Empty,
            warehouseId = token.WarehouseId.Value,
            sourceWarehouseId = HaulRouteEligibilityRules.TryParseWarehouseId(
                source.sourceStorageDestinationId,
                out string sourceWarehouseId)
                    ? sourceWarehouseId
                    : string.Empty,
            sourceStackId = source.stackId,
            itemId = token.ItemId.Value,
            itemInstanceId = token.ItemInstanceId,
            lotFingerprint = token.LotFingerprint,
            quantity = token.AcceptedQuantity,
            reservedMassGrams = token.ReservedMassGrams,
            catalogRevision = token.CatalogRevision,
            sourceRevision = token.SourceRevision
        };
    }

    internal static bool ExactWarehouseAdmissionMatches(
        WorldItemStackRecord stack,
        int exactQuantity,
        WarehouseMassAdmissionToken token)
    {
        if (stack == null
            || exactQuantity <= 0
            || exactQuantity != stack.quantity
            || !FacilityOutputExactRouteCustodyCodec.TryRead(
                stack.components,
                out FacilityOutputExactRouteCustodyMetadata custody)
            || custody.Phase !=
                FacilityOutputExactRouteCustodyPhase.Routable
            || custody.Quantity != stack.quantity)
        {
            return false;
        }

        string tokenDestinationId = token.WarehouseId.IsValid
            ? WarehouseStorageIdentity.DestinationPrefix + token.WarehouseId.Value
            : string.Empty;
        return string.Equals(
                tokenDestinationId,
                custody.CurrentTargetDestinationId,
                StringComparison.Ordinal)
            && string.Equals(
                token.ItemId.Value,
                stack.itemId,
                StringComparison.Ordinal)
            && string.Equals(
                token.ItemInstanceId,
                stack.itemInstanceId ?? string.Empty,
                StringComparison.Ordinal)
            && string.Equals(
                token.LotFingerprint,
                ItemReservationSignature.Create(
                    stack.itemId,
                    stack.components),
                StringComparison.Ordinal)
            && token.AcceptedQuantity == exactQuantity
            && token.ReservedMassGrams == custody.MassGrams;
    }

    private void ReleaseWarehouseAdmissions(
        IEnumerable<WarehouseHaulAdmissionSaveData> admissions,
        WarehouseMassAdmissionReleaseReason reason)
    {
        if (warehouseMassAdmission == null)
        {
            return;
        }
        foreach (WarehouseHaulAdmissionSaveData admission in admissions
                     ?? Array.Empty<WarehouseHaulAdmissionSaveData>())
        {
            if (admission != null && !string.IsNullOrWhiteSpace(admission.tokenId))
            {
                warehouseMassAdmission.TryRelease(admission.tokenId, reason, out _);
            }
        }
    }

    private bool HasAvailablePlanCore(
        CharacterActor actor,
        Grid grid,
        GridPathSearchResult reachable,
        CharacterCarryInventory inventory,
        (float Maximum, float Current) carryCapacity)
    {
        HaulPlanningRead transitRead = default;
        string actorId = characterIdRegistry.GetOrAssignPersistentId(actor);
        IReadOnlyList<WorldItemStackRecord> stacks = GetHaulableStacks();
        for (int index = 0; index < stacks.Count; index++)
        {
            WorldItemStackRecord stack = stacks[index];
            int available = reservationService.GetAvailableQuantity(new ItemStackId(stack.stackId));
            int acceptable = GetAcceptableQuantity(
                    inventory,
                    stack,
                    available,
                    plannedWeight: 0f,
                    out _, capturedCapacity: carryCapacity);
            if (!CanUseStack(stack, actorId, available)
                || acceptable <= 0
                || !TryResolvePickupStandCell(
                    grid,
                    reachable,
                    stack.position,
                    out _))
            {
                continue;
            }

            if (stack.hasDestinationPosition
                && !string.IsNullOrWhiteSpace(stack.destinationId))
            {
                WorldItemHaulDestinationKind explicitKind =
                    HaulRouteEligibilityRules.TryParseWarehouseId(stack.destinationId, out _)
                        ? WorldItemHaulDestinationKind.Warehouse
                        : WorldItemHaulDestinationKind.FacilityBuffer;
                if (WorldItemHaulDestinationAuthority.TryResolve(
                        grid,
                        worldRegistry,
                        destinationClaims,
                        explicitKind,
                        stack.destinationId,
                        stack.destinationPosition,
                        out WorldItemHaulDestinationAuthority.Resolution
                            destination,
                        out _))
                {
                    if (reachable.GetMoveCostTo(destination.DeliveryPosition)
                        != int.MaxValue)
                    {
                        return true;
                    }
                }

                continue;
            }

            if (ApplySurvivalTransitReserve(
                    stack,
                    WorldItemHaulDestinationKind.Warehouse,
                    acceptable,
                    ref transitRead) > 0
                && HasAvailableWarehouseDestination(grid, reachable, stack, ref transitRead))
            {
                return true;
            }
        }

        return false;
    }

    private bool HasAvailableWarehouseDestination(
        Grid grid,
        GridPathSearchResult reachable,
        WorldItemStackRecord stack,
        ref HaulPlanningRead transitRead)
    {
        // Candidate availability and reservation must share exactly the same
        // category, gram-admission, building-lifecycle, delivery-cell and
        // reachability authority. A looser preflight makes AI repeatedly start
        // work that the real plan builder can never commit.
        return TryFindWarehouse(
            grid,
            reachable,
            stack,
            ref transitRead,
            out _,
            out _,
            existenceOnly: true);
    }

    private HaulCandidate FindSeedCandidate(
        Grid grid,
        GridPathSearchResult reachable,
        CharacterActor actor,
        CharacterCarryInventory inventory,
        string actorId,
        bool activeEmergencySupportOnly,
        ref HaulPlanningRead transitRead,
        out string priorityFailureReason,
        out (float Maximum, float Current)? carryCapacity,
        bool priorityOnly = false)
    {
        priorityFailureReason = string.Empty;
        carryCapacity = null;
        HaulCandidate best = null;
        IReadOnlyList<WorldItemStackRecord> stacks = GetHaulableStacks();
        IEnumerable<WorldItemStackRecord> seedScan = stacks;
        if (stacks.Any(stack => GetPriorityRank(stack) >= 2))
        {
            // Check committed destinations in the order in which they can win.
            // The existing dominance checks then avoid expensive resolution of
            // lower ranks and later destinations. Stable ordering retains the
            // original score tie order within a destination and priority.
            seedScan = stacks.OrderBy(stack => stack,
                Comparer<WorldItemStackRecord>.Create(CompareSeedDispatchOrder));
        }
        foreach (WorldItemStackRecord stack in seedScan)
        {
            int priorityRank = GetPriorityRank(stack);
            // A valid higher-priority seed wins regardless of the later score.
            // Eligible committed destinations take turns within their rank.
            if ((priorityOnly && priorityRank == 0)
                || (best != null && priorityRank < best.PriorityRank))
            {
                continue;
            }

            // An already valid seed dominates later committed destinations.
            // Only equal destinations still need quantity/value/path scoring.
            if (best != null && priorityRank >= 2 && priorityRank == best.PriorityRank)
            {
                string destination = stack.destinationId.Trim();
                if (!string.Equals(destination, best.DestinationId, StringComparison.Ordinal)
                    && !IsPreferredCommittedDestination(destination, best.DestinationId, priorityRank))
                    continue;
            }
            if (!CanUseStack(stack, actorId))
            {
                continue;
            }

            if (!carryCapacity.HasValue)
            {
                // Candidate selection is read-only; equipment and carried items
                // cannot change until this synchronous plan calculation returns.
                using (QuantityCarryMarker.Auto())
                {
                    carryCapacity = (
                        inventory.GetMaxAllowedWeight(haulingSettingsProvider),
                        inventory.GetCurrentWeight(catalogProvider));
                }
            }
            bool isPriority = repository.PrioritizedHaulStackIds.Contains(stack.stackId);
            if (!TryBuildCandidate(
                    grid,
                    reachable,
                    actor,
                    inventory,
                    stack,
                    plannedWeight: 0f,
                    out HaulCandidate candidate,
                    out string candidateFailureReason,
                    ref transitRead,
                    carryCapacity,
                    haulabilityAlreadyChecked: true))
            {
                if (isPriority && string.IsNullOrWhiteSpace(priorityFailureReason))
                {
                    priorityFailureReason =
                        $"priority stack {stack.stackId}: {candidateFailureReason}";
                }
                else if (string.IsNullOrWhiteSpace(priorityFailureReason)
                    && FacilityOutputExactRouteCustodyCodec.HasAnyCustody(
                        stack.components))
                {
                    priorityFailureReason =
                        $"exact route stack {stack.stackId}: {candidateFailureReason}";
                }

                continue;
            }

            if (activeEmergencySupportOnly
                && !IsActiveEmergencySupportCandidate(candidate))
            {
                continue;
            }

            if (IsPreferredSeed(candidate, best))
            {
                best = candidate;
            }
        }

        return best;
    }

    private int CompareSeedDispatchOrder(WorldItemStackRecord left, WorldItemStackRecord right)
    {
        int leftRank = GetPriorityRank(left);
        int rightRank = GetPriorityRank(right);
        if (leftRank != rightRank) return rightRank.CompareTo(leftRank);
        if (leftRank < 2) return 0;
        string leftDestination = left.destinationId.Trim();
        string rightDestination = right.destinationId.Trim();
        if (string.Equals(leftDestination, rightDestination, StringComparison.Ordinal)) return 0;
        return IsPreferredCommittedDestination(leftDestination, rightDestination, leftRank) ? -1 : 1;
    }

    private bool IsPreferredSeed(HaulCandidate candidate, HaulCandidate best)
    {
        if (best == null || candidate.PriorityRank != best.PriorityRank)
            return best == null || candidate.PriorityRank > best.PriorityRank;

        if (candidate.PriorityRank >= 2
            && !string.Equals(candidate.DestinationId, best.DestinationId, StringComparison.Ordinal))
        {
            return IsPreferredCommittedDestination(
                candidate.DestinationId, best.DestinationId, candidate.PriorityRank);
        }

        // Keep quantity/value/distance selection within a destination, and
        // preserve the existing policy for uncommitted warehouse hauling.
        return candidate.Score > best.Score;
    }

    private bool IsPreferredCommittedDestination(string candidate, string best, int priorityRank)
    {
        string cursor = priorityRank == 3
            ? lastMarkedCommittedDispatchDestination : lastCommittedDispatchDestination;
        // Walk eligible destinations cyclically, including wrap after the last ID.
        bool candidateAfter = string.CompareOrdinal(candidate, cursor) > 0;
        bool bestAfter = string.CompareOrdinal(best, cursor) > 0;
        if (candidateAfter != bestAfter) return candidateAfter;
        return string.CompareOrdinal(candidate, best) < 0;
    }

    private bool IsActiveEmergencySupportCandidate(HaulCandidate candidate)
    {
        return candidate != null
            && candidate.DestinationKind
                == WorldItemHaulDestinationKind.FacilityBuffer
            && destinationClaims.TryGetClaim(
                candidate.DestinationId,
                candidate.DropPosition,
                out FacilityBufferDestinationClaim claim)
            && EnvironmentalFireWaterDestinationIdentity
                .IsExactEmergencySupportClaim(claim);
    }

    private List<HaulCandidate> SelectOpportunisticCandidates(
        Grid grid,
        GridPathSearchResult reachable,
        CharacterActor actor,
        CharacterCarryInventory inventory,
        string actorId,
        HaulCandidate seed,
        (float Maximum, float Current) carryCapacity,
        ref HaulPlanningRead transitRead,
        out float plannedWeight,
        out int expectedDetour)
    {
        List<HaulCandidate> selected = new List<HaulCandidate> { seed };
        HashSet<string> selectedIds =
            new HashSet<string>(StringComparer.Ordinal) { seed.Stack.stackId };
        plannedWeight = seed.TotalWeight;
        expectedDetour = 0;
        int directDistance = Manhattan(actor.GetNowXY(), seed.PickupStandPosition)
            + Manhattan(seed.PickupStandPosition, seed.DeliveryPosition);
        int detourLimit = Mathf.Min(
            4,
            Mathf.Max(1, Mathf.RoundToInt(directDistance * 0.15f)));

        List<HaulCandidate> opportunistic = new List<HaulCandidate>();
        foreach (WorldItemStackRecord stack in GetHaulableStacks())
        {
            // Explicit routes to another facility cannot join this delivery.
            // Leave unresolved routes and the final authority checks below intact.
            if (selectedIds.Contains(stack.stackId)
                || (seed.DestinationKind == WorldItemHaulDestinationKind.FacilityBuffer
                    && stack.hasDestinationPosition
                    && !string.IsNullOrWhiteSpace(stack.destinationId)
                    && !string.Equals(seed.DestinationId, stack.destinationId,
                        StringComparison.Ordinal))
                || !CanUseStack(stack, actorId)
                || !TryBuildCandidate(
                    grid,
                    reachable,
                    actor,
                    inventory,
                    stack,
                    plannedWeight: 0f,
                    out HaulCandidate candidate,
                    out _,
                    ref transitRead,
                    carryCapacity,
                    haulabilityAlreadyChecked: true)
                || !HasSameDestination(seed, candidate))
            {
                continue;
            }

            int detour = GetDetour(seed, candidate);
            if (detour <= detourLimit)
            {
                candidate.DetourCost = Mathf.Max(0, detour);
                opportunistic.Add(candidate);
            }
        }

        foreach (HaulCandidate candidate in opportunistic
            .OrderBy(candidate => candidate.DetourCost)
            .ThenBy(candidate => Manhattan(
                seed.PickupStandPosition,
                candidate.PickupStandPosition))
            .ThenByDescending(candidate => candidate.Score))
        {
            if (selected.Count >= MaximumPickupLegs)
            {
                break;
            }

            if (!TryBuildCandidate(
                    grid,
                    reachable,
                    actor,
                    inventory,
                    candidate.Stack,
                    plannedWeight,
                    out HaulCandidate refreshed,
                    out _,
                    ref transitRead,
                    carryCapacity)
                || refreshed.Quantity <= 0)
            {
                continue;
            }

            refreshed.DetourCost = candidate.DetourCost;
            selected.Add(refreshed);
            selectedIds.Add(refreshed.Stack.stackId);
            plannedWeight += refreshed.TotalWeight;
            expectedDetour += refreshed.DetourCost;

            float maxAllowed = Mathf.Max(
                0.01f,
                carryCapacity.Maximum);
            float actualWeight = carryCapacity.Current;
            if ((actualWeight + plannedWeight) / maxAllowed >= 0.98f)
            {
                break;
            }
        }

        return selected;
    }

    private bool TryBuildCandidate(
        Grid grid,
        GridPathSearchResult reachable,
        CharacterActor actor,
        CharacterCarryInventory inventory,
        WorldItemStackRecord stack,
        float plannedWeight,
        out HaulCandidate candidate,
        out string failureReason,
        ref HaulPlanningRead transitRead,
        (float Maximum, float Current)? carryCapacity = null,
        bool haulabilityAlreadyChecked = false)
    {
        candidate = null;
        failureReason = string.Empty;
        if (grid == null
            || actor == null
            || inventory == null)
        {
            failureReason = "invalid planning context";
            return false;
        }

        // The seed and opportunistic scans have just called CanUseStack on this
        // stack. Reuse that check within the synchronous, read-only calculation;
        // standalone candidates and the later quantity refresh still validate.
        FacilityOutputExactRouteFailure routeFailure = FacilityOutputExactRouteFailure.None;
        if (!haulabilityAlreadyChecked && !CanHaul(stack, out routeFailure))
        {
            failureReason = routeFailure.IsFailure
                ? $"exact route is not haulable:{routeFailure.Code}:"
                    + routeFailure.Reason
                : "stack is not haulable";
            return false;
        }

        bool exactWarehouseCustody =
            FacilityOutputExactRouteCustodyCodec.TryRead(
                stack.components,
                out FacilityOutputExactRouteCustodyMetadata exactCustody)
            && exactCustody.Phase ==
                FacilityOutputExactRouteCustodyPhase.Routable
            && HaulRouteEligibilityRules.TryParseWarehouseId(
                exactCustody.CurrentTargetDestinationId,
                out _);

        int acceptable = GetAcceptableQuantity(
            inventory,
            stack,
            reservationService.GetAvailableQuantity(
                new ItemStackId(stack.stackId)),
            plannedWeight,
            out float unitWeight,
            capturedCapacity: carryCapacity);
        if (acceptable <= 0)
        {
            failureReason = "carry capacity exhausted";
            return false;
        }
        if (exactWarehouseCustody && acceptable != stack.quantity)
        {
            failureReason =
                "exact warehouse route requires the current physical stack quantity";
            return false;
        }

        if (!TryResolvePickupStandCell(
                grid,
                reachable,
                stack.position,
                out Vector2Int pickupStand))
        {
            failureReason = $"no pickup stand near {stack.position}";
            return false;
        }

        IWarehouseFacility warehouse = null;
        Vector2Int deliveryCell;
        Vector2Int dropCell;
        WorldItemHaulDestinationKind destinationKind;
        string destinationId = stack.destinationId ?? string.Empty;
        if (stack.hasDestinationPosition && !string.IsNullOrWhiteSpace(destinationId))
        {
            WorldItemHaulDestinationKind explicitKind =
                HaulRouteEligibilityRules.TryParseWarehouseId(destinationId, out _)
                    ? WorldItemHaulDestinationKind.Warehouse
                    : WorldItemHaulDestinationKind.FacilityBuffer;
            if (!WorldItemHaulDestinationAuthority.TryResolve(
                    grid,
                    worldRegistry,
                    null,
                    destinationClaims,
                    explicitKind,
                    destinationId,
                    stack.destinationPosition,
                    ref transitRead.Destinations,
                    out WorldItemHaulDestinationAuthority.Resolution destination,
                    out failureReason))
            {
                return false;
            }

            warehouse = destination.Warehouse;
            deliveryCell = destination.DeliveryPosition;
            dropCell = destination.DropPosition;
            destinationKind = destination.Kind;
            destinationId = destination.DestinationId;
            if (reachable.GetMoveCostTo(deliveryCell) == int.MaxValue)
            {
                failureReason = "explicit destination is unreachable";
                return false;
            }
        }
        else if (TryFindWarehouse(
                     grid,
                     reachable,
                     stack,
                     ref transitRead,
                     out warehouse,
                     out deliveryCell))
        {
            dropCell = deliveryCell;
            destinationKind = WorldItemHaulDestinationKind.Warehouse;
            destinationId = WarehouseStorageIdentity.RequireDestinationId(warehouse);
            if (!WorldItemHaulDestinationAuthority.TryResolve(
                    grid,
                    worldRegistry,
                    null,
                    destinationClaims,
                    destinationKind,
                    destinationId,
                    dropCell,
                    ref transitRead.Destinations,
                    out WorldItemHaulDestinationAuthority.Resolution destination,
                    out failureReason))
            {
                return false;
            }
            warehouse = destination.Warehouse;
            deliveryCell = destination.DeliveryPosition;
            dropCell = destination.DropPosition;
        }
        else
        {
            failureReason = "no reachable destination";
            return false;
        }

        acceptable = ApplySurvivalTransitReserve(
            stack,
            destinationKind,
            acceptable,
            ref transitRead);
        if (destinationKind == WorldItemHaulDestinationKind.Warehouse
            && warehouse?.Inventory != null)
        {
            acceptable = warehouse.Inventory.GetAcceptableQuantity(
                stack.itemId,
                acceptable);
        }
        if (exactWarehouseCustody && acceptable != stack.quantity)
        {
            failureReason =
                "exact warehouse route capacity changed before admission";
            return false;
        }
        if (acceptable <= 0)
        {
            failureReason = "survival transit reserve protected";
            return false;
        }

        DungeonItemDefinition definition = catalogProvider.GetDefinition(stack.itemId);
        int distance = Manhattan(actor.GetNowXY(), pickupStand)
            + Manhattan(pickupStand, deliveryCell);
        // A stack with a concrete live destination is already committed to a
        // service/output/input route.  It must outrank a generic player-priority
        // tidy-up stack; otherwise two persistent priority flags can let the
        // higher-value loose stack starve the committed delivery forever.
        int priorityRank = GetPriorityRank(stack);
        float priorityBonus = priorityRank > 0 ? 12f : 0f;
        candidate = new HaulCandidate
        {
            Stack = stack,
            Quantity = acceptable,
            PickupStandPosition = pickupStand,
            Warehouse = warehouse,
            DeliveryPosition = deliveryCell,
            DropPosition = dropCell,
            DestinationKind = destinationKind,
            DestinationId = destinationId,
            PriorityRank = priorityRank,
            IsPriority = priorityRank > 0,
            Score = priorityBonus
                + definition.UnitPrice * acceptable * 0.02f
                + Mathf.Min(acceptable, definition.MaxStack) * 0.01f
                - distance * 0.01f,
            TotalWeight = unitWeight * acceptable
        };
        return true;
    }

    private int GetPriorityRank(WorldItemStackRecord stack)
    {
        bool committed = stack.hasDestinationPosition && !string.IsNullOrWhiteSpace(stack.destinationId);
        bool marked = repository.PrioritizedHaulStackIds.Contains(stack.stackId);
        return committed ? (marked ? 3 : 2) : (marked ? 1 : 0);
    }

    private int GetAcceptableQuantity(
        CharacterCarryInventory inventory,
        WorldItemStackRecord stack,
        int requestedQuantity,
        float plannedWeight,
        out float unitWeight,
        (float Maximum, float Current)? capturedCapacity = null)
    {
        using var sample = QuantityMarker.Auto();
        unitWeight = 0f;
        if (inventory == null || requestedQuantity <= 0)
        {
            return 0;
        }

        if (stack == null
            || string.IsNullOrWhiteSpace(stack.itemId))
        {
            throw new InvalidOperationException(
                "Haul mass planning requires an exact physical stack.");
        }
        unitWeight = PhysicalItemMassSubjectAdapter.GetUnitMass(
                massQuery,
                (ItemDefinitionId)stack.itemId,
                stack.itemInstanceId,
                stack.components)
            .Value / 1000f;
        if (!(unitWeight > 0f) || float.IsInfinity(unitWeight))
        {
            throw new InvalidOperationException(
                $"Haul stack '{stack.stackId}' has invalid unit mass.");
        }
        float maxAllowed, current;
        if (capturedCapacity.HasValue)
        {
            maxAllowed = capturedCapacity.Value.Maximum;
            current = capturedCapacity.Value.Current;
        }
        else
        {
            using (QuantityCarryMarker.Auto())
            {
                maxAllowed = inventory.GetMaxAllowedWeight(haulingSettingsProvider);
                current = inventory.GetCurrentWeight(catalogProvider);
            }
        }
        float remainingWeight = Mathf.Max(
            0f,
            maxAllowed - current - Mathf.Max(0f, plannedWeight));
        int byWeight = Mathf.FloorToInt(
            remainingWeight / unitWeight);
        return Mathf.Clamp(byWeight, 0, Mathf.Max(0, requestedQuantity));
    }

    /// <summary>
    /// Ordinary warehouse hauling must not make the settlement's last immediately
    /// consumable food or water disappear into transit. Quantity leases let us leave
    /// one emergency serving per active character across free loose sources while
    /// the warehouse has not yet received an equivalent reserve. Once the first delivery lands,
    /// the remaining source quantity becomes haulable normally.
    /// </summary>
    private int ApplySurvivalTransitReserve(
        WorldItemStackRecord stack,
        WorldItemHaulDestinationKind destinationKind,
        int proposedQuantity,
        ref HaulPlanningRead transitRead)
    {
        using var sample = ReserveMarker.Auto();
        if (stack == null
            || proposedQuantity <= 0
            || stack.state != WorldItemStackState.Loose
            || destinationKind != WorldItemHaulDestinationKind.Warehouse
            // A prepared facility output is an indivisible, exact-custody
            // batch. Holding one serving at the source would split the batch
            // after its output and destination admission were committed.
            // Ordinary loose survival stock still uses the reserve below.
            || HaulRouteEligibilityRules.IsExactWarehouseCustody(stack)
            || !TryGetWarehouseStockCategory(stack.itemId, out StockCategory category)
            || !RequiresImmediateSurvivalReserve(stack.itemId, category))
        {
            return Mathf.Max(0, proposedQuantity);
        }

        if (!transitRead.ActiveConsumers.HasValue)
        {
            int activeConsumers = 0;
            IReadOnlyList<CharacterActor> characters = worldRegistry.Characters;
            for (int index = 0; index < characters.Count; index++)
            {
                CharacterActor character = characters[index];
                if (character != null
                    && character.CurrentLifecycleState == CharacterLifecycleState.Active)
                    activeConsumers++;
            }
            // Preserve the bootstrap actor's own next serving.
            transitRead.ActiveConsumers = Mathf.Max(1, activeConsumers);
        }
        int availableStored;
        if (category == StockCategory.Food)
        {
            transitRead.StoredFood ??= CountAvailableStoredStock(category);
            availableStored = transitRead.StoredFood.Value;
        }
        else
        {
            transitRead.StoredWater ??= CountAvailableStoredStock(category);
            availableStored = transitRead.StoredWater.Value;
        }
        int sourceReserve = Mathf.Max(0, transitRead.ActiveConsumers.Value - availableStored);
        int sourceAvailable = reservationService.GetAvailableQuantity(
            new ItemStackId(stack.stackId));
        int movable;
        if (string.IsNullOrWhiteSpace(stack.destinationId))
        {
            // Free survival stock shares one settlement reserve. Applying the
            // full consumer count to every small source deadlocked the first
            // warehouse delivery even when the combined stock had excess.
            int loose;
            if (category == StockCategory.Food)
            {
                transitRead.LooseFood ??= CountAvailableLooseSurvivalStock(category);
                loose = transitRead.LooseFood.Value;
            }
            else
            {
                transitRead.LooseWater ??= CountAvailableLooseSurvivalStock(category);
                loose = transitRead.LooseWater.Value;
            }
            movable = Mathf.Max(0, loose - sourceReserve);
        }
        else
        {
            // Existing explicit destination custody keeps its admission rule.
            movable = Mathf.Max(0, sourceAvailable - sourceReserve);
        }
        return Mathf.Min(Mathf.Min(proposedQuantity, sourceAvailable), movable);
    }

    private int CountAvailableLooseSurvivalStock(StockCategory category)
    {
        int total = 0;
        foreach (WorldItemStackRecord candidate in repository.Records)
        {
            if (candidate == null || candidate.forbidden || candidate.state != WorldItemStackState.Loose
                || !string.IsNullOrWhiteSpace(candidate.destinationId)
                || !TryGetWarehouseStockCategory(candidate.itemId, out StockCategory actual)
                || actual != category || !RequiresImmediateSurvivalReserve(candidate.itemId, actual))
                continue;
            total += reservationService.GetAvailableQuantity(new ItemStackId(candidate.stackId));
        }
        return Mathf.Max(0, total);
    }

    private bool RequiresImmediateSurvivalReserve(
        string itemId,
        StockCategory category)
    {
        if (category == StockCategory.Water)
            return true;
        return category == StockCategory.Food
            && catalogProvider.TryGetDefinition(itemId, out DungeonItemDefinition definition)
            && definition != null
            && definition.ResourceKind == ResourceItemKind.Food;
    }

    private int CountAvailableStoredStock(StockCategory category)
    {
        int total = 0;
        foreach (WorldItemStackRecord candidate in repository.Records)
        {
            if (candidate == null
                || candidate.forbidden
                || candidate.state != WorldItemStackState.Stored
                || !TryGetWarehouseStockCategory(candidate.itemId, out StockCategory storedCategory)
                || storedCategory != category)
            {
                continue;
            }

            total += reservationService.GetAvailableQuantity(
                new ItemStackId(candidate.stackId));
        }

        return Mathf.Max(0, total);
    }

    private bool TryFindWarehouse(
        Grid grid,
        GridPathSearchResult reachable,
        WorldItemStackRecord stack,
        ref HaulPlanningRead transitRead,
        out IWarehouseFacility warehouse,
        out Vector2Int deliveryCell,
        bool existenceOnly = false)
    {
        using var sample = WarehouseMarker.Auto();
        warehouse = null;
        deliveryCell = default;
        bool isStockItem = TryGetWarehouseStockCategory(
            stack.itemId,
            out StockCategory category);
        bool isEquipmentItem = PhysicalItemIds.TryGetEquipmentDefinitionId(
            stack.itemId,
            out _);
        if (!isStockItem && !isEquipmentItem)
        {
            return false;
        }

        int bestFaultSaturation = int.MaxValue;
        int bestDistance = int.MaxValue;
        int bestUtilization = int.MaxValue;
        string bestId = string.Empty;
        foreach (IWarehouseFacility candidate in GetWarehouses())
        {
            WarehouseInventory inventory;
            using (WarehouseCandidateMarker.Auto())
            {
                if (!candidate.HasWarehouseInventory || candidate.Inventory == null) continue;
                inventory = candidate.Inventory;
                if (!inventory.Accepts(category)) continue;
            }
            if (candidate is not BuildableObject building
                || building.isDestroy
                || !TryResolveDeliveryCell(
                    grid,
                    building,
                    ref transitRead,
                    out Vector2Int candidateDelivery)
                || reachable.GetMoveCostTo(candidateDelivery) == int.MaxValue
                )
            {
                continue;
            }

            int distance = Manhattan(stack.position, candidateDelivery);
            // Saturation ranks before distance. Once the best is unsaturated,
            // a farther candidate cannot win even with lower utilization.
            if (bestFaultSaturation == 0 && distance > bestDistance)
            {
                using var pruned = WarehouseDistancePrunedMarker.Auto();
                continue;
            }
            int acceptable;
            long remainingMass;
            using (WarehouseAdmissionMarker.Auto())
                acceptable = inventory.GetAcceptableQuantity(stack.itemId, 1, out remainingMass);
            if (acceptable != 1) continue;
            // Availability needs one usable destination. The plan builder
            // still ranks every eligible warehouse before reserving anything.
            if (existenceOnly)
            {
                warehouse = candidate;
                deliveryCell = candidateDelivery;
                return true;
            }
            int utilization;
            using (WarehouseUtilizationMarker.Auto())
                utilization = GetWarehouseUtilizationPermille(inventory.MaxMassGrams, remainingMass);
            int faultSaturation = utilization >= 900 ? 1 : 0;
            string candidateId = candidate.PersistentInstanceId.Value ?? string.Empty;
            bool improves = faultSaturation < bestFaultSaturation
                || faultSaturation == bestFaultSaturation && distance < bestDistance
                || faultSaturation == bestFaultSaturation && distance == bestDistance
                    && utilization < bestUtilization
                || faultSaturation == bestFaultSaturation && distance == bestDistance
                    && utilization == bestUtilization
                    && string.CompareOrdinal(candidateId, bestId) < 0;
            if (!improves)
            {
                continue;
            }

            bestFaultSaturation = faultSaturation;
            bestDistance = distance;
            bestUtilization = utilization;
            bestId = candidateId;
            warehouse = candidate;
            deliveryCell = candidateDelivery;
        }

        return warehouse != null;
    }

    private static int GetWarehouseUtilizationPermille(
        long maximumMass, long remainingMass)
    {
        if (maximumMass <= 0L)
        {
            throw new InvalidOperationException(
                "Warehouse utilization requires positive gram-capacity authority.");
        }
        // Called only after at least one item fits, so remaining mass is positive
        // and its original zero clamp has not discarded occupancy information.
        long occupied = checked(maximumMass - remainingMass);
        long scaled = checked(Math.Max(0L, occupied) * 1000L);
        long massRoundedUp = checked(
            (scaled + maximumMass - 1L) / maximumMass);
        return checked((int)Math.Min(1000L, massRoundedUp));
    }

    private IEnumerable<IWarehouseFacility> GetWarehouses()
    {
        using var observation = WarehouseRegistryMarker.Auto();
        return worldRegistry.Warehouses.Where(IsUsableWarehouse);
    }

    private IReadOnlyList<WorldItemStackRecord> GetHaulableStacks()
    {
        using var sample = StacksMarker.Auto();
        if (!repository.HaulableCacheDirty)
        {
            return repository.HaulableCache;
        }

        repository.HaulableCache.Clear();
        foreach (WorldItemStackRecord stack in repository.Records)
        {
            if (HasHaulableLocation(stack) && CanHaul(stack, out _))
            {
                repository.HaulableCache.Add(stack);
            }
        }

        repository.HaulableCacheDirty = false;
        return repository.HaulableCache;
    }

    private static bool IsUsableWarehouse(IWarehouseFacility warehouse)
    {
        return warehouse != null
            && warehouse.HasWarehouseInventory
            && warehouse.Inventory != null
            && warehouse.Inventory.HasMassCapacityAuthority;
    }

    private bool CanUseStack(WorldItemStackRecord stack, string actorId, int? availableQuantity = null)
    {
        _ = actorId;
        return CanHaul(stack, out _)
            && (availableQuantity ?? reservationService.GetAvailableQuantity(
                new ItemStackId(stack.stackId))) > 0;
    }

    private bool CanHaul(
        WorldItemStackRecord stack,
        out FacilityOutputExactRouteFailure routeFailure)
    {
        using var sample = EligibilityMarker.Auto();
        routeFailure = FacilityOutputExactRouteFailure.None;
        return stack != null
            && stack.quantity > 0
            && !stack.forbidden
            && !FacilityOutputExactRouteCustodyCodec.IsRouteBlocked(
                stack.components)
            && !IsCapacityDrainBlocked(stack)
            && !repository.IsProductionInputDestinationDrainOpen(
                stack.destinationId)
            && HasConsistentRoutableCustody(stack)
            && HaulRouteEligibilityRules.IsExactRouteDeliveryCandidate(
                stack,
                exactRouteQuery,
                out routeFailure,
                exactDestinationAdmission)
            && HasHaulableLocation(stack);
    }

    private bool IsCapacityDrainBlocked(WorldItemStackRecord stack) =>
        capacityDrains != null
        && FacilityOutputExactRouteCustodyCodec.TryRead(
            stack?.components,
            out FacilityOutputExactRouteCustodyMetadata custody)
        && capacityDrains.IsBatchPending(custody.BatchCommitId);

    private static bool HasConsistentRoutableCustody(
        WorldItemStackRecord stack)
    {
        if (stack == null
            || !FacilityOutputExactRouteCustodyCodec.HasAnyCustody(
                stack.components))
        {
            return true;
        }
        return FacilityOutputExactRouteCustodyCodec.TryRead(
                stack.components,
                out FacilityOutputExactRouteCustodyMetadata metadata)
            && metadata.Phase ==
                FacilityOutputExactRouteCustodyPhase.Routable
            && metadata.Quantity == stack.quantity
            && string.Equals(
                metadata.ItemId,
                stack.itemId,
                StringComparison.Ordinal);
    }

    internal static bool IsExactWarehouseCustody(WorldItemStackRecord stack) =>
        HaulRouteEligibilityRules.IsExactWarehouseCustody(stack);

    internal static bool RequiresExactWarehouseAdmissionsBeforeLease(
        IEnumerable<WorldItemStackRecord> stacks) =>
        HaulRouteEligibilityRules.RequiresExactWarehouseAdmissionsBeforeLease(
            stacks);

    internal static bool IsExactRouteDeliveryCandidate(
        WorldItemStackRecord stack,
        IFacilityOutputExactRouteOutboxQuery query,
        out FacilityOutputExactRouteFailure failure,
        IPreparedOutputExactDestinationAdmissionParticipant
            destinationAdmission = null) =>
        HaulRouteEligibilityRules.IsExactRouteDeliveryCandidate(
            stack,
            query,
            out failure,
            destinationAdmission);

    private static bool HasHaulableLocation(WorldItemStackRecord stack) =>
        stack != null && !IsFacilityInputBuffer(stack)
        && (stack.state == WorldItemStackState.Loose
            || stack.state == WorldItemStackState.FacilityBuffer
            || IsOutboundStoredStack(stack));

    private static bool IsOutboundStoredStack(WorldItemStackRecord stack)
    {
        return stack != null
            && stack.state == WorldItemStackState.Stored
            && stack.hasDestinationPosition
            && !string.IsNullOrWhiteSpace(stack.destinationId)
            && !string.IsNullOrWhiteSpace(stack.sourceStorageDestinationId);
    }

    private static bool IsFacilityInputBuffer(WorldItemStackRecord stack)
    {
        return stack != null
            && stack.state == WorldItemStackState.FacilityBuffer
            && stack.hasDestinationPosition
            && !string.IsNullOrWhiteSpace(stack.destinationId);
    }

    private bool TryGetWarehouseStockCategory(
        string itemId,
        out StockCategory category) =>
        catalogProvider.TryGetStockCategory(itemId, out category);

    private static bool HasSameDestination(HaulCandidate a, HaulCandidate b)
    {
        if (a == null || b == null || a.DestinationKind != b.DestinationKind)
        {
            return false;
        }

        if (!HaulRouteEligibilityRules.CanShareOpportunisticRoute(a.Stack, b.Stack))
        {
            return false;
        }
        return a.DestinationKind == WorldItemHaulDestinationKind.FacilityBuffer
            ? string.Equals(a.DestinationId, b.DestinationId, StringComparison.Ordinal)
            : ReferenceEquals(a.Warehouse, b.Warehouse);
    }

    internal static bool CanShareOpportunisticRoute(
        WorldItemStackRecord first,
        WorldItemStackRecord second) =>
        HaulRouteEligibilityRules.CanShareOpportunisticRoute(first, second);

    private static int GetDetour(HaulCandidate seed, HaulCandidate candidate)
    {
        int direct = Manhattan(
            seed.PickupStandPosition,
            seed.DeliveryPosition);
        int withPickup = Manhattan(
                seed.PickupStandPosition,
                candidate.PickupStandPosition)
            + Manhattan(
                candidate.PickupStandPosition,
                seed.DeliveryPosition);
        return Mathf.Max(0, withPickup - direct);
    }

    private static int Manhattan(Vector2Int a, Vector2Int b)
    {
        return Mathf.Abs(a.x - b.x) + Mathf.Abs(a.y - b.y);
    }

    private bool TryGetPlanningSearch(
        CharacterActor actor,
        Grid grid,
        out GridPathSearchResult reachable)
    {
        reachable = null;
        return actor != null
            && grid != null
            && GridPathSearchBroker.TryGetSearchWithLiveVisitability(
                pathSearchBroker,
                grid,
                actor.GetNowXY(),
                out reachable,
                GridPathSearchPriority.Normal,
                GridTraversalContext.ForCharacter(
                    CharacterPersistentIdentity.Require(actor)));
    }

    private static bool TryResolvePickupStandCell(
        Grid grid,
        GridPathSearchResult reachable,
        Vector2Int itemPosition,
        out Vector2Int standCell)
    {
        standCell = default;
        if (grid == null || reachable == null)
        {
            return false;
        }

        // Items may occupy a cell that is statically walkable but cannot be
        // entered under the actor's traversal authority (resource nodes are a
        // common example).  Planning and execution must agree on the exact
        // reachable stand instead of retrying an impossible exact-cell plan.
        Vector2Int[] candidates =
        {
            itemPosition,
            itemPosition + Vector2Int.left,
            itemPosition + Vector2Int.right
        };
        int bestCost = int.MaxValue;
        for (int index = 0; index < candidates.Length; index++)
        {
            Vector2Int candidate = candidates[index];
            if (!grid.IsValidGridPos(candidate) || !grid.IsWalkable(candidate))
            {
                continue;
            }

            int moveCost = reachable.GetMoveCostTo(candidate);
            if (moveCost == int.MaxValue || moveCost >= bestCost)
            {
                continue;
            }

            bestCost = moveCost;
            standCell = candidate;
        }

        return bestCost != int.MaxValue;
    }

    private static bool TryResolveDeliveryCell(
        Grid grid,
        BuildableObject warehouse,
        ref HaulPlanningRead transitRead,
        out Vector2Int deliveryCell)
    {
        // The caller owns one synchronous, pre-reservation planning pass.
        // Item acceptance and mass admission are still evaluated for every lot.
        transitRead.WarehouseDeliveryCells ??= new Dictionary<BuildableObject, Vector2Int?>();
        if (!transitRead.WarehouseDeliveryCells.TryGetValue(warehouse, out Vector2Int? found))
        {
            found = TryResolveDeliveryCell(grid, warehouse, out Vector2Int current)
                ? current : (Vector2Int?)null;
            transitRead.WarehouseDeliveryCells.Add(warehouse, found);
        }
        deliveryCell = found.GetValueOrDefault();
        return found.HasValue;
    }

    private static bool TryResolveDeliveryCell(
        Grid grid,
        BuildableObject warehouse,
        out Vector2Int deliveryCell)
    {
        deliveryCell = default;
        if (grid == null || warehouse == null)
        {
            return false;
        }

        foreach (Vector2Int position in
            warehouse.buildPoses ?? Array.Empty<Vector2Int>())
        {
            if (grid.IsValidGridPos(position) && grid.IsWalkable(position))
            {
                deliveryCell = position;
                return true;
            }
        }

        return grid.TryFindNearbyWalkablePositionOnSameFloor(
            warehouse.centerPos,
            out deliveryCell,
            maxDistance: 2);
    }

    private static bool TryResolveFacilityDeliveryCell(
        Grid grid,
        Vector2Int destinationPosition,
        out Vector2Int deliveryCell)
    {
        deliveryCell = default;
        if (grid == null)
        {
            return false;
        }

        if (grid.IsValidGridPos(destinationPosition)
            && grid.IsWalkable(destinationPosition))
        {
            deliveryCell = destinationPosition;
            return true;
        }

        return grid.TryFindNearbyWalkablePositionOnSameFloor(
            destinationPosition,
            out deliveryCell,
            maxDistance: 2);
    }

    private sealed class HaulCandidate
    {
        public WorldItemStackRecord Stack;
        public int Quantity;
        public Vector2Int PickupStandPosition;
        public IWarehouseFacility Warehouse;
        public Vector2Int DeliveryPosition;
        public Vector2Int DropPosition;
        public WorldItemHaulDestinationKind DestinationKind;
        public string DestinationId = string.Empty;
        public int PriorityRank;
        public bool IsPriority;
        public float Score;
        public float TotalWeight;
        public int DetourCost;
    }
}
