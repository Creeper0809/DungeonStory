using System;
using DungeonStory.World.Hauling;
using DungeonStory.World.Inventory;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Construction
{
    internal sealed class ActivitySupplies : IActivitySupplies
    {
        private readonly ConstructionWorkforce workers;
        private readonly Predicate<string> ownsActivity;
        internal ActivitySupplies(ConstructionWorkforce workers, Predicate<string> ownsActivity)
        { this.workers = workers; this.ownsActivity = ownsActivity ?? throw new ArgumentNullException(nameof(ownsActivity)); }
        public int SourceCount => workers.System.Supplies.Count;
        public ActivitySupply ReadSource(int index)
        {
            var source = workers.System.Supplies[index];
            return new ActivitySupply(source.Id, new WorkplaceApproach(source.Id, 1, source.Cell, source.Shape), source);
        }
        public bool TryReadSource(string id, out ActivitySupply source)
        {
            source = default;
            if (!workers.System.TryGetSupply(id, out var stock)) return false;
            source = new ActivitySupply(stock.Id, new WorkplaceApproach(stock.Id, 1, stock.Cell, stock.Shape), stock);
            return true;
        }
        public int AvailableAt(string source, string item) => workers.System.TryGetSupply(source, out var stock) ? stock.Available(item) : 0;
        public bool TrySelectSource(string actor, System.Collections.Generic.IReadOnlyList<string> candidates, out int selected)
        {
            if (candidates == null) throw new ArgumentNullException(nameof(candidates));
            selected = -1;
            if (candidates.Count == 0 || !workers.TryGet(actor, out var worker) ||
                !(worker.CanYieldForCare || worker.CanYieldForSurvivalCare)) return false;
            var travel = workers.System.Travel;
            var routes = candidates.Count > 1 ? new WorkerNavigation.RouteQuery(travel.Navigation, worker.Navigation.Policy) : null;
            long best = long.MaxValue;
            for (int i = 0; i < candidates.Count; i++)
            {
                if (!workers.System.TryGetSupply(candidates[i], out _) || !travel.TryReadApproach(candidates[i], out var approach) ||
                    !worker.Navigation.TryPlanActivityFacility(travel, approach, false, out long cost, routeQuery: routes, costLimit: best)) continue;
                if (cost >= best) continue;
                selected = i; best = cost;
                if (best == 0) break;
            }
            return selected >= 0;
        }
        public int FreeUnits(string actor, string item) => workers.TryGet(actor, out var worker) ? worker.FreeCarryUnits(item) : 0;
        public int CarriedUnits(string actor, string item) => workers.TryGet(actor, out var worker) ? worker.Bag.Count(item) : 0;
        public bool TryPlanPickup(string actor, WorkplaceApproach pickup, WorkplaceApproach destination, long costLimit, out long cost)
        {
            cost = 0;
            if (!workers.TryGet(actor, out var worker) || !worker.CanYieldForCare ||
                !worker.Navigation.TryPlan(workers.System.Travel, worker.Cell, new WorkArea(pickup.Origin, pickup.Shape).WithBodyHeightSideApproaches(),
                    new WorkArea(destination.Origin, destination.Shape).WithBodyHeightSideApproaches(), out var inward, out var outward, costLimit: costLimit)) return false;
            cost = inward.Cost + outward.Cost; return true;
        }
        public bool Collect(string actor, PickupReservation pickup) => ownsActivity(actor) && workers.TryGet(actor, out var worker) && worker.CollectActivityPickup(pickup);
        public bool TryReserveCarried(string actor, string owner, string item, int units, out StockReservation reservation)
            => TryReserveCarried(actor, owner, item, units, StockUse.Usable, out reservation);
        public bool TryReserveCarried(string actor, string owner, string item, int units, StockUse use, out StockReservation reservation)
        {
            reservation = default;
            return ownsActivity(actor) && workers.TryGet(actor, out var worker) && worker.ReserveActivityCargo(owner, item, units, out reservation, use);
        }
    }
}
