using System;
using System.Collections.Generic;

namespace DungeonStory.World.Inventory
{
    // A pickup owns exact identities until collection or cancellation. After collection
    // the existing carrier's manifest owns the cargo, just like counted stock.
    public sealed class ProductPickup
    {
        private readonly ItemInstances items;
        internal readonly List<string> Ids = new();
        internal readonly string Source, Owner;
        internal readonly Predicate<ItemInstanceView> Filter;
        internal Predicate<ItemInstanceView> RetainedFilter;
        internal int RetainedUnits;
        private bool closed;
        internal string RestoreItem;
        internal int RestoreUnits;
        public bool FinishRestore() => !closed && items.ResumePickup(this);
        internal ProductPickup(ItemInstances items, string source, string owner, Predicate<ItemInstanceView> filter)
        { this.items = items; Source = source; Owner = owner; Filter = filter; }
        public bool IsUsable => !closed && items.PickupIsUsable(this);
        public bool TryExtend(string item, int units) => !closed && items.ExtendPickup(this, item, units);
        public bool Collect(StockInventory receiver, double capacityFactor = 1)
        {
            if (closed || !items.CollectPickup(this, receiver, capacityFactor)) return false;
            closed = true; return true;
        }
        public void Release()
        { if (closed) return; closed = true; items.ReleasePickup(this); }
    }
    public sealed partial class StockInventory
    {
        internal string IndividualContainer(ItemInstances owner) => ReferenceEquals(instanceOwner,owner) ? instanceContainer : null;
        public string HauledProduct { get; private set; }
        public int HauledUnits { get; private set; }
        private List<string> expiredHaul;
        public int FreshHauledUnits => HauledUnits - (expiredHaul?.Count ?? 0);
        internal void TrackExpiredHaul(string id) => (expiredHaul ??= new List<string>()).Add(id);
        internal void CompleteSpoiledDrop(string id)
        {
            expiredHaul.Remove(id);
            SetHaulLoad(HauledProduct, HauledUnits - 1);
        }
        public void DropExpiredHaul(string site, int x, int y)
        {
            while (expiredHaul is { Count: > 0 })
                if (!instanceOwner.TryDropExpiredHaul(expiredHaul[expiredHaul.Count - 1], instanceContainer, site, x, y)) break;
        }
        internal void SetHaulLoad(string item, int units)
        { HauledProduct = units == 0 ? null : item; HauledUnits = units; }
        public bool RestoreHaulLoad(string carrier,string item,int units,bool allowsPartial)
        {
            if (instanceOwner == null || units <= 0 || HauledUnits != 0 ||
                !instanceOwner.ReadHaulLoad(instanceContainer, carrier, item, out int count, out var spoiled) ||
                count < units || !allowsPartial && count - (spoiled?.Count ?? 0) != units) return false;
            expiredHaul = spoiled;
            SetHaulLoad(item,count); return true;
        }
        public bool IsIndividualProduct(string item) => instanceOwner?.IsIndividualProduct(item) == true;
        public int MatchingProductCount(string item, Predicate<ItemInstanceView> filter, bool availableOnly = true,
            Predicate<ItemInstanceView> retainedFilter = null, int retainedUnits = 0) =>
            instanceUnits == 0 ? 0 : instanceOwner.MatchingProducts(instanceContainer, item, filter, availableOnly, retainedFilter, retainedUnits);
        public bool TryReserveProductPickup(string owner, string item, int units,
            Predicate<ItemInstanceView> filter, out ProductPickup pickup, bool restoring = false,
            Predicate<ItemInstanceView> retainedFilter = null, int retainedUnits = 0)
        {
            pickup = null;
            if (instanceOwner == null || string.IsNullOrWhiteSpace(owner) || units <= 0) return false;
            var candidate = new ProductPickup(instanceOwner, instanceContainer, ItemInstances.HaulOwner(owner), filter)
                { RetainedFilter = retainedFilter, RetainedUnits = retainedUnits };
            if (restoring) { candidate.RestoreItem = item; candidate.RestoreUnits = units; }
            else if (!candidate.TryExtend(item, units)) return false;
            pickup = candidate; return true;
        }
    }
    public sealed partial class ItemInstances
    {
        internal static string HaulOwner(string actor) => "haul-product/" + actor;
        internal bool ReadHaulLoad(string container,string actor,string item,out int count,out List<string> spoiled)
        {
            count=0;
            spoiled=null;
            string owner=HaulOwner(actor);
            foreach(var e in entries.Values)
                if(e.ReservedBy==owner)
                {
                    if(e.Container!=container || e.Item!=item || e.Destination!=null)return false;
                    if (e.DisposalClaim) (spoiled ??= new List<string>()).Add(e.Id);
                    count++;
                }
            return count>0;
        }
        private bool IsCarriedHaul(Entry entry, StockInventory bag) =>
            bag.HauledProduct == entry.Item && bag.HauledUnits > 0 &&
            IndividualContainerKey.TryReadCharacter(entry.Container, out var actor) && entry.ReservedBy == HaulOwner(actor);
        internal bool TryDropExpiredHaul(string id, string container, string site, int x, int y) =>
            entries.TryGetValue(id, out var e) && e.Container == container && e.DisposalClaim &&
            e.Preservation?.Spoiled == true && Drop(e.Id, e.Claim, site, x, y, releaseHaul: true);
        internal bool ResumePickup(ProductPickup pickup)
        {
            if (pickup.RestoreUnits <= 0) return false;
            foreach (var e in entries.Values)
                if (e.ReservedBy == pickup.Owner)
                {
                    if (e.Container != pickup.Source || e.Item != pickup.RestoreItem || e.Destination != null || !MatchesPickup(e,pickup.Filter)) return false;
                    pickup.Ids.Add(e.Id);
                }
            if (pickup.Ids.Count != pickup.RestoreUnits) return false;
            pickup.RestoreUnits = 0;
            return true;
        }
        private bool MatchesPickup(Entry entry, Predicate<ItemInstanceView> filter) =>
            entry.Preservation?.Spoiled != true && (filter == null ? entry.Condition > 0 : filter(entry.View));
        private bool Retain(Entry entry, Predicate<ItemInstanceView> filter, ref int units)
        {
            if (units <= 0 || filter == null || !MatchesPickup(entry, filter)) return false;
            units--;
            return true;
        }
        internal int MatchingProducts(string container, string item, Predicate<ItemInstanceView> filter, bool availableOnly,
            Predicate<ItemInstanceView> retainedFilter, int retainedUnits)
        {
            int count = 0;
            foreach (var entry in entries.Values)
                if (entry.Container == container && entry.Item == item && (!availableOnly || entry.ReservedBy == null) &&
                    !Retain(entry, retainedFilter, ref retainedUnits) && MatchesPickup(entry, filter)) count++;
            return count;
        }
        internal bool ExtendPickup(ProductPickup pickup, string item, int units)
        {
            if (units <= 0 || !individual(item) || !containers.ContainsKey(pickup.Source)) return false;
            var selected = new List<Entry>();
            int retained = pickup.RetainedUnits;
            foreach (var entry in entries.Values)
            {
                if (entry.Container != pickup.Source || entry.Item != item || entry.ReservedBy != null || entry.Committing ||
                    Retain(entry, pickup.RetainedFilter, ref retained) || !MatchesPickup(entry, pickup.Filter)) continue;
                selected.Add(entry); if (selected.Count == units) break;
            }
            if (selected.Count != units) return false;
            foreach (var entry in selected)
            {
                entry.ReservedBy = pickup.Owner; entry.Claim = ++sequence;
                pickup.Ids.Add(entry.Id);
            }
            Revision++; containers[pickup.Source].InstanceReservationChanged();
            foreach (var entry in selected) Publish(entry);
            return true;
        }
        internal bool PickupIsUsable(ProductPickup pickup)
        {
            if (pickup.Ids.Count == 0) return false;
            foreach (var id in pickup.Ids)
                if (!entries.TryGetValue(id, out var entry) || entry.Container != pickup.Source || entry.ReservedBy != pickup.Owner ||
                    entry.Destination != null || !MatchesPickup(entry, pickup.Filter)) return false;
            return true;
        }
        internal bool CollectPickup(ProductPickup pickup, StockInventory receiver, double factor)
        {
            var destination = receiver?.IndividualContainer(this);
            if (!PickupIsUsable(pickup) || destination == null || destination == pickup.Source || receiver.HauledUnits != 0 ||
                !IndividualContainerKey.TryReadCharacter(destination, out var carrier) || pickup.Owner != HaulOwner(carrier)) return false;
            var allowance = receiver.RemainingLoad(factor);
            foreach (var id in pickup.Ids)
            {
                var entry = entries[id];
                if (!allowance.TryIncludeInstance(entry.Item) || entry.Preservation != null && !entry.Preservation.CanMove(receiver)) return false;
            }
            var sender = containers[pickup.Source];
            foreach (var id in pickup.Ids)
            {
                var entry = entries[id]; entry.Preservation?.Move(receiver);
                sender.DetachInstance(entry.Item); receiver.AttachInstance(entry.Item);
                entry.Container = destination;
            }
            receiver.SetHaulLoad(entries[pickup.Ids[0]].Item,pickup.Ids.Count);
            Revision++; sender.InstanceTransferred(receiver);
            foreach (var id in pickup.Ids) Publish(entries[id]);
            return true;
        }
        internal void ReleasePickup(ProductPickup pickup)
        {
            foreach (var id in pickup.Ids)
                if (entries.TryGetValue(id, out var entry) && entry.ReservedBy == pickup.Owner && entry.Container == pickup.Source)
                    Release(id, entry.Claim);
        }
        internal bool DeliverHaul(StockInventory sender, StockInventory receiver, string item, int units, Predicate<ItemInstanceView> filter)
        {
            string from = sender.IndividualContainer(this), to = receiver?.IndividualContainer(this);
            if (to == null || from == to || sender.HauledProduct != item || units <= 0 || units > sender.HauledUnits ||
                !IndividualContainerKey.TryReadCharacter(from,out var carrier) || receiver.FreeProductUnits(item)<units) return false;
            string owner=HaulOwner(carrier);
            var chosen=new List<Entry>(units);
            foreach(var e in entries.Values)
                if(e.Container==from && e.ReservedBy==owner && e.Item==item && (filter==null || filter(e.View)) &&
                    e.Preservation?.Spoiled!=true && (e.Preservation==null || e.Preservation.CanMove(receiver)))
                { chosen.Add(e);if(chosen.Count==units)break; }
            if(chosen.Count!=units)return false;
            foreach(var e in chosen)
            {
                e.Preservation?.Move(receiver);
                sender.DetachInstance(item);receiver.AttachInstance(item);
                e.Container=to;e.ReservedBy=null;e.Claim=0;
            }
            sender.SetHaulLoad(item,sender.HauledUnits-units);
            Revision++; sender.InstanceTransferred(receiver);
            foreach(var e in chosen)Publish(e);
            return true;
        }
    }
}
