using DungeonStory.World.Spatial;
namespace DungeonStory.World.Runtime
{
    public sealed partial class GridWorld
    {
        private double ReadSurfaceIceCoverage(CellCoord cell)=>surfacePrecipitation?.Query.IceCoverageAt(cell)??0;
    }
}
