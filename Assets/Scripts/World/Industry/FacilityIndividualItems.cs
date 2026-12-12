using System;
using DungeonStory.World.Inventory;

namespace DungeonStory.World.Industry
{
    public sealed partial class FacilitySimulation
    {
        public event Action<string, string, string, bool> ItemServiced
        { add => Facilities.ItemServiced += value; remove => Facilities.ItemServiced -= value; }
        public void BindIndividualItems(ItemInstances items) => Facilities.BindIndividualItems(items);
        public bool TryResolveIndividualPickup(string container, out string facility) => Facilities.TryResolveIndividualPickup(container, out facility);
        public void RestoreItemServiceClaims() => Facilities.RestoreItemServiceClaims();
        public void ValidateItemServiceClaims(SavedItemInstance[] saved) => Facilities.ValidateItemServiceClaims(saved);
    }
    public sealed partial class FacilitySystem
    {
        public System.Collections.Generic.IReadOnlyList<HeldItemServiceView> ReadHeldItemServices(string facility) =>
            TryGet(facility, out var node) && node.ItemService != null ? node.ItemService.ReadHolds() : Array.Empty<HeldItemServiceView>();
        public bool TryResumeItemService(string facility, string instance)
        {
            if (!TryGet(facility, out var node) || !node.Operational || node.ItemService?.Resume(instance) != true) return false;
            node.ProductionSupplyChanged();
            OperationChanged();
            return true;
        }
        internal void ValidateItemServiceClaims(SavedItemInstance[] saved)
        {
            foreach (var item in saved)
            {
                if (item.reservation?.StartsWith("item-service/", StringComparison.Ordinal) != true) continue;
                if (!byId.TryGetValue(item.reservation.Substring("item-service/".Length), out var node) ||
                    node.ItemService?.OwnsClaim(item.id, item.reservation) != true)
                    throw new ArgumentException("Item service reservation has no corresponding workpiece: " + item.id);
            }
        }
        internal event Action<string, string, string, bool> ItemServiced;
        internal void ReportItemService(string actor, string facility, string item, bool dismantled) => ItemServiced?.Invoke(actor, facility, item, dismantled);
        internal void RestoreItemServiceClaims()
        { foreach (var node in nodes) node.RestoreItemServiceClaims(); }
        private ItemInstances individualItems;
        internal bool TryResolveIndividualPickup(string container, out string facility)
        {
            if (IndividualContainerKey.TryReadFacility(container, out var id) && byId.TryGetValue(id, out var node) && node.Definition.OffersHauling)
            { facility = node.Id; return true; }
            facility = null; return false;
        }
        internal void BindIndividualItems(ItemInstances items)
        {
            if (items == null || individualItems != null || nodes.Count != 0) throw new InvalidOperationException("Bind physical item ownership before placing facilities.");
            individualItems = items;
        }
    }
    internal sealed partial class FacilityNode
    {
        internal void FinishedItemService(string actor, string item, bool dismantled) => owner.ReportItemService(actor, Id, item, dismantled);
        internal int SaleUnits(string item) => stock.ProductAvailable(item, Definition.MinimumSaleCondition);
        internal bool TransferSaleUnit(StockInventory.TransferPort destination, string item) => stock.Transfers.TryTransferProductTo(destination, item, 1, minimumCondition: Definition.MinimumSaleCondition);
        internal void RestoreItemServiceClaims() => production?.RestoreItemServiceClaims();
        internal ItemServiceWork ItemService { get; private set; }
        internal void RequireItemServiceStock(string source, StockLoad load)
        {
            if (!replenishment.CanRequireStock(source, load, stock.Capacity)) throw new InvalidOperationException("Item service materials exceed workstation capacity.");
            replenishment.RequireStock(source, load);
        }
        internal void ReleaseItemServiceStock(string source) => replenishment.ReleaseStock(source);
        internal void BindIndividualItems(ItemInstances items)
        {
            if (items == null) return;
            items.RegisterContainer(IndividualContainerKey.Facility(Id), stock);
            if (Definition.ItemServices.Count > 0) ItemService = new ItemServiceWork(this, exchange, items);
        }
    }
}
