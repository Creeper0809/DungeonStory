using System;

namespace DungeonStory.World.Inventory
{
    public readonly partial struct StockReservation
    {
        private readonly StockInventory stock;
        private readonly OutgoingStockLedger.Ticket ticket;
        internal StockReservation(StockInventory stock, OutgoingStockLedger.Ticket ticket)
        { this.stock = stock; this.ticket = ticket; }
        internal OutgoingStockLedger.Ticket Ticket => ticket;
        public StockReservationState State => stock?.ReservationState(ticket) ?? StockReservationState.Closed;
        public bool Holds(string item, int units) => stock != null && ticket.Source.HoldsExactly(ticket, item, units);
        public bool Consume() => stock != null && stock.ConsumeReserved(ticket);
        public bool TryConsumeIf(Func<bool> commit) => stock != null && stock.ConsumeReserved(ticket, commit);
        public bool TryConsumeIf(string owner, string item, int units, Func<bool> commit) =>
            stock != null && ticket.Owner == owner && ticket.Source.HoldsExactly(ticket, item, units) &&
            stock.ConsumeReserved(ticket, commit);
        public bool TryExtend(string item, int units) => stock != null && stock.TryExtendReservation(ticket, item, units);
        public bool Collect(StockInventory receiver, double capacityFactor = 1) =>
            stock != null && stock.TryTransferReservedTo(ticket, receiver, capacityFactor);
        // The callback commits the receiver's business ledger only; it must not edit inventory or publish observers.
        // Quantity, freshness and capacity are validated before it runs. Notifications follow the physical handoff.
        public bool CollectIf<T>(StockInventory receiver, T context, Func<T, bool> commit, double capacityFactor = 1) =>
            stock != null && commit != null && stock.TryTransferReservedTo(ticket, receiver, capacityFactor, context, commit);
        public bool CollectPortion(string item, int units, StockInventory receiver, double capacityFactor = 1) =>
            stock != null && stock.TryTransferPortion(ticket, item, units, receiver, capacityFactor);
        public bool Release() => stock != null && stock.ReleaseReservation(ticket);
    }
}
