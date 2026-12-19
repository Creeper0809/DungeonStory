using System;
using System.Collections.Generic;
using DungeonStory.World.Inventory;
using DungeonStory.World.Navigation;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Construction
{
    public sealed class FieldAccessTool
    {
        public string Item { get; }
        internal bool Descend { get; }
        internal int Reach { get; }
        internal double Seconds { get; }
        private readonly int unitCost;
        public FieldAccessTool(string item, bool descend, int reach, int costPerCell, double setupSeconds)
        {
            if (string.IsNullOrWhiteSpace(item) || reach < 1 || costPerCell <= 0 || reach > int.MaxValue / costPerCell ||
                !double.IsFinite(setupSeconds) || setupSeconds <= 0) throw new ArgumentException("Invalid field access tool.");
            Item = item;
            Descend = descend;
            Reach = reach;
            unitCost = costPerCell;
            Seconds = setupSeconds;
        }
        internal TraversalLink Create(CellCoord start, CellCoord end, string id)
        {
            int span = Math.Abs(end.Y - start.Y);
            return new TraversalLink(id, start, end, TraversalKind.Stairs, checked(span * unitCost), openingWidth: 1, installedItem: Item);
        }
        internal bool Supports(CellCoord start, CellCoord end)
        {
            long dy = (long)end.Y - start.Y;
            return dy != 0 && Descend == (dy < 0) && Math.Abs(dy) <= Reach && Math.Abs((long)end.X - start.X) <= 1;
        }
        internal bool Matches(TraversalLink link) => Item == link.InstalledItem && Supports(link.From, link.To) &&
            link.Cost == (long)unitCost * Math.Abs((long)link.From.Y - link.To.Y);
    }

    public sealed class FieldWorkPolicy
    {
        internal IReadOnlyList<FieldAccessTool> Tools { get; }
        internal IReadOnlyList<string> Food { get; }
        internal double TripSeconds { get; }
        internal int MaxPortions { get; }
        public FieldWorkPolicy(FieldAccessTool[] tools, string[] provisions, double tripSeconds, int maxPortions)
        {
            if (tools == null || provisions == null || !double.IsFinite(tripSeconds) || tripSeconds < 0 || maxPortions < 1)
                throw new ArgumentException("Invalid field preparation settings.");
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var t in tools)
                if (t == null || !seen.Add(t.Item)) throw new ArgumentException("Invalid or duplicate access tool.");
            foreach (string item in provisions)
                if (string.IsNullOrWhiteSpace(item) || !seen.Add(item)) throw new ArgumentException("Invalid or duplicate provision.");
            Tools = Array.AsReadOnly((FieldAccessTool[])tools.Clone());
            Food = Array.AsReadOnly((string[])provisions.Clone());
            TripSeconds = tripSeconds;
            MaxPortions = maxPortions;
        }

        public bool Accepts(TraversalLink link)
        {
            foreach (var tool in Tools) if (tool.Matches(link)) return true;
            return false;
        }
    }

    public delegate bool ConsumeFieldSupply(string actor, string item, Func<bool> consume, out double seconds);

    public sealed partial class ConstructionWorkforce
    {
        internal FieldWorkPolicy FieldPolicy { get; private set; }
        internal Func<string, string, double, int> Portions { get; private set; }
        internal ConsumeFieldSupply Serve { get; private set; }
        internal Action<string, IReadOnlyList<FoodExposureDose>> ApplyFieldExposure { get; private set; }
        internal Func<TraversalLink, bool> Deploy { get; private set; }
        internal Action<string, string> Installed { get; private set; }
        internal void BindFieldWork(FieldWorkPolicy policy, Func<string, string, double, int> portions,
            ConsumeFieldSupply serve, Action<string, IReadOnlyList<FoodExposureDose>> exposure,
            Func<TraversalLink, bool> deploy, Action<string, string> installed)
        {
            if (FieldPolicy != null || policy == null || portions == null || serve == null || exposure == null || deploy == null || installed == null)
                throw new InvalidOperationException("Invalid field work binding.");
            FieldPolicy = policy;
            Portions = portions;
            Serve = serve;
            ApplyFieldExposure = exposure;
            Deploy = deploy;
            Installed = installed;
        }
    }
}
