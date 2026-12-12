using System;
using System.Collections.Generic;

namespace DungeonStory.World.Inventory
{
    // Facilities, carriers and in-transit cargo use the same all-or-nothing handoff.
    public sealed partial class StockInventory
    {
        private readonly Dictionary<string, int> stacks = new Dictionary<string, int>(StringComparer.Ordinal);
        private OutgoingStockLedger outgoing;
        private OutgoingStockLedger Reservations => outgoing ??= new OutgoingStockLedger(CountForUse);
        public long Revision { get; private set; }
        private Action changed, contentsChanged;
        private Delegate[] changedSubscribers = Array.Empty<Delegate>(), contentsSubscribers = Array.Empty<Delegate>();
        private readonly Action<Exception> reportNotificationError;
        public event Action Changed
        {
            add { changed += value; changedSubscribers = changed?.GetInvocationList() ?? Array.Empty<Delegate>(); }
            remove { changed -= value; changedSubscribers = changed?.GetInvocationList() ?? Array.Empty<Delegate>(); }
        }
        public event Action ContentsChanged
        {
            add { contentsChanged += value; contentsSubscribers = contentsChanged?.GetInvocationList() ?? Array.Empty<Delegate>(); }
            remove { contentsChanged -= value; contentsSubscribers = contentsChanged?.GetInvocationList() ?? Array.Empty<Delegate>(); }
        }
        private InventorySnapshot snapshot;
        private bool snapshotCurrent;
        // Physical contents only: outbound reservations still belong here; inbound promises do not.
        public long ReadMassGrams(Func<string,int> itemMassGrams)
        {
            if(itemMassGrams==null)throw new ArgumentNullException(nameof(itemMassGrams));
            if(MassGrams==itemMassGrams)return UsedGrams;
            long mass=0;
            foreach(var stack in stacks)mass=checked(mass+(long)RequireUnitMass(itemMassGrams,stack.Key)*stack.Value);
            if(instanceUnits>0)mass=checked(mass+instanceOwner.ReadIndividualMassGrams(instanceContainer,itemMassGrams));
            return mass;
        }
        internal static int RequireUnitMass(Func<string,int> read,string item)
        {
            int grams=read(item);
            if(grams<=0)throw new ArgumentException("Missing or invalid physical mass for item: "+item);
            return grams;
        }
        public int StackCount => stacks.Count;
        public InventorySnapshot Snapshot
        {
            get
            {
                if (!snapshotCurrent) { snapshot = new InventorySnapshot(this); snapshotCurrent = true; }
                return snapshot;
            }
        }

        public static StockInventory FromSavedStock(int capacity, ReadOnlySpan<InventoryStack> contents, Predicate<string> acceptsItem = null, Func<string,int> massGrams = null, bool allowLegacyOverweight = false, Predicate<string> requiresIdentity = null,
            SavedStockLot[] food = null)
        {
            var inventory = new StockInventory(capacity, null, acceptsItem, massGrams, requiresIdentity);
            foreach (var stack in contents)
                inventory.RestoreStack(stack.Item, stack.Count, allowLegacyOverweight, false);
            if (food != null)
            {
                var durable = new HashSet<string>(inventory.stacks.Keys, StringComparer.Ordinal);
                foreach (var lot in food)
                {
                    if (lot == null || durable.Contains(lot.item)) throw new ArgumentException("Food quantities must be recorded only in their lots.");
                    inventory.RestoreStack(lot.item, lot.units, allowLegacyOverweight, true);
                }
            }
            return inventory;
        }
        private void RestoreStack(string item, int count, bool allowLegacyOverweight, bool allowSameItem)
        {
            if (count <= 0 || string.IsNullOrWhiteSpace(item) || !allowSameItem && Count(item) != 0 || RequiresIdentity?.Invoke(item) == true)
                throw new ArgumentException("Invalid saved inventory stack.");
            if (allowLegacyOverweight && MassGrams != null)
            {
                if (count > Capacity - Total) throw new ArgumentException("Invalid legacy bag count.");
                AddUnits(item, count);
            }
            else if (!TryAdd(item, count)) throw new ArgumentException("Saved inventory exceeds capacity.");
        }
        public int Capacity { get; }
        private int countedTotal;
        public int CountedTotal => countedTotal;
        public int Total => countedTotal + instanceUnits;
        private int reservedGrowth;
        public int AvailableSpace => retired ? 0 : Capacity - Total - reservedGrowth - incomingInstanceUnits;
        internal Dictionary<string, int>.Enumerator GetStacks() => stacks.GetEnumerator();

        public string FindAvailableItem(string tag, Func<string, string, bool> matches)
        {
            foreach (var stack in stacks)
            {
                if (Available(stack.Key) > 0 && matches(stack.Key, tag)) return stack.Key;
            }
            return null;
        }
        private readonly string acceptedItem;
        private readonly Predicate<string> acceptsItem;
        public StockInventory(int capacity, string acceptedItem = null, Predicate<string> acceptsItem = null, Func<string,int> massGrams = null, Predicate<string> requiresIdentity = null,
            Action<Exception> reportNotificationError = null)
        {
            if (capacity < 0) throw new ArgumentOutOfRangeException(nameof(capacity));
            Capacity = capacity; MassGrams = massGrams; RequiresIdentity = requiresIdentity;
            this.acceptedItem = acceptedItem;
            this.acceptsItem = acceptsItem;
            this.reportNotificationError = reportNotificationError ?? (error => Console.Error.WriteLine("Inventory notification failed: " + error));
        }
        public int Count(string item) => item != null && stacks.TryGetValue(item, out var count) ? count : 0;
        public int Available(string item) => Available(item, StockUse.Usable);
        public bool TryReserve(string owner, string item, int units, out StockReservation reservation)
            => TryReserve(owner, item, units, StockUse.Usable, out reservation);
        public bool TryReserve(string owner, string item, int units, StockUse use, out StockReservation reservation)
        {
            reservation = default;
            if (use != StockUse.Usable && use != StockUse.Disposal) throw new ArgumentOutOfRangeException(nameof(use));
            if (stacks.Count == 0 || !Reservations.TryReserve(owner, item, units, out var ticket, use)) return false;
            if (IsPerishable(item))
            {
                var load = new StockLoad(); load.Add(item, units); EnsurePerishables().HoldStock(ticket, load, use);
            }
            reservation = new StockReservation(this, ticket);
            Notify();
            return true;
        }
        internal bool TryExtendReservation(OutgoingStockLedger.Ticket ticket, string item, int units)
        {
            if (outgoing == null || !outgoing.TryExtend(ticket, item, units)) return false;
            if (IsPerishable(item)) EnsurePerishables().ExtendHold(ticket, item, units, outgoing.Use(ticket));
            Notify();
            return true;
        }
        internal bool ReleaseReservation(OutgoingStockLedger.Ticket ticket)
        {
            if (outgoing == null || !outgoing.TryRelease(ticket)) return false;
            perishables?.Release(ticket); SettleExchange(ticket, false);
            Notify();
            return true;
        }
        private void Withdraw(StockLoad items, StockInventory receiver, OutgoingStockLedger.Ticket ticket)
        {
            if (perishables != null && perishables.Holds(ticket)) perishables.TransferHeld(ticket, receiver.EnsurePerishables());
            for (int i = 0; i < items.StackCount; i++)
            {
                var row = items.StackAt(i);
                TakeCountUnits(row.item, row.units);
                receiver.AddCountUnits(row.item, row.units);
            }
        }

        internal bool TryReserveLoad(string owner, StockLoad items, int growth, out OutgoingStockLedger.Ticket ticket, StockLoad outputs = default, FluidStock tank = null, int fluidUnits = 0, FluidTreatment treatment = null, FluidBatchReservation fluids = null)
        {
            ticket = default;
            if (retired || growth > AvailableSpace || !Reservations.TryReserve(owner, items, out ticket)) return false;
            reservedGrowth += growth;
            ChangeProductionOutputs(outputs,1);
            if (perishables != null) perishables.HoldStock(ticket, items, StockUse.Usable);
            RememberExchange(ticket, growth, outputs, tank, fluidUnits, treatment, fluids);
            Notify();
            return true;
        }
        internal bool ConsumeReserved(OutgoingStockLedger.Ticket ticket, Func<bool> commit = null)
        {
            if (outgoing == null || !outgoing.TryConsume(ticket, commit, out var items)) return false;
            var outputs = exchanges != null && exchanges.TryGetValue(ticket.Sequence, out var hold) ? hold.Outputs : default;
            SettleExchange(ticket, true);
            ApplyExchange(items, outputs, 1, ticket);
            return true;
        }
        internal bool TryTransferReservedTo(OutgoingStockLedger.Ticket ticket, StockInventory receiver, double capacityFactor)
            => TryTransferReservedTo<object>(ticket, receiver, capacityFactor, null, null);

        internal bool TryTransferReservedTo<T>(OutgoingStockLedger.Ticket ticket, StockInventory receiver, double capacityFactor,
            T context, Func<T, bool> commit)
        {
            if (receiver == null || ReferenceEquals(this, receiver) || outgoing == null || !outgoing.TryRead(ticket, out var pending, out _) || !CanTransferFood(receiver, pending) ||
                !outgoing.TryCollect(ticket, receiver.RemainingLoad(capacityFactor), out var items, context, commit)) return false;
            Withdraw(items, receiver, ticket);
            NotifyTransfer(receiver);
            return true;
        }
        internal bool TryTransferPortion(OutgoingStockLedger.Ticket ticket, string item, int units,
            StockInventory receiver, double capacityFactor)
        {
            if (receiver == null || ReferenceEquals(this, receiver) || outgoing == null || !CanTransferFood(receiver, item) ||
                !outgoing.TryCollectPortion(ticket, item, units, receiver.RemainingLoad(capacityFactor))) return false;
            if (IsPerishable(item)) perishables.TransferHeld(ticket, receiver.EnsurePerishables(), item, units);
            TakeCountUnits(item, units);
            receiver.AddCountUnits(item, units);
            NotifyTransfer(receiver);
            return true;
        }

        private void MarkChanged() { snapshotCurrent = false; Revision++; }
        private void Dispatch(Delegate[] subscribers)
        {
            foreach (Action observer in subscribers)
            {
                try { observer(); }
                catch (Exception error) { reportNotificationError(error); }
            }
        }
        private void Notify() { MarkChanged(); Dispatch(changedSubscribers); }
        private void NotifyContentsChanged()
        {
            MarkChanged();
            Dispatch(contentsSubscribers);
            Dispatch(changedSubscribers);
        }
        public string FirstItem(string ignored = null)
        {
            foreach (var item in stacks.Keys) if (item != ignored) return item;
            return null;
        }
        private long countedGrams;
        internal long UsedGrams => countedGrams + instanceGrams;
        private Func<string,int> MassGrams { get; }
        private Predicate<string> RequiresIdentity { get; }
        public InventoryAllowance RemainingLoad(double factor = 1, bool empty = false) =>
            new(retired ? 0 : Capacity, empty ? 0 : Total + reservedGrowth + incomingInstanceUnits, empty ? 0 : UsedGrams + incomingInstanceGrams, factor, MassGrams, acceptedItem, acceptsItem, RequiresIdentity);

        public bool CanAdd(string item, int units) => units > 0 && units <= RemainingLoad().FreeUnitsFor(item);

        internal void ApplyExchange(StockLoad inputs, StockLoad outputs, int times, OutgoingStockLedger.Ticket? ticket = null)
        {
            if (ContainsFood(inputs) || ContainsFood(outputs)) EnsurePerishables().Exchange(inputs, outputs, times, ticket);
            List<string> created = null;
            for (int i = 0; i < inputs.StackCount; i++)
            {
                var row = inputs.StackAt(i);
                if (IsPerishable(row.item)) TakeCountUnits(row.item, checked(row.units * times));
                else TakeUnits(row.item, checked(row.units * times));
            }
            for (int i = 0; i < outputs.StackCount; i++)
            {
                var row = outputs.StackAt(i);
                if (RequiresIdentity?.Invoke(row.item) == true) created ??= new List<string>();
                if (IsPerishable(row.item)) AddCountUnits(row.item, checked(row.units * times));
                else AddOutputUnits(row.item, checked(row.units * times), created);
            }
            NotifyContentsChanged();
            if (created != null) foreach (var id in created) instanceOwner.PublishProductionOutput(id);
        }
        public bool TryAdd(string item, int units)
        {
            if (!CanAdd(item, units)) return false;
            AddUnits(item, units);
            NotifyContentsChanged();
            return true;
        }
        private void AddUnits(string item, int units)
        {
            if (IsPerishable(item)) EnsurePerishables().AddFresh(item, units);
            AddCountUnits(item, units);
        }
        private void AddCountUnits(string item, int units)
        {
            stacks[item] = Count(item) + units;
            countedTotal += units;
            if (MassGrams != null) countedGrams += (long)MassGrams(item) * units;
        }
        public bool TryTake(string item, int units)
        {
            if (units <= 0 || Available(item) < units) return false;
            TakeUnits(item, units);
            NotifyContentsChanged();
            return true;
        }
        private void TakeUnits(string item, int units)
        {
            if (IsPerishable(item)) perishables.TakeFree(item, units, StockUse.Usable);
            TakeCountUnits(item, units);
        }
        private void TakeCountUnits(string item, int units)
        {
            int remaining = stacks[item] - units;
            if (remaining == 0) stacks.Remove(item);
            else stacks[item] = remaining;
            countedTotal -= units;
            if (MassGrams != null) countedGrams -= (long)MassGrams(item) * units;
        }
        public TransferPort Transfers => new TransferPort(this);

        public readonly struct TransferPort
        {
            private readonly StockInventory stock;
            internal TransferPort(StockInventory stock) => this.stock = stock;
            internal StockInventory Stock => stock;
            public bool TryDeliverHaul(TransferPort receiver,string item,int units,Predicate<ItemInstanceView> filter=null) =>
                stock?.instanceOwner?.DeliverHaul(stock,receiver.stock,item,units,filter)==true;
            public bool TryTransferProductTo(TransferPort receiver, string item, int units, double capacityFactor = 1, double minimumCondition = 0) =>
                stock != null && stock.TryTransferProductTo(receiver.stock, item, units, capacityFactor, minimumCondition);
            public bool TryTransferTo(TransferPort receiver, string item, int units, double capacityFactor = 1, StockUse use = StockUse.Usable) =>
                stock != null && stock.TryTransferTo(receiver.stock, item, units, capacityFactor, use);
        }

        public bool TryTransferTo(StockInventory receiver, string item, int units, double capacityFactor = 1, StockUse use = StockUse.Usable)
        {
            if (receiver == null || ReferenceEquals(this, receiver) || !receiver.RemainingLoad(capacityFactor).TryInclude(item, units) || units > Available(item, use) || !CanTransferFood(receiver, item)) return false;
            if (IsPerishable(item)) perishables.TakeFree(item, units, use, receiver.EnsurePerishables());
            TakeCountUnits(item, units);
            receiver.AddCountUnits(item, units);
            NotifyTransfer(receiver);
            return true;
        }
        private void NotifyTransfer(StockInventory receiver)
        {
            MarkChanged();
            receiver.MarkChanged();
            Dispatch(contentsSubscribers);
            receiver.Dispatch(receiver.contentsSubscribers);
            Dispatch(changedSubscribers);
            receiver.Dispatch(receiver.changedSubscribers);
        }
    }
}
