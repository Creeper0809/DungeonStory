using System;
using DungeonStory.World.Inventory;

namespace DungeonStory.World.Hauling
{
    // A carrier can collect or release only the specific reservation issued to it.
    public readonly struct PickupReservation : IHaulPickup<StockInventory>
    {
        public System.Collections.Generic.IReadOnlyList<FoodExposureDose> ReadFoodExposures() => reservation.ReadFoodExposures();
        private readonly StockReservation reservation;
        private readonly IHaulPickup<StockInventory> material;
        private sealed class Portion
        {
            internal readonly StockReservation Source;
            internal readonly string Item;
            internal readonly int Units;
            internal bool Closed;
            internal Portion(StockReservation source, string item, int units)
            { Source = source; Item = item; Units = units; }
        }

        private readonly Portion portion;
        public StockReservation StockClaim => reservation;
        public bool IsUsable => material != null ? material.IsUsable : portion == null ? reservation.State == StockReservationState.Held :
            !portion.Closed && portion.Source.State == StockReservationState.Held;
        internal PickupReservation(StockReservation reservation) { this.reservation = reservation; portion = null; material = null; }
        private PickupReservation(Portion portion) { reservation = default; this.portion = portion; material = null; }
        public PickupReservation(IHaulPickup<StockInventory> material)
        { this.material = material ?? throw new ArgumentNullException(nameof(material)); reservation = default; portion = null; }

        // The holder of a whole stock claim can issue a single-use pickup against it.
        // Cancelling the pickup leaves those units reserved for another carrier.
        public PickupReservation ForPortion(string item, int units) =>
            new PickupReservation(new Portion(reservation, item, units));
        public bool TryConsumeIf(Func<bool> commit) => reservation.TryConsumeIf(commit);
        public bool Collect(StockInventory receiver, double capacityFactor = 1)
        {
            if (material != null) return material.Collect(receiver, capacityFactor);
            if (portion == null) return reservation.Collect(receiver, capacityFactor);
            if (portion.Closed) return false;
            portion.Closed = true;
            if (portion.Source.CollectPortion(portion.Item, portion.Units, receiver, capacityFactor)) return true;
            portion.Closed = false;
            return false;
        }
        public void Release()
        {
            if (material != null) material.Release();
            else if (portion == null) reservation.Release();
            else portion.Closed = true;
        }
        bool IHaulPickup<StockInventory>.TryExtend(string item, int units) =>
            material != null ? material.TryExtend(item, units) : portion == null && reservation.TryExtend(item, units);
    }

    [DungeonStory.World.Loading.PrepareOnWorldLoad(nameof(TryReservePickup))]
    public static class StockPickups
    {
        private sealed class Physical : IHaulPickup<StockInventory>
        {
            private readonly ProductPickup reservation;
            internal Physical(ProductPickup reservation) => this.reservation = reservation;
            public bool IsUsable => reservation.IsUsable;
            public bool Collect(StockInventory bag, double capacityFactor) => reservation.Collect(bag,capacityFactor);
            public void Release() => reservation.Release();
            public bool TryExtend(string item, int units) => false; // Other stops may require different item conditions.
        }
        internal static PickupReservation PhysicalPickup(ProductPickup reservation) => new(new Physical(reservation));
        public static bool TryReservePickup(this StockInventory stock, string owner, string item, int units, out PickupReservation pickup, StockUse use = StockUse.Usable)
        {
            bool reserved = stock.TryReserve(owner, item, units, use, out var reservation);
            pickup = new PickupReservation(reservation);
            return reserved;
        }
    }
}
