using System;
using DungeonStory.World.Inventory;

namespace DungeonStory.World.Hauling
{
    // A workflow keeps its durable physical reservation. A carrier borrows it for the
    // same pickup/destination procedure as counted cargo, without acquiring a second claim.
    public sealed class ReservedIndividualDelivery : IHaulSource<ReservedIndividualDelivery.Pickup>, IHaulDestination
    {
        private readonly string carrier, item;
        private readonly ItemInstanceReservation reservation;
        private bool leased;
        private string receivingContainer;
        string IHaulDestination.Id => receivingContainer;
        public ReservedIndividualDelivery(string carrier, string item, ItemInstanceReservation reservation)
        {
            this.carrier = carrier ?? throw new ArgumentNullException(nameof(carrier));
            this.item = item ?? throw new ArgumentNullException(nameof(item));
            this.reservation = reservation;
        }
        public bool TryCollect(string worker, string container, double capacityFactor)
        {
            if (worker != carrier || container == null || leased) return false;
            receivingContainer = container;
            var booking = new HaulBooking<Pickup, string>();
            if (!booking.TryStart(this, worker, new HaulLine(this, item, 1))) return false;
            try { return booking.TryCollect(container, capacityFactor); }
            finally { booking.Cancel(); receivingContainer = null; }
        }
        bool IHaulDestination.TryReserve(string requestedItem, int units, bool restoring)
        {
            if (leased || requestedItem != item || units != 1 || restoring) return false;
            leased = true; return true;
        }
        void IHaulDestination.Release(string requestedItem, int units)
        {
            if (!leased || requestedItem != item || units != 1) throw new InvalidOperationException("Lost individual delivery lease.");
            leased = false;
        }
        bool IHaulSource<Pickup>.TryReserve(string worker, string requestedItem, int units, out Pickup ticket, StockUse use)
        {
            ticket = default;
            if (use != StockUse.Usable || !leased || worker != carrier || requestedItem != item || units != 1) return false;
            ticket = new Pickup(this); return true;
        }
        public readonly struct Pickup : IHaulPickup<string>
        {
            private readonly ReservedIndividualDelivery delivery;
            internal Pickup(ReservedIndividualDelivery delivery) { this.delivery = delivery; }
            public bool IsUsable => delivery != null && delivery.leased;
            public bool TryExtend(string item, int units) => false; // One specifically reserved physical object.
            public bool Collect(string bag, double factor) => delivery != null && delivery.leased &&
                bag == delivery.receivingContainer && delivery.reservation.TransferTo(bag, factor);
            public void Release() { /* The owning workflow, not its temporary carrier, releases the physical claim. */ }
        }
    }
}
