using System;
using System.Collections.Generic;
using DungeonStory.World.Travel;
using DungeonStory.World.WorldMap;

namespace DungeonStory.World.Encounters
{
    // Spatial candidates and continuous edge crossings are independent of encounter choices.
    internal sealed class EncounterContacts
    {
        private readonly List<TravelPartyView> parties = new(), neighbours = new();
        private readonly Dictionary<string, TravelPartyView> indexed = new(StringComparer.Ordinal);
        private readonly HashSet<(string first, string second)> pairs = new();
        private readonly Dictionary<(string first, string second), HexCoord> crossings = new();
        private readonly Dictionary<(HexCoord first, HexCoord second), List<TravelMotion>> edges = new();
        internal IEnumerable<(string first, string second)> Pairs => pairs;
        internal bool TryRead(string id, out TravelPartyView party) => indexed.TryGetValue(id, out party);
        internal static (string, string) Pair(string first, string second) =>
            string.CompareOrdinal(first, second) < 0 ? (first, second) : (second, first);

        internal void Scan(HexWorld world, IEncounterTravel travel, IReadOnlyDictionary<string, EncounterPartyPolicy> policies)
        {
            parties.Clear(); neighbours.Clear(); indexed.Clear(); pairs.Clear(); crossings.Clear();
            foreach (var edge in edges.Values) edge.Clear();
            travel.CollectParties(parties);
            parties.RemoveAll(p => p.CaptureSite != null);
            foreach (var party in parties)
            {
                if (!policies.ContainsKey(party.Definition.Id)) throw new InvalidOperationException("Missing encounter policy: " + party.Definition.Id);
                indexed.Add(party.Id, party);
            }
            foreach (var party in parties)
            {
                int radius = Math.Min(world.Radius * 2, policies[party.Definition.Id].Visibility.SearchRadius);
                for (int q = -radius; q <= radius; q++)
                for (int r = Math.Max(-radius, -q - radius); r <= Math.Min(radius, -q + radius); r++)
                {
                    neighbours.Clear();
                    travel.CollectAt(new HexCoord(party.Cell.Q + q, party.Cell.R + r), neighbours);
                    foreach (var other in neighbours) if (other.Id != party.Id) pairs.Add(Pair(party.Id, other.Id));
                }
            }
            foreach (var motion in travel.Motions)
            {
                if (!indexed.ContainsKey(motion.PartyId)) continue;
                bool forward = Compare(motion.From, motion.To) < 0;
                var edge = forward ? (motion.From, motion.To) : (motion.To, motion.From);
                if (!edges.TryGetValue(edge, out var previous)) edges.Add(edge, previous = new List<TravelMotion>());
                foreach (var other in previous)
                {
                    if (other.PartyId == motion.PartyId || !Crosses(motion, other)) continue;
                    var key = Pair(motion.PartyId, other.PartyId);
                    pairs.Add(key); crossings[key] = edge.Item1;
                }
                previous.Add(motion);
            }
        }
        internal bool TryContact(TravelPartyView first, TravelPartyView second, out HexCoord cell)
        {
            if (crossings.TryGetValue(Pair(first.Id, second.Id), out cell)) return true;
            cell = first.Cell; return first.Cell == second.Cell;
        }
        private static int Compare(HexCoord first, HexCoord second)
        { int q = first.Q.CompareTo(second.Q); return q != 0 ? q : first.R.CompareTo(second.R); }
        private static double Position(TravelMotion motion, double time)
        {
            double fraction = motion.End <= motion.Start ? motion.ToFraction :
                motion.FromFraction + (motion.ToFraction - motion.FromFraction) * ((time - motion.Start) / (motion.End - motion.Start));
            return Compare(motion.From, motion.To) < 0 ? fraction : 1 - fraction;
        }
        private static bool Crosses(TravelMotion first, TravelMotion second)
        {
            double start = Math.Max(first.Start, second.Start), end = Math.Min(first.End, second.End);
            if (end < start) return false;
            double before = Position(first, start) - Position(second, start), after = Position(first, end) - Position(second, end);
            return before <= 0 && after >= 0 || before >= 0 && after <= 0;
        }
    }
}
