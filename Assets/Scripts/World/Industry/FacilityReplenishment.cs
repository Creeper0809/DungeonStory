using System;
using System.Collections.Generic;
using DungeonStory.World.Construction;
using DungeonStory.World.Inventory;

namespace DungeonStory.World.Industry
{
    // Owns replenishment policy and worker promises for one physical facility.
    internal sealed class FacilityReplenishment
    {
        private readonly FacilityNode node;
        private readonly FacilityRestocking owner;
        private Dictionary<RestockDemand, int> reservations;

        internal FacilityReplenishment(FacilityNode node, FacilityRestocking owner)
        {
            this.node = node;
            this.owner = owner;
        }

        private Dictionary<string, int> stockTargets;
        private Dictionary<string, StockLoad> featureRequirements;
        internal bool CanRequireStock(string source, StockLoad load, int capacity)
        {
            long total = load.TotalUnits;
            if (featureRequirements != null)
                foreach (var pair in featureRequirements) if (pair.Key != source) total += pair.Value.TotalUnits;
            return total <= capacity;
        }
        internal void RequireStock(string source, StockLoad load)
        {
            if (string.IsNullOrWhiteSpace(source)) throw new ArgumentException("Missing stock requirement owner.");
            featureRequirements ??= new Dictionary<string, StockLoad>(StringComparer.Ordinal);
            featureRequirements[source] = load;
            EnsureDemands();
            for (int i = 0; i < load.StackCount; i++)
            {
                var row = load.StackAt(i);
                if (!restockDemands.ContainsKey((row.item, StockUse.Usable))) AddRestockDemand(new ConstructionMaterial(row.item, 0));
            }
            RefreshRestockWork();
        }
        internal void ReleaseStock(string source)
        {
            if (featureRequirements != null && featureRequirements.Remove(source))
                foreach (var demand in restockDemands.Values)
                    owner.UpdateCandidate(demand, supplyPolicyChanged: node.Definition.OffersHauling);
        }
        private Dictionary<(string, StockUse), RestockDemand> restockDemands;
        private void EnsureDemands()
        {
            if (restockDemands != null) return;
            restockDemands = new Dictionary<(string, StockUse), RestockDemand>();
            node.StockContentsChanged += RefreshRestockWork;
        }
        internal int Reserved { get; private set; }
        internal bool TryGetRestockDemand(string item, out RestockDemand demand, StockUse use = StockUse.Usable)
        {
            demand = null;
            return restockDemands != null && restockDemands.TryGetValue((item, use), out demand);
        }
        internal int StockTarget(string item)
        {
            int target = stockTargets != null && stockTargets.TryGetValue(item, out int selected) ? selected :
                TryGetRestockDemand(item, out var demand) ? demand.DefaultTarget : 0;
            int needed = 0;
            if (featureRequirements != null)
                foreach (var load in featureRequirements.Values)
                    for (int i = 0; i < load.StackCount; i++)
                    { var row = load.StackAt(i); if (row.item == item) needed = checked(needed + row.units); }
            return Math.Max(target, needed);
        }
        internal void MergeLegacyTarget(string item, int target)
        {
            if (stockTargets != null && stockTargets.TryGetValue(item, out int previous)) target = Math.Max(target, previous);
            AssignTarget(item, target);
        }
        internal int IncomingByWorker(string item, StockUse use = StockUse.Usable) => TryGetRestockDemand(item, out var demand, use) ? demand.Reserved : 0;
        internal void CopyStockTargets(List<KeyValuePair<string, int>> destination)
        {
            destination.Clear();
            if (stockTargets != null)
                foreach (var pair in stockTargets) destination.Add(pair);
            if (restockDemands != null)
                foreach (var demand in restockDemands.Values)
                    if (demand.Use == StockUse.Usable && (stockTargets == null || !stockTargets.ContainsKey(demand.Item)))
                        destination.Add(new KeyValuePair<string, int>(demand.Item, demand.DefaultTarget));
        }
        internal bool TryRestoreTarget(string item, int target)
        {
            if (stockTargets != null && stockTargets.ContainsKey(item)) return false;
            AssignTarget(item, target);
            return true;
        }
        internal void AssignTarget(string item, int target)
        {
            stockTargets ??= new Dictionary<string, int>(StringComparer.Ordinal);
            int previous = StockTarget(item);
            stockTargets[item] = target;
            EnsureDemands();
            if (!restockDemands.ContainsKey((item, StockUse.Usable))) AddRestockDemand(new ConstructionMaterial(item, 0));
            if (target != previous && TryGetRestockDemand(item, out var demand))
                owner.UpdateCandidate(demand, supplyPolicyChanged: node.Definition.OffersHauling);
        }
        internal void Initialize()
        {
            bool servingCounter = node.Definition.IsRestaurantKitchen && !node.Definition.PreparesMeals;
            if (node.Definition.ReplenishmentTargets.Count == 0 && node.Definition.DisposalTargets.Count == 0 && !node.HasShelves && node.Definition.ItemServices.Count == 0 && !servingCounter) return;
            EnsureDemands();
            foreach (var row in node.Definition.ReplenishmentTargets)
                AddRestockDemand(row);
            // Stable destinations must exist before workforce pickup/delivery claims restore.
            if (servingCounter)
                foreach (var menu in node.Definition.Kitchen.Menus)
                    if (!restockDemands.ContainsKey((menu.Item, StockUse.Usable))) AddRestockDemand(new ConstructionMaterial(menu.Item, 0));
            foreach (var service in node.Definition.ItemServices)
                if (!restockDemands.ContainsKey((service.Item, StockUse.Usable))) AddRestockDemand(new ConstructionMaterial(service.Item, 1));
            foreach (var row in node.Definition.DisposalTargets)
                AddRestockDemand(row, StockUse.Disposal);
            foreach (var shelf in node.ShelfOffers)
                if (!restockDemands.ContainsKey((shelf.Item, StockUse.Usable))) AddRestockDemand(new ConstructionMaterial(shelf.Item, 0));
        }
        private void AddRestockDemand(ConstructionMaterial row, StockUse use = StockUse.Usable)
        {
            var demand = new RestockDemand(node, row, owner, this, use);
            restockDemands.Add((row.item, use), demand);
            if (node.Operational) owner.UpdateCandidate(demand); else demand.Detach();
        }
        internal void RetainIndependentDemand(string previous)
        {
            if (node.OffersItem(previous)) return;
            foreach (var rule in node.Definition.ItemServices) if (rule.Item == previous) return;
            // Other replenishment rows can serve a second capability on the same fixture.
            bool independentDemand = false;
            foreach (var row in node.Definition.ReplenishmentTargets)
                if (row.item == previous)
                {
                    bool authoredShelf = false;
                    foreach (var interaction in node.Definition.Interactions)
                        if (interaction.Kind == FacilityInteractionKind.Shelf && interaction.Item == previous) authoredShelf = true;
                    if (!authoredShelf) independentDemand = true;
                }
            if (!independentDemand)
            {
                restockDemands[(previous, StockUse.Usable)].Detach();
                restockDemands.Remove((previous, StockUse.Usable));
                stockTargets?.Remove(previous);
            }
        }
        internal void EnsureShelfDemand(string item)
        {
            EnsureDemands();
            if (!restockDemands.ContainsKey((item, StockUse.Usable))) AddRestockDemand(new ConstructionMaterial(item, 0));
        }
        internal bool AcceptsShipment(string item) => !node.HasShelves || item != null && restockDemands.ContainsKey((item, StockUse.Usable));
        internal int ReservedFor(RestockDemand demand) => reservations != null && reservations.TryGetValue(demand, out int units) ? units : 0;

        internal bool TryReserve(RestockDemand demand, int units, bool restoring)
        {
            if (units <= 0 || !demand.Live || units > (restoring ? node.Definition.Capacity - Reserved : demand.Available)) return false;
            ChangeReservation(demand, units);
            return true;
        }

        internal void Release(RestockDemand demand, int units)
        {
            if (units <= 0 || units > ReservedFor(demand))
                throw new InvalidOperationException("Invalid replenishment release: " + node.Id);
            ChangeReservation(demand, -units);
        }

        private void ChangeReservation(RestockDemand demand, int change)
        {
            int remaining = ReservedFor(demand) + change;
            if (remaining == 0) reservations.Remove(demand); else (reservations ??= new Dictionary<RestockDemand, int>())[demand] = remaining;
            Reserved += change;
            RefreshRestockWork();
        }

        private void RefreshRestockWork()
        {
            foreach (var demand in restockDemands.Values) owner.UpdateCandidate(demand);
        }

        internal void Detach()
        {
            if (restockDemands == null) return;
            node.StockContentsChanged -= RefreshRestockWork;
            foreach (var demand in restockDemands.Values) demand.Detach();
        }
        internal void Resume()
        {
            if(restockDemands==null)return;
            node.StockContentsChanged+=RefreshRestockWork;
            foreach(var demand in restockDemands.Values)demand.Resume();
        }
        internal void Reopen()
        {
            if (Reserved != 0) throw new InvalidOperationException("Cannot reopen held replenishment: " + node.Id);
            var targets = new List<KeyValuePair<string, int>>();
            CopyStockTargets(targets);
            restockDemands = null; reservations = null;
            Initialize();
            foreach (var target in targets) AssignTarget(target.Key, target.Value);
        }
    }
}
