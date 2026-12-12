using System;
using System.Collections.Generic;
using System.Globalization;
using DungeonStory.World.Environment;
using DungeonStory.World.Inventory;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Runtime
{
    // Composition adapter: supplies climate observations to Inventory, never changes food quantities.
    internal sealed class WorldStockStorage
    {
        private readonly GridWorld world;
        private readonly StockLifecycle lifecycle = new();
        private readonly Dictionary<string, PerishabilityDefinition> definitions = new(StringComparer.Ordinal);
        private readonly Dictionary<CellCoord, HomeClimate> home = new();
        private readonly Dictionary<string, ActorClimate> carried = new(StringComparer.Ordinal);
        private readonly OutdoorClimate outdoors;
        // Same initial climate as the room-temperature owner; actual step inputs replace it before ageing.
        private double outdoorTemperature = 20;
        private bool requireSavedMetadata;
        private bool migrateUntrackedFood;
        private long nextTransit;
        internal WorldStockStorage(GridWorld world) { this.world = world; outdoors = new OutdoorClimate(this); }
        internal bool Enabled => definitions.Count > 0;
        internal PerishabilityDefinition Definition(string item) => definitions.TryGetValue(item, out var definition) ? definition : null;
        internal void BindLoose(StockInventory stock, string site, int x, int y)
        {
            if (site == WorldSites.Local) BindHome(stock, null, new CellCoord(x, y), Array.Empty<SavedStockLot>());
            else BindOutdoor(stock, Array.Empty<SavedStockLot>());
        }
        internal void BeginRestore(int version) { requireSavedMetadata = version >= 77; migrateUntrackedFood = version is 77 or 78; }
        internal void EndRestore() { requireSavedMetadata = false; migrateUntrackedFood = false; }
        internal void ReserveRestoredIds(long maximum) => lifecycle.ReserveRestoredLotIdsThrough(maximum);
        internal void Register(string item, PerishabilityDefinition definition)
        {
            if (!lifecycle.TryRegisterDefinition(item, definition)) throw new ArgumentException("Invalid or duplicate food preservation: " + item);
            definitions.Add(item, definition);
        }
        internal void CopyDefinitionsTo(WorldStockStorage target)
        { foreach (var row in definitions) target.Register(row.Key, row.Value); }

        internal void BindHome(StockInventory stock, string owner, CellCoord cell, SavedStockLot[] saved)
        {
            if (!Enabled)
            {
                if (saved is { Length: > 0 }) throw new ArgumentException("Saved food has no preservation definitions.");
                return;
            }
            if (stock.Capacity == 0) return;
            if (!home.TryGetValue(cell, out var climate)) home.Add(cell, climate = new HomeClimate(world.Environment.Query, cell));
            Bind(stock, climate, saved);
        }
        internal void BindBag(StockInventory stock, string actor, CellCoord cell, SavedStockLot[] saved)
        {
            if (!Enabled)
            {
                if (saved is { Length: > 0 }) throw new ArgumentException("Saved food has no preservation definitions.");
                return;
            }
            if (!carried.TryGetValue(actor, out var climate)) carried.Add(actor, climate = new ActorClimate(this, actor));
            Bind(stock, climate, saved);
        }
        internal void BindOutdoor(StockInventory stock, SavedStockLot[] saved = null)
        { if (Enabled) Bind(stock, outdoors, saved); }
        internal void BindTravelBag(StockInventory stock, string actor, SavedStockLot[] saved) => BindBag(stock, actor, default, saved);
        internal void BindMoving(StockInventory stock, Func<CellCoord?> position, SavedStockLot[] saved)
        {
            BindTemperature(stock, () => position() is CellCoord cell ? Temperature(world.Environment.Query, cell) : outdoorTemperature, saved);
        }
        internal void BindTemperature(StockInventory stock, Func<double> temperature, SavedStockLot[] saved)
        {
            if (!Enabled)
            {
                if (saved is { Length: > 0 }) throw new ArgumentException("Saved food has no preservation definitions.");
                return;
            }
            Bind(stock, new MovingClimate("transit:" + checked(++nextTransit).ToString(CultureInfo.InvariantCulture), temperature), saved, true);
        }
        private void Bind(StockInventory stock, IStockClimate climate, SavedStockLot[] saved, bool owned = false)
        {
            if (requireSavedMetadata && saved == null) throw new ArgumentException("Missing saved food metadata for " + climate.Id);
            if (saved == null) lifecycle.Bind(stock, climate, owned);
            else lifecycle.BindRestored(stock, climate, saved, owned, migrateUntrackedFood);
        }
        internal void Advance(double elapsed, EnvironmentStepInputs inputs)
        {
            if (!Enabled) return;
            outdoorTemperature = inputs.OutdoorTemperature;
            lifecycle.Advance(elapsed);
        }
        private static double Temperature(EnvironmentQuery environment, CellCoord cell)
        {
            if (!environment.TryGetValue(EnvironmentChannels.Temperature, cell, out float value))
                throw new InvalidOperationException("Storage has no temperature at " + cell);
            return value;
        }
        private sealed class HomeClimate : IStockClimate
        {
            private readonly EnvironmentQuery environment;
            private readonly CellCoord cell;
            public string Id { get; }
            internal HomeClimate(EnvironmentQuery environment, CellCoord cell)
            {
                this.environment = environment; this.cell = cell;
                Id = "home:" + cell.X.ToString(CultureInfo.InvariantCulture) + ":" + cell.Y.ToString(CultureInfo.InvariantCulture);
            }
            public double ReadTemperature() => Temperature(environment, cell);
        }
        private sealed class ActorClimate : IStockClimate
        {
            private readonly WorldStockStorage storage;
            private readonly string actor;
            public string Id { get; }
            internal ActorClimate(WorldStockStorage storage, string actor) { this.storage = storage; this.actor = actor; Id = "actor:" + actor; }
            public double ReadTemperature() => storage.world.TryReadHomeStorageCell(actor, out var cell)
                ? Temperature(storage.world.Environment.Query, cell) : storage.outdoorTemperature;
        }
        private sealed class OutdoorClimate : IStockClimate
        {
            private readonly WorldStockStorage storage;
            internal OutdoorClimate(WorldStockStorage storage) => this.storage = storage;
            public string Id => "outdoors";
            public double ReadTemperature() => storage.outdoorTemperature;
        }
        private sealed class MovingClimate : IStockClimate
        {
            private readonly Func<double> temperature;
            public string Id { get; }
            internal MovingClimate(string id, Func<double> temperature) { Id = id; this.temperature = temperature; }
            public double ReadTemperature() => temperature();
        }
    }
}
