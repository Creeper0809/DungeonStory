using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.Foundation;
using UnityEngine;
using Unity.Profiling;
using UnityEngine.Scripting.APIUpdating;
using VContainer.Unity;

[MovedFrom(true, sourceAssembly: "Assembly-CSharp")]
public sealed class ProductionConsumerDemandTarget
{
    public string RuntimeConsumerId { get; set; } = string.Empty;
    public string DestinationId { get; set; } = string.Empty;
    public Vector2Int DestinationPosition { get; set; }
    public int DemandQuantity { get; set; }
    public int ReservedQuantity { get; set; }
    public int ReservationLimit { get; set; }
    public string BlockedReason { get; set; } = string.Empty;
    public bool RoutingOwnedExternally { get; set; }
}

public readonly struct ProductionConsumerDemandContext
{
    public ProductionConsumerDemandContext(
        string itemId,
        ProductionConsumerLink link)
    {
        ItemId = itemId?.Trim() ?? string.Empty;
        Link = link ?? throw new ArgumentNullException(nameof(link));
    }

    public string ItemId { get; }
    public ProductionConsumerLink Link { get; }
}

public interface IProductionConsumerDemandProvider
{
    bool Supports(ProductionConsumerKind kind);
    void Collect(
        ProductionConsumerDemandContext context,
        ICollection<ProductionConsumerDemandTarget> destination);
}

public interface IProductionDistributionQuery
{
    bool SupportsConsumerKind(ProductionConsumerKind kind);
    IReadOnlyList<ProductionConsumerRouteState> GetRouteStates(
        ProductionBillId billId);
}

// Compatibility probe retained for the assembly-local delivery-coordinator
// regression. Runtime distribution no longer calls this helper; all production
// routing goes through IProductionPreparedOutputExactRouteLifecycle.
internal static class ProductionPreparedOutputDeliveryDispatch
{
    internal static bool RequiresCompletedAuthority(
        ProductionPreparedOutputRouteRequestSnapshot route) =>
        route.Phase == ProductionPreparedOutputRoutePhase
            .ItemsAcknowledgedAwaitingCheckpointGc
        && (route.CurrentDeliveryTargetKind ==
                ProductionPreparedOutputDeliveryTargetKind
                    .WarehouseSelectionPending
            || string.IsNullOrEmpty(route.CurrentTargetAuthorityFingerprint));

    internal static bool TryApply(
        IProductionPreparedOutputDeliveryCoordinator coordinator,
        ProductionPreparedOutputRouteRequestSnapshot route)
    {
        if (coordinator == null)
            throw new ArgumentNullException(nameof(coordinator));
        if (string.IsNullOrEmpty(route.RouteOperationId))
        {
            throw new InvalidOperationException(
                "Prepared-output delivery route identity is missing.");
        }

        return (string.IsNullOrEmpty(route.CurrentTargetDestinationId)
                ? coordinator.TryApplyCompatibleWarehouse(
                    route.RouteOperationId,
                    route.ItemId,
                    route.CurrentTargetPositionX,
                    route.CurrentTargetPositionY)
                : coordinator.TryApplyExactTarget(
                    route.RouteOperationId,
                    ProductionPreparedOutputDeliveryRerouteReason
                        .InitialTargetAuthorityConfirmed,
                    route.CurrentTargetDestinationId,
                    route.CurrentTargetPositionX,
                    route.CurrentTargetPositionY))
            .Succeeded;
    }
}

[MovedFrom(true, sourceAssembly: "Assembly-CSharp")]
public sealed class ProductionDistributionRuntime :
    IProductionDistributionQuery,
    ITickable
{
    private const int MaximumRoutesPerTick = 16;
    private const float WaitingTimeQuantumSeconds = 1f;
    private IReadOnlyList<ProductionBillRecord> waitingBills;
    private float waitingRemainder;
    private static readonly ProfilerMarker WaitingDemandMarker = new("ProductionDistribution.WaitingDemand");
    private static readonly ProfilerMarker PolicyMarker = new("ProductionDistribution.Policies");
    private static readonly ProfilerMarker WaitingMarker = new("ProductionDistribution.Waiting");
    private static readonly ProfilerMarker FacilityMarker = new("ProductionDistribution.Facility");
    private static readonly ProfilerMarker DemandMarker = new("ProductionDistribution.Demand");
    private static readonly IReadOnlyDictionary<ProductionConsumerKind, ProfilerMarker> DemandMarkers =
        Enum.GetValues(typeof(ProductionConsumerKind)).Cast<ProductionConsumerKind>()
            .ToDictionary(kind => kind, kind => new ProfilerMarker("ProductionDistribution.Demand." + kind));
    private readonly ProductionAggregateStateStore stateStore;
    private readonly IResourceEconomyContentCatalog catalog;
    private readonly IProductionDependencyCatalog dependencies;
    private readonly IReadOnlyList<IProductionConsumerDemandProvider> providers;
    private readonly IProductionAssemblyBridge bridge;
    private readonly IProductionPreparedOutputRoutingAuthority preparedRouting;
    private readonly IProductionPreparedOutputExactRouteLifecycle routeLifecycle;
    private readonly IGameClock clock;

    public ProductionDistributionRuntime(
        ProductionAggregateStateStore stateStore,
        IResourceEconomyContentCatalog catalog,
        IProductionDependencyCatalog dependencies,
        IReadOnlyList<IProductionConsumerDemandProvider> providers,
        IProductionAssemblyBridge bridge,
        IProductionPreparedOutputRoutingAuthority preparedRouting,
        IProductionPreparedOutputExactRouteLifecycle routeLifecycle,
        IGameClock clock)
    {
        this.stateStore = stateStore
            ?? throw new ArgumentNullException(nameof(stateStore));
        this.catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
        this.dependencies = dependencies
            ?? throw new ArgumentNullException(nameof(dependencies));
        this.providers = providers
            ?? throw new ArgumentNullException(nameof(providers));
        this.bridge = bridge ?? throw new ArgumentNullException(nameof(bridge));
        this.preparedRouting = preparedRouting
            ?? throw new ArgumentNullException(nameof(preparedRouting));
        this.routeLifecycle = routeLifecycle
            ?? throw new ArgumentNullException(nameof(routeLifecycle));
        this.clock = clock ?? throw new ArgumentNullException(nameof(clock));
    }

    public bool SupportsConsumerKind(ProductionConsumerKind kind)
    {
        for (int index = 0; index < providers.Count; index++)
        {
            IProductionConsumerDemandProvider provider = providers[index];
            if (provider != null && provider.Supports(kind)) return true;
        }
        return false;
    }

    public void Tick()
    {
        if (clock.IsPaused || clock.DeltaTime <= 0f)
        {
            return;
        }

        IReadOnlyList<ProductionBillRecord> bills = stateStore.Bills;
        if (!ReferenceEquals(waitingBills, bills))
        {
            // A replaced aggregate starts a new remainder. Saved policy values
            // retain their existing float representation.
            waitingBills = bills;
            waitingRemainder = 0f;
        }
        waitingRemainder += clock.DeltaTime;
        float waitingElapsed = waitingRemainder >= WaitingTimeQuantumSeconds
            ? Mathf.Floor(waitingRemainder / WaitingTimeQuantumSeconds) * WaitingTimeQuantumSeconds
            : 0f;
        waitingRemainder -= waitingElapsed;

        bool changed = false;
        int routedCount = 0;
        // Definition links are immutable during this Tick. Keep detached rows
        // only for this call so repeated bills do not clone the same catalog list.
        var consumerLinksByItem = new Dictionary<string, IReadOnlyList<ProductionConsumerLink>>(StringComparer.Ordinal);
        var selectedConsumerIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (ProductionBillRecord bill in bills
                     .Where(candidate => candidate != null)
                     .OrderBy(candidate => candidate.billId.Value, StringComparer.Ordinal)
                     .ToArray())
        {
            if (!catalog.TryGetRecipe(bill.recipeId, out ProductionRecipeSO recipe))
            {
                continue;
            }
            changed |= EnsurePolicies(bill, recipe, consumerLinksByItem);
            selectedConsumerIds.Clear();
            if (ProductionPreparedOutputCapabilitySelection
                .UsesPreparedOutputMaterializer(recipe, bridge))
            {
                if (routedCount < MaximumRoutesPerTick
                    && TryProgressPreparedOutputRoute(
                        bill,
                        selectedConsumerIds, consumerLinksByItem))
                {
                    routedCount++;
                    changed = true;
                }
                changed |= UpdateWaitingTimes(
                    bill,
                    recipe,
                    selectedConsumerIds,
                    waitingElapsed, consumerLinksByItem);
                continue;
            }
            ProductionFacilityHandle facility = ResolveFacility(bill.buildingInstanceId);
            if (facility != null)
            {
                foreach (IGrouping<string, ProductionOutputDefinition> output in
                         recipe.Outputs
                             .Where(value => value != null && value.Amount > 0)
                             .GroupBy(value => value.ItemId, StringComparer.Ordinal))
                {
                    if (routedCount >= MaximumRoutesPerTick)
                    {
                        break;
                    }
                    int buffered = bridge.CountBufferedOutput(
                        output.Key,
                        bill.outputDestinationId);
                    if (buffered <= 0)
                    {
                        continue;
                    }
                    int quantum = Mathf.Max(1, output.Sum(value => value.Amount));
                    if (TryRouteOne(
                            bill,
                            facility,
                            output.Key,
                            Mathf.Min(buffered, quantum),
                            selectedConsumerIds, consumerLinksByItem))
                    {
                        routedCount++;
                        changed = true;
                    }
                }
            }
            changed |= UpdateWaitingTimes(
                bill,
                recipe,
                selectedConsumerIds,
                waitingElapsed, consumerLinksByItem);
        }

        if (changed)
        {
            unchecked
            {
                stateStore.IncrementBillVersion();
            }
        }
    }

    public IReadOnlyList<ProductionConsumerRouteState> GetRouteStates(
        ProductionBillId billId)
    {
        ProductionBillRecord record = stateStore.Bills.FirstOrDefault(
            candidate => candidate != null
                && candidate.billId.Equals(billId));
        if (record == null
            || !catalog.TryGetRecipe(
                record.recipeId,
                out ProductionRecipeSO recipe))
        {
            return Array.Empty<ProductionConsumerRouteState>();
        }

        IReadOnlyList<ProductionConsumerRoutePolicy> policies =
            GetEffectivePolicies(record, recipe);
        var outputLinks = recipe.Outputs.Where(output => output != null)
            .Select(output =>
            {
                var links = dependencies.GetConsumers(output.ItemId);
                return (output.ItemId, Links: links,
                    ById: policies.Count > 1 ? IndexConsumerLinks(links) : null);
            })
            .ToArray();
        List<ProductionConsumerRouteState> result = new();
        foreach (ProductionConsumerRoutePolicy policy in policies)
        {
            ProductionConsumerRouteState[] itemStates = outputLinks
                .Select(output => BuildStateForItem(
                    output.ItemId,
                    policy,
                    output.ById == null || policy.consumerId == null
                        ? FindLink(output.Links, policy.consumerId)
                        : output.ById.TryGetValue(policy.consumerId, out var found) ? found : null))
                .Where(state => state != null)
                .ToArray();
            if (itemStates.Length == 0)
            {
                result.Add(new ProductionConsumerRouteState
                {
                    policy = policy.Clone(),
                    displayName = policy.consumerId,
                    blockedReason = "consumer-definition-unavailable"
                });
                continue;
            }
            ProductionConsumerRouteState active = itemStates
                .Where(state => string.IsNullOrWhiteSpace(state.blockedReason)
                    && state.currentDemand > state.reservedQuantity)
                .OrderBy(state => state.stage)
                .FirstOrDefault();
            ProductionConsumerRouteState first = active ?? itemStates[0];
            result.Add(new ProductionConsumerRouteState
            {
                policy = policy.Clone(),
                kind = first.kind,
                displayName = first.displayName,
                destinationId = first.destinationId,
                currentDemand = itemStates.Sum(state => state.currentDemand),
                reservedQuantity = itemStates.Sum(state => state.reservedQuantity),
                reservationLimit = itemStates.Sum(state => state.reservationLimit),
                activeConsumerCount = itemStates.Sum(
                    state => state.activeConsumerCount),
                stage = first.stage,
                blockedReason = active != null
                    ? string.Empty
                    : string.Join(
                        ",",
                        itemStates
                            .Select(state => state.blockedReason)
                            .Where(reason => !string.IsNullOrWhiteSpace(reason))
                            .Distinct(StringComparer.Ordinal))
            });
        }
        return result;
    }

    private bool TryRouteOne(
        ProductionBillRecord bill,
        ProductionFacilityHandle facility,
        string itemId,
        int amount,
        ISet<string> selectedConsumerIds,
        Dictionary<string, IReadOnlyList<ProductionConsumerLink>> consumerLinksByItem)
    {
        List<RouteEvaluation> evaluations = BuildEvaluations(bill, itemId, consumerLinksByItem);
        ProductionConsumerRoutePolicy selected =
            ProductionDistributionPlanner.SelectNext(
                bill.distributionMode,
                evaluations.Select(value => value.State));
        if (selected != null)
        {
            RouteEvaluation evaluation = evaluations.First(value =>
                string.Equals(
                    value.State.policy.consumerId,
                    selected.consumerId,
                    StringComparison.Ordinal));
            ProductionConsumerDemandTarget target = SelectTarget(evaluation);
            int shortage = Mathf.Max(
                0,
                evaluation.State.currentDemand
                    - evaluation.State.reservedQuantity);
            int targetCapacity = target == null
                ? 0
                : evaluation.State.stage
                    == ProductionDistributionStage.ActiveDemand
                    ? Mathf.Max(
                        0,
                        target.ReservationLimit
                            - target.ReservedQuantity)
                    : shortage;
            int routedAmount = Mathf.Min(amount, Mathf.Min(shortage, targetCapacity));
            if (target != null && routedAmount > 0)
            {
                bool completed = bridge.TryRouteBufferedOutput(
                    bill.outputDestinationId,
                    itemId,
                    routedAmount,
                    target.DestinationPosition,
                    target.DestinationId,
                    out int routed,
                    out _);
                if (routed > 0)
                {
                    selectedConsumerIds.Add(selected.consumerId);
                    return true;
                }
                if (!completed)
                {
                    return false;
                }
            }
        }

        if (HasCompatibleWarehouse(itemId))
        {
            bool completed = bridge.TryRouteBufferedOutput(
                bill.outputDestinationId,
                itemId,
                amount,
                facility.Position,
                string.Empty,
                out int routed,
                out DomainFailure failure);
            if (completed && routed == amount)
            {
                bill.SetBlockedFailure(DomainFailure.None);
                return true;
            }
            if (failure.IsFailure)
                bill.SetBlockedFailure(failure);
            return false;
        }

        if (facility.AllowsOverflowDump)
        {
            bool completed = bridge.TryRouteBufferedOutput(
                bill.outputDestinationId,
                itemId,
                amount,
                facility.Position + facility.OverflowOffset,
                string.Empty,
                out int routed,
                out DomainFailure failure);
            if (completed && routed == amount)
            {
                bill.SetBlockedFailure(DomainFailure.None);
                return true;
            }
            if (failure.IsFailure)
                bill.SetBlockedFailure(failure);
            return false;
        }

        bill.SetBlockedFailure(new DomainFailure(
            FailureCode.ProductionOutputUnavailable,
            itemId,
            "compatible-warehouse-missing-and-overflow-disabled"));
        return false;
    }

    private bool TryProgressPreparedOutputRoute(
        ProductionBillRecord bill,
        ISet<string> selectedConsumerIds,
        Dictionary<string, IReadOnlyList<ProductionConsumerLink>> consumerLinksByItem)
    {
        if (!preparedRouting.MayHaveRoutingWorkForBill(bill.billId)) return false;
        ProductionPreparedOutputRoutingLineSnapshot[] lines = preparedRouting
            .CaptureBill(bill.billId)
            .OrderBy(value => value.CycleSequence)
            .ThenBy(value => value.BatchCommitId, StringComparer.Ordinal)
            .ThenBy(value => value.OutputLineId, StringComparer.Ordinal)
            .ToArray();
        if (lines.Length == 0)
        {
            return false;
        }

        HashSet<string> lineCommitIds = lines
            .Select(value => value.LineCommitId)
            .ToHashSet(StringComparer.Ordinal);
        ProductionPreparedOutputRouteRequestSnapshot[] operations = preparedRouting
            .CaptureRouteOperations(bill.billId)
            .Where(value => lineCommitIds.Contains(value.LineCommitId))
            .OrderBy(value => value.RouteOperationId, StringComparer.Ordinal)
            .ToArray();
        ProductionPreparedOutputRouteRequestSnapshot pendingAuthority = operations
            .Where(value => value.Phase == ProductionPreparedOutputRoutePhase
                    .ItemsAcknowledgedAwaitingCheckpointGc
                && (value.CurrentDeliveryTargetKind ==
                        ProductionPreparedOutputDeliveryTargetKind
                            .WarehouseSelectionPending
                    || string.IsNullOrEmpty(
                        value.CurrentTargetAuthorityFingerprint)))
            .FirstOrDefault();
        if (!string.IsNullOrEmpty(pendingAuthority.RouteOperationId))
        {
            return routeLifecycle.TryProgress(pendingAuthority).Completed;
        }
        ProductionPreparedOutputRouteRequestSnapshot pending = operations
            .Where(value => value.Phase != ProductionPreparedOutputRoutePhase
                .ItemsAcknowledgedAwaitingCheckpointGc)
            .FirstOrDefault();
        if (!string.IsNullOrEmpty(pending.RouteOperationId))
        {
            return routeLifecycle.TryProgress(pending).Completed;
        }

        ProductionFacilityHandle facility = ResolveFacility(bill.buildingInstanceId);
        foreach (ProductionPreparedOutputRoutingLineSnapshot line in lines
                     .Where(value => value.RemainingQuantity > 0
                         && value.RemainingMassGrams > 0L))
        {
            if (!TrySelectPreparedRouteTarget(
                    bill,
                    facility,
                    line,
                    consumerLinksByItem,
                    out string targetDestinationId,
                    out Vector2Int targetPosition,
                    out int requestedQuantity,
                    out string selectedConsumerId))
            {
                continue;
            }

            int exactQuantity = routeLifecycle.ResolveExactQuantity(
                line,
                requestedQuantity);
            if (exactQuantity <= 0
                && targetDestinationId.Length > 0
                && HasCompatibleWarehouse(line.ItemId))
            {
                targetDestinationId = string.Empty;
                targetPosition = facility?.Position ?? default;
                exactQuantity = routeLifecycle.ResolveExactQuantity(
                    line,
                    line.RemainingQuantity);
                selectedConsumerId = string.Empty;
            }
            if (exactQuantity <= 0)
            {
                continue;
            }

            ProductionPreparedOutputRouteRequestSnapshot operation =
                preparedRouting.PrepareRoute(
                    line.BatchCommitId,
                    line.LineCommitId,
                    targetDestinationId,
                    targetPosition.x,
                    targetPosition.y,
                    exactQuantity);
            bool routed = routeLifecycle.TryProgress(operation).Completed;
            if (routed && !string.IsNullOrEmpty(selectedConsumerId))
            {
                selectedConsumerIds.Add(selectedConsumerId);
            }
            return routed;
        }

        return false;
    }

    private bool TrySelectPreparedRouteTarget(
        ProductionBillRecord bill,
        ProductionFacilityHandle facility,
        ProductionPreparedOutputRoutingLineSnapshot line,
        Dictionary<string, IReadOnlyList<ProductionConsumerLink>> consumerLinksByItem,
        out string targetDestinationId,
        out Vector2Int targetPosition,
        out int requestedQuantity,
        out string selectedConsumerId)
    {
        targetDestinationId = string.Empty;
        targetPosition = facility?.Position ?? default;
        requestedQuantity = 0;
        selectedConsumerId = string.Empty;

        List<RouteEvaluation> evaluations = BuildEvaluations(
            bill,
            line.ItemId, consumerLinksByItem);
        ProductionConsumerRoutePolicy selected =
            ProductionDistributionPlanner.SelectNext(
                bill.distributionMode,
                evaluations.Select(value => value.State));
        if (selected != null)
        {
            RouteEvaluation evaluation = evaluations.First(value =>
                string.Equals(
                    value.State.policy.consumerId,
                    selected.consumerId,
                    StringComparison.Ordinal));
            ProductionConsumerDemandTarget target = SelectTarget(evaluation);
            int shortage = Mathf.Max(
                0,
                evaluation.State.currentDemand
                    - evaluation.State.reservedQuantity);
            int targetCapacity = target == null
                ? 0
                : evaluation.State.stage
                    == ProductionDistributionStage.ActiveDemand
                    ? Mathf.Max(
                        0,
                        target.ReservationLimit - target.ReservedQuantity)
                    : shortage;
            int amount = Mathf.Min(
                line.RemainingQuantity,
                Mathf.Min(shortage, targetCapacity));
            if (target != null
                && amount > 0
                && !string.IsNullOrEmpty(target.DestinationId))
            {
                targetDestinationId = target.DestinationId;
                targetPosition = target.DestinationPosition;
                requestedQuantity = amount;
                selectedConsumerId = selected.consumerId;
                return true;
            }
        }

        if (!HasCompatibleWarehouse(line.ItemId))
        {
            return false;
        }

        requestedQuantity = line.RemainingQuantity;
        return requestedQuantity > 0;
    }

    private List<RouteEvaluation> BuildEvaluations(
        ProductionBillRecord bill,
        string itemId,
        Dictionary<string, IReadOnlyList<ProductionConsumerLink>> consumerLinksByItem = null)
    {
        IReadOnlyList<ProductionConsumerLink> links = GetConsumerLinks(itemId, consumerLinksByItem);
        Dictionary<string, ProductionConsumerLink> linksById = bill.routePolicies.Count > 1
            ? IndexConsumerLinks(links) : null;
        List<RouteEvaluation> result = new();
        List<ProductionConsumerDemandTarget> targetBuffer = null;
        foreach (ProductionConsumerRoutePolicy policy in bill.routePolicies)
        {
            if (!policy.enabled) continue;
            ProductionConsumerLink link = linksById == null || policy.consumerId == null
                ? FindLink(links, policy.consumerId)
                : linksById.TryGetValue(policy.consumerId, out var found) ? found : null;
            if (link == null)
            {
                continue;
            }
            List<ProductionConsumerDemandTarget> targets = CollectTargets(
                itemId,
                link, targetBuffer);
            ProductionConsumerRouteState state = BuildStateForItem(itemId, policy, link, targets,
                requireSelectable: true);
            if (state == null)
            {
                targetBuffer = targets;
                continue;
            }
            result.Add(new RouteEvaluation(state, targets));
            // The retained candidate owns its targets; only rejected buffers are reused.
            targetBuffer = null;
        }
        return result;
    }

    private ProductionConsumerRouteState BuildStateForItem(
        string itemId,
        ProductionConsumerRoutePolicy policy,
        ProductionConsumerLink link)
    {
        return link == null
            ? null
            : BuildStateForItem(
                itemId,
                policy,
                link,
                CollectTargets(itemId, link));
    }

    private static ProductionConsumerRouteState BuildStateForItem(
        string itemId,
        ProductionConsumerRoutePolicy policy,
        ProductionConsumerLink link,
        IReadOnlyList<ProductionConsumerDemandTarget> targets,
        bool requireSelectable = false)
    {
        var demand = SummarizeDemand(policy, targets);
        if (requireSelectable && !ProductionDistributionPlanner.IsCandidate(policy, demand.BlockedReason,
                demand.Desired, demand.Reserved, demand.Limit)) return null;
        return new ProductionConsumerRouteState
        {
            policy = policy.Clone(),
            kind = link.kind,
            displayName = string.IsNullOrWhiteSpace(link.displayName)
                ? link.consumerId
                : link.displayName,
            destinationId = demand.UsableCount == 1
                ? demand.FirstUsable.DestinationId
                : demand.UsableCount > 1
                    ? $"multiple:{demand.UsableCount}"
                    : string.Empty,
            currentDemand = demand.Desired,
            reservedQuantity = demand.Reserved,
            reservationLimit = demand.Limit,
            activeConsumerCount = demand.UsableCount,
            stage = demand.Stage,
            blockedReason = demand.BlockedReason
        };
    }

    private static (int Desired, int Reserved, int Limit, int UsableCount,
        ProductionConsumerDemandTarget FirstUsable,
        ProductionDistributionStage Stage, string BlockedReason) SummarizeDemand(
        ProductionConsumerRoutePolicy policy,
        IReadOnlyList<ProductionConsumerDemandTarget> targets)
    {
        int usableCount = 0;
        ProductionConsumerDemandTarget firstUsable = null;
        if (targets != null)
            for (int i = 0; i < targets.Count; i++)
                if (targets[i] != null && string.IsNullOrWhiteSpace(targets[i].BlockedReason))
                {
                    firstUsable ??= targets[i];
                    usableCount++;
                }
        int activeDemand = 0, reserved = 0, limit = 0;
        if (targets != null)
            for (int i = 0; i < targets.Count; i++)
            {
                ProductionConsumerDemandTarget target = targets[i];
                if (target == null || (usableCount > 0
                    && !string.IsNullOrWhiteSpace(target.BlockedReason)))
                    continue;
                checked
                {
                    activeDemand += target.DemandQuantity;
                    reserved += target.ReservedQuantity;
                    limit += target.ReservationLimit;
                }
            }
        int desired = activeDemand;
        ProductionDistributionStage stage =
            ProductionDistributionStage.ActiveDemand;
        if (desired <= reserved && policy.minimumReserve > reserved)
        {
            desired = policy.minimumReserve;
            stage = ProductionDistributionStage.MinimumReserve;
        }
        if (desired <= reserved && policy.targetStock > reserved)
        {
            desired = policy.targetStock;
            stage = ProductionDistributionStage.TargetStock;
        }
        limit = Mathf.Max(limit, desired);

        string blocked = string.Empty;
        if (!policy.enabled)
        {
            blocked = "route-disabled";
        }
        else if (targets == null || targets.Count == 0)
        {
            blocked = "inactive-consumer";
        }
        else if (usableCount == 0)
        {
            blocked = string.Join(
                ",",
                targets
                    .Select(target => target?.BlockedReason)
                    .Where(reason => !string.IsNullOrWhiteSpace(reason))
                    .Distinct(StringComparer.Ordinal));
        }
        else if (desired <= reserved)
        {
            blocked = "demand-satisfied";
        }
        else if (limit > 0 && reserved >= limit)
        {
            blocked = "reservation-cap-reached";
        }

        return (Mathf.Max(0, desired), Mathf.Max(0, reserved), Mathf.Max(0, limit),
            usableCount, firstUsable, stage, blocked);
    }

    private List<ProductionConsumerDemandTarget> CollectTargets(
        string itemId,
        ProductionConsumerLink link,
        List<ProductionConsumerDemandTarget> reusableTargets = null)
    {
        using var observation = (DemandMarkers.TryGetValue(link.kind, out var marker) ? marker : DemandMarker).Auto();
        List<ProductionConsumerDemandTarget> result = reusableTargets ?? new();
        result.Clear();
        bool matched = false;
        for (int index = 0; index < providers.Count; index++)
        {
            IProductionConsumerDemandProvider provider = providers[index];
            if (provider == null || !provider.Supports(link.kind)) continue;
            matched = true;
            provider.Collect(new ProductionConsumerDemandContext(itemId, link), result);
        }
        if (!matched)
        {
            result.Add(new ProductionConsumerDemandTarget
            {
                RuntimeConsumerId = link.consumerId,
                BlockedReason = "consumer-provider-unavailable"
            });
        }
        return result;
    }

    private static ProductionConsumerDemandTarget SelectTarget(
        RouteEvaluation evaluation)
    {
        if (evaluation == null)
        {
            return null;
        }
        return evaluation.Targets
            .Where(target => target != null
                && !target.RoutingOwnedExternally
                && string.IsNullOrWhiteSpace(target.BlockedReason)
                && (evaluation.State.stage
                        != ProductionDistributionStage.ActiveDemand
                    || target.ReservedQuantity < target.ReservationLimit))
            .OrderBy(target =>
                evaluation.State.stage == ProductionDistributionStage.ActiveDemand
                    ? target.ReservedQuantity >= target.DemandQuantity
                    : false)
            .ThenBy(target => target.ReservedQuantity)
            .ThenBy(target => target.RuntimeConsumerId, StringComparer.Ordinal)
            .FirstOrDefault();
    }

    private bool EnsurePolicies(
        ProductionBillRecord bill,
        ProductionRecipeSO recipe,
        Dictionary<string, IReadOnlyList<ProductionConsumerLink>> consumerLinksByItem)
    {
        using var observation = PolicyMarker.Auto();
        // 저장된 미지원 경로는 상태 조회에서 차단 이유를 표시하고 보존한다.
        bool changed = bill.RemoveRoutes(policy => policy == null) > 0;
        var existing = new HashSet<string>(StringComparer.Ordinal);
        foreach (ProductionConsumerRoutePolicy policy in bill.routePolicies)
            existing.Add(policy.consumerId);
        var supportByKind = new Dictionary<ProductionConsumerKind, bool>();
        List<string> missing = null;
        void Include(ProductionConsumerIdentity identity)
        {
            if (!identity.IsRealConsumer) return;
            if (!supportByKind.TryGetValue(identity.Kind, out bool supported))
            {
                supported = SupportsConsumerKind(identity.Kind);
                supportByKind.Add(identity.Kind, supported);
            }
            if (supported && existing.Add(identity.ConsumerId))
                (missing ??= new List<string>()).Add(identity.ConsumerId);
        }
        foreach (ProductionOutputDefinition output in recipe.Outputs)
        {
            if (output == null) continue;
            if (dependencies is IProductionConsumerIdentityQuery identityQuery)
            {
                var identities = identityQuery.GetConsumerIdentities(output.ItemId);
                for (int i = 0; i < identities.Count; i++) Include(identities[i]);
            }
            else
            {
                // Existing catalogs keep their detached-definition query contract.
                var links = GetConsumerLinks(output.ItemId, consumerLinksByItem);
                for (int i = 0; i < links.Count; i++) Include(new ProductionConsumerIdentity(links[i]));
            }
        }
        if (missing == null) return changed;
        missing.Sort(StringComparer.Ordinal);
        foreach (string consumerId in missing)
            bill.AddRoute(new ProductionConsumerRoutePolicy
            {
                consumerId = consumerId, enabled = true, priority = 50, weight = 1
            });
        changed = true;
        return changed;
    }

    private IReadOnlyList<ProductionConsumerRoutePolicy> GetEffectivePolicies(
        ProductionBillRecord bill,
        ProductionRecipeSO recipe)
    {
        if (bill.routePolicies.Count > 0)
        {
            return bill.routePolicies;
        }
        return GetSupportedConsumerLinks(recipe)
            .GroupBy(link => link.consumerId, StringComparer.Ordinal)
            .Select(group => new ProductionConsumerRoutePolicy
            {
                consumerId = group.Key,
                enabled = true,
                priority = 50,
                weight = 1
            })
            .ToArray();
    }

    private IEnumerable<ProductionConsumerLink> GetSupportedConsumerLinks(ProductionRecipeSO recipe,
        Dictionary<string, IReadOnlyList<ProductionConsumerLink>> consumerLinksByItem = null)
    {
        // Support remains live between queries; repeated links of one kind
        // share only this enumeration's read of the registered providers.
        var supportByKind = new Dictionary<ProductionConsumerKind, bool>();
        foreach (ProductionOutputDefinition output in recipe.Outputs)
        {
            if (output == null) continue;
            IReadOnlyList<ProductionConsumerLink> links = GetConsumerLinks(output.ItemId, consumerLinksByItem);
            foreach (ProductionConsumerLink link in links)
            {
                if (link == null || !link.IsRealConsumer) continue;
                if (!supportByKind.TryGetValue(link.kind, out bool supported))
                {
                    supported = SupportsConsumerKind(link.kind);
                    supportByKind.Add(link.kind, supported);
                }
                if (supported) yield return link;
            }
        }
    }

    private bool UpdateWaitingTimes(
        ProductionBillRecord bill,
        ProductionRecipeSO recipe,
        ISet<string> selected,
        float deltaTime,
        Dictionary<string, IReadOnlyList<ProductionConsumerLink>> consumerLinksByItem = null)
    {
        using var observation = WaitingMarker.Auto();
        bool changed = false;
        // Selection clears its bonus immediately between whole-second samples.
        if (deltaTime <= 0f)
        {
            if (selected.Count == 0) return false;
            foreach (ProductionConsumerRoutePolicy policy in bill.routePolicies)
            {
                if (!selected.Contains(policy.consumerId)) continue;
                float previous = policy.waitingSeconds;
                policy.waitingSeconds = 0f;
                changed |= !Mathf.Approximately(previous, 0f);
            }
            return changed;
        }
        using var demandSample = WaitingDemandMarker.Auto();
        // Waiting needs demand totals, not detached UI states and policy clones.
        var outputLinks = recipe.Outputs.Where(output => output != null)
            .Select(output =>
            {
                var links = GetConsumerLinks(output.ItemId, consumerLinksByItem);
                return (output.ItemId, Links: links, ById: IndexConsumerLinks(links));
            })
            .ToArray();
        var targetBuffer = new List<ProductionConsumerDemandTarget>();
        foreach (ProductionConsumerRoutePolicy policy in bill.routePolicies)
        {
            float previous = policy.waitingSeconds;
            if (selected.Contains(policy.consumerId))
            {
                policy.waitingSeconds = 0f;
            }
            else if (policy.enabled)
            {
                bool active = false;
                int desired = 0, reserved = 0;
                foreach (var output in outputLinks)
                {
                    ProductionConsumerLink link = policy.consumerId == null
                        ? FindLink(output.Links, null)
                        : output.ById.TryGetValue(policy.consumerId, out var found) ? found : null;
                    if (link == null)
                        continue;
                    var demand = SummarizeDemand(policy, CollectTargets(output.ItemId, link, targetBuffer));
                    checked
                    {
                        desired += demand.Desired;
                        reserved += demand.Reserved;
                    }
                    active |= string.IsNullOrWhiteSpace(demand.BlockedReason)
                        && demand.Desired > demand.Reserved;
                }
                if (active && desired > reserved)
                    policy.waitingSeconds = Mathf.Min(
                        86400f,
                        policy.waitingSeconds + Mathf.Max(0f, deltaTime));
            }
            if (!Mathf.Approximately(previous, policy.waitingSeconds))
            {
                changed = true;
            }
        }
        return changed;
    }

    private IReadOnlyList<ProductionConsumerLink> GetConsumerLinks(string itemId,
        Dictionary<string, IReadOnlyList<ProductionConsumerLink>> consumerLinksByItem)
    {
        if (consumerLinksByItem == null || itemId == null) return dependencies.GetConsumers(itemId);
        if (!consumerLinksByItem.TryGetValue(itemId, out var links))
        {
            links = dependencies.GetConsumers(itemId);
            consumerLinksByItem.Add(itemId, links);
        }
        return links;
    }

    private static ProductionConsumerLink FindLink(
        IReadOnlyList<ProductionConsumerLink> links, string consumerId)
    {
        return links.FirstOrDefault(link =>
            link != null
            && string.Equals(
                link.consumerId,
                consumerId,
                StringComparison.Ordinal));
    }

    private static Dictionary<string, ProductionConsumerLink> IndexConsumerLinks(
        IReadOnlyList<ProductionConsumerLink> links)
    {
        var result = new Dictionary<string, ProductionConsumerLink>(links.Count, StringComparer.Ordinal);
        foreach (var link in links)
            if (link != null && link.consumerId != null)
                result.TryAdd(link.consumerId, link);
        return result;
    }

    private ProductionFacilityHandle ResolveFacility(BuildingInstanceId id)
    {
        using var observation = FacilityMarker.Auto();
        return bridge.FindFacility(id);
    }

    private bool HasCompatibleWarehouse(string itemId)
    {
        return bridge.HasCompatibleWarehouse(itemId);
    }

    private sealed class RouteEvaluation
    {
        public RouteEvaluation(
            ProductionConsumerRouteState state,
            IReadOnlyList<ProductionConsumerDemandTarget> targets)
        {
            State = state;
            Targets = targets ?? Array.Empty<ProductionConsumerDemandTarget>();
        }

        public ProductionConsumerRouteState State { get; }
        public IReadOnlyList<ProductionConsumerDemandTarget> Targets { get; }
    }
}
