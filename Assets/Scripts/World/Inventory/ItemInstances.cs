using System;
using System.Collections.Generic;

namespace DungeonStory.World.Inventory
{
    public readonly struct ItemInstanceView
    {
        public string Id { get; }
        public string Item { get; }
        public string Container { get; }
        public double Condition { get; }
        public bool Reserved { get; }
        public bool Spoiled { get; }
        public double Preservation { get; }
        public double PreservationSeconds { get; }
        internal ItemInstanceView(string id, string item, string container, double condition, bool reserved, IndividualPreservation life)
        { Id = id; Item = item; Container = container; Condition = condition; Reserved = reserved;
            Spoiled = life?.Spoiled == true; Preservation = life?.Fraction ?? 1; PreservationSeconds = life?.Seconds ?? double.PositiveInfinity; }
    }
    [Serializable] public sealed class SavedItemInstance
    {
        public string id, item, container, reservation, destination;
        public double condition;
        public bool hasPreservation, spoiled, disposalClaim;
        public double preservationRemaining;
    }

    public interface IItemInstancesQuery
    {
        long Revision { get; }
        bool TryRead(string id, out ItemInstanceView view);
        void Collect(string container, List<ItemInstanceView> output);
    }
    // Exactly one record owns a physical identity, independent of NPC role and world location.
    public sealed partial class ItemInstances : IItemInstancesQuery
    {
        private sealed class Entry
        {
            internal string Id, Item, Container, ReservedBy, Destination;
            internal double Condition;
            internal long Claim;
            internal long ExpiredClaim;
            internal bool DisposalClaim;
            internal bool Committing;
            internal IndividualPreservation Preservation;
            internal ItemInstanceView View => new(Id, Item, Container, Condition, ReservedBy != null, Preservation);
        }
        private readonly Dictionary<string, Entry> entries = new(StringComparer.Ordinal);
        private readonly Dictionary<string, StockInventory> containers = new(StringComparer.Ordinal);
        private readonly HashSet<StockInventory> boundStocks = new();
        private readonly Predicate<string> individual;
        private readonly Action<Exception> reportNotificationError;
        private readonly Func<string, PerishabilityDefinition> preservation;
        private readonly Action<StockInventory, string, int, int> bindLooseStorage;
        private Action<string> changed;
        private Delegate[] subscribers = Array.Empty<Delegate>();
        private long sequence;
        public long Revision { get; private set; }
        public event Action<string> Changed
        {
            add { changed += value; subscribers = changed?.GetInvocationList() ?? Array.Empty<Delegate>(); }
            remove { changed -= value; subscribers = changed?.GetInvocationList() ?? Array.Empty<Delegate>(); }
        }
        public ItemInstances(Predicate<string> individual, Action<Exception> reportNotificationError = null,
            Func<string, PerishabilityDefinition> preservation = null, Action<StockInventory, string, int, int> bindLooseStorage = null)
        {
            this.individual = individual ?? throw new ArgumentNullException(nameof(individual));
            this.reportNotificationError = reportNotificationError ?? (e => Console.Error.WriteLine("Item instance notification failed: " + e));
            this.preservation = preservation; this.bindLooseStorage = bindLooseStorage;
        }

        public void RegisterContainer(string key, StockInventory stock)
        {
            if (string.IsNullOrWhiteSpace(key) || stock == null || containers.ContainsKey(key) || boundStocks.Contains(stock) || !stock.CanBindInstances(this, key))
                throw new ArgumentException("Missing or duplicate instance container: " + key);
            stock.BindInstances(this, key);
            boundStocks.Add(stock); containers.Add(key, stock);
        }
        // Role changes replace the carrying implementation while preserving every identity and claim.
        public bool RebindPossessions(string key, StockInventory stock, bool preserveExistingLoad = false)
        {
            if (key == null || stock == null || !containers.TryGetValue(key, out var old)) return false;
            if (ReferenceEquals(old, stock)) return true;
            if (boundStocks.Contains(stock) || !stock.CanBindInstances(this, key) || old.StackCount != 0 || HasInbound(key)) return false;
            var allowance = stock.RemainingLoad();
            foreach (var entry in entries.Values) if (entry.Container == key &&
                (entry.Preservation != null && !entry.Preservation.CanMove(stock) || !allowance.TryIncludeInstance(entry.Item) && !preserveExistingLoad)) return false;
            foreach (var entry in entries.Values) if (entry.Container == key) { entry.Preservation?.Move(stock); old.DetachInstance(entry.Item); stock.AttachInstance(entry.Item); }
            boundStocks.Remove(old); boundStocks.Add(stock); containers[key] = stock; stock.BindInstances(this, key);
            old.UnbindInstances(this); Revision++; old.InstanceTransferred(stock); return true;
        }
        public bool HasContainer(string key) => key != null && containers.ContainsKey(key);
        public bool TryReadContainerMassGrams(string key,Func<string,int> itemMassGrams,out long grams)
        {
            if(itemMassGrams==null)throw new ArgumentNullException(nameof(itemMassGrams));
            grams=0;
            if(key==null || !containers.TryGetValue(key,out var stock))return false;
            grams=stock.ReadMassGrams(itemMassGrams);return true;
        }
        internal long ReadIndividualMassGrams(string container,Func<string,int> itemMassGrams)
        {
            long grams=0;
            foreach(var entry in entries.Values)
                if(entry.Container==container)grams=checked(grams+StockInventory.RequireUnitMass(itemMassGrams,entry.Item));
            return grams;
        }
        public bool TryReadCapacity(string key, out int capacity)
        {
            capacity = 0;
            if (key == null || !containers.TryGetValue(key, out var stock)) return false;
            capacity = stock.Capacity; return true;
        }
        public bool CanReceive(string container, string item, double capacityFactor = 1) =>
            container != null && !string.IsNullOrWhiteSpace(item) && individual(item) && containers.TryGetValue(container, out var stock) &&
            CanPreserve(stock, item) && stock.CanReceiveInstance(item, capacityFactor);
        public bool HasItems(string container)
            => container != null && containers.TryGetValue(container, out var stock) && stock.IndividualCount != 0;
        public bool CanRemoveContainer(string key) => HasContainer(key) && !HasItems(key) && !HasInbound(key);
        private bool HasInbound(string key)
            => key != null && containers.TryGetValue(key, out var stock) && stock.HasIncomingInstanceClaims;
        public bool TryRemoveContainer(string key)
        {
            if (!CanRemoveContainer(key)) return false;
            var stock = containers[key]; stock.UnbindInstances(this);
            boundStocks.Remove(stock); return containers.Remove(key);
        }
        // Departing NPC possessions leave this simulated world with their owner.
        public bool CanRetireContainer(string key, Predicate<string> releasingInstance)
        {
            if (!HasContainer(key)) return true;
            if (HasInbound(key)) return false;
            var contents = containers[key].Snapshot;
            for (int i = 0; i < contents.StackCount; i++)
                if (contents.GetStack(i).Available != contents.GetStack(i).Count) return false;
            foreach (var entry in entries.Values)
                if (entry.Container == key && entry.ReservedBy != null && releasingInstance?.Invoke(entry.Id) != true) return false;
            return true;
        }
        public bool TryRetireContainer(string key)
        {
            if (!HasContainer(key)) return true;
            if (!CanRetireContainer(key, null)) return false;
            var stock = containers[key];
            var removed = new List<Entry>();
            foreach (var entry in entries.Values) if (entry.Container == key) removed.Add(entry);
            foreach (var entry in removed) { entry.Preservation?.Detach(); entries.Remove(entry.Id); stock.DetachInstance(entry.Item); }
            stock.UnbindInstances(this); boundStocks.Remove(stock); containers.Remove(key); Revision++;
            foreach (var entry in removed) Publish(entry);
            return true;
        }
        public bool TryRead(string id, out ItemInstanceView view)
        {
            view = default;
            if (id == null || !entries.TryGetValue(id, out var entry)) return false;
            view = entry.View; return true;
        }
        public void Collect(string container, List<ItemInstanceView> output)
        {
            if (output == null) throw new ArgumentNullException(nameof(output));
            output.Clear();
            foreach (var entry in entries.Values) if (container == null || entry.Container == container) output.Add(entry.View);
        }
        public bool TryCreate(string container, string item, out string id)
        {
            id = null;
            if (container == null || string.IsNullOrWhiteSpace(item) || !individual(item) || !containers.TryGetValue(container, out var stock) || !stock.CanReceiveInstance(item) || !CanPreserve(stock, item)) return false;
            var entry = CreateEntry(container, item, stock); id = entry.Id;
            Revision++; stock.InstanceChanged(); Publish(entry); return true;
        }
        private Entry CreateEntry(string container, string item, StockInventory stock)
        {
            var entry = new Entry { Id = Guid.NewGuid().ToString("N"), Item = item, Container = container, Condition = 1 };
            InitializePreservation(entry, stock, null);
            entries.Add(entry.Id, entry); stock.AttachInstance(item); return entry;
        }
        internal string CreateProductionOutput(string container, string item)
        {
            if (!individual(item) || !containers.TryGetValue(container, out var stock) || !stock.CanReceiveInstance(item) || !CanPreserve(stock, item))
                throw new InvalidOperationException("Validated individual production output does not fit its inventory.");
            var entry = CreateEntry(container, item, stock); Revision++; return entry.Id;
        }
        internal void PublishProductionOutput(string id) => Publish(entries[id]);
        public bool TryCreateBatch(string container, IReadOnlyList<string> requested, out IReadOnlyList<string> identities, double capacityFactor = 1)
        {
            identities = Array.Empty<string>();
            if (container == null || requested == null || !containers.TryGetValue(container, out var stock)) return false;
            var allowance = stock.RemainingLoad(capacityFactor);
            foreach (var item in requested)
                if (string.IsNullOrWhiteSpace(item) || !individual(item) || !CanPreserve(stock, item) || !allowance.TryIncludeInstance(item)) return false;
            var created = new Entry[requested.Count]; var ids = new string[requested.Count];
            for (int i = 0; i < created.Length; i++)
            { created[i] = CreateEntry(container, requested[i], stock); ids[i] = created[i].Id; }
            identities = Array.AsReadOnly(ids); Revision++; stock.InstanceChanged();
            foreach (var entry in created) Publish(entry);
            return true;
        }
        public bool TryReserve(string id, string owner, string destination, out ItemInstanceReservation reservation, double destinationCapacityFactor = 1, StockUse use = StockUse.Usable)
        {
            reservation = default;
            if (string.IsNullOrWhiteSpace(owner) || id == null || !entries.TryGetValue(id, out var entry) || entry.ReservedBy != null ||
                destination == entry.Container || destination != null && !containers.ContainsKey(destination) ||
                use != StockUse.Usable && use != StockUse.Disposal || (entry.Preservation?.Spoiled == true) != (use == StockUse.Disposal)) return false;
            if (destination != null && entry.Preservation != null && !entry.Preservation.CanMove(containers[destination])) return false;
            if (destination != null && !containers[destination].HoldInstanceSpace(entry.Item, destinationCapacityFactor)) return false;
            entry.ReservedBy = owner; entry.Destination = destination; entry.Claim = ++sequence;
            entry.DisposalClaim = use == StockUse.Disposal;
            reservation = new ItemInstanceReservation(this, id, entry.Claim);
            Revision++; containers[entry.Container].InstanceReservationChanged();
            if (destination != null) containers[destination].InstanceReservationChanged();
            Publish(entry); return true;
        }
        public bool TryResumeReservation(string id, string owner, out ItemInstanceReservation reservation)
        {
            reservation = default;
            if (id == null || owner == null || !entries.TryGetValue(id, out var entry) || entry.ReservedBy != owner) return false;
            reservation = new ItemInstanceReservation(this, id, entry.Claim); return true;
        }
        internal bool ExpectsDestination(string id,long claim,string destination) => FindClaim(id,claim,out var entry) && entry.Destination==destination;
        internal bool Release(string id, long claim)
        {
            if (!FindClaim(id, claim, out var entry)) return false;
            StockInventory receiving = null;
            if (entry.Destination != null) { receiving = containers[entry.Destination]; receiving.ReleaseInstanceSpace(entry.Item); }
            entry.ReservedBy = entry.Destination = null; entry.Claim = 0; entry.DisposalClaim = false;
            Revision++; containers[entry.Container].InstanceReservationChanged(); receiving?.InstanceReservationChanged(); Publish(entry); return true;
        }
        private bool FindClaim(string id, long claim, out Entry entry) =>
            entries.TryGetValue(id, out entry) && claim > 0 && entry.Claim == claim && entry.ReservedBy != null && !entry.Committing;
        internal bool Transfer(string id, long claim, string destination, double factor, bool releaseHaul = false)
        {
            if (!FindClaim(id, claim, out var entry) || destination == entry.Container || !containers.TryGetValue(destination, out var receiver) ||
                entry.Preservation != null && !entry.Preservation.CanMove(receiver)) return false;
            bool held = entry.Destination == destination;
            if (entry.Destination != null && !held || !(held ? receiver.CanReceiveHeldInstance(entry.Item, factor) : receiver.CanReceiveInstance(entry.Item, factor))) return false;
            var source = containers[entry.Container];
            entry.Preservation?.Move(receiver);
            if (held) receiver.ReleaseInstanceSpace(entry.Item);
            source.DetachInstance(entry.Item); receiver.AttachInstance(entry.Item);
            entry.Container = destination; entry.Destination = null;
            if (releaseHaul)
            {
                source.CompleteSpoiledDrop(entry.Id);
                entry.Claim = 0; entry.ReservedBy = null; entry.DisposalClaim = false;
            }
            // The owner retains the opaque claim while the same item travels or is equipped.
            Revision++; source.InstanceTransferred(receiver); Publish(entry); return true;
        }
        public bool TryWear(string id, double loss)
        {
            if (id == null || !double.IsFinite(loss) || loss < 0 || !entries.TryGetValue(id, out var entry) || entry.Committing) return false;
            if (loss == 0 || entry.Condition == 0) return true;
            entry.Condition = Math.Max(0, entry.Condition - loss); Revision++; Publish(entry); return true;
        }
        private void Publish(Entry entry)
        {
            foreach (Action<string> observer in subscribers)
                try { observer(entry.Id); } catch (Exception e) { reportNotificationError(e); }
        }

        public SavedItemInstance[] Capture()
        {
            var result = new SavedItemInstance[entries.Count]; int index = 0;
            foreach (var e in entries.Values) result[index++] = new SavedItemInstance { id = e.Id, item = e.Item, container = e.Container,
                condition = e.Condition, reservation = e.ReservedBy, destination = e.Destination, disposalClaim = e.DisposalClaim,
                hasPreservation = e.Preservation != null, spoiled = e.Preservation?.Spoiled == true, preservationRemaining = e.Preservation?.Remaining ?? 0 };
            return result;
        }
        public void Restore(SavedItemInstance[] saved, Predicate<string> preserveExistingLoad = null)
        {
            if (saved == null || entries.Count != 0) throw new ArgumentException("Missing or already restored individual inventory.");
            // Validate all identities and shared budgets before writing to any container.
            var loose = new Dictionary<string, StockInventory>(StringComparer.Ordinal);
            StockInventory Container(string key) {
                if (containers.TryGetValue(key, out var known)) return known;
                if (!TryReadLooseLocation(key, out string site, out int x, out int y)) throw new ArgumentException("Unknown physical container: " + key);
                if (!loose.TryGetValue(key, out var value))
                { loose.Add(key, value = new StockInventory(int.MaxValue, requiresIdentity: individual)); bindLooseStorage?.Invoke(value, site, x, y); }
                return value;
            }
            bool Exists(string key) => key != null && (containers.ContainsKey(key) || TryReadLooseLocation(key, out _, out _, out _));
            var staged = new List<Entry>(); var ids = new HashSet<string>(StringComparer.Ordinal);
            var allowances = new Dictionary<string, InventoryAllowance>(StringComparer.Ordinal);
            foreach (var row in saved)
            {
                string reservedBy = string.IsNullOrEmpty(row?.reservation) ? null : row.reservation;
                string destination = string.IsNullOrEmpty(row?.destination) ? null : row.destination;
                if (row == null || string.IsNullOrWhiteSpace(row.id) || !ids.Add(row.id) || string.IsNullOrWhiteSpace(row.item) || !individual(row.item) ||
                    !double.IsFinite(row.condition) || row.condition < 0 || row.condition > 1 ||
                    row.container == null || !Exists(row.container) ||
                    destination != null && (reservedBy == null || destination == row.container || !Exists(destination)) ||
                    reservedBy != null && string.IsNullOrWhiteSpace(reservedBy)) throw new ArgumentException("Invalid individual item record: " + row?.id);
                void Include(string key)
                {
                    if (!allowances.TryGetValue(key, out var free)) free = Container(key).RemainingLoad();
                    if (!free.TryIncludeInstance(row.item) && preserveExistingLoad?.Invoke(key) != true) throw new ArgumentException("Individual stock exceeds container capacity: " + key);
                    allowances[key] = free;
                }
                Include(row.container); if (destination != null) Include(destination);
                ValidatePreservation(row, Container(row.container));
                if (row.hasPreservation && destination != null && !ReferenceEquals(Container(row.container).Lifecycle, Container(destination).Lifecycle))
                    throw new ArgumentException("Individual destination has no matching preservation clock: " + row.id);
                if (row.spoiled && reservedBy != null && !row.disposalClaim || row.disposalClaim && (reservedBy == null || !row.spoiled))
                    throw new ArgumentException("Invalid preserved item claim: " + row.id);
                staged.Add(new Entry { Id = row.id, Item = row.item, Container = row.container, Condition = row.condition,
                    ReservedBy = reservedBy, Destination = destination, DisposalClaim = row.disposalClaim, Claim = reservedBy == null ? 0 : ++sequence });
            }
            foreach (var pair in loose) RegisterContainer(pair.Key, pair.Value);
            for (int i = 0; i < staged.Count; i++)
            {
                var entry = staged[i]; InitializePreservation(entry, containers[entry.Container], saved[i]);
                entries.Add(entry.Id, entry); containers[entry.Container].AttachInstance(entry.Item);
                if (entry.Destination != null) containers[entry.Destination].RestoreInstanceSpace(entry.Item);
            }
            foreach (var stock in containers.Values) stock.InstanceChanged(); Revision++;
        }
    }

    public readonly struct ItemInstanceReservation
    {
        private readonly ItemInstances items;
        private readonly string id;
        private readonly long claim;
        public StockReservationState State => items?.ClaimState(id, claim) ?? StockReservationState.Closed;
        internal ItemInstanceReservation(ItemInstances items, string id, long claim) { this.items = items; this.id = id; this.claim = claim; }
        public bool ExpectsDestination(string destination) => items!=null && items.ExpectsDestination(id,claim,destination);
        public bool TryConsumeIf(Func<bool> commit) => items != null && items.ConsumeIf(id, claim, commit);
        public bool Release() => items != null && items.Release(id, claim);
        public bool DropAt(string site, int x, int y) => items != null && items.Drop(id, claim, site, x, y);
        public bool TransferTo(string container, double capacityFactor = 1) => items != null && items.Transfer(id, claim, container, capacityFactor);
    }
}
