using DungeonStory.World.Spatial;

namespace DungeonStory.World.Construction
{
    public interface IExcavationTerrain
    {
        bool ContainsExcavatableTerrain(CellCoord cell);
        bool CanExcavate(CellCoord cell);
        bool TryExcavate(CellCoord cell, out GridChange change);
    }
    public interface IConstructionSpace : IBuildLocationQueries
    {
        bool TryPlaceStockpile(string id, CellCoord cell, out GridChange change, out GridFailure failure);
        void Publish(GridChange change);
    }
}
