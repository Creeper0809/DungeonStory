using System;
using System.Collections.Generic;

namespace DungeonStory.World.Inventory
{
    public sealed partial class StockInventory
    {
        private StockLifecycle lifecycle;
        private string storageClimate;
        private PerishableStock perishables;
        private bool retired;
        internal StockLifecycle Lifecycle => lifecycle;
        internal string StorageClimate => storageClimate;
        public int LotCount => perishables?.LotCount ?? 0;
        public SavedStockLot[] CaptureLots() => lifecycle == null ? Array.Empty<SavedStockLot>() : lifecycle.CaptureStock(this);
        public InventoryStack[] CaptureDurableStock()
        {
            var rows = new List<InventoryStack>(stacks.Count);
            foreach (var row in stacks) if (!IsPerishable(row.Key)) rows.Add(new InventoryStack(row.Key, row.Value));
            return rows.ToArray();
        }
        // The owning NPC/container leaves simulation. Held cargo must be settled first.
        public bool TryRetire()
        {
            if (retired || outgoing?.HasClaims == true || reservedGrowth != 0 || incomingInstanceUnits != 0 || instanceOwner != null) return false;
            perishables?.Retire();
            lifecycle?.ReleaseOwnedClimate(this, storageClimate);
            perishables = null; lifecycle = null; storageClimate = null;
            stacks.Clear(); countedTotal = 0; countedGrams = 0; retired = true;
            NotifyContentsChanged(); return true;
        }
        public StockLotSnapshot ReadLot(int index) => perishables != null ? perishables.Read(index) : throw new ArgumentOutOfRangeException(nameof(index));
        public int UsableCount(string item) => CountForUse(item, StockUse.Usable);
        public int SpoiledCount(string item) => CountForUse(item, StockUse.Disposal);
        public int SpoiledUnits => perishables?.SpoiledUnits ?? 0;
        public int Available(string item, StockUse use)
        {
            if (use != StockUse.Usable && use != StockUse.Disposal) throw new ArgumentOutOfRangeException(nameof(use));
            int eligible = CountForUse(item, use);
            return outgoing?.Available(item, eligible, use) ?? eligible;
        }
        internal bool IsPerishable(string item) => lifecycle?.Definition(item) != null;
        private bool ContainsFood(StockLoad load)
        {
            for (int i = 0; i < load.StackCount; i++) if (IsPerishable(load.StackAt(i).item)) return true;
            return false;
        }
        private int CountForUse(string item, StockUse use) => IsPerishable(item)
            ? perishables?.Count(item, use) ?? 0 : use == StockUse.Usable ? Count(item) : 0;

        internal void ValidateLifecycleBinding(StockLifecycle life)
        {
            if (retired) throw new InvalidOperationException("The inventory has left simulation.");
            if (lifecycle != null) throw new InvalidOperationException("The inventory already belongs to a storage lifecycle.");
            if (outgoing != null) throw new InvalidOperationException("Bind storage before reserving its contents.");
            foreach (var item in stacks.Keys)
                if (life.Definition(item) != null && RequiresIdentity?.Invoke(item) == true)
                    throw new ArgumentException("Counted food preservation cannot replace individual-item ownership.");
        }
        internal void BindLifecycle(StockLifecycle life, string context, SavedStockLot[] saved = null)
        {
            ValidateLifecycleBinding(life);
            lifecycle = life; storageClimate = context;
            if (saved != null)
                foreach (var row in saved) EnsurePerishables().AddRestored(row);
            else
                foreach (var row in stacks)
                    if (IsPerishable(row.Key)) EnsurePerishables().AddFresh(row.Key, row.Value);
            MarkChanged();
        }
        internal void RelocateClimate(string context)
        {
            string previous = storageClimate;
            perishables?.Expire();
            perishables?.Relocate(context); storageClimate = context;
            instanceOwner?.RelocatePreservation(instanceContainer, this);
            if (previous != context) lifecycle.ReleaseOwnedClimate(this, previous);
        }
        private PerishableStock EnsurePerishables() => perishables ??= new PerishableStock(this, lifecycle, storageClimate);
        internal StockReservationState ReservationState(OutgoingStockLedger.Ticket ticket) => outgoing?.State(ticket) ?? StockReservationState.Closed;
        internal StockUse ReservationUse(OutgoingStockLedger.Ticket ticket) => outgoing?.Use(ticket) ?? StockUse.Usable;
        internal void InvalidateFoodReservation(OutgoingStockLedger.Ticket ticket)
        {
            if (outgoing == null || !outgoing.Invalidate(ticket)) return;
            perishables.Release(ticket); SettleExchange(ticket, false);
        }
        internal void FoodExpired() => NotifyContentsChanged();
        private bool CanTransferFood(StockInventory receiver, string item)
        {
            if (!IsPerishable(item) && !receiver.IsPerishable(item)) return true;
            return ReferenceEquals(lifecycle, receiver.lifecycle) && IsPerishable(item) && receiver.IsPerishable(item);
        }
        private bool CanTransferFood(StockInventory receiver, StockLoad items)
        {
            for (int i = 0; i < items.StackCount; i++) if (!CanTransferFood(receiver, items.StackAt(i).item)) return false;
            return true;
        }

        // Exchange resource holds share the stock ticket. Expiry releases them before observers run.
        private readonly struct ExchangeHold
        {
            internal readonly int Growth, FluidUnits;
            internal readonly StockLoad Outputs;
            internal readonly FluidStock Tank;
            internal readonly FluidTreatment Treatment;
            internal readonly FluidBatchReservation Fluids;
            internal ExchangeHold(int growth, StockLoad outputs, FluidStock tank, int fluidUnits, FluidTreatment treatment, FluidBatchReservation fluids)
            { Growth = growth; Outputs = outputs; Tank = tank; FluidUnits = fluidUnits; Treatment = treatment; Fluids = fluids; }
        }
        private Dictionary<long, ExchangeHold> exchanges;
        private void RememberExchange(OutgoingStockLedger.Ticket ticket, int growth, StockLoad outputs, FluidStock tank, int fluidUnits, FluidTreatment treatment, FluidBatchReservation fluids)
        {
            exchanges ??= new Dictionary<long, ExchangeHold>();
            exchanges.Add(ticket.Sequence, new ExchangeHold(growth, outputs, tank, fluidUnits, treatment, fluids));
        }
        private void SettleExchange(OutgoingStockLedger.Ticket ticket, bool consume)
        {
            if (exchanges == null || !exchanges.TryGetValue(ticket.Sequence, out var hold)) return;
            hold.Fluids?.Settle(consume);
            if ((hold.FluidUnits > 0 || hold.Treatment != null) && !(hold.Treatment != null ? hold.Tank.SettleTreatment(hold.FluidUnits, consume, hold.Treatment) : hold.Tank.Settle(hold.FluidUnits, consume)))
                throw new InvalidOperationException("Lost reserved production fluid.");
            exchanges.Remove(ticket.Sequence); reservedGrowth -= hold.Growth; ChangeProductionOutputs(hold.Outputs, -1);
        }
    }
}
