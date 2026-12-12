using System;
using System.Collections.Generic;
namespace DungeonStory.World.TerrainGeneration
{
    public enum GenerationFrequency { None, Rare, Normal, Frequent }
    public enum LakeSizePreference { Small, Normal, Large }
    public sealed class LocalMapSize
    {
        public int Width { get; }
        public int UndergroundDepth { get; }
        public LocalMapSize(int width, int undergroundDepth)
        {
            if (width < 1 || undergroundDepth < 5) throw new ArgumentOutOfRangeException(nameof(width), "Map width and underground depth must be positive and usable.");
            Width = width; UndergroundDepth = undergroundDepth;
        }
    }
    public sealed class LocalGenerationSettings
    {
        public LocalMapSize MapSize { get; }
        public int Relief { get; }
        public GenerationFrequency SurfaceLakeFrequency { get; }
        public GenerationFrequency UndergroundLakeFrequency { get; }
        public LakeSizePreference LakeSize { get; }
        public IReadOnlyList<ResourceSiteFrequency> ResourceFrequencies { get; }
        public GenerationFrequency CaveFrequency { get; }
        public int TreePercent { get; }
        public int ResourcePercent { get; }
        public LocalGenerationSettings(int relief,int surfaceLakes,int undergroundLakes,int lakeSize,
            int caves,int treePercent,int resourcePercent, LocalMapSize mapSize = null, IReadOnlyList<ResourceSiteFrequency> resources = null)
        {
            if(relief<0 || (uint)surfaceLakes>3 || (uint)undergroundLakes>3 || (uint)lakeSize>2 ||
                (uint)caves>3 ||
                (uint)treePercent>400 || (uint)resourcePercent>400)
                throw new ArgumentException("Invalid generation frequency settings.");
            MapSize=mapSize;
            Relief=relief;SurfaceLakeFrequency=(GenerationFrequency)surfaceLakes;
            UndergroundLakeFrequency=(GenerationFrequency)undergroundLakes;LakeSize=(LakeSizePreference)lakeSize;
            CaveFrequency=(GenerationFrequency)caves;TreePercent=treePercent;ResourcePercent=resourcePercent;
            var copy = new ResourceSiteFrequency[resources?.Count ?? 0];
            var keys = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < copy.Length; i++)
            {
                var value = resources[i];
                if (string.IsNullOrWhiteSpace(value.Key) || (uint)value.Frequency > 3 || !keys.Add(value.Key))
                    throw new ArgumentException("Invalid or duplicate resource frequency key: " + value.Key);
                copy[i] = value;
            }
            ResourceFrequencies = Array.AsReadOnly(copy);
        }
        public LocalGenerationSettings WithMapSize(LocalMapSize size) => new LocalGenerationSettings(
            Relief,(int)SurfaceLakeFrequency,(int)UndergroundLakeFrequency,(int)LakeSize,
            (int)CaveFrequency,TreePercent,ResourcePercent,size,ResourceFrequencies);
        internal GenerationFrequency FrequencyFor(ResourceSiteGenerationRule rule)
        {
            foreach (var value in ResourceFrequencies) if (value.Key == rule.Key) return value.Frequency;
            return rule.Frequency;
        }
        internal static int Chance(GenerationFrequency frequency) => frequency switch
        { GenerationFrequency.None=>0,GenerationFrequency.Rare=>22,GenerationFrequency.Normal=>48,GenerationFrequency.Frequent=>78,_=>throw new ArgumentOutOfRangeException(nameof(frequency)) };
    }
}
