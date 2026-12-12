using System;
using System.Collections.Generic;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Residents
{
    public enum DiningProgress { Moving, Waiting, Eating, Completed, Cancelled }

    public delegate void ReadResidentDiningRoutes(IReadOnlyList<ServiceLocation> locations, List<long?> costs);

    public interface IResidentDining
    {
        bool TryOrder(string resident, CellCoord start, string itemFilter, ReadResidentDiningRoutes readRoutes,
            Func<Predicate<string>, bool> hasOtherCook, long travelLimit, out string table, out string item);
        bool TryShortenPickup(string resident, CellCoord start, ReadResidentDiningRoutes readRoutes, out string table, out string item);
        DiningProgress AdvanceMeal(string resident, CellCoord cell, bool arrived, double seconds);
        bool TryReadPickup(string resident, out string facility);
        bool TryReadSeat(string resident, out CellCoord cell);
        bool IsCarryingMeal(string resident);
        void CancelMeal(string resident);
        bool ExpectRestoredMeal(string resident, string table, string item, string itemFilter);
    }

    public interface IResidentServices
    {
        long LayoutRevision { get; }
        long AvailabilityRevision { get; }
        void ReadLocations(string facilityTag, List<ServiceLocation> locations);
        bool HoldsSeat(string actor);
        bool TryHoldSeat(string location, string actor) => false;
        bool IsDiningLocation(string location) => false;
        bool TryReadSeatPosition(string location, string actor, out CellCoord cell, out float offsetX)
        { cell=default; offsetX=0; return false; }
        string SeatHolder(string location, int slot);
        bool TrySwitchVisit(string actor, Func<bool> tryStartReplacement);
        bool TryOffer(string location, ResidentServiceRequest request, out string item);
        bool TryBook(string location, string actor, ResidentServiceRequest request, string item, bool restoring = false,
            bool resumingUse = false);
        // Services with a physical completion output grant relief only when that output commits.
        bool DefersUseRecovery(string location) => false;
        bool TryCompleteUse(string location, string actor) => true;
        bool TryBeginUse(string location, string actor);
        bool EndVisit(string location, string actor, bool consume);
    }

    public readonly struct ResidentServiceRequest
    {
        // Route comparison uses an exclusive centisecond bound. Zero removes the limit.
        internal static long TravelLimit(double seconds)
        {
            double cost = Math.Round(seconds * 100d, MidpointRounding.AwayFromZero);
            return seconds == 0 || cost >= long.MaxValue ? long.MaxValue : (long)cost + 1;
        }
        public string FacilityTag { get; }
        public string ItemTag { get; }
        public string RequiredItem { get; }
        public string ExcludedItem { get; }
        public bool AllowsItem(string item) => (RequiredItem == null || item == RequiredItem) && item != ExcludedItem;
        internal bool IsSleep { get; }
        internal ResidentServiceRequest(string facilityTag, string itemTag, bool isSleep = false, string requiredItem = null, string excludedItem = null)
        {
            FacilityTag = facilityTag;
            ItemTag = itemTag; IsSleep = isSleep; RequiredItem = requiredItem; ExcludedItem = excludedItem;
        }
    }

    public readonly struct ServiceLocation
    {
        public readonly string Id;
        public readonly CellCoord Cell;
        public readonly int Capacity;
        public ServiceLocation(string id, CellCoord cell, int capacity = 1) { Id = id; Cell = cell; Capacity = capacity; }
    }
}
