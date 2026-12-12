using System.Linq;
using DungeonStory.World.TerrainGeneration;

namespace DungeonStory.Tests.WorldContracts
{
    // Explicit authoring for the two resource definitions used by the existing terrain contracts.
    internal static class TerrainGenerationTestProfiles
    {
        internal static LocalTerrainProfile Profile(int surface, int relief, int lakeWidth, int lakeHeight, int capacityPerCell,
            string springDefinition, string oreDefinition, int lakeCount = 1, int oreCount = 3, int springCount = 1,
            int surfaceLakeCount = 0, LocalCaveProfile caves = null, LocalGenerationSettings distribution = null)
        {
            var springFrequency = distribution == null ? GenerationFrequency.Normal : distribution.ResourceFrequencies.Single(value => value.Key == "spring").Frequency;
            var oreFrequency = distribution == null ? GenerationFrequency.Normal : distribution.ResourceFrequencies.Single(value => value.Key == "ore").Frequency;
            var resources = new[]
            {
                new ResourceSiteGenerationRule("spring", springDefinition, springFrequency, minimumY: 2, surfaceClearance: 3,
                    edgeMargin: 2, preferExposedCaveFloor: true, patchWidth: 16, patchHeight: 12, minimumSpacing: 4,
                    exactCount: distribution == null ? springCount : (int?)null),
                new ResourceSiteGenerationRule("ore", oreDefinition, oreFrequency, minimumY: 1, surfaceClearance: 1,
                    edgeMargin: 1, excludeStartColumns: true, patchWidth: 12, patchHeight: 10, minimumSpacing: 3,
                    exactCount: distribution == null ? oreCount : (int?)null)
            };
            return new LocalTerrainProfile(surface, relief, lakeWidth, lakeHeight, capacityPerCell, resources,
                lakeCount, surfaceLakeCount, caves, distribution);
        }

        internal static LocalGenerationSettings Settings(int relief, int surfaceLakes, int undergroundLakes, int lakeSize,
            int waterSources, int oreSites, int caves, int treePercent, int resourcePercent, LocalMapSize mapSize = null) =>
            new LocalGenerationSettings(relief, surfaceLakes, undergroundLakes, lakeSize, caves, treePercent, resourcePercent, mapSize,
                new[] { new ResourceSiteFrequency("spring", (GenerationFrequency)waterSources), new ResourceSiteFrequency("ore", (GenerationFrequency)oreSites) });
    }
}
