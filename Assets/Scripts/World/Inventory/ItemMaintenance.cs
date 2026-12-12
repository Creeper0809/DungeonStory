using System;

namespace DungeonStory.World.Inventory
{
    public sealed partial class ItemInstances
    {
        public bool CanReserveMaintenance(string instance, StockExchange stock, StockLoad inputs, StockLoad outputs, bool dismantle, double restoredCondition)
        {
            if (stock == null || !double.IsFinite(restoredCondition) || restoredCondition < 0 || restoredCondition > 1 ||
                instance == null || !entries.TryGetValue(instance, out var entry) || entry.ReservedBy != null || entry.Committing ||
                entry.Preservation?.Spoiled == true || !containers.TryGetValue(entry.Container, out var container) || !ReferenceEquals(container, stock.Inventory) ||
                !dismantle && (outputs.StackCount != 0 || restoredCondition <= entry.Condition)) return false;
            for (int i = 0; i < inputs.StackCount; i++)
            { var row = inputs.StackAt(i); if (container.Available(row.item) < row.units) return false; }
            for (int i = 0; i < outputs.StackCount; i++) if (!container.AllowsOutput(outputs.StackAt(i).item)) return false;
            return Math.Max(0, outputs.TotalUnits - inputs.TotalUnits - (dismantle ? 1 : 0)) <= container.AvailableSpace;
        }
        public bool TryReserveMaintenance(string instance, string owner, StockExchange stock,
            StockLoad inputs, StockLoad outputs, bool dismantle, double restoredCondition, out IStockOperation reservation)
            => ReserveMaintenance(instance, owner, stock, inputs, outputs, dismantle, restoredCondition, false, out reservation);
        public bool TryRestoreMaintenance(string instance, string owner, StockExchange stock,
            StockLoad inputs, StockLoad outputs, bool dismantle, double restoredCondition, out IStockOperation reservation)
            => ReserveMaintenance(instance, owner, stock, inputs, outputs, dismantle, restoredCondition, true, out reservation);
        private bool ReserveMaintenance(string instance, string owner, StockExchange stock,
            StockLoad inputs, StockLoad outputs, bool dismantle, double restoredCondition, bool restoring, out IStockOperation reservation)
        {
            reservation = null;
            if (!restoring && !CanReserveMaintenance(instance, stock, inputs, outputs, dismantle, restoredCondition)) return false;
            if (stock == null || !double.IsFinite(restoredCondition) || restoredCondition < 0 || restoredCondition > 1 ||
                instance == null || !entries.TryGetValue(instance, out var entry) || entry.Committing ||
                entry.Preservation?.Spoiled == true || !containers.TryGetValue(entry.Container, out var container) ||
                !ReferenceEquals(container, stock.Inventory) ||
                !dismantle && (outputs.StackCount != 0 || restoredCondition <= entry.Condition)) return false;
            for (int i = 0; i < outputs.StackCount; i++)
                if (!container.AllowsOutput(outputs.StackAt(i).item)) return false;
            ItemInstanceReservation target;
            if (restoring ? !TryResumeReservation(instance, owner, out target) || !target.ExpectsDestination(null) : !TryReserve(instance, owner, null, out target)) return false;
            int growth = Math.Max(0, outputs.TotalUnits - inputs.TotalUnits - (dismantle ? 1 : 0));
            bool reserved = false;
            try
            {
                if (!container.TryReserveLoad(owner, inputs, growth, out var ticket, outputs)) return false;
                reservation = new Maintenance(this, instance, target, container, ticket, dismantle, restoredCondition);
                reserved = true;
                return true;
            }
            finally { if (!reserved) target.Release(); }
        }

        private sealed class Maintenance : IStockOperation
        {
            private readonly ItemInstances items;
            private readonly string instance;
            private readonly ItemInstanceReservation target;
            private readonly StockInventory stock;
            private readonly OutgoingStockLedger.Ticket ticket;
            private readonly bool dismantle;
            private readonly double restoredCondition;
            private bool closed, busy;
            internal Maintenance(ItemInstances items, string instance, ItemInstanceReservation target, StockInventory stock,
                OutgoingStockLedger.Ticket ticket, bool dismantle, double restoredCondition)
            {
                this.items = items; this.instance = instance; this.target = target; this.stock = stock;
                this.ticket = ticket; this.dismantle = dismantle; this.restoredCondition = restoredCondition;
            }
            public StockReservationState State => closed ? StockReservationState.Closed :
                target.State != StockReservationState.Held ? StockReservationState.Expired : stock.ReservationState(ticket);

            public bool Consume()
            {
                if (busy || State != StockReservationState.Held || !items.entries.TryGetValue(instance, out var entry) ||
                    entry.Committing || entry.Destination != null || entry.Preservation?.Spoiled == true ||
                    !items.containers.TryGetValue(entry.Container, out var container) || !ReferenceEquals(container, stock)) return false;
                busy = true; entry.Committing = true;
                bool consumed = false;
                try
                {
                    consumed = stock.ConsumeReserved(ticket, () =>
                    {
                        if (dismantle)
                        {
                            entry.Preservation?.Detach();
                            items.entries.Remove(instance);
                            stock.DetachInstance(entry.Item);
                        }
                        else entry.Condition = Math.Max(entry.Condition, restoredCondition);
                        entry.ReservedBy = entry.Destination = null; entry.Claim = 0; entry.DisposalClaim = false;
                        items.Revision++;
                        entry.Committing = false;
                        closed = true;
                        return true;
                    });
                    if (!consumed) return false;
                }
                finally { entry.Committing = false; busy = false; }
                // Counted inputs and outputs are committed before the instance notification.
                items.Publish(entry);
                return true;
            }

            public bool Release()
            {
                if (closed || busy) return false;
                busy = true;
                try
                {
                    if (!stock.ReleaseReservation(ticket)) return false;
                    if (target.State == StockReservationState.Held && !target.Release())
                        throw new InvalidOperationException("Lost maintenance target reservation.");
                    closed = true;
                    return true;
                }
                finally { busy = false; }
            }
        }
    }
}
