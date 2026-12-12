using System;
using System.Collections.Generic;
using DungeonStory.World.Environment;
using DungeonStory.World.Inventory;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Runtime
{
    internal sealed class WorldStockExposureDefinition
    {
        internal string Item { get; }
        internal string Channel { get; }
        internal double GasPerUnitPerSecond { get; }
        internal double PollutionPerUnitPerSecond { get; }
        internal WorldStockExposureDefinition(string item, string channel, double gasPerUnitPerSecond, double pollutionPerUnitPerSecond)
        {
            if (string.IsNullOrWhiteSpace(item) || string.IsNullOrWhiteSpace(channel) ||
                !double.IsFinite(gasPerUnitPerSecond) || gasPerUnitPerSecond < 0 ||
                !double.IsFinite(pollutionPerUnitPerSecond) || pollutionPerUnitPerSecond < 0 ||
                gasPerUnitPerSecond == 0 && pollutionPerUnitPerSecond == 0)
                throw new ArgumentException("Invalid stock exposure item, gas channel or rates.");
            Item = item; Channel = channel;
            GasPerUnitPerSecond = gasPerUnitPerSecond; PollutionPerUnitPerSecond = pollutionPerUnitPerSecond;
        }
    }

    internal readonly struct WorldStockExposureResult
    {
        internal int RejectedGasSources { get; }
        internal int RejectedPollutionSources { get; }
        internal WorldStockExposureResult(int gas, int pollution)
        { RejectedGasSources = gas; RejectedPollutionSources = pollution; }
    }

    // Derived stock locations/rates only. Inventory and the existing environment owners retain all state authority.
    internal sealed class WorldStockExposure
    {
        private readonly GridWorld world;
        private readonly WorldStockExposureDefinition[] definitions;
        private readonly Dictionary<string, List<WorldStockExposureDefinition>> byItem = new(StringComparer.Ordinal);
        private readonly List<Source> sources = new();
        private EnvironmentEmission[] emissions = Array.Empty<EnvironmentEmission>();
        private readonly Dictionary<(CellCoord Cell, string Channel), double> pendingGas = new();
        private readonly Dictionary<CellCoord, double> pendingPollution = new();
        private double pendingSeconds;
        private double sourceSeconds;
        private WorldStockExposureResult lastResult;
        private long layout = -1, stock = -1, ground = -1, construction = -1;

        internal WorldStockExposure(GridWorld world, IReadOnlyList<WorldStockExposureDefinition> definitions)
        {
            this.world = world ?? throw new ArgumentNullException(nameof(world));
            if (definitions == null) throw new ArgumentNullException(nameof(definitions));
            this.definitions = new WorldStockExposureDefinition[definitions.Count];
            var pairs = new HashSet<(string item, string channel)>();
            for (int i = 0; i < definitions.Count; i++)
            {
                var definition = definitions[i] ?? throw new ArgumentException("Missing stock exposure definition.");
                bool gasRegistered = false;
                foreach (var gas in world.Environment.GasDefinitions)
                    if (gas.Channel == definition.Channel) { gasRegistered = true; break; }
                if (!world.Facilities.AcceptsCountedItem(definition.Item) || !RegisteredItem(definition.Item) || !gasRegistered ||
                    !pairs.Add((definition.Item, definition.Channel)))
                    throw new ArgumentException("Invalid or duplicate stock exposure binding: " + definition.Item + " / " + definition.Channel);
                this.definitions[i] = definition;
                if (!byItem.TryGetValue(definition.Item, out var list))
                    byItem.Add(definition.Item, list = new List<WorldStockExposureDefinition>());
                list.Add(definition);
            }
        }

        private bool RegisteredItem(string item)
        {
            foreach (string registered in world.Facilities.ItemIds) if (registered == item) return true;
            return false;
        }

        internal WorldStockExposureDefinition[] CopyDefinitions() => (WorldStockExposureDefinition[])definitions.Clone();

        internal WorldStockExposureResult Advance(double seconds)
        {
            if (!double.IsFinite(seconds) || seconds < 0) throw new ArgumentOutOfRangeException(nameof(seconds));
            if (seconds == 0 || definitions.Length == 0) return default;
            RefreshSources();
            sourceSeconds += seconds;
            pendingSeconds += seconds;
            if (pendingSeconds + 1e-12 < world.WorkStepDurationSeconds) return lastResult;
            AccumulateSources();
            return Publish();
        }

        private void AccumulateSources()
        {
            double seconds = sourceSeconds;
            if (seconds == 0) return;
            // Reject invalid amounts before any output from this step reaches an owner.
            foreach (var source in sources)
                if (!double.IsFinite(source.GasRate * seconds) || source.GasRate * seconds > float.MaxValue ||
                    !double.IsFinite(source.PollutionRate * seconds))
                    throw new ArgumentOutOfRangeException(nameof(seconds), "Stock exposure amount exceeds the environment's supported range.");
            foreach (var source in sources)
            {
                var key = (source.Cell, source.Channel);
                pendingGas.TryGetValue(key, out double gas);
                pendingGas[key] = gas + source.GasRate * seconds;
                pendingPollution.TryGetValue(source.Cell, out double pollution);
                pendingPollution[source.Cell] = pollution + source.PollutionRate * seconds;
            }
            sourceSeconds = 0;
        }

        private WorldStockExposureResult Publish()
        {
            int rejectedGas = 0, rejectedPollution = 0;
            if (emissions.Length < pendingGas.Count) Array.Resize(ref emissions, Math.Max(pendingGas.Count, Math.Max(4, emissions.Length * 2)));
            int emissionCount = 0;
            foreach (var pair in pendingGas)
            {
                if (pair.Value <= 0) continue;
                if (!double.IsFinite(pair.Value) || pair.Value > float.MaxValue)
                    throw new InvalidOperationException("Accumulated stock gas exceeds the supported range.");
                if (world.Environment.CanReceiveEmission(pair.Key.Channel, pair.Key.Cell))
                    emissions[emissionCount++] = new EnvironmentEmission(pair.Key.Channel, pair.Key.Cell, (float)pair.Value);
                else rejectedGas++;
            }
            // Publish a single batch per work interval; individual deposits invalidate global caches.
            if (emissionCount > 0) world.Environment.Emissions.Deposit(emissions.AsSpan(0, emissionCount));
            foreach (var pair in pendingPollution)
                if (pair.Value > 0 && (world.StockPollution == null || !world.StockPollution.TryAddPollution(pair.Key, pair.Value)))
                    rejectedPollution++;
            pendingGas.Clear(); pendingPollution.Clear(); pendingSeconds = 0;
            lastResult = new WorldStockExposureResult(rejectedGas, rejectedPollution);
            return lastResult;
        }

        private void RefreshSources()
        {
            var facilities = world.Facilities;
            var groundStock = world.Construction.Ground;
            if (layout == facilities.LayoutRevision && stock == facilities.StockContentsRevision && ground == groundStock.Revision && construction == world.Construction.Revision) return;
            // Keep elapsed exposure at its old location before stock moves or becomes sealed.
            AccumulateSources();
            sources.Clear();
            for (int i = 0; i < facilities.StockViewCount; i++)
            {
                var facility = facilities.ReadStockView(i);
                if (facility.ExposureFactor > 0) Include(facility.Cell, facility.Inventory, facility.ExposureFactor);
            }
            foreach (var supply in world.Construction.SupplySnapshots)
                if (supply.IsStockpile) Include(supply.Cell, supply.Inventory, 1);
            // Facility supply registration refers to the same inventory; it is deliberately not visited again.
            foreach (var pile in groundStock.PileSnapshots) Include(pile.Cell, pile.Inventory, 1);
            layout = facilities.LayoutRevision; stock = facilities.StockContentsRevision; ground = groundStock.Revision; construction = world.Construction.Revision;
        }

        private void Include(CellCoord cell, InventorySnapshot inventory, double factor)
        {
            for (int i = 0; i < inventory.StackCount; i++)
            {
                var stack = inventory.GetStack(i);
                if (stack.Count <= 0 || !byItem.TryGetValue(stack.Item, out var profiles)) continue;
                foreach (var profile in profiles)
                {
                    double gas = stack.Count * factor * profile.GasPerUnitPerSecond;
                    double pollution = stack.Count * factor * profile.PollutionPerUnitPerSecond;
                    if (!double.IsFinite(gas) || !double.IsFinite(pollution))
                        throw new InvalidOperationException("Stock exposure rate exceeds the supported range: " + stack.Item);
                    sources.Add(new Source(cell, profile.Channel, gas, pollution));
                }
            }
        }

        private readonly struct Source
        {
            internal CellCoord Cell { get; }
            internal string Channel { get; }
            internal double GasRate { get; }
            internal double PollutionRate { get; }
            internal Source(CellCoord cell, string channel, double gasRate, double pollutionRate)
            { Cell = cell; Channel = channel; GasRate = gasRate; PollutionRate = pollutionRate; }
        }
    }
}
