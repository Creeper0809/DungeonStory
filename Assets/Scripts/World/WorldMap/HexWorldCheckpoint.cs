using System;

namespace DungeonStory.World.WorldMap
{
    [Serializable]
    public sealed class HexWorldCheckpoint
    {
        public int Version = 4;
        public int HomeQ;
        public int HomeR;
        public int Radius;
        public int HalfColumns;
        public int HalfRows;
        public int GoalRadius;
        public int Seed;
        public double SecondsPerStep;
        public HexTerrainRow[] Terrains;
        public HexCellRow[] Cells;
        public HexSiteRow[] Sites;
        public WorldCountryRow[] Countries;
    }
    [Serializable]
    public sealed class WorldCountryRow
    {
        public string Id;
        public string Label;
        public string FactionId;
        public uint TintRGB;
    }
    [Serializable]
    public sealed class HexTerrainRow
    {
        public string Id;
        public string Label;
        public int Weight;
        public double MoveCost;
        public bool Passable;
        public uint TintRGB;
    }
    [Serializable]
    public sealed class HexCellRow
    {
        public int Q;
        public int R;
        public string TerrainId;
    }
    [Serializable]
    public sealed class HexSiteRow
    {
        public string Id;
        public string Label;
        public int Q;
        public int R;
        public string CountryId;
        public string OwnerFactionId;
        public bool IsPrimary;
        public bool IsAttackTarget = true;
        public bool AllowsCaravanOrigin;
        public bool AllowsPatronHome;
        public int MinimumDistance;
        public int MaximumDistance;
    }
}
