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
        private static long Distance(CellCoord a, CellCoord b) => Math.Abs((long)a.X - b.X) + Math.Abs((long)a.Y - b.Y);
    }
}
