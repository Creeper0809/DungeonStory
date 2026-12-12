namespace DungeonStory.World.Spatial
{
    //////////////////////////////
    // 타입 정의 영역
    //////////////////////////////
    public enum TerrainKind : byte { Ground, ShallowWater, DeepWater }
    public enum CellArea : byte { Interior, Exterior, Blocked }

    public readonly struct CellData
    {
        public TerrainKind Terrain { get; }
        public CellArea Area { get; }
        public bool IsExcavated { get; }
        public bool IsNaturalTerrain { get; }
        public bool IsNaturalCavity => IsNaturalTerrain && Area == CellArea.Interior;
        public CellData(TerrainKind terrain, CellArea area, bool isExcavated = false, bool isNaturalTerrain = false)
        {
            Terrain = terrain;
            Area = area;
            IsExcavated = isExcavated;
            IsNaturalTerrain = isNaturalTerrain;
        }
    }
}
