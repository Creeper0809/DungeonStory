using DungeonStory.World.Inventory;
using System;
using DungeonStory.World.Hauling;
using System.Collections.Generic;
using DungeonStory.World.Construction;

namespace DungeonStory.World.Industry
{
    // A worker keeps this handle for the commissioned instance that accepted its delivery.
    [DungeonStory.World.Loading.PrepareOnWorldLoad(nameof(Remaining))]
    public sealed class RestockDemand : IWorkDeliveryDestination, IFilteredProductDestination, IPreferredPickup
    {
        private readonly FacilityNode node;
        private readonly FacilityRestocking owner;
        private readonly FacilityReplenishment replenishment;
        public string Item { get; }
        public WorkArea Area { get; }
        internal int DefaultTarget { get; }
        public StockUse Use { get; }
        public Predicate<ItemInstanceView> ProductFilter { get; }
        private bool MatchesProduct(ItemInstanceView item)
        {
            if (node.OffersItem(Item)) return item.Condition > 0 && item.Condition >= node.Definition.MinimumSaleCondition;
            bool handles = false;
            foreach (var rule in node.Definition.ItemServices)
                if (rule.Item == Item) { handles = true; if (item.Condition < rule.BelowCondition) return true; }
            return !handles && item.Condition > 0;
        }
        public int KeepInStock => Use == StockUse.Disposal ? DefaultTarget : node.StockTarget(Item);
        // Available stock already excludes the units physically held by installed attachments.
        internal int RetainedAvailable => Math.Max(0, KeepInStock - node.InstalledUnits(Item));
        string IPreferredPickup.SourceId => Use == StockUse.Usable ? node.PreferredPickup(Item) : null;
        internal int Reserved => replenishment.ReservedFor(this);
        internal bool Listed { get; set; }
        internal bool Live { get; private set; } = true;

        internal RestockDemand(FacilityNode node, ConstructionMaterial row, FacilityRestocking owner, FacilityReplenishment replenishment, StockUse use = StockUse.Usable)
        {
            this.node = node;
            this.owner = owner;
            this.replenishment = replenishment;
            Use = use;
            Item = row.item;
            ProductFilter = MatchesProduct;
            DefaultTarget = row.units;
            Area = new WorkArea(node.Cell, node.Definition.ShapeAt(node.Rotation)).WithBodyHeightSideApproaches();
        }

        internal bool CanOfferWork => Live && KeepInStock - (Use == StockUse.Usable ? node.UsableItemCount(Item) : 0) > Reserved &&
            node.FreeStockSpace > node.RestockReserved;

        public int Available => Remaining(0);
        internal DeliveryWorkOffer WorkOffer
        {
            get
            {
                int available = Available;
                return new DeliveryWorkOffer(this, Item, available,
                    KeepInStock > 0 ? (double)available / KeepInStock : 0);
            }
        }
        public int Receivable(int ownUnits) => Remaining(Math.Min(ownUnits, Reserved));
        // Only stable inputs belong in the cached list. Hauling checks live return cargo before reserving.
        internal int PotentialDemand => Remaining(0, includeReturns: false);

        private int Remaining(int ownUnits, bool includeReturns = true) => !Live ? 0 :
            owner.UnclaimedTarget(node, Item, ownUnits, includeReturns, Use);

        public const string DeliveryKind = "replenishment";
        internal const string DisposalKind = "disposal";
        string IWorkDeliveryDestination.DeliveryKind => Use == StockUse.Disposal ? DisposalKind : DeliveryKind;
        bool IWorkDeliveryDestination.IsResupply => true;
        void IWorkDeliveryDestination.HandoffCompleted(string carrier, int units)
        {
            if (Use == StockUse.Disposal) owner.ReportDisposal(carrier, node.Id, Item, units);
        }
        int IWorkDeliveryDestination.Receivable(string item, int reservedUnits) => item == Item ? Receivable(reservedUnits) : 0;
        int IWorkDeliveryDestination.DeliverReserved(StockInventory.TransferPort bag, string item, int reservedUnits) =>
            item == Item ? DeliverReserved(bag, reservedUnits) : 0;
        string IHaulDestination.Id => node.Id;
        bool IHaulDestination.TryReserve(string item, int units, bool restoring) =>
            item == Item && (restoring ? TryRestoreReservation(units) : TryReserve(units));
        void IHaulDestination.Release(string item, int units) => Release(units);

        private bool TryReserve(int units) => replenishment.TryReserve(this, units, restoring: false);

        // A resumed promise may exceed a subsequently lowered target or deposited stock.
        private bool TryRestoreReservation(int units) => replenishment.TryReserve(this, units, restoring: true);

        private void Release(int units) => replenishment.Release(this, units);

        public int DeliverReserved(StockInventory.TransferPort bag, int ownUnits)
        {
            int units = Math.Min(ownUnits, Receivable(ownUnits));
            return units > 0 && units <= Reserved && node.AcceptDelivery(bag, Item, units, Use, ProductFilter) ? units : 0;
        }

        internal void Resume()
        {Live=true;owner.UpdateCandidate(this);}
        internal void Detach()
        {
            Live = false;
            owner.UpdateCandidate(this);
        }
    }

    [DungeonStory.World.Loading.PrepareOnWorldLoad(nameof(Demands))]
    public sealed class FacilityRestocking : IReplenishmentWork
    {
        private readonly FacilitySystem facilities;
        private readonly MaterialTransport transport;
        private readonly List<RestockDemand> candidates = new();
        private readonly List<RestockDemand> available = new();
        private readonly IReadOnlyList<RestockDemand> availableView;
        private bool dirty;
        public event Action Changed;

        internal FacilityRestocking(FacilitySystem facilities, MaterialTransport transport)
        {
            this.facilities = facilities;
            this.transport = transport;
            availableView = available.AsReadOnly();
        }

        public IReadOnlyList<RestockDemand> Demands
        {
            get
            {
                if (!dirty) return availableView;
                available.Clear();
                foreach (var candidate in candidates)
                    if (candidate.PotentialDemand > 0) available.Add(candidate);
                dirty = false;
                return availableView;
            }
        }

        private static readonly IReadOnlyList<(string kind, StockUse use)> deliveryKinds = Array.AsReadOnly(new[]
        { (RestockDemand.DeliveryKind, StockUse.Usable), (RestockDemand.DisposalKind, StockUse.Disposal) });
        IReadOnlyList<(string kind, StockUse use)> IReplenishmentWork.DeliveryKinds => deliveryKinds;
        internal event Action<string, string, string, int> Disposed;
        internal void ReportDisposal(string carrier, string facility, string item, int units) => Disposed?.Invoke(carrier, facility, item, units);
        int IReplenishmentWork.DemandCount => Demands.Count;
        DeliveryWorkOffer IReplenishmentWork.ReadDemand(int index)
        {
            var demand = Demands[index];
            return demand.WorkOffer;
        }
        DeliveryWorkOffer? IReplenishmentWork.FindOffer(string id, string item, StockUse use) =>
            TryGet(id, item, out var demand, use) ? demand.WorkOffer : (DeliveryWorkOffer?)null;
        int IReplenishmentWork.RetainedStock(string id, string item) =>
            TryGet(id, item, out var demand) ? demand.RetainedAvailable : 0;

        public bool TryGet(string facilityId, string item, out RestockDemand demand, StockUse use = StockUse.Usable)
        {
            demand = null;
            return item != null && facilities.TryGet(facilityId, out var node) && node.TryGetRestockDemand(item, out demand, use);
        }

        internal void UpdateCandidate(RestockDemand demand, bool supplyPolicyChanged = false)
        {
            facilities.InvalidateProductionSupply();
            bool needed = demand.CanOfferWork;
            if (!needed && !demand.Listed && !supplyPolicyChanged) return;
            if (needed != demand.Listed)
            {
                if (needed) candidates.Add(demand); else candidates.Remove(demand);
                demand.Listed = needed;
            }
            dirty = true;
            Changed?.Invoke();
        }

        // Cargo in a belt, a restock promise and a returning worker all compete for the same physical slots.
        // Construction owns worker stages and bags. Read those live instead of saving a second reservation.
        private Func<string, string, string, (long matching, long total)> returningLoads;

        public void BindReturningLoads(Func<string, string, string, (long matching, long total)> readLoads)
        {
            if (returningLoads != null) throw new InvalidOperationException("Return cargo already bound.");
            returningLoads = readLoads ?? throw new ArgumentNullException(nameof(readLoads));
        }

        internal bool CanDispatch(FacilityNode node, string item, bool targeted)
        {
            if (targeted) return UnclaimedTarget(node, item) > 0;
            long workers = node.RestockReserved;
            if (node.Definition.OffersHauling && returningLoads != null)
                workers += returningLoads(node.Id, null, null).total;
            if (workers == 0) return true; // Undirected belts may buffer cargo while a destination is full.
            transport.ReadIncoming(node, item, out _, out long inTransit);
            return node.FreeStockSpace > workers + inTransit;
        }

        internal (long matching,long total) ReturnIncoming(FacilityNode node,string item,string exceptWorker=null) =>
            node.Definition.OffersHauling && returningLoads!=null?returningLoads(node.Id,item,exceptWorker):default;
        internal (long matching, long total) Incoming(FacilityNode node, string item, string exceptWorker = null,
            bool includeReturns = true)
        {
            transport.ReadIncoming(node, item, out long matching, out long total);
            if (includeReturns && node.Definition.OffersHauling && returningLoads != null)
            {
                var returning = ReturnIncoming(node,item,exceptWorker);
                matching += returning.matching;
                total += returning.total;
            }
            return (matching + (item == null ? 0 : node.IncomingByWorker(item)), total + node.RestockReserved);
        }

        internal int UnclaimedTarget(FacilityNode node, string item, int ownUnits = 0, bool includeReturns = true, StockUse use = StockUse.Usable)
        {
            long wanted;
            if (use == StockUse.Disposal)
            {
                if (!node.TryGetRestockDemand(item, out var demand, use)) return 0;
                wanted = demand.KeepInStock;
            }
            else wanted = node.StockTarget(item) - node.UsableItemCount(item);
            long space = node.FreeStockSpace;
            if (wanted <= 0 || space <= 0) return 0;
            var incoming = Incoming(node, item, includeReturns: includeReturns);
            if (use == StockUse.Disposal) incoming.matching = node.IncomingByWorker(item, use);
            return (int)Math.Max(0, Math.Min(wanted - incoming.matching + ownUnits, space - incoming.total + ownUnits));
        }

        public int FreeReturnSpace(string storeId, int remainingCapacity, string exceptWorker)
        {
            long arriving = facilities.TryGet(storeId, out var node) && node.Definition.OffersHauling
                ? Incoming(node, null, exceptWorker).total
                : returningLoads(storeId, null, exceptWorker).total;
            return (int)Math.Max(0, remainingCapacity - arriving);
        }

        internal void BeltCargoChanged()
        {
            if (candidates.Count == 0) return;
            dirty = true;
            Changed?.Invoke();
        }
    }
}
