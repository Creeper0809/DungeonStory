using System;
using System.Collections.Generic;
using DungeonStory.World.Content;
using DungeonStory.World.Spatial;
using DungeonStory.World.TerrainGeneration;
using UnityEngine;

namespace DungeonStory.World.Authoring
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Underground Harvest Distribution")]
    public sealed class UndergroundHarvestProfileSO : ScriptableObject
    {
        [SerializeField] private WorldHarvestSourceSO source;
        [SerializeField, Min(1)] private int unitsPerNode = 2;
        [SerializeField, Min(0)] private int maximumClusters = 3;
        [SerializeField, Min(1)] private int nodesPerCluster = 2;
        [SerializeField, Min(1)] private int clusterRadius = 2;
        public WorldHarvestSourceSO Source => source;
        public int UnitsPerNode => unitsPerNode;
        public IReadOnlyList<CellCoord> SelectCells(int seed, IReadOnlyList<CellCoord> dryFloorCandidates)
        {
            if (!source || unitsPerNode < 1) throw new ArgumentException("Underground harvest needs a source and positive quantity: " + name);
            return UndergroundHarvestDistribution.Select(seed, dryFloorCandidates, maximumClusters, nodesPerCluster, clusterRadius);
        }
    }
}
