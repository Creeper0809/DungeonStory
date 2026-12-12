using System;
using DungeonStory.World.Inventory;

namespace DungeonStory.World.Hauling
{
    // Construction can observe and reserve warehouse cargo and accept a carrier's physical delivery.
    // General deposits and withdrawals stay with the facility that owns the warehouse.
    public sealed class SupplyPickupAccess
    {
        private readonly StockInventory stock;
        private readonly bool acceptsLooseStorage;
        private readonly Func<bool> acceptsDeliveries;
        private readonly Func<string, StockUse, bool> permitsPickup;
        private bool Receiving => acceptsDeliveries == null || acceptsDeliveries();
        public bool AcceptsLooseStorage => acceptsLooseStorage && Receiving;
        public SupplyPickupAccess(StockInventory stock, bool acceptsLooseStorage = true, Func<bool> acceptsDeliveries = null,
            Func<string, StockUse, bool> permitsPickup = null)
        { this.stock = stock; this.acceptsLooseStorage = acceptsLooseStorage; this.acceptsDeliveries = acceptsDeliveries; this.permitsPickup = permitsPickup; }
        public InventorySnapshot Inventory => stock.Snapshot;
        public int Available(string item, StockUse use = StockUse.Usable) => permitsPickup?.Invoke(item, use) == false ? 0 : stock.Available(item, use);
        public int AvailableProducts(string item, Predicate<ItemInstanceView> filter, Predicate<ItemInstanceView> retained, int keep) =>
            permitsPickup?.Invoke(item, StockUse.Usable) == false ? 0 : stock.MatchingProductCount(item, filter, true, retained, keep);
        public bool CanAccept(string item, int units) => Receiving && (stock.IsIndividualProduct(item)
            ? units>0 && stock.FreeProductUnits(item)>=units : stock.CanAdd(item, units));
        public bool TryReserveProducts(string owner,string item,int units,Predicate<ItemInstanceView> filter,bool restoring,
            out PickupReservation ticket,out ProductPickup reservation,Predicate<ItemInstanceView> retained,int keep)
        {
            ticket=default;reservation=default;
            if (permitsPickup?.Invoke(item, StockUse.Usable) == false) return false;
            if(!stock.TryReserveProductPickup(owner,item,units,filter,out reservation,restoring,retained,keep))return false;
            ticket=StockPickups.PhysicalPickup(reservation);return true;
        }
        public int RemainingCapacity => Receiving ? stock.AvailableSpace : 0;
        public event Action Changed
        {
            add => stock.Changed += value;
            remove => stock.Changed -= value;
        }
        public bool TryReserve(string owner, string item, int units, out PickupReservation claim, StockUse use = StockUse.Usable)
        {
            claim = default;
            return permitsPickup?.Invoke(item, use) != false && stock.TryReservePickup(owner, item, units, out claim, use);
        }
        public bool AcceptFrom(StockInventory.TransferPort bag, string item, int units, StockUse use = StockUse.Usable) => Receiving &&
            (stock.IsIndividualProduct(item) ? use==StockUse.Usable && bag.TryDeliverHaul(stock.Transfers,item,units) :
            bag.TryTransferTo(stock.Transfers, item, units, use: use));
    }
}
