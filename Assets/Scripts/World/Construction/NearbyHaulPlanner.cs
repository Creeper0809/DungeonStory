using System.Collections.Generic;
using DungeonStory.World.Hauling;
using DungeonStory.World.Industry;
using DungeonStory.World.Inventory;
using DungeonStory.World.Navigation;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Construction
{
    internal readonly struct HaulWalk : IHaulWalk
    {
        private readonly NavigationService navigation;
        private readonly TraversalPolicy policy;

        internal HaulWalk(ConstructionWorker worker)
        {
            navigation = worker.Crew.System.Travel.Navigation;
            policy = worker.Navigation.Policy;
        }

        public int WalkCost => policy.WalkCost;
        public bool TryStepCost(CellCoord from, CellCoord to, out long cost) =>
            navigation.TryGetStepCost(new TraversalStep(from, to), policy, out cost);
    }

    [DungeonStory.World.Loading.PrepareOnWorldLoad(nameof(Fill))]
    internal static class NearbyHaulPlanner
    {
        private struct SupplyRoutes : IHaulRoutes<(PathResult pickup, PathResult outward)>
        {
            private readonly ConstructionWorker worker;
            private readonly WorkArea destination;
            private readonly string destinationId;
            private readonly string item;
            private readonly bool replenishing;
            private readonly StockUse use;
            private readonly IFilteredProductDestination productDestination;
            private readonly IWorkSupplyDirectory collections;
            private WorkerNavigation.RouteQuery routes;
            private int routedSources;
            private long bestCost;
            private double bestCostPerUnit;

            internal SupplyRoutes(ConstructionWorker worker, IWorkDeliveryDestination endpoint, WorkArea destination, string item, long costLimit)
            {
                this.worker = worker;
                routes = worker.Navigation.SelectionRoutes; routedSources = 0; bestCost = costLimit;
                bestCostPerUnit = double.PositiveInfinity;
                this.destination = destination;
                destinationId = endpoint.Id;
                this.item = item;
                productDestination = worker.CarriesIndividualKind(item) ? endpoint as IFilteredProductDestination : null;
                replenishing = endpoint.IsResupply;
                use = endpoint.Use;
                collections = use == StockUse.Usable && replenishing &&
                    worker.Crew.System.TryGetSupply(endpoint.Id, out var store) && store.AcceptsLooseStorage
                    ? worker.Crew.System.CollectionSources : null;
            }

            public int Count => use == StockUse.Disposal ? worker.Crew.System.WasteSourceCount :
                worker.Crew.System.Supplies.Count + worker.Crew.System.Ground.Piles.Count + (collections?.CountFor(item) ?? 0);
            internal IWorkStockSource Source(int index)
            {
                var system = worker.Crew.System;
                if (use == StockUse.Disposal) return system.ReadWasteSource(index);
                if (index < system.Supplies.Count) return system.Supplies[index];
                index -= system.Supplies.Count;
                if (index < system.Ground.Piles.Count) return system.Ground.Piles[index];
                return collections.Read(index - system.Ground.Piles.Count);
            }
            public int Available(int index)
            {
                var source = Source(index);
                if (source == null || source.Id == destinationId) return 0;
                if (productDestination != null)
                    return source is ConstructionSupply supply
                        ? supply.AvailableProducts(worker.Crew.System, destinationId, item, productDestination.ProductFilter) : 0;
                return AvailableStock(worker.Crew.System, source, destinationId, item, replenishing, use);
            }

            public bool TryRoute(int index, int units, out (PathResult pickup, PathResult outward) route, out long cost)
            {
                if (++routedSources == 2 && routes == null) routes = new WorkerNavigation.RouteQuery(worker.Crew.System.Travel.Navigation, worker.Navigation.Policy);
                double bound = bestCostPerUnit * units;
                long costLimit = replenishing && bound < bestCost ? (long)System.Math.Ceiling(bound) : bestCost;
                if (worker.Navigation.TryPlan(worker.Crew.System.Travel, worker.Cell, Source(index).Area, destination,
                    out var pickup, out var outward, routeQuery: routes, costLimit: costLimit))
                {
                    route = (pickup, outward);
                    cost = pickup.Cost + outward.Cost;
                    if (replenishing) bestCostPerUnit = System.Math.Min(bestCostPerUnit, (double)System.Math.Max(1, cost) / units);
                    else bestCost = cost;
                    return true;
                }
                route = default;
                cost = 0;
                return false;
            }
        }

        private struct StorageRoutes : IHaulRoutes<PathResult>
        {
            private readonly ConstructionWorker worker;
            private readonly string item;
            private readonly WorkArea? pickup;
            private WorkerNavigation.RouteQuery routes;
            private int routedStores;
            private long bestCost;

            internal StorageRoutes(ConstructionWorker worker, string item, WorkArea? pickup, long costLimit)
            {
                this.worker = worker;
                this.item = item;
                this.pickup = pickup;
                routes = worker.Navigation.SelectionRoutes;
                routedStores = 0;
                bestCost = costLimit;
            }

            public int Count => worker.Crew.System.Supplies.Count;
            public int Available(int index)
            {
                var store = worker.Crew.System.Supplies[index];
                return store.AcceptsLooseStorage ? worker.Crew.FreeReturnSpace(store, worker) : 0;
            }

            public bool TryRoute(int index, int units, out PathResult approach, out long cost)
            {
                var system = worker.Crew.System;
                var store = system.Supplies[index];
                if (store.CanAccept(item, units))
                {
                    // A unique receiving candidate keeps the existing targeted search.
                    // Repeated candidates share the same directed departure trees.
                    if (++routedStores == 2 && routes == null) routes = new WorkerNavigation.RouteQuery(system.Travel.Navigation, worker.Navigation.Policy);
                    if (worker.Navigation.TryPlan(system.Travel, worker.Cell,
                        pickup ?? store.Area, pickup.HasValue ? store.Area : (WorkArea?)null, out approach, out var onward,
                        routeQuery: routes, costLimit: bestCost))
                    {
                        cost = approach.Cost + (onward?.Cost ?? 0);
                        bestCost = cost;
                        return true;
                    }
                }
                approach = null;
                cost = 0;
                return false;
            }
        }

        internal static bool TryFindStore(ConstructionWorker worker, string item, int limit, WorkArea? pickup, HaulRouteOrder order,
            out ConstructionSupply store, out PathResult approach, out int units, long costLimit = long.MaxValue)
        {
            int index = HaulPlanner.SelectRoute(new StorageRoutes(worker, item, pickup, costLimit), limit, order, out approach, out units);
            store = index >= 0 ? worker.Crew.System.Supplies[index] : null;
            return store != null;
        }

        private static int AvailableStock(ConstructionSystem system, IWorkStockSource source, string destinationId, string item, bool replenishing, StockUse use = StockUse.Usable)
        {
            int stock = source.Available(item, use);
            if (use != StockUse.Usable || !replenishing || stock <= 0) return stock;
            bool destinationStorage = system.TryGetSupply(destinationId, out var destination) && destination.AcceptsLooseStorage;
            if (source is ConstructionSupply supply)
            {
                // Dispatch storage buffers supplies for consumers. Its refill target must not
                // prevent those consumers from using the unreserved physical stock.
                if (supply.AcceptsLooseStorage && !destinationStorage) return stock;
            }
            stock -= system.Restocking.RetainedStock(source.Id, item);
            return stock;
        }

        internal static bool TryFindSupply(ConstructionWorker worker, IWorkDeliveryDestination endpoint, WorkArea area,
            string item, int limit, out IWorkStockSource source, out (PathResult pickup, PathResult outward) route, out int units,
            long costLimit = long.MaxValue)
        {
            var options = new SupplyRoutes(worker, endpoint, area, item, costLimit);
            if (endpoint is IPreferredPickup preferred && preferred.SourceId is string origin)
            {
                var supplies = worker.Crew.System.Supplies;
                for (int i = 0; i < supplies.Count; i++)
                {
                    if (supplies[i].Id != origin) continue;
                    units = System.Math.Min(limit, options.Available(i));
                    if (units > 0)
                    {
                        if (options.TryRoute(i, units, out route, out _))
                        {
                            source = supplies[i];
                            return true;
                        }
                        // Defer until this source is reachable instead of spending a spare elsewhere.
                        source = null;
                        units = 0;
                        return false;
                    }
                    break;
                }
            }
            var order = endpoint.IsResupply ? HaulRouteOrder.LowestCostPerUnit : HaulRouteOrder.FirstReachable;
            int index = HaulPlanner.SelectRoute(options, limit, order, out route, out units);
            source = index >= 0 ? options.Source(index) : null;
            return source != null;
        }

        internal static void Fill(ConstructionWorker worker, IWorkStockSource source, PathResult outward,
            bool sameDestinationOnly)
        {
            var remaining = worker.CarryLoad();
            if (!remaining.TryInclude(worker.Item, worker.Units) || remaining.Full || source.Inventory.Total == 0) return;
            var stand = outward.Steps.Count == 0 ? outward.Start : outward.Steps[outward.Steps.Count - 1].To;
            var stops = new FacilityStops(worker, source, remaining, sameDestinationOnly);
            HaulPlanner.FillNearby<HaulWalk, FacilityStops, int>(new HaulWalk(worker), stand, outward.Cost, int.MaxValue, ref stops);
        }

        [DungeonStory.World.Loading.PrepareOnWorldLoad(nameof(Inspect))]
        private struct FacilityStops : INearbyHaulStops<int>
        {
            private readonly ConstructionWorker worker;
            private readonly IWorkStockSource source;
            private readonly InventorySnapshot stock;
            private readonly bool sameDestinationOnly;
            private readonly InventoryAllowance emptyBag;
            private InventoryAllowance remaining;

            internal FacilityStops(ConstructionWorker worker, IWorkStockSource source, InventoryAllowance remaining, bool sameDestinationOnly)
            {
                this.worker = worker;
                this.source = source;
                stock = source.Inventory;
                this.sameDestinationOnly = sameDestinationOnly;
                emptyBag = worker.CarryLoad(emptyBag: true);
                this.remaining = remaining;
            }

            public void Inspect(CellCoord stand, ref NearbyHaulChoice<int> choice)
            {
                if (remaining.Full) return;
                var crew = worker.Crew;
                var world = crew.System.Travel;
                foreach (var side in WorkArea.Sides)
                {
                    var target = new CellCoord(stand.X + side.X, stand.Y + side.Y);
                    if (!world.Contains(target)) continue;
                    var placements = world.GetPlacements(target);
                    for (int i = 0; i < placements.Count; i++)
                    {
                        string id = placements[i].Id;
                        if (id == source.Id || sameDestinationOnly && id != worker.SiteId) continue;
                        for (int j = 0; j < stock.StackCount; j++)
                        {
                            var item = stock.GetStack(j).Item;
                            var offer = crew.System.FindDeliveryAt(id, item, worker.DeliveryUse);
                            if (offer.HasValue && offer.Value.Destination.Area.CanInteract(world.Navigation, worker.Navigation.Policy, stand))
                                Offer(id, item, offer.Value.Available, offer.Value.Destination.IsResupply, ref choice);
                        }
                    }
                }
            }

            private void Offer(string id, string item, int need, bool replenishing, ref NearbyHaulChoice<int> choice)
            {
                if (need <= 0 || worker.HasDeliveryLine(id, item)) return;
                int available = AvailableStock(worker.Crew.System, source, id, item, replenishing, worker.DeliveryUse);
                choice.OfferPickup(id, item, need, available, remaining, emptyBag);
            }

            public bool TryTake(string id, string item, int units)
            {
                var next = remaining;
                if (!next.TryInclude(item, units) || !worker.TryAddDeliveryLine(id, item, units)) return false;
                remaining = next;
                return true;
            }
        }
    }
}
