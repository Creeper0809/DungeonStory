using DungeonStory.World.Inventory;
using System;
using DungeonStory.World.Hauling;
using System.Collections.Generic;
using DungeonStory.World.Industry;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Construction
{
    internal sealed partial class ConstructionSupply : IWorkStockSource
    {
        public string Id { get; }
        public CellCoord Cell { get; }
        internal WorkArea Area { get; }
        internal Footprint Shape { get; }
        WorkArea IWorkStockSource.Area => Area;
        private readonly StockInventory pile;
        private readonly SupplyPickupAccess pickup;
        public InventorySnapshot Inventory => pickup.Inventory;
        internal int Available(string item, StockUse use = StockUse.Usable) => pickup.Available(item, use);
        int IWorkStockSource.Available(string item, StockUse use) => Available(item, use);
        private (Predicate<ItemInstanceView> filter, int units) RetainedProducts(ConstructionSystem system, string destination, string item)
        {
            if (AcceptsLooseStorage && !(system.TryGetSupply(destination, out var store) && store.AcceptsLooseStorage))
                return default;
            int keep = system.Restocking.RetainedStock(Id, item);
            return keep > 0 && system.Restocking.FindOffer(Id, item)?.Destination is IFilteredProductDestination local
                ? (local.ProductFilter, keep) : default;
        }
        internal int AvailableProducts(ConstructionSystem system, string destination, string item, Predicate<ItemInstanceView> filter)
        {
            var retained = RetainedProducts(system, destination, item);
            return pickup.AvailableProducts(item, filter, retained.filter, retained.units);
        }
        internal sealed class ProductSource : IHaulSource<PickupReservation>
        {
            private readonly SupplyPickupAccess source;
            private readonly Predicate<ItemInstanceView> filter;
            private readonly bool restoring;
            private readonly (Predicate<ItemInstanceView> filter, int units) retained;
            internal ProductPickup Ticket { get; private set; }
            internal ProductSource(ConstructionSupply stock, IFilteredProductDestination destination, bool restoring,
                ConstructionSystem system, string destinationId, string item)
            {
                source = stock.pickup; filter = destination.ProductFilter; this.restoring = restoring;
                retained = restoring ? default : stock.RetainedProducts(system, destinationId, item);
            }
            public bool TryReserve(string carrier,string item,int units,out PickupReservation ticket,StockUse use=StockUse.Usable)
            {
                ticket=default;
                if(use!=StockUse.Usable || !source.TryReserveProducts(carrier,item,units,filter,restoring,out ticket,out var physical,retained.filter,retained.units))return false;
                Ticket=physical;return true;
            }
        }
        internal bool TryBorrowTool(string owner, string item, out PickupReservation claim) =>
            pickup.TryReserveProducts(owner, item, 1, v => v.Condition > 0, false, out claim, out _, null, 0);
        internal bool CanAccept(string item, int units) => pickup.CanAccept(item, units);
        internal bool AcceptsLooseStorage => pickup.AcceptsLooseStorage;
        internal int RemainingCapacity => pickup.RemainingCapacity;
        internal bool IsStockpile => pile != null;
        internal SavedStockLot[] CaptureFood() => pile?.CaptureLots() ?? Array.Empty<SavedStockLot>();
        internal ConstructionSupply(string id, CellCoord cell, SupplyPickupAccess pickup, Footprint shape)
        { Id = id; Cell = cell; Shape = shape; Area = new WorkArea(cell, shape).WithBodyHeightSideApproaches(); this.pickup = pickup; }
        internal ConstructionSupply(string id, CellCoord cell, StockInventory pile)
            : this(id, cell, new SupplyPickupAccess(pile), ConstructionSystem.StockpileShape) { this.pile = pile; }

        internal event Action Changed
        {
            add => pickup.Changed += value;
            remove => pickup.Changed -= value;
        }
        internal bool TryReserve(string owner, string item, int units, out PickupReservation reservation) =>
            pickup.TryReserve(owner, item, units, out reservation);
        bool IHaulSource<PickupReservation>.TryReserve(string owner, string item, int units, out PickupReservation ticket, StockUse use) =>
            pickup.TryReserve(owner, item, units, out ticket, use);
        internal bool AcceptFrom(StockInventory.TransferPort bag, string item, int units) => pickup.AcceptFrom(bag, item, units);
        internal bool TryDeposit(string item, int units) => pile != null && pile.TryAdd(item, units);
        internal bool TryWithdraw(string item, int units) => pile != null && pile.TryTake(item, units);
    }
}
