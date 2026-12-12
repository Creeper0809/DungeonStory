using System;
using System.Collections.Generic;
using DungeonStory.World.Construction;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Industry
{
    public interface IShopFacilities : IRestaurantFacilities
    {
        long LayoutRevision { get; }
        IEnumerable<ShopStation> Stations { get; }
        bool TryGet(string id, out ShopStation station);
        bool HasStock(ShopStation shelf);
        bool TryTakeUnit(ShopStation shelf, Inventory.StockInventory.TransferPort destination);
        bool IsRegisteredMerchandise(string item);
    }

    internal enum ShopStationKind { Shelf, Checkout, Kitchen, DiningTable }

    // One installed fixture. Rebuilding with the same ID creates a new identity.
    public sealed class ShopStation
    {
        public string Id { get; }
        internal string FacilityId { get; }
        internal CellCoord Cell { get; }
        internal WorkArea Area { get; }
        internal ShopStationKind Kind { get; }
        public string Item { get; }
        internal int UnitPrice { get; }
        internal double ServiceSeconds { get; }
        internal int BuffetTarget { get; }
        internal bool RequiresResident { get; }

        private ShopStation(string id, CellCoord cell, Footprint shape, ShopStationKind kind,
            string item, int unitPrice, double seconds, int buffetTarget = 0, bool requiresResident = true, string facilityId = null)
        {
            if (string.IsNullOrWhiteSpace(id) || facilityId != null && string.IsNullOrWhiteSpace(facilityId) ||
                shape == null || !double.IsFinite(seconds) || seconds <= 0)
                throw new ArgumentException("A shop station needs a placement, footprint and positive service time.");
            Id = id; FacilityId = facilityId ?? id; Cell = cell; Area = new WorkArea(cell, shape).WithBodyHeightSideApproaches(); Kind = kind;
            Item = item; UnitPrice = unitPrice; ServiceSeconds = seconds;
            if (buffetTarget < 0) throw new ArgumentOutOfRangeException(nameof(buffetTarget));
            BuffetTarget = buffetTarget;
            RequiresResident = requiresResident;
        }

        public static ShopStation Shelf(string id, CellCoord cell, Footprint shape, string item, int unitPrice, double seconds, string facilityId = null)
        {
            if (string.IsNullOrWhiteSpace(item) || unitPrice < 1)
                throw new ArgumentException("A shelf needs merchandise and a positive price.");
            return new ShopStation(id, cell, shape, ShopStationKind.Shelf, item, unitPrice, seconds, facilityId: facilityId);
        }

        public static ShopStation Kitchen(string id, CellCoord cell, Footprint shape, int buffetTarget = 0, bool requiresResident = true) =>
            new ShopStation(id, cell, shape, ShopStationKind.Kitchen, null, 0, 1, buffetTarget, buffetTarget == 0 || requiresResident);
        public static ShopStation DiningTable(string id, CellCoord cell, Footprint shape, string facilityId = null) =>
            new ShopStation(id, cell, shape, ShopStationKind.DiningTable, null, 0, 1, facilityId: facilityId);

        public static ShopStation Checkout(string id, CellCoord cell, Footprint shape, double seconds, string facilityId = null) =>
            new ShopStation(id, cell, shape, ShopStationKind.Checkout, null, 0, seconds, facilityId: facilityId);

        internal static bool TryResolve(IShopFacilities facilities, string id, ShopStationKind kind, out ShopStation station)
        {
            station = null;
            if (string.IsNullOrEmpty(id)) return false;
            if (id.StartsWith("service:", StringComparison.Ordinal))
                return facilities.TryGet(id, out station) && station.Kind == kind;
            // Old saves and direct facility commands use the physical fixture ID.
            foreach (var candidate in facilities.Stations)
                if (candidate.Kind == kind && candidate.FacilityId == id)
                {
                    if (station != null) { station = null; return false; }
                    station = candidate;
                }
            return station != null;
        }
    }
}
