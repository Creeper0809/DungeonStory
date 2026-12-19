using System;
using System.Collections.Generic;
using DungeonStory.World.Inventory;
using DungeonStory.World.Spatial;
using DungeonStory.World.Hauling;

namespace DungeonStory.World.Construction
{
    public interface IGroundProduction
    {
        StockExchangeAvailability Availability(CellCoord cell, StockLoad outputs);
        bool TryReserve(string owner, CellCoord cell, StockLoad outputs, out IStockOperation operation);
    }
    public readonly struct GroundPileSnapshot
    {
        public CellCoord Cell { get; }
        public string Item { get; }
        public InventorySnapshot Inventory { get; }
        internal GroundPileSnapshot(GroundResourcePile pile)
        { Cell = pile.Cell; Item = pile.Item; Inventory = pile.Inventory; }
    }

    // A ground carrier may collect its reserved stack or leave it in the pile.
    public readonly struct GroundPickup
    {
        public IReadOnlyList<FoodExposureDose> ReadFoodExposures() => ticket.ReadFoodExposures();
        private readonly StockReservation ticket;
        internal GroundPickup(StockReservation ticket) => this.ticket = ticket;
        public bool Collect(StockInventory bag, double capacityFactor) => ticket.Collect(bag, capacityFactor);
        public bool TryConsumeIf(Func<bool> apply) => ticket.TryConsumeIf(apply);
        public bool IsUsable => ticket.State == StockReservationState.Held;
        public void Release() => ticket.Release();
    }

    public sealed class GroundResourcePile : IWorkStockSource
    {
        private string wasteSourceId;
        string IWorkStockSource.Id => wasteSourceId ??= "$ground:" + Cell.X + ":" + Cell.Y + ":" + Item;
        public WorkArea Area => ((WorkArea)Cell).WithBodyHeightSideApproaches();
        int IWorkStockSource.Available(string item, StockUse use) => item == Item ? stock.Available(item, use) : 0;
        bool IHaulSource<PickupReservation>.TryReserve(string carrier, string item, int units, out PickupReservation ticket, StockUse use)
        {
            ticket = default;
            return item == Item && ReservePickup(carrier, units, out ticket, use);
        }
        public CellCoord Cell { get; }
        public string Item { get; }
        private readonly StockInventory stock;
        private readonly List<StockReservation> pickups = new();
        private readonly StockExchange exchange;
        public InventorySnapshot Inventory => stock.Snapshot;
        internal bool IsEmpty => stock.Total == 0;
        internal bool HoldsOutput => stock.AvailableSpace < stock.Capacity - stock.Total;
        internal bool Registered;
        public SavedStockLot[] CaptureFood() => stock.CaptureLots();
        private readonly GroundStock field;
        private int lastQuantity;

        internal GroundResourcePile(GroundStock field, CellCoord cell, string item, int initialUnits = 0, SavedStockLot[] food = null)
        {
            this.field = field; Cell = cell; Item = item;
            exchange = new StockExchange(int.MaxValue, AcceptsItem, _ => false);
            stock = exchange.Inventory;
            if (food is { Length: > 0 } && initialUnits != 0) throw new ArgumentException("Ground food quantity recorded twice.");
            if (initialUnits > 0 && !stock.TryAdd(item, initialUnits)) throw new ArgumentException("Invalid ground quantity.");
            if (food != null)
                foreach (var lot in food)
                    if (lot == null || lot.item != item || !stock.TryAdd(item, lot.units)) throw new ArgumentException("Invalid ground food lot.");
            field.BindStorage(stock, cell, food);
            lastQuantity = stock.Total;
            stock.Changed += InventoryChanged;
        }
        public bool TryReserve(string owner, int units, out GroundPickup pickup)
        {
            bool reserved = stock.TryReserve(owner, Item, units, out var ticket);
            if (reserved) TrackPickup(ticket);
            pickup = new GroundPickup(ticket);
            return reserved;
        }
        public bool TryReservePickup(string owner, int units, out PickupReservation pickup) =>
            ReservePickup(owner, units, out pickup, StockUse.Usable);
        private bool ReservePickup(string owner, int units, out PickupReservation pickup, StockUse use)
        {
            bool reserved = stock.TryReservePickup(owner, Item, units, out pickup, use);
            if (reserved) TrackPickup(pickup.StockClaim);
            return reserved;
        }
        private void TrackPickup(StockReservation ticket)
        {
            for (int i = pickups.Count - 1; i >= 0; i--)
                if (pickups[i].State != StockReservationState.Held) pickups.RemoveAt(i);
            pickups.Add(ticket);
        }
        internal int Quantity => stock.Total;
        internal bool SettleInto(GroundResourcePile destination)
        {
            if (!destination.CanDrop(stock.Total)) return false;
            foreach (var ticket in pickups)
                if (ticket.State == StockReservationState.Held && !ticket.Release())
                    throw new InvalidOperationException("Cannot release displaced ground pickup.");
            pickups.Clear();
            int usable = stock.Available(Item, StockUse.Usable);
            int spoiled = stock.Available(Item, StockUse.Disposal);
            if (usable > 0 && !stock.TryTransferTo(destination.stock, Item, usable))
                throw new InvalidOperationException("Cannot settle usable ground stock.");
            if (spoiled > 0 && !stock.TryTransferTo(destination.stock, Item, spoiled, use: StockUse.Disposal))
                throw new InvalidOperationException("Cannot settle spoiled ground stock.");
            return true;
        }
        internal bool CanDrop(int units) => stock.CanAdd(Item, units);
        internal bool TryDrop(int units) => stock.TryAdd(Item, units);
        private bool AcceptsItem(string item) => item == Item;
        internal bool TryReserveOutput(string owner, int units, out StockExchange.Reservation operation) =>
            exchange.TryReserve(owner, default, StockLoad.FromRequirements(new[] { (Item, units) }, row => row), out operation);
        internal bool TryAccept(int units, StockReservation contents) => contents.Holds(Item, units) && contents.Collect(stock);
        private void InventoryChanged()
        {
            int quantity = stock.Total;
            bool quantityChanged = quantity != lastQuantity;
            lastQuantity = quantity;
            field.InventoryChanged(this, quantityChanged);
        }
        internal void Detach()
        {
            stock.Changed -= InventoryChanged;
            if (stock.Total == 0 && !stock.TryRetire()) throw new InvalidOperationException("Ground storage still has reservations.");
        }
    }

    public sealed class GroundStock
    {
        private sealed class CellPiles
        {
            internal readonly List<GroundResourcePile> Items = new List<GroundResourcePile>();
            internal readonly IReadOnlyList<GroundResourcePile> View;
            internal readonly IReadOnlyList<GroundPileSnapshot> Snapshots;
            internal CellPiles()
            {
                View = Items.AsReadOnly();
                Snapshots = new SnapshotList<GroundResourcePile, GroundPileSnapshot>(Items, p => new GroundPileSnapshot(p));
            }
        }
        private readonly List<GroundResourcePile> piles = new();
        private readonly List<GroundResourcePile> settling = new();
        private readonly Dictionary<(CellCoord, string), int> pileSlots = new();
        private readonly Dictionary<CellCoord, CellPiles> byCell = new();
        private readonly Dictionary<(CellCoord, string), GroundResourcePile> pending = new();
        private readonly HashSet<string> outputOwners = new(StringComparer.Ordinal);
        private readonly Action<bool> changed;
        private readonly Action<StockInventory, CellCoord, SavedStockLot[]> bindStorage;
        private readonly Func<CellCoord, string, bool> canProduce;
        private int batchDepth;
        private bool hasChanges, quantityChanges;
        internal void BindStorage(StockInventory stock, CellCoord cell, SavedStockLot[] food) => bindStorage?.Invoke(stock, cell, food);

        // The wildlife owner retains this storage; it never becomes a hauling source or ground pile.
        public StockInventory CreateCarcassStorage(CellCoord cell, string item, int units, SavedStockLot[] food = null)
        {
            if (units <= 0 || string.IsNullOrWhiteSpace(item)) throw new ArgumentException("Invalid carcass contents.");
            if (bindStorage == null) throw new InvalidOperationException("Carcass storage requires its world preservation binding.");
            if (food != null)
            {
                // One death creates one age cohort; this private store never receives other food.
                if (food.Length > 1) throw new ArgumentException("A carcass must preserve its single original food lot.");
                long total = 0;
                foreach (var lot in food)
                {
                    if (lot == null || lot.item != item || lot.units <= 0) throw new ArgumentException("Invalid carcass food lot.");
                    total += lot.units;
                }
                if (food.Length > 0 && total != units) throw new ArgumentException("Carcass food quantity does not match its remaining yield.");
            }
            var contents = new StockInventory(units, item);
            if (!contents.TryAdd(item, units)) throw new InvalidOperationException("Cannot initialize carcass storage.");
            try { BindStorage(contents, cell, food); }
            catch { contents.TryRetire(); throw; }
            return contents;
        }

        public IReadOnlyList<GroundResourcePile> Piles { get; }
        public IReadOnlyList<GroundPileSnapshot> Snapshots { get; }
        public IGroundProduction Production { get; }

        public GroundStock(Action<bool> changed, Action<StockInventory, CellCoord, SavedStockLot[]> bindStorage = null,
            Func<CellCoord, string, bool> canProduce = null)
        {
            this.changed = changed ?? throw new ArgumentNullException(nameof(changed));
            this.bindStorage = bindStorage;
            this.canProduce = canProduce;
            Production = new OutputPort(this);
            Piles = piles.AsReadOnly();
            Snapshots = new SnapshotList<GroundResourcePile, GroundPileSnapshot>(piles, p => new GroundPileSnapshot(p));
        }

        public IReadOnlyList<GroundResourcePile> At(CellCoord cell) =>
            byCell.TryGetValue(cell, out var local) ? local.View : Array.Empty<GroundResourcePile>();

        public IReadOnlyList<GroundPileSnapshot> ReadAt(CellCoord cell) =>
            byCell.TryGetValue(cell, out var local) ? local.Snapshots : Array.Empty<GroundPileSnapshot>();

        public bool TryGetPile(CellCoord cell, string item, out GroundResourcePile pile)
        {
            if (pileSlots.TryGetValue((cell, item), out int slot)) { pile = piles[slot]; return true; }
            pile = null;
            return false;
        }

        // Only committed movement is published; output promises remain at their original cell.
        public event Action<CellCoord, CellCoord, string, int> Settled;
        public int Settle(Func<CellCoord, CellCoord> landing)
        {
            if (landing == null) throw new ArgumentNullException(nameof(landing));
            if (batchDepth != 0) return 0;
            settling.Clear(); settling.AddRange(piles);
            int moved = 0;
            batchDepth++;
            try
            {
                foreach (var source in settling)
                {
                    if (source.IsEmpty) continue;
                    var target = landing(source.Cell);
                    if (target.Equals(source.Cell)) continue;
                    bool created = !FindStorage(target, source.Item, out var destination);
                    if (created) destination = CreatePile(target, source.Item);
                    int units = source.Quantity;
                    if (!source.SettleInto(destination))
                    {
                        if (created) CleanupEmpty(destination);
                        continue;
                    }
                    moved++;
                    Settled?.Invoke(source.Cell, target, source.Item, units);
                }
                return moved;
            }
            finally { settling.Clear(); EndBatch(); }
        }

        public bool CanDrop(CellCoord cell, string item, int units) =>
            batchDepth == 0 && units > 0 && !string.IsNullOrWhiteSpace(item) && (!FindStorage(cell, item, out var pile) || pile.CanDrop(units));

        public bool TryDrop(CellCoord cell, string item, int units)
        {
            if (!CanDrop(cell, item, units)) return false;
            if (!FindStorage(cell, item, out var pile)) pile = CreatePile(cell, item);
            return pile.TryDrop(units);
        }

        public bool TryDrop(CellCoord cell, string item, int units, StockReservation contents)
        {
            if (!contents.Holds(item, units) || !CanDrop(cell, item, units)) return false;
            bool created = !FindStorage(cell, item, out var pile);
            if (created) pile = CreatePile(cell, item);
            if (pile.TryAccept(units, contents)) return true;
            if (created) CleanupEmpty(pile);
            return false;
        }

        private GroundResourcePile CreatePile(CellCoord cell, string item)
        {
            var pile = new GroundResourcePile(this, cell, item, food: Array.Empty<SavedStockLot>());
            pending.Add((cell, item), pile); return pile;
        }
        private bool FindStorage(CellCoord cell, string item, out GroundResourcePile pile) =>
            TryGetPile(cell, item, out pile) || pending.TryGetValue((cell, item), out pile);
        public bool TryRestore(CellCoord cell, string item, int units, SavedStockLot[] food)
        {
            if (batchDepth != 0 || string.IsNullOrWhiteSpace(item) || units < 0 || units == 0 && (food == null || food.Length == 0) || FindStorage(cell, item, out _)) return false;
            RegisterPile(new GroundResourcePile(this, cell, item, units, food));
            Notify(true); return true;
        }
        private void RegisterPile(GroundResourcePile pile)
        {
            var cell = pile.Cell; var item = pile.Item;
            pending.Remove((cell, item)); pile.Registered = true;
            pileSlots.Add((cell, item), piles.Count); piles.Add(pile);
            if (!byCell.TryGetValue(cell, out var local)) byCell.Add(cell, local = new CellPiles());
            local.Items.Add(pile);
        }

        internal void InventoryChanged(GroundResourcePile pile, bool quantityChanged)
        {
            if (!pile.IsEmpty && !pile.Registered) RegisterPile(pile);
            if (pile.IsEmpty) CleanupEmpty(pile);
            Notify(quantityChanged);
        }

        private void CleanupEmpty(GroundResourcePile pile)
        {
            if (!pile.IsEmpty) return;
            if (pile.Registered) UnregisterPile(pile);
            if (pile.HoldsOutput) { pending[(pile.Cell, pile.Item)] = pile; return; }
            pending.Remove((pile.Cell, pile.Item)); pile.Detach();
        }
        private void UnregisterPile(GroundResourcePile pile)
        {
            pile.Registered = false;
            var local = byCell[pile.Cell];
            local.Items.Remove(pile);
            if (local.Items.Count == 0) byCell.Remove(pile.Cell);
            int slot = pileSlots[(pile.Cell, pile.Item)], last = piles.Count - 1;
            piles[slot] = piles[last];
            pileSlots[(piles[slot].Cell, piles[slot].Item)] = slot;
            piles.RemoveAt(last);
            pileSlots.Remove((pile.Cell, pile.Item));
        }

        private void Notify(bool quantityChanged)
        {
            if (batchDepth > 0) { hasChanges = true; quantityChanges |= quantityChanged; return; }
            changed(quantityChanged);
        }
        private void EndBatch()
        {
            if (--batchDepth != 0 || !hasChanges) return;
            bool physical = quantityChanges; hasChanges = quantityChanges = false; changed(physical);
        }
        private StockExchangeAvailability OutputAvailability(CellCoord cell, StockLoad outputs)
        {
            if (batchDepth != 0 || outputs.StackCount == 0) return StockExchangeAvailability.InvalidRequest;
            for (int i = 0; i < outputs.StackCount; i++)
            {
                var row = outputs.StackAt(i);
                if (canProduce?.Invoke(cell, row.item) == false) return StockExchangeAvailability.InvalidRequest;
                if (FindStorage(cell, row.item, out var pile) && !pile.CanDrop(row.units)) return StockExchangeAvailability.NoSpace;
            }
            return StockExchangeAvailability.Ready;
        }
        private bool ReserveOutput(string owner, CellCoord cell, StockLoad outputs, out IStockOperation operation)
        {
            operation = null;
            if (string.IsNullOrWhiteSpace(owner) || outputOwners.Contains(owner) || OutputAvailability(cell, outputs) != StockExchangeAvailability.Ready) return false;
            var held = new List<(GroundResourcePile pile, StockExchange.Reservation ticket)>(outputs.StackCount);
            GroundResourcePile acquiring = null; outputOwners.Add(owner); batchDepth++;
            try
            {
                for (int i = 0; i < outputs.StackCount; i++)
                {
                    var row = outputs.StackAt(i);
                    if (!FindStorage(cell, row.item, out acquiring)) acquiring = CreatePile(cell, row.item);
                    if (!acquiring.TryReserveOutput(owner, row.units, out var ticket)) return false;
                    held.Add((acquiring, ticket)); acquiring = null;
                }
                operation = new OutputBatch(this, owner, cell, outputs, held); Notify(false); return true;
            }
            finally
            {
                if (operation == null)
                {
                    foreach (var row in held)
                        if (!row.ticket.Release()) throw new InvalidOperationException("Cannot roll back ground output capacity.");
                    if (acquiring != null) CleanupEmpty(acquiring);
                    outputOwners.Remove(owner);
                }
                EndBatch();
            }
        }
        private sealed class OutputPort : IGroundProduction
        {
            private readonly GroundStock owner;
            internal OutputPort(GroundStock owner) => this.owner = owner;
            public StockExchangeAvailability Availability(CellCoord cell, StockLoad outputs) => owner.OutputAvailability(cell, outputs);
            public bool TryReserve(string id, CellCoord cell, StockLoad outputs, out IStockOperation operation) => owner.ReserveOutput(id, cell, outputs, out operation);
        }
        private sealed class OutputBatch : IStockOperation
        {
            private readonly GroundStock owner;
            private readonly string id;
            private readonly CellCoord cell;
            private readonly StockLoad outputs;
            private List<(GroundResourcePile pile, StockExchange.Reservation ticket)> held;
            private bool committing;
            internal OutputBatch(GroundStock owner, string id, CellCoord cell, StockLoad outputs,
                List<(GroundResourcePile pile, StockExchange.Reservation ticket)> held)
            { this.owner = owner; this.id = id; this.cell = cell; this.outputs = outputs; this.held = held; }
            public StockReservationState State => held == null ? StockReservationState.Closed : StockReservationState.Held;
            public bool Consume()
            {
                if (held == null || committing || owner.batchDepth != 0) return false;
                for (int i = 0; i < outputs.StackCount; i++)
                    if (owner.canProduce?.Invoke(cell, outputs.StackAt(i).item) == false) return false;
                return Settle(true);
            }
            public bool Release() => held != null && !committing && owner.batchDepth == 0 && Settle(false);
            private bool Settle(bool consume)
            {
                foreach (var row in held)
                    if (row.ticket.State != StockReservationState.Held) throw new InvalidOperationException("Ground output reservation was lost.");
                committing = true; owner.batchDepth++;
                try
                {
                    foreach (var row in held)
                        if (!(consume ? row.ticket.Consume() : row.ticket.Release())) throw new InvalidOperationException("Cannot settle ground output reservation.");
                    held = null; owner.outputOwners.Remove(id); owner.Notify(consume); return true;
                }
                finally { committing = false; owner.EndBatch(); }
            }
        }
    }
}
