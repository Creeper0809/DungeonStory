using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Unity.Profiling;
using UnityEngine;

internal enum CharacterSafeDrinkTargetKind
{
    None = 0,
    ItemStack = 1,
    Facility = 2,
    WorldSource = 3
}

internal enum CharacterSafeDrinkPendingKind
{
    None,
    ExactPath,
    ApproachOccupied,
    StockInTransit
}

internal enum CharacterSafeReliefApproachSearchStatus
{
    Invalid = 0,
    Pending = 1,
    Reachable = 2,
    TemporarilyOccupied = 3,
    TravelRequired = 4
}

internal readonly struct CharacterSafeDrinkPlan
{
    public CharacterSafeDrinkPlan(
        CharacterSafeDrinkTargetKind kind,
        Vector2Int targetPosition,
        Vector2Int approachPosition,
        Queue<GridMoveStep> path,
        string targetId = "",
        BuildableObject facility = null,
        WorldItemReservedStackQuantity itemReservation = default,
        bool includeTarget = true)
    {
        Kind = kind;
        TargetPosition = targetPosition;
        ApproachPosition = approachPosition;
        Path = path;
        TargetId = targetId ?? string.Empty;
        Facility = facility;
        ItemReservation = itemReservation;
        IncludeTarget = includeTarget;
    }

    public CharacterSafeDrinkTargetKind Kind { get; }
    public Vector2Int TargetPosition { get; }
    public Vector2Int ApproachPosition { get; }
    public Queue<GridMoveStep> Path { get; }
    public string TargetId { get; }
    public BuildableObject Facility { get; }
    public WorldItemReservedStackQuantity ItemReservation { get; }
    public bool IncludeTarget { get; }
    public bool IsValid => Kind != CharacterSafeDrinkTargetKind.None
        && (Kind != CharacterSafeDrinkTargetKind.ItemStack
            || ItemReservation.IsValid);
}

/// <summary>
/// Finds and reserves safe drinking targets without owning character need state.
/// </summary>
internal sealed class CharacterSafeDrinkPlanner
{
    private sealed class PendingExactPathTrace
    {
        private bool initialized;
        private Vector2Int lastOrigin;
        private Vector2Int lastDestination;
        private int lastGridVersion;
        private int lastDoorVersion;
        private int lastCostVersion;

        public int Observations { get; private set; }
        public int SignatureChanges { get; private set; }
        public Vector2Int FirstOrigin { get; private set; }
        public Vector2Int LastOrigin => lastOrigin;
        public int FirstGridVersion { get; private set; }
        public int LastGridVersion => lastGridVersion;
        public int FirstDoorVersion { get; private set; }
        public int LastDoorVersion => lastDoorVersion;
        public int FirstCostVersion { get; private set; }
        public int LastCostVersion => lastCostVersion;

        public void Observe(
            Vector2Int origin,
            Vector2Int destination,
            int gridVersion,
            int doorVersion,
            int costVersion)
        {
            if (!initialized)
            {
                initialized = true;
                FirstOrigin = origin;
                FirstGridVersion = gridVersion;
                FirstDoorVersion = doorVersion;
                FirstCostVersion = costVersion;
            }
            else if (origin != lastOrigin
                || destination != lastDestination
                || gridVersion != lastGridVersion
                || doorVersion != lastDoorVersion
                || costVersion != lastCostVersion)
            {
                SignatureChanges++;
            }

            Observations++;
            lastOrigin = origin;
            lastDestination = destination;
            lastGridVersion = gridVersion;
            lastDoorVersion = doorVersion;
            lastCostVersion = costVersion;
        }

        public override string ToString()
        {
            return $"observations={Observations};"
                + $"signatureChanges={SignatureChanges};"
                + $"origin={FirstOrigin}->{LastOrigin};"
                + $"gridVersion={FirstGridVersion}->{LastGridVersion};"
                + $"doorVersion={FirstDoorVersion}->{LastDoorVersion};"
                + $"costVersion={FirstCostVersion}->{LastCostVersion}";
        }
    }

    private const float SafeReliefRetrySeconds = 1.25f;
    private static readonly ProfilerMarker SafeReliefPlanProfilerMarker =
        new ProfilerMarker("SafeRelief.Plan");
    private static readonly ProfilerMarker SafeReliefStackProfilerMarker =
        new ProfilerMarker("SafeRelief.StackCandidates");
    private static readonly ProfilerMarker SafeReliefApproachProfilerMarker =
        new ProfilerMarker("SafeRelief.Approach");
    private static readonly ProfilerMarker SafeReliefDirectPathProfilerMarker =
        new ProfilerMarker("SafeRelief.DirectPath");
    private static readonly ProfilerMarker SafeReliefExactPathProfilerMarker =
        new ProfilerMarker("SafeRelief.ExactPath");
    private static readonly ProfilerMarker SafeReliefEnvironmentProfilerMarker =
        new ProfilerMarker("SafeRelief.Environment");
    private static readonly ProfilerMarker SafeReliefPendingDiagnosticsProfilerMarker =
        new ProfilerMarker("SafeRelief.PendingDiagnostics");

    private readonly IGridSystemProvider gridSystemProvider;
    private readonly IWorldItemStackRuntime itemStackRuntime;
    private readonly IWorldWaterQuery waterQuery;
    private readonly IItemQuantityReservationService quantityReservations;
    private readonly IDoorAccessQuery doorAccessQuery;
    private readonly IEnvironmentWorkPolicy environmentWorkPolicy;
    private readonly CharacterDeprivationDiagnostics diagnostics;
    private readonly Dictionary<Vector2Int, string> approachOwners = new(128);
    private readonly Dictionary<string, Vector2Int> approachByActor =
        new(128, StringComparer.Ordinal);
    private readonly Dictionary<string, WorldItemReservedStackQuantity>
        itemReservationByActor = new(128, StringComparer.Ordinal);
    private readonly List<WorldItemStockCandidate> stockCandidates = new(64);
    private readonly List<GridMoveStep> directPathSteps = new(64);
    private readonly HashSet<(Vector2Int Position, bool IncludeTarget)>
        searchedStockApproaches = new(32);
    private readonly Dictionary<string, PendingExactPathTrace>
        pendingExactPathTraceByActor = new(32, StringComparer.Ordinal);
    private string lastStackSearchFailureDetail = string.Empty;
    internal int ApproachReleaseVersion { get; private set; }

    public CharacterSafeDrinkPlanner(
        IGridSystemProvider gridSystemProvider,
        IWorldItemStackRuntime itemStackRuntime,
        IWorldWaterQuery waterQuery,
        IItemQuantityReservationService quantityReservations,
        IDoorAccessQuery doorAccessQuery,
        IEnvironmentWorkPolicy environmentWorkPolicy,
        CharacterDeprivationDiagnostics diagnostics)
    {
        this.gridSystemProvider = gridSystemProvider
            ?? throw new ArgumentNullException(nameof(gridSystemProvider));
        this.itemStackRuntime = itemStackRuntime
            ?? throw new ArgumentNullException(nameof(itemStackRuntime));
        this.waterQuery = waterQuery
            ?? throw new ArgumentNullException(nameof(waterQuery));
        this.quantityReservations = quantityReservations
            ?? throw new ArgumentNullException(nameof(quantityReservations));
        this.doorAccessQuery = doorAccessQuery
            ?? throw new ArgumentNullException(nameof(doorAccessQuery));
        this.environmentWorkPolicy = environmentWorkPolicy
            ?? throw new ArgumentNullException(nameof(environmentWorkPolicy));
        this.diagnostics = diagnostics
            ?? throw new ArgumentNullException(nameof(diagnostics));
    }

    public bool HasReservation(string actorId) =>
        approachByActor.ContainsKey(actorId?.Trim() ?? string.Empty)
        || itemReservationByActor.ContainsKey(actorId?.Trim() ?? string.Empty);

    public void ReleaseForActor(string actorId)
    {
        string normalizedActorId = actorId?.Trim() ?? string.Empty;
        pendingExactPathTraceByActor.Remove(normalizedActorId);
        if (approachByActor.TryGetValue(
                normalizedActorId,
                out Vector2Int approach))
        {
            Release(normalizedActorId, approach);
            return;
        }

        ReleaseItemReservation(normalizedActorId);
    }

    public void Reset()
    {
        if (approachOwners.Count > 0) unchecked { ApproachReleaseVersion++; }
        approachOwners.Clear();
        approachByActor.Clear();
        itemReservationByActor.Clear();
        stockCandidates.Clear();
        directPathSteps.Clear();
        searchedStockApproaches.Clear();
        pendingExactPathTraceByActor.Clear();
    }

    public int ResetAfterWorldRestore()
    {
        // These leases belong to transient AI actions, not to a consumption
        // receipt. A replacement actor replans; it must not inherit an orphan
        // claim from the retired action's epoch.
        int released = ReleaseRestoredActionReservations(itemStackRuntime.GetAllStacks(), quantityReservations);
        Reset();
        return released;
    }

    internal static int ReleaseRestoredActionReservations(
        IReadOnlyList<WorldItemStackSnapshot> stacks, IItemQuantityReservationService reservations)
    {
        if (stacks == null) throw new ArgumentNullException(nameof(stacks));
        if (reservations == null) throw new ArgumentNullException(nameof(reservations));
        if (reservations is IItemReservationMutationGate gate && gate.BlocksNewReservations)
            throw new InvalidOperationException("Safe-drink action retirement requires a completed world restore.");
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (WorldItemStackSnapshot stack in stacks)
        {
            if (stack == null) continue;
            foreach (ItemQuantityLease lease in reservations.GetLeasesForStack(new ItemStackId(stack.StackId)))
            {
                if (lease == null || lease.purpose != ItemReservationPurpose.PersonalConsumption
                    || string.IsNullOrWhiteSpace(lease.ownerCharacterId)) continue;
                string cohort = "safe-drink:" + lease.ownerCharacterId;
                string prefix = cohort + ":";
                if (lease.aggregationCohortId != cohort
                    || lease.ownerOperationId == null
                    || !lease.ownerOperationId.StartsWith(prefix, StringComparison.Ordinal)
                    || !long.TryParse(lease.ownerOperationId.Substring(prefix.Length),
                        NumberStyles.None, CultureInfo.InvariantCulture, out long epoch)
                    || lease.ownerOperationId != ItemReservationOwnerId(lease.ownerCharacterId, epoch)) continue;
                ids.Add(lease.leaseId);
            }
        }
        int released = 0;
        foreach (string id in ids)
            if (reservations.Release(id, ItemReservationReleaseReason.WorldRestore)) released++;
        return released;
    }

    internal static string ItemReservationOwnerId(string actorId, long epoch) =>
        "safe-drink:" + actorId + ":" + epoch.ToString("D16", CultureInfo.InvariantCulture);

    public bool TryCreatePlan(
        CharacterActor actor,
        string actorId,
        out CharacterSafeDrinkPlan plan,
        out CharacterSafeDrinkPendingKind pending)
        => TryCreatePlanCore(actor, actorId, out plan, out pending, reserveApproach: true);

    public bool TryCreateTravelPlan(
        CharacterActor actor,
        string actorId,
        out CharacterSafeDrinkPlan plan,
        out CharacterSafeDrinkPendingKind pending)
        => TryCreatePlanCore(actor, actorId, out plan, out pending, reserveApproach: false);

    private bool TryCreatePlanCore(
        CharacterActor actor,
        string actorId,
        out CharacterSafeDrinkPlan plan,
        out CharacterSafeDrinkPendingKind pending,
        bool reserveApproach)
    {
        using ProfilerMarker.AutoScope profile =
            SafeReliefPlanProfilerMarker.Auto();
        plan = default;
        pending = CharacterSafeDrinkPendingKind.None;
        if (actor == null
            || string.IsNullOrWhiteSpace(actorId)
            || !gridSystemProvider.TryGetGrid(out Grid grid))
        {
            diagnostics.SafeReliefPlanNoSource++;
            diagnostics.LastSafeReliefPlanFailureDetail =
                $"invalid-request actorNull={actor == null}; actorId='{actorId}'; grid={gridSystemProvider.TryGetGrid(out _)}";
            return false;
        }

        if (TryFindReservableWaterStack(
                grid,
                actor,
                actorId,
                out WorldItemStockCandidate stack,
                out Vector2Int stackApproach,
                out Queue<GridMoveStep> stackPath,
                out CharacterSafeDrinkPendingKind stackPending,
                reserveApproach: reserveApproach))
        {
            WorldItemStackSnapshot stackSnapshot = null;
            IReadOnlyList<WorldItemStackSnapshot> stacks =
                itemStackRuntime.GetStacksAt(stack.Position, includeStored: true);
            for (int index = 0; index < stacks.Count; index++)
            {
                WorldItemStackSnapshot candidate = stacks[index];
                if (candidate != null
                    && string.Equals(
                        candidate.StackId,
                        stack.StackId,
                        StringComparison.Ordinal))
                {
                    stackSnapshot = candidate;
                    break;
                }
            }

            string operationId = ItemReservationOwnerId(actorId, actor.Brain?.RuntimeActionEpoch ?? 0L);
            if (stackSnapshot == null
                || !quantityReservations.TryReserve(
                    operationId,
                    actorId,
                    ItemReservationPurpose.PersonalConsumption,
                    $"safe-drink:{actorId}",
                    new ItemQuantityReservationRequest(
                        new ItemStackId(stack.StackId),
                        1,
                        stackSnapshot.ReservationSignature),
                    out ItemQuantityLease lease,
                    out _))
            {
                diagnostics.SafeReliefPlanReservationRejected++;
                Release(actorId, stackApproach);
                return false;
            }

            WorldItemReservedStackQuantity reservation = new(
                stack.StackId,
                stackSnapshot.ItemId,
                1,
                stack.Position,
                WorldItemHaulDestinationKind.Warehouse,
                stackSnapshot.DestinationId,
                lease.leaseId,
                operationId);
            itemReservationByActor[actorId] = reservation;
            plan = new CharacterSafeDrinkPlan(
                CharacterSafeDrinkTargetKind.ItemStack,
                stack.Position,
                stackApproach,
                stackPath,
                stack.StackId,
                itemReservation: reservation,
                includeTarget: stack.State != WorldItemStackState.Stored);
            return true;
        }

        if (stackPending != CharacterSafeDrinkPendingKind.None)
        {
            diagnostics.SafeReliefPlanSearchPending++;
            diagnostics.LastSafeReliefPlanFailureDetail =
                string.IsNullOrWhiteSpace(lastStackSearchFailureDetail)
                    ? "safe-drink-stack-search-pending"
                    : lastStackSearchFailureDetail;
            pending = stackPending;
            return false;
        }

        if (waterQuery.TryFindDrinkSource(
                actor.GetNowXY(),
                allowFoul: false,
                out WorldWaterSourceSnapshot source)
            && source.Quality == WorldWaterQuality.Clean)
        {
            float? movementSpeed = null;
            CharacterSafeReliefApproachSearchStatus sourceStatus =
                TryFindReachableSafeReliefApproach(
                grid,
                actor,
                actorId,
                source.Position,
                includeTarget:
                    source.TerrainType != GridCellTerrainType.DeepWater,
                allowPathSearch: true,
                ref movementSpeed,
                out Vector2Int sourceApproach,
                out Queue<GridMoveStep> sourcePath);
            if (sourceStatus is CharacterSafeReliefApproachSearchStatus.Pending
                or CharacterSafeReliefApproachSearchStatus.TemporarilyOccupied)
            {
                diagnostics.SafeReliefPlanSearchPending++;
                pending = sourceStatus == CharacterSafeReliefApproachSearchStatus.Pending
                    ? CharacterSafeDrinkPendingKind.ExactPath
                    : CharacterSafeDrinkPendingKind.ApproachOccupied;
                return false;
            }
            if (sourceStatus == CharacterSafeReliefApproachSearchStatus.Reachable)
            {
                if (reserveApproach) ReserveSafeReliefApproach(actorId, sourceApproach);
                plan = new CharacterSafeDrinkPlan(
                    CharacterSafeDrinkTargetKind.WorldSource,
                    source.Position,
                    sourceApproach,
                    sourcePath,
                    source.SourceId,
                    includeTarget: source.TerrainType != GridCellTerrainType.DeepWater);
                return true;
            }
        }

        diagnostics.SafeReliefPlanNoSource++;
        diagnostics.LastSafeReliefPlanFailureDetail =
            $"actor={actorId}; origin={actor.GetNowXY()}; stack={lastStackSearchFailureDetail}; worldSource=unavailable-or-unreachable";
        return false;
    }

    public bool TryFindReservableWaterStack(
        Grid grid,
        CharacterActor actor,
        string actorId,
        out WorldItemStockCandidate selected,
        out Vector2Int selectedApproach,
        out Queue<GridMoveStep> selectedPath,
        out CharacterSafeDrinkPendingKind pending,
        bool countSafeReliefPlan = true,
        bool reserveApproach = true)
    {
        using ProfilerMarker.AutoScope profile =
            SafeReliefStackProfilerMarker.Auto();
        selected = default;
        selectedApproach = default;
        selectedPath = null;
        pending = CharacterSafeDrinkPendingKind.None;
        lastStackSearchFailureDetail = string.Empty;
        itemStackRuntime.CopyAvailableStockCandidates(
            StockCategory.Water,
            stockCandidates);

        // Transitional stock matters only when no drinkable stock is available.
        // Pending path searches otherwise copied the whole inventory every frame.
        if (stockCandidates.Count == 0)
        {
            int transitionalWaterStackCount = 0;
            int transitionalWaterQuantity = 0;
            WorldItemStackState lastTransitionalWaterState = default;
            IReadOnlyList<WorldItemStackSnapshot> allStacks =
                itemStackRuntime.GetAllStacks();
            for (int index = 0; index < allStacks.Count; index++)
            {
                WorldItemStackSnapshot snapshot = allStacks[index];
                if (snapshot == null
                    || snapshot.Forbidden
                    || snapshot.StockCategory != StockCategory.Water
                    || snapshot.Quantity <= 0
                    || snapshot.State is not (WorldItemStackState.Carried
                        or WorldItemStackState.InTransit))
                {
                    continue;
                }

                transitionalWaterStackCount++;
                transitionalWaterQuantity += snapshot.Quantity;
                lastTransitionalWaterState = snapshot.State;
            }

            if (transitionalWaterStackCount > 0)
            {
                lastStackSearchFailureDetail =
                    $"transitional-water stacks={transitionalWaterStackCount}; quantity={transitionalWaterQuantity}; state={lastTransitionalWaterState}";
                pending = CharacterSafeDrinkPendingKind.StockInTransit;
                return false;
            }
        }

        Vector2Int origin = actor.GetNowXY();
        float? movementSpeed = null;
        bool hasSameFloorCandidate = false;
        for (int index = 0; index < stockCandidates.Count; index++)
        {
            WorldItemStockCandidate candidate =
                stockCandidates[index];
            if (candidate.IsValid && candidate.Position.y == origin.y)
            {
                hasSameFloorCandidate = true;
                break;
            }
        }

        string occupiedApproachFailure = null;
        for (int searchPass = 0;
             searchPass < 2 && !selected.IsValid;
             searchPass++)
        {
            searchedStockApproaches.Clear();
            bool allowPathSearch = searchPass > 0;
            bool hasAvailableApproach = false;
            int previousDistance = -1;
            int previousIndex = -1;
            for (int rank = 0; rank < stockCandidates.Count; rank++)
            {
                int nextIndex = -1;
                int nextDistance = int.MaxValue;
                for (int index = 0;
                     index < stockCandidates.Count;
                     index++)
                {
                    WorldItemStockCandidate candidateEntry =
                        stockCandidates[index];
                    if (!candidateEntry.IsValid)
                    {
                        continue;
                    }

                    int distance = GetSafeReliefDistance(
                        origin,
                        candidateEntry.Position,
                        grid.width);
                    if (distance < previousDistance
                        || distance == previousDistance
                            && index <= previousIndex
                        || distance > nextDistance
                        || distance == nextDistance
                            && nextIndex >= 0
                            && index >= nextIndex)
                    {
                        continue;
                    }

                    nextIndex = index;
                    nextDistance = distance;
                }

                if (nextIndex < 0)
                {
                    break;
                }

                previousDistance = nextDistance;
                previousIndex = nextIndex;
                WorldItemStockCandidate selectedCandidate =
                    stockCandidates[nextIndex];
                bool includeTarget = selectedCandidate.State != WorldItemStackState.Stored;
                // Co-located stacks share the same path and environment check.
                // Keep their first ranked candidate; retry on the next search pass/call.
                if (!searchedStockApproaches.Add((selectedCandidate.Position, includeTarget)))
                    continue;

                if (HasAvailableSafeReliefApproach(
                        grid,
                        actorId,
                        origin,
                        selectedCandidate.Position,
                        includeTarget: includeTarget))
                {
                    hasAvailableApproach = true;
                }

                CharacterSafeReliefApproachSearchStatus approachStatus =
                    TryFindReachableSafeReliefApproach(
                        grid,
                        actor,
                        actorId,
                        selectedCandidate.Position,
                        includeTarget: includeTarget,
                        allowPathSearch: allowPathSearch,
                        ref movementSpeed,
                        out Vector2Int approach,
                        out Queue<GridMoveStep> path);
                if (approachStatus == CharacterSafeReliefApproachSearchStatus.TemporarilyOccupied)
                {
                    occupiedApproachFailure ??=
                        $"pending stack={selectedCandidate.StackId};position={selectedCandidate.Position};"
                        + $"origin={origin};approach={lastApproachFailureDetail}";
                    continue;
                }
                if (approachStatus ==
                    CharacterSafeReliefApproachSearchStatus.Pending)
                {
                    lastStackSearchFailureDetail =
                        $"pending stack={selectedCandidate.StackId};"
                        + $"position={selectedCandidate.Position};"
                        + $"origin={origin};approach={lastApproachFailureDetail}";
                    pending = CharacterSafeDrinkPendingKind.ExactPath;
                    return false;
                }

                if (approachStatus !=
                    CharacterSafeReliefApproachSearchStatus.Reachable)
                {
                    continue;
                }

                selected = selectedCandidate;
                selectedApproach = approach;
                selectedPath = path;
                break;
            }

            // No synchronous exact search can free an occupied/invalid approach.
            // An actor's existing owned approach can still need an exact continuation.
            if (!allowPathSearch && !selected.IsValid
                && !hasAvailableApproach && !approachByActor.ContainsKey(actorId))
                break;
        }

        if (!selected.IsValid)
        {
            if (occupiedApproachFailure != null)
            {
                lastStackSearchFailureDetail = occupiedApproachFailure;
                pending = CharacterSafeDrinkPendingKind.ApproachOccupied;
                return false;
            }
            int validCandidateCount = 0;
            for (int index = 0; index < stockCandidates.Count; index++)
            {
                if (stockCandidates[index].IsValid)
                {
                    validCandidateCount++;
                }
            }

            lastStackSearchFailureDetail =
                $"no-selection candidates={stockCandidates.Count}; valid={validCandidateCount}; sameFloor={hasSameFloorCandidate}; origin={origin}; lastApproach={lastApproachFailureDetail}";
            return false;
        }

        if (reserveApproach) ReserveSafeReliefApproach(actorId, selectedApproach);
        if (countSafeReliefPlan
            && selected.State == WorldItemStackState.Stored)
        {
            diagnostics.SafeReliefStoredStackPlans++;
        }
        return true;
    }

    public bool OwnsApproach(string actorId, Vector2Int approach) =>
        !string.IsNullOrWhiteSpace(actorId)
        && approachOwners.TryGetValue(approach, out string owner)
        && string.Equals(owner, actorId, StringComparison.Ordinal);

    public CharacterSafeReliefApproachSearchStatus TryReserveArrivalApproach(
        CharacterActor actor,
        string actorId,
        in CharacterSafeDrinkPlan travel,
        out CharacterSafeDrinkPlan arrival)
    {
        arrival = default;
        if (actor == null || actor.IsDead || !travel.IsValid
            || string.IsNullOrWhiteSpace(actorId)
            || !gridSystemProvider.TryGetGrid(out Grid grid))
        {
            diagnostics.LastSafeReliefPlanFailureDetail = "safe-drink-arrival-invalid-context";
            return CharacterSafeReliefApproachSearchStatus.Invalid;
        }
        if (travel.Kind == CharacterSafeDrinkTargetKind.ItemStack
            && (!itemReservationByActor.TryGetValue(actorId, out var ownedItem)
                || !string.Equals(ownedItem.LeaseId, travel.ItemReservation.LeaseId, StringComparison.Ordinal)
                || !quantityReservations.Revalidate(ownedItem.LeaseId, out _, out _)))
        {
            diagnostics.LastSafeReliefPlanFailureDetail = "safe-drink-arrival-item-lease-unavailable";
            return CharacterSafeReliefApproachSearchStatus.Invalid;
        }
        float? speed = null;
        var status = TryFindReachableSafeReliefApproach(grid, actor, actorId,
            travel.TargetPosition, travel.IncludeTarget, true, ref speed,
            out Vector2Int approach, out Queue<GridMoveStep> path);
        if (status != CharacterSafeReliefApproachSearchStatus.Reachable) return status;
        arrival = new CharacterSafeDrinkPlan(travel.Kind, travel.TargetPosition,
            approach, path, travel.TargetId, travel.Facility, travel.ItemReservation, travel.IncludeTarget);
        // Detours remain travel, including a changed door/stair route. Acquire
        // the exclusive cell only for the final actual traversal step.
        if ((path?.Count ?? 0) > 1) return CharacterSafeReliefApproachSearchStatus.TravelRequired;
        if (approachByActor.TryGetValue(actorId, out Vector2Int previous) && previous != approach)
        {
            diagnostics.LastSafeReliefPlanFailureDetail = "safe-drink-arrival-owned-approach-conflict";
            return CharacterSafeReliefApproachSearchStatus.Invalid;
        }
        ReserveSafeReliefApproach(actorId, approach);
        return CharacterSafeReliefApproachSearchStatus.Reachable;
    }

    private bool HasAvailableSafeReliefApproach(
        Grid grid,
        string actorId,
        Vector2Int origin,
        Vector2Int target,
        bool includeTarget)
    {
        for (int candidateIndex = 0; candidateIndex < 3; candidateIndex++)
        {
            if (candidateIndex == 0 && !includeTarget)
            {
                continue;
            }

            Vector2Int candidatePosition = candidateIndex switch
            {
                0 => target,
                1 => target + Vector2Int.left,
                _ => target + Vector2Int.right
            };
            if (!grid.IsValidGridPos(candidatePosition)
                || (candidatePosition != origin
                    && !grid.IsWalkable(candidatePosition))
                || (approachOwners.TryGetValue(
                        candidatePosition,
                        out string owner)
                    && !string.Equals(
                        owner,
                        actorId,
                        StringComparison.Ordinal)))
            {
                continue;
            }

            return true;
        }

        return false;
    }

    // Compatibility endpoint for the breakdown runner. Production facilities
    // create inventory; they never grant hydration directly.
    internal bool TryFindReservableWaterFacility(
        Grid grid,
        CharacterActor actor,
        string actorId,
        out BuildableObject selected,
        out Vector2Int selectedApproach,
        out Queue<GridMoveStep> selectedPath,
        out bool searchPending)
    {
        selected = null;
        selectedApproach = default;
        selectedPath = null;
        searchPending = false;
        return false;
    }

    private CharacterSafeReliefApproachSearchStatus TryFindReachableSafeReliefApproach(
        Grid grid,
        CharacterActor actor,
        string actorId,
        Vector2Int target,
        bool includeTarget,
        bool allowPathSearch,
        ref float? movementSpeed,
        out Vector2Int approach,
        out Queue<GridMoveStep> path)
    {
        using ProfilerMarker.AutoScope profile =
            SafeReliefApproachProfilerMarker.Auto();
        approach = default;
        path = null;
        if (grid == null
            || actor == null
            || string.IsNullOrWhiteSpace(actorId)
            || actor.PathSearchBroker == null)
        {
            lastApproachFailureDetail =
                $"invalid-context target={target}; grid={grid != null}; actor={actor != null}; actorId={actorId}; broker={actor?.PathSearchBroker != null}";
            return CharacterSafeReliefApproachSearchStatus.Invalid;
        }

        Vector2Int origin = actor.GetNowXY();
        if (approachByActor.TryGetValue(
                actorId,
                out Vector2Int existing))
        {
            return TryPrepareSafeReliefApproach(
                grid,
                actor,
                existing,
                allowPathSearch,
                ref movementSpeed,
                out approach,
                out path);
        }

        int previousDistance = -1;
        int previousIndex = -1;
        bool temporarilyOwnedApproach = false;
        for (int rank = 0; rank < 3; rank++)
        {
            int nextIndex = -1;
            int nextDistance = int.MaxValue;
            for (int candidateIndex = 0; candidateIndex < 3; candidateIndex++)
            {
                if (candidateIndex == 0 && !includeTarget)
                {
                    continue;
                }

                Vector2Int candidatePosition = candidateIndex switch
                {
                    0 => target,
                    1 => target + Vector2Int.left,
                    _ => target + Vector2Int.right
                };
                if (!grid.IsValidGridPos(candidatePosition)
                    || (candidatePosition != origin
                        && !grid.IsWalkable(candidatePosition)))
                {
                    continue;
                }

                if (approachOwners.TryGetValue(
                        candidatePosition,
                        out string owner)
                    && !string.Equals(
                        owner,
                        actorId,
                        StringComparison.Ordinal))
                {
                    temporarilyOwnedApproach = true;
                    continue;
                }

                int distance = Manhattan(origin, candidatePosition);
                if (distance < previousDistance
                    || distance == previousDistance && candidateIndex <= previousIndex
                    || distance > nextDistance
                    || distance == nextDistance
                        && nextIndex >= 0
                        && candidateIndex >= nextIndex)
                {
                    continue;
                }

                nextIndex = candidateIndex;
                nextDistance = distance;
            }

            if (nextIndex < 0)
            {
                break;
            }

            previousDistance = nextDistance;
            previousIndex = nextIndex;
            Vector2Int selectedPosition = nextIndex switch
            {
                0 => target,
                1 => target + Vector2Int.left,
                _ => target + Vector2Int.right
            };
            CharacterSafeReliefApproachSearchStatus searchStatus =
                TryPrepareSafeReliefApproach(
                    grid,
                    actor,
                    selectedPosition,
                    allowPathSearch,
                    ref movementSpeed,
                    out Vector2Int preparedApproach,
                    out Queue<GridMoveStep> preparedPath);
            if (searchStatus == CharacterSafeReliefApproachSearchStatus.Reachable)
            {
                approach = preparedApproach;
                path = preparedPath;
                return CharacterSafeReliefApproachSearchStatus.Reachable;
            }

            if (searchStatus == CharacterSafeReliefApproachSearchStatus.Pending)
            {
                approach = preparedApproach;
                path = preparedPath;
                return CharacterSafeReliefApproachSearchStatus.Pending;
            }

        }

        if (temporarilyOwnedApproach)
        {
            lastApproachFailureDetail =
                $"approach-owned-by-another actor={actorId};target={target}";
            return CharacterSafeReliefApproachSearchStatus.TemporarilyOccupied;
        }

        return CharacterSafeReliefApproachSearchStatus.Invalid;
    }

    private string lastApproachFailureDetail = string.Empty;

    private CharacterSafeReliefApproachSearchStatus TryPrepareSafeReliefApproach(
        Grid grid,
        CharacterActor actor,
        Vector2Int destination,
        bool allowPathSearch,
        ref float? movementSpeed,
        out Vector2Int approach,
        out Queue<GridMoveStep> path)
    {
        approach = destination;
        path = null;
        Vector2Int origin = actor.GetNowXY();
        if (origin == destination)
        {
            return CharacterSafeReliefApproachSearchStatus.Reachable;
        }

        if (!grid.IsValidGridPos(destination)
            || !grid.IsWalkable(destination)
            || actor.PathSearchBroker == null)
        {
            lastApproachFailureDetail =
                $"invalid-destination origin={origin}; destination={destination}; valid={grid.IsValidGridPos(destination)}; walkable={grid.IsValidGridPos(destination) && grid.IsWalkable(destination)}; broker={actor.PathSearchBroker != null}";
            return CharacterSafeReliefApproachSearchStatus.Invalid;
        }

        if (TryBuildDirectHorizontalSafeReliefPath(
                grid,
                actor,
                origin,
                destination,
                out IReadOnlyList<GridMoveStep> directRoute))
        {
            if (!IsEnvironmentallySafeApproach(actor, destination, directRoute, ref movementSpeed))
                return CharacterSafeReliefApproachSearchStatus.Invalid;
            // Assessment is synchronous. Only the selected route leaves this scratch list.
            path = new Queue<GridMoveStep>(directRoute);
            return CharacterSafeReliefApproachSearchStatus.Reachable;
        }

        if (!allowPathSearch)
        {
            lastApproachFailureDetail =
                $"direct-path-unavailable origin={origin}; destination={destination}; exactSearch=not-requested";
            return CharacterSafeReliefApproachSearchStatus.Invalid;
        }

        GridPathRequestStatus requestStatus;
        using (SafeReliefExactPathProfilerMarker.Auto())
        {
            requestStatus = actor.PathSearchBroker.RequestMovePathTo(
                grid,
                origin,
                destination,
                out path,
                GridPathSearchPriority.Urgent,
                GridTraversalContext.ForCharacter(
                    CharacterPersistentIdentity.Require(actor),
                    movementIntent: GridMovementIntent.SafeChore));
        }
        if (requestStatus == GridPathRequestStatus.Pending)
        {
            using var diagnosticProfile = SafeReliefPendingDiagnosticsProfilerMarker.Auto();
            string pendingActorId =
                CharacterPersistentIdentity.Require(actor).Value;
            if (!pendingExactPathTraceByActor.TryGetValue(
                    pendingActorId,
                    out PendingExactPathTrace pendingTrace))
            {
                pendingTrace = new PendingExactPathTrace();
                pendingExactPathTraceByActor.Add(
                    pendingActorId,
                    pendingTrace);
            }
            GridPathSearchBroker traceBroker = actor.PathSearchBroker
                as GridPathSearchBroker;
            pendingTrace.Observe(
                origin,
                destination,
                grid.TraversalVersion,
                traceBroker?.DoorAccessVersionForDiagnostics ?? 0,
                traceBroker?.GetCostPolicyVersionForDiagnostics(GridTraversalContext.ForCharacter(
                    CharacterPersistentIdentity.Require(actor), movementIntent: GridMovementIntent.SafeChore)) ?? 0);
            string brokerDetail = actor.PathSearchBroker
                is GridPathSearchBroker concreteBroker
                    ? concreteBroker.DescribeExactSearchForDiagnostics(
                        grid,
                        origin,
                        destination,
                        GridTraversalContext.ForCharacter(
                            CharacterPersistentIdentity.Require(actor),
                            movementIntent: GridMovementIntent.SafeChore))
                    : $"broker={actor.PathSearchBroker.GetType().Name}";
            lastApproachFailureDetail =
                $"exact-path-pending origin={origin}; destination={destination};"
                + $" trace={pendingTrace}; {brokerDetail}";
            return CharacterSafeReliefApproachSearchStatus.Pending;
        }

        pendingExactPathTraceByActor.Remove(
            CharacterPersistentIdentity.Require(actor).Value);

        if (requestStatus != GridPathRequestStatus.Reachable
            || path == null
            || path.Count == 0)
        {
            lastApproachFailureDetail =
                $"exact-path-{requestStatus} origin={origin}; destination={destination}; pathSteps={path?.Count ?? 0}";
        }

        if (requestStatus != GridPathRequestStatus.Reachable
            || path == null
            || path.Count == 0)
        {
            return CharacterSafeReliefApproachSearchStatus.Invalid;
        }

        return IsEnvironmentallySafeApproach(actor, destination, path.ToArray(), ref movementSpeed)
            ? CharacterSafeReliefApproachSearchStatus.Reachable
            : CharacterSafeReliefApproachSearchStatus.Invalid;
    }

    private bool IsEnvironmentallySafeApproach(
        CharacterActor actor,
        Vector2Int destination,
        IReadOnlyList<GridMoveStep> route,
        ref float? movementSpeed)
    {
        using var environmentProfile = SafeReliefEnvironmentProfilerMarker.Auto();
        route ??= Array.Empty<GridMoveStep>();
        if (!movementSpeed.HasValue) movementSpeed = actor.GetMoveSpeed();
        float expectedSeconds = Mathf.Max(
            1f,
            route.Count / Mathf.Max(0.1f, movementSpeed.Value));
        WorkEnvironmentAssessment assessment =
            environmentWorkPolicy.AssessStart(
                actor,
                destination,
                route,
                expectedSeconds,
                EnvironmentalWorkKind.General,
                forced: false);
        if (assessment.CanStart)
        {
            return true;
        }

        lastApproachFailureDetail =
            $"environment-rejected destination={destination};"
            + $"routeSteps={route.Count};"
            + $"projected={assessment.ProjectedExposure:0.###};"
            + $"failure={assessment.Failure.Code}";
        return false;
    }

    private bool TryBuildDirectHorizontalSafeReliefPath(
        Grid grid,
        CharacterActor actor,
        Vector2Int origin,
        Vector2Int destination,
        out IReadOnlyList<GridMoveStep> route)
    {
        using ProfilerMarker.AutoScope profile =
            SafeReliefDirectPathProfilerMarker.Auto();
        route = null;
        directPathSteps.Clear();
        if (grid == null
            || actor == null
            || origin.y != destination.y
            || origin.x == destination.x)
        {
            return false;
        }

        int direction = destination.x > origin.x ? 1 : -1;
        int stepCount = Mathf.Abs(destination.x - origin.x);
        GridTraversalContext traversalContext =
            GridTraversalContext.ForCharacter(
                CharacterPersistentIdentity.Require(actor),
                movementIntent: GridMovementIntent.SafeChore);
        Vector2Int current = origin;
        for (int stepIndex = 0; stepIndex < stepCount; stepIndex++)
        {
            Vector2Int next = new Vector2Int(
                current.x + direction,
                current.y);
            if (!grid.IsValidGridPos(next)
                || !grid.IsWalkable(next)
                || grid.IsMovementBlockedByWall(next)
                || (doorAccessQuery != null
                    && !doorAccessQuery.CanTraverse(
                        grid,
                        next,
                        traversalContext,
                        out _)))
            {
                return false;
            }

            current = next;
        }

        if (directPathSteps.Capacity < stepCount) directPathSteps.Capacity = stepCount;
        current = origin;
        for (int stepIndex = 0; stepIndex < stepCount; stepIndex++)
        {
            Vector2Int next = new Vector2Int(
                current.x + direction,
                current.y);
            directPathSteps.Add(new GridMoveStep(
                current,
                next,
                grid.GetGridCell(next)?.GetTopOccupant(),
                null,
                GridMoveType.Walk));
            current = next;
        }

        route = directPathSteps;
        return route.Count > 0;
    }

    private void ReserveSafeReliefApproach(
        string actorId,
        Vector2Int approach)
    {
        approachOwners[approach] = actorId;
        approachByActor[actorId] = approach;
    }

    public void Release(
        string actorId,
        Vector2Int expectedApproach)
    {
        if (string.IsNullOrWhiteSpace(actorId)
            || !approachByActor.TryGetValue(
                actorId,
                out Vector2Int approach))
        {
            ReleaseItemReservation(actorId?.Trim() ?? string.Empty);
            return;
        }

        approachByActor.Remove(actorId);
        if (approach == expectedApproach
            && approachOwners.TryGetValue(
                approach,
                out string owner)
            && string.Equals(owner, actorId, StringComparison.Ordinal))
        {
            if (approachOwners.Remove(approach)) unchecked { ApproachReleaseVersion++; }
        }

        ReleaseItemReservation(actorId);
    }

    public bool RenewItemReservation(
        string actorId,
        in CharacterSafeDrinkPlan plan,
        double requestedUntil,
        out DomainFailure failure)
    {
        if (plan.Kind != CharacterSafeDrinkTargetKind.ItemStack
            || !itemReservationByActor.TryGetValue(actorId, out var current)
            || !string.Equals(current.LeaseId, plan.ItemReservation.LeaseId, StringComparison.Ordinal))
        {
            failure = new DomainFailure(FailureCode.ItemReservationLeaseMissing, plan.ItemReservation.LeaseId);
            return false;
        }
        return quantityReservations.Renew(current.LeaseId, requestedUntil, out failure);
    }

    public void CompleteItemReservation(
        string actorId,
        string expectedLeaseId)
    {
        string normalizedActorId = actorId?.Trim() ?? string.Empty;
        if (itemReservationByActor.TryGetValue(
                normalizedActorId,
                out WorldItemReservedStackQuantity reservation)
            && string.Equals(
                reservation.LeaseId,
                expectedLeaseId?.Trim(),
                StringComparison.Ordinal))
        {
            itemReservationByActor.Remove(normalizedActorId);
        }
    }

    private void ReleaseItemReservation(string actorId)
    {
        if (!itemReservationByActor.TryGetValue(
                actorId,
                out WorldItemReservedStackQuantity reservation))
        {
            return;
        }

        itemReservationByActor.Remove(actorId);
        if (!string.IsNullOrWhiteSpace(reservation.LeaseId))
        {
            quantityReservations.Release(
                reservation.LeaseId,
                ItemReservationReleaseReason.Cancelled);
        }
    }

    public static float GetRetryDelay(string actorId)
    {
        unchecked
        {
            int hash = 17;
            for (int index = 0; index < actorId.Length; index++)
            {
                hash = (hash * 31) + actorId[index];
            }

            int stagger = (hash & int.MaxValue) % 76;
            return SafeReliefRetrySeconds + stagger * 0.01f;
        }
    }

    private static int GetSafeReliefDistance(
        Vector2Int origin,
        Vector2Int target,
        int gridWidth)
    {
        int horizontal = Mathf.Abs(origin.x - target.x);
        int floorDistance = Mathf.Abs(origin.y - target.y);
        return horizontal + floorDistance * Mathf.Max(1, gridWidth);
    }

    private static int Manhattan(Vector2Int left, Vector2Int right)
    {
        return Mathf.Abs(left.x - right.x) + Mathf.Abs(left.y - right.y);
    }
}
