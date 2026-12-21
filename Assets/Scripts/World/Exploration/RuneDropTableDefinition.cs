using System;
using System.Collections.Generic;
using DungeonStory.World.Simulation;

namespace DungeonStory.World.Exploration
{
    public enum RuneDropKind { Rune, Pattern }

    public sealed class RuneDropEntry
    {
        public RuneDropKind Kind { get; }
        public string Id { get; }
        public int Count { get; }
        public int Weight { get; }
        public int MinimumDepth { get; }

        public RuneDropEntry(RuneDropKind kind, string id, int count = 1, int weight = 1, int minimumDepth = 1)
        {
            if ((kind != RuneDropKind.Rune && kind != RuneDropKind.Pattern) ||
                string.IsNullOrWhiteSpace(id) || id != id.Trim() || count < 1 ||
                (kind == RuneDropKind.Pattern && count != 1) || weight < 1 || minimumDepth < 1)
                throw new ArgumentException("Invalid rune drop entry " + id);
            Kind = kind;
            Id = id;
            Count = count;
            Weight = weight;
            MinimumDepth = minimumDepth;
        }
    }

    public sealed class RuneDropAward
    {
        public string SourceId { get; }
        public int FloorDepth { get; }
        public RuneDropEntry Entry { get; }
        public string PatternInstanceId => Entry.Kind == RuneDropKind.Pattern ? "drop/" + SourceId : null;

        internal RuneDropAward(string sourceId, int floorDepth, RuneDropEntry entry)
        {
            SourceId = sourceId;
            FloorDepth = floorDepth;
            Entry = entry;
        }
    }

    public sealed class RuneDropTableDefinition
    {
        public IReadOnlyList<RuneDropEntry> Entries { get; }

        public RuneDropTableDefinition(IEnumerable<RuneDropEntry> entries)
        {
            var copy = new List<RuneDropEntry>(entries ?? throw new ArgumentNullException(nameof(entries)));
            if (copy.Contains(null) || !copy.Exists(e => e.MinimumDepth == 1))
                throw new ArgumentException("A drop table needs valid entries and a first-floor reward.");
            Entries = copy.AsReadOnly();
        }

        public RuneDropAward Roll(int seed, string sourceId, int floorDepth = 1)
        {
            if (string.IsNullOrWhiteSpace(sourceId) || sourceId != sourceId.Trim() || floorDepth < 1)
                throw new ArgumentException("Invalid rune drop source or depth.");
            // Derive an independent stream per site. Observation order and combat rolls cannot change the loot.
            uint state = unchecked((uint)seed ^ 2166136261u);
            foreach (char c in sourceId) state = unchecked((state ^ c) * 16777619u);
            state = unchecked((state ^ (uint)floorDepth) * 16777619u);
            if (state == 0) state = 1;
            long total = 0;
            foreach (var entry in Entries)
                if (entry.MinimumDepth <= floorDepth) total += entry.Weight;
            long choice = (long)(SimulationRandom.NextUnit(ref state) * total);
            foreach (var entry in Entries)
                if (entry.MinimumDepth <= floorDepth && (choice -= entry.Weight) < 0)
                    return new RuneDropAward(sourceId, floorDepth, entry);
            throw new InvalidOperationException("Invalid rune drop weights.");
        }
    }
}
