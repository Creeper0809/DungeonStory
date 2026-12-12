using DungeonStory.World.Inventory;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Hauling
{
    // A work provider receives pickup rights, never the carrier's mutable bag.
    public readonly struct ActivitySupply
    {
        public string Id { get; }
        public WorkplaceApproach Approach { get; }
        public IHaulSource<PickupReservation> Source { get; }
        public ActivitySupply(string id, WorkplaceApproach approach, IHaulSource<PickupReservation> source)
        { Id = id; Approach = approach; Source = source; }
    }

    public interface IActivitySupplies
    {
        int SourceCount { get; }
        ActivitySupply ReadSource(int index);
        bool TryReadSource(string id, out ActivitySupply source);
        // Read-only cheapest approach; equal costs retain candidate order. No pickup is reserved.
        bool TrySelectSource(string actor, System.Collections.Generic.IReadOnlyList<string> candidates, out int selected);
        int AvailableAt(string source, string item);
        int FreeUnits(string actor, string item);
        int CarriedUnits(string actor, string item);
        bool TryPlanPickup(string actor, WorkplaceApproach pickup, WorkplaceApproach destination, long costLimit, out long cost);
        bool Collect(string actor, PickupReservation pickup);
        bool TryReserveCarried(string actor, string owner, string item, int units, out StockReservation reservation);
        // Spoiled physical cargo may be reserved only for its existing disposal transfer, never for consumption.
        bool TryReserveCarried(string actor, string owner, string item, int units, StockUse use, out StockReservation reservation)
        { reservation = default; return false; }
    }
}
