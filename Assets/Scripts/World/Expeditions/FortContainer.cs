using System;
using System.Collections.Generic;
using DungeonStory.World.Inventory;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Expeditions
{
    // A physical access point to the fortress's existing stores, never a second inventory.
    public sealed class FortContainerDefinition
    {
        public string Id { get; }
        public string Label { get; }
        public CellCoord Cell { get; }
        public double OpenSeconds { get; }
        public IReadOnlyList<string> Items { get; }
        public FortContainerDefinition(string id, string label, CellCoord cell, double openSeconds, params string[] items)
        {
            if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(label) || !FortDefinition.Positive(openSeconds) || items == null || items.Length == 0)
                throw new ArgumentException("Invalid fortress container.");
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var item in items) if (string.IsNullOrWhiteSpace(item) || !seen.Add(item)) throw new ArgumentException("Missing or repeated container item: " + id);
            Id = id; Label = label; Cell = cell; OpenSeconds = openSeconds; Items = Array.AsReadOnly((string[])items.Clone());
        }
        internal bool Offers(string item) { foreach (var allowed in Items) if (allowed == item) return true; return false; }
    }

    public readonly struct FortContainerStock
    {
        public string Item { get; }
        public int Available { get; }
        internal FortContainerStock(string item, int available) { Item = item; Available = available; }
    }
    public readonly struct FortContainerView
    {
        public bool Opened { get; }
        public IReadOnlyList<FortContainerStock> Items { get; }
        internal FortContainerView(bool opened, FortContainerStock[] items) { Opened = opened; Items = Array.AsReadOnly(items); }
    }

    public interface IExpeditionPacks
    {
        ITravelPack Pack(string actor);
    }
}
