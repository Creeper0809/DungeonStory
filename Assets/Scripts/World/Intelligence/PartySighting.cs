using System;
using DungeonStory.World.WorldMap;

namespace DungeonStory.World.Intelligence
{
    public readonly struct PartySighting
    {
        public string Party { get; }
        public string Label { get; }
        public string Faction { get; }
        public HexCoord Cell { get; }
        public double ObservedAt { get; }
        public double ExpiresAt { get; }
        public bool Hostile { get; }
        public PartySighting(string party, string label, string faction, HexCoord cell, double observedAt, double expiresAt, bool hostile)
        { Party = party; Label = label; Faction = faction; Cell = cell; ObservedAt = observedAt; ExpiresAt = expiresAt; Hostile = hostile; }
    }
    [Serializable] public sealed class PartySightingRow
    {
        public string party, label, faction;
        public int q, r;
        public double observedAt, expiresAt;
        public bool hostile;
        internal PartySighting Value => new(party, label, faction, new HexCoord(q, r), observedAt, expiresAt, hostile);
        internal static PartySightingRow From(PartySighting value) => new() { party = value.Party, label = value.Label, faction = value.Faction,
            q = value.Cell.Q, r = value.Cell.R, observedAt = value.ObservedAt, expiresAt = value.ExpiresAt, hostile = value.Hostile };
    }
}
