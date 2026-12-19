using System;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.TerrainGeneration
{
    public readonly struct ResourceSiteFrequency
    {
        public string Key { get; }
        public GenerationFrequency Frequency { get; }
        public ResourceSiteFrequency(string key, GenerationFrequency frequency)
        {
            if (string.IsNullOrWhiteSpace(key) || (uint)frequency > 3) throw new ArgumentException("Invalid resource generation frequency.");
            Key = key; Frequency = frequency;
        }
    }

    public readonly struct ResourceSiteGenerationOption
    {
        public string Key { get; }
        public string Label { get; }
        public GenerationFrequency Frequency { get; }
        public ResourceSiteGenerationOption(string key, string label, GenerationFrequency frequency)
        {
            if (string.IsNullOrWhiteSpace(key) || string.IsNullOrWhiteSpace(label) || (uint)frequency > 3)
                throw new ArgumentException("Resource generation options require a key, label and frequency.");
            Key = key; Label = label; Frequency = frequency;
        }
    }

    public enum StartingResourcePlacement { None, NearSettlement, CaveEntrance }

    public sealed class ResourceSiteGenerationRule
    {
        public string Key { get; }
        public string DefinitionId { get; }
        public GenerationFrequency Frequency { get; }
        public int MinimumY { get; }
        public int SurfaceClearance { get; }
        public int EdgeMargin { get; }
        public bool ExcludeStartColumns { get; }
        public bool PreferExposedCaveFloor { get; }
        public int PatchWidth { get; }
        public int PatchHeight { get; }
        public int MinimumSpacing { get; }
        public int? ExactCount { get; }
        public StartingResourcePlacement StartingPlacement { get; }
        public ResourceSiteGenerationRule(string key, string definitionId, GenerationFrequency frequency,
            int minimumY = 1, int surfaceClearance = 1, int edgeMargin = 1, bool excludeStartColumns = false,
            bool preferExposedCaveFloor = false, int patchWidth = 12, int patchHeight = 10, int minimumSpacing = 3, int? exactCount = null,
            StartingResourcePlacement startingPlacement = StartingResourcePlacement.None)
        {
            if (string.IsNullOrWhiteSpace(key) || string.IsNullOrWhiteSpace(definitionId) || (uint)frequency > 3 ||
                minimumY < 0 || surfaceClearance < 1 || edgeMargin < 0 || patchWidth < 1 || patchHeight < 1 || minimumSpacing < 1 || exactCount < 0 ||
                (uint)startingPlacement > (uint)StartingResourcePlacement.CaveEntrance ||
                exactCount.HasValue && startingPlacement != StartingResourcePlacement.None)
                throw new ArgumentException("Invalid resource site generation rule: " + key);
            Key = key; DefinitionId = definitionId; Frequency = frequency; MinimumY = minimumY;
            SurfaceClearance = surfaceClearance; EdgeMargin = edgeMargin; ExcludeStartColumns = excludeStartColumns;
            PreferExposedCaveFloor = preferExposedCaveFloor; PatchWidth = patchWidth; PatchHeight = patchHeight;
            MinimumSpacing = minimumSpacing; ExactCount = exactCount; StartingPlacement = startingPlacement;
        }
        internal bool AcceptsColumn(int x, TerrainStartFootprint start) => !ExcludeStartColumns || x < start.X - 1 || x > (long)start.X + start.Width;
    }
}
