using System;
using System.Collections.Generic;
using System.Globalization;
using DungeonStory.World.Construction;
using DungeonStory.World.Hauling;
using DungeonStory.World.Inventory;
using DungeonStory.World.Liquids;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Runtime
{
    // Converts liquid collection handles to the existing hauling contracts.
    internal sealed class NaturalWaterSupplies : IWorkSupplyDirectory
    {
        private readonly NaturalIntakeSource intake;
        private readonly Dictionary<string, Source> sources = new(StringComparer.Ordinal);
        private readonly Dictionary<(CellCoord water, CellCoord bank), Source> byLocation = new();
        public NaturalWaterSupplies(NaturalIntakeSource intake) => this.intake = intake;
        public long Revision => intake.Revision;
        public int CountFor(string item) => item == intake.Item ? intake.Banks.Count : 0;
        public IWorkStockSource Read(int index)
        {
            var value = intake.Banks[index];
            if (byLocation.TryGetValue(value, out var cached)) return cached;
            string key = Key(value.water, value.bank);
            if (!sources.TryGetValue(key, out var source)) sources.Add(key, source = new Source(key, intake, value.water, value.bank));
            byLocation.Add(value, source);
            return source;
        }
        private static string Key(CellCoord water, CellCoord bank) => string.Format(CultureInfo.InvariantCulture,
            "$water:{0}:{1}:{2}:{3}", water.X, water.Y, bank.X, bank.Y);
        public bool TryGet(string id, out IWorkStockSource source)
        {
            source = null;
            if (id == null || !id.StartsWith("$water:", StringComparison.Ordinal)) return false;
            if (sources.TryGetValue(id, out var known)) { source = known; return true; }
            // Only registered bank/source pairs can be restored; no arbitrary coordinates.
            for (int i = 0; i < intake.Banks.Count; i++)
            {
                var candidate = Read(i);
                if (candidate.Id == id) { source = candidate; return true; }
            }
            return false;
        }
        private sealed class Source : IWorkStockSource
        {
            private readonly NaturalIntakeSource intake;
            private readonly CellCoord water, bank;
            public string Id { get; }
            public WorkArea Area { get; }
            // Terrain has no stored item inventory. Collection feeds one stock target.
            public InventorySnapshot Inventory => default;
            internal Source(string id, NaturalIntakeSource intake, CellCoord water, CellCoord bank)
            { Id = id; this.intake = intake; this.water = water; this.bank = bank;
                WorkArea area = water; Area = area.WithUpperSideApproaches(requireIntermediateSupport: false).AtStandingCell(bank); }
            public int Available(string item, StockUse use) => use == StockUse.Usable && item == intake.Item ? intake.AvailableAt(bank, water) : 0;
            public bool TryReserve(string carrier, string item, int units, out PickupReservation ticket, StockUse use = StockUse.Usable)
            {
                ticket = default;
                if (string.IsNullOrWhiteSpace(carrier) || Available(item, use) < units || units <= 0 ||
                    !intake.TryReserve(bank, water, units, out var collection)) return false;
                ticket = new PickupReservation(new Pickup(collection, item)); return true;
            }
        }
        private sealed class Pickup : IHaulPickup<StockInventory>
        {
            private readonly NaturalIntakeSource.Collection collection;
            private readonly string item;
            private readonly Func<bool> receive;
            private StockInventory receiver;
            internal Pickup(NaturalIntakeSource.Collection collection, string item)
            { this.collection = collection; this.item = item; receive = Receive; }
            private bool Receive() => receiver.TryAdd(item, collection.Units);
            public bool IsUsable => collection.IsUsable;
            public bool TryExtend(string item, int units) => item == this.item && collection.TryExtend(units);
            public bool Collect(StockInventory bag, double capacityFactor)
            {
                if (bag == null || !bag.RemainingLoad(capacityFactor).TryInclude(item, collection.Units)) return false;
                receiver = bag;
                try { return collection.TryCollect(receive); }
                finally { receiver = null; }
            }
            public void Release() => collection.Release();
        }
    }
}
