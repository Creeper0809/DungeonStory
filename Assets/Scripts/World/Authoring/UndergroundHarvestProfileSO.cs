using System;
using System.Collections.Generic;
using DungeonStory.World.Content;
using DungeonStory.World.ResourceSites;
using DungeonStory.World.Spatial;
using DungeonStory.World.TerrainGeneration;
using UnityEngine;

namespace DungeonStory.World.Authoring
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Underground Harvest Distribution")]
    public sealed class UndergroundHarvestProfileSO : ScriptableObject
    {
        [SerializeField] private WorldHarvestSourceSO source;
        [SerializeField, Tooltip("Optional permanent site. Each site seeds a vein in solid rock. Without a site this profile places resources on dry cave floors.")]
        private ResourceSiteDefinitionSO veinSite;
        [SerializeField, Min(1)] private int minimumVeinSize = 1;
        [SerializeField, Min(1), Tooltip("Floor resources only. Rock yields are defined by the excavation source.")]
        private int unitsPerNode = 2;
        [SerializeField, Min(0), Tooltip("Floor resources only. Underground veins follow the site frequency.")]
        private int maximumClusters = 3;
        [SerializeField, Min(1)] private int nodesPerCluster = 2;
        [SerializeField, Min(1)] private int clusterRadius = 2;
        internal ResourceSiteDefinitionSO VeinSite => veinSite;
        internal IReadOnlyList<CellCoord> GrowVein(int seed, CellCoord origin,
            Func<CellCoord, bool> canOccupy, Func<CellCoord, bool> exposed) =>
            UndergroundHarvestDistribution.GrowVein(seed, origin, minimumVeinSize, nodesPerCluster,
                clusterRadius, canOccupy, exposed);

        public WorldHarvestSourceSO Source => source;
        public int UnitsPerNode => unitsPerNode;
        public IReadOnlyList<CellCoord> SelectCells(int seed, IReadOnlyList<CellCoord> dryFloorCandidates)
        {
            if (!source || unitsPerNode < 1) throw new ArgumentException("Underground harvest needs a source and positive quantity: " + name);
            return UndergroundHarvestDistribution.Select(seed, dryFloorCandidates, maximumClusters, nodesPerCluster, clusterRadius);
        }
    }
}
