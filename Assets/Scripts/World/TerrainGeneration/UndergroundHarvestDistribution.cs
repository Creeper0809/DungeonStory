using System;
using System.Collections.Generic;
using DungeonStory.World.Spatial;
using DungeonStory.World.Simulation;

namespace DungeonStory.World.TerrainGeneration
{
    // A maximum density, not a promise to fill caves that do not have enough dry floor.
    public static class UndergroundHarvestDistribution
    {
        public static IReadOnlyList<CellCoord> Select(int seed, IReadOnlyList<CellCoord> candidates,
            int maximumClusters, int nodesPerCluster, int clusterRadius)
        {
            if (candidates == null) throw new ArgumentNullException(nameof(candidates));
            if (maximumClusters < 0 || nodesPerCluster < 1 || clusterRadius < 1) throw new ArgumentOutOfRangeException(nameof(maximumClusters));
            var available = new List<CellCoord>(); var distinct = new HashSet<CellCoord>();
            foreach (var cell in candidates)
                if (!distinct.Add(cell)) throw new ArgumentException("Duplicate harvest candidate.", nameof(candidates));
                else available.Add(cell);
            available.Sort((a, b) => a.Y == b.Y ? a.X.CompareTo(b.X) : a.Y.CompareTo(b.Y));
            uint state = unchecked((uint)seed ^ 0x6d2b79f5u); if (state == 0) state = 1;
            var selected = new List<CellCoord>();
            for (int group = 0; group < maximumClusters && available.Count > 0; group++)
            {
                var center = available[(int)(SimulationRandom.NextUnit(ref state) * available.Count)];
                var nearby = new List<CellCoord>();
                foreach (var cell in available)
                    if (Distance(center, cell) <= clusterRadius) nearby.Add(cell);
                nearby.Sort((a, b) => { int order = Distance(center, a).CompareTo(Distance(center, b));
                    return order != 0 ? order : a.Y == b.Y ? a.X.CompareTo(b.X) : a.Y.CompareTo(b.Y); });
                for (int i = 0; i < Math.Min(nodesPerCluster, nearby.Count); i++) selected.Add(nearby[i]);
                available.RemoveAll(cell => Distance(center, cell) <= 2L * clusterRadius);
            }
            return selected.AsReadOnly();
        }
        // Grow a connected seam from a geological site. The caller reserves other
        // sites and earlier seams. Open cave faces get priority without fixing a shape.
        public static IReadOnlyList<CellCoord> GrowVein(int seed, CellCoord origin, int minimum, int maximum,
            int radius, Func<CellCoord, bool> canOccupy, Func<CellCoord, bool> exposed)
        {
            if (canOccupy == null) throw new ArgumentNullException(nameof(canOccupy));
            if (exposed == null) throw new ArgumentNullException(nameof(exposed));
            if (minimum < 1 || maximum < minimum || radius < 1)
                throw new ArgumentException("Invalid vein size or radius.");
            if (!canOccupy(origin)) throw new ArgumentException("Vein origin is not available rock: " + origin, nameof(origin));

            uint state = unchecked((uint)seed * 2654435761u ^ (uint)origin.X * 73856093u ^ (uint)origin.Y * 19349663u ^ 0x347af95bu);
            if (state == 0) state = 1;
            int target = minimum + (int)(SimulationRandom.NextUnit(ref state) * (maximum - minimum + 1));
            var cells = new List<CellCoord> { origin };
            var seen = new HashSet<CellCoord> { origin };
            var frontier = new List<(CellCoord cell, int weight)>();
            int total = 0;
            while (cells.Count < target)
            {
                var last = cells[cells.Count - 1];
                Offer(last.X - 1, last.Y); Offer(last.X + 1, last.Y);
                Offer(last.X, last.Y - 1); Offer(last.X, last.Y + 1);
                if (total == 0) break;
                int pick = (int)(SimulationRandom.NextUnit(ref state) * total);
                int index = 0;
                while (pick >= frontier[index].weight) pick -= frontier[index++].weight;
                cells.Add(frontier[index].cell);
                total -= frontier[index].weight;
                frontier.RemoveAt(index);
            }
            return cells.AsReadOnly();

            void Offer(int x, int y)
            {
                var cell = new CellCoord(x, y);
                if (Distance(origin, cell) > radius || !seen.Add(cell) || !canOccupy(cell)) return;
                int weight = exposed(cell) ? 4 : 1;
                frontier.Add((cell, weight));
                total += weight;
            }
        }

        private static long Distance(CellCoord a, CellCoord b) => Math.Abs((long)a.X - b.X) + Math.Abs((long)a.Y - b.Y);
    }
}
