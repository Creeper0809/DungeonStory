using System;
using System.Collections.Generic;
using DungeonStory.World.WorldMap;

namespace DungeonStory.World.Travel
{
    internal sealed class HexJourney
    {
        private readonly IReadOnlyList<HexCoord> path;
        private readonly double[] durations;
        private int reached;
        private double fraction;
        internal IReadOnlyList<HexCoord> Path => path;
        internal HexCoord Cell => path[reached];
        internal HexCoord Next => path[Math.Min(reached + 1, path.Count - 1)];
        internal HexCoord Destination => path[path.Count - 1];
        internal double Fraction => fraction;
        internal double Remaining { get; private set; }
        internal bool Arrived => reached == path.Count - 1;

        private HexJourney(HexWorld world, IReadOnlyList<HexCoord> route)
        {
            path = route;
            durations = new double[path.Count - 1];
            for (int i = 0; i < durations.Length; i++)
            { durations[i] = world.StepSeconds(path[i], path[i + 1]); Remaining += durations[i]; }
        }

        internal static bool TryCreate(HexWorld world, HexCoord from, HexCoord to, out HexJourney journey)
        {
            journey = null;
            if (world == null || !world.TryFindPath(from, to, out var path) || path.Count == 0) return false;
            journey = new HexJourney(world, path); return true;
        }

        internal bool TryRedirect(HexWorld world, HexCoord destination, out HexJourney journey)
        {
            journey = null;
            if (!world.TryFindPath(Cell, destination, out var route)) return false;
            if (fraction == 0) { journey = new HexJourney(world, route); return true; }
            if (route.Count > 1 && route[1] == Next)
            {
                journey = new HexJourney(world, route); journey.fraction = fraction;
            }
            else
            {
                var points = new HexCoord[route.Count + 1]; points[0] = Next;
                for (int i = 0; i < route.Count; i++) points[i + 1] = route[i];
                journey = new HexJourney(world, Array.AsReadOnly(points)); journey.fraction = 1 - fraction;
            }
            journey.Remaining = Math.Max(0, journey.Remaining - journey.durations[0] * journey.fraction);
            return true;
        }

        internal void Advance(TravelParty party, double seconds, double rate, double now, List<TravelMotion> motions,
            Action<TravelParty, HexCoord, HexCoord> reachedCell)
        {
            if (rate <= 0 || Arrived) return;
            // Completion belongs to the route index. Repeated subtraction can round the
            // displayed total to zero just before the last edge completes.
            double budget = seconds * rate, elapsed = 0;
            while (budget > 0 && !Arrived)
            {
                double left = durations[reached] * (1 - fraction), used = Math.Min(left, budget);
                double first = fraction, last = Math.Min(1, fraction + used / durations[reached]);
                motions.Add(new TravelMotion(party.Id, Cell, Next, now + elapsed, now + elapsed + used / rate, first, last));
                fraction = last; elapsed += used / rate; budget -= used; Remaining = Math.Max(0, Remaining - used);
                if (used >= left)
                { var before = Cell; reached++; fraction = 0; reachedCell(party, before, Cell); }
                else break;
            }
            if (Arrived) Remaining = 0;
        }
    }
}
