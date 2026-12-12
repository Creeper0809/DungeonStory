using DungeonStory.World.Content;
using DungeonStory.World.Spatial;
using UnityEngine;
namespace DungeonStory.World.Presentation
{
    internal static class LocalTerrainArt
    {
        internal static UnityEngine.Tilemaps.Tile NaturalRock(WorldSiteArtSO art,CellCoord cell) => art.SoilAt(cell.X,cell.Y);
        internal static Sprite RememberedBackground(WorldSiteArtSO art,CellCoord cell,CellData data)
        {
            if(data.IsNaturalTerrain && data.Area==CellArea.Blocked) return NaturalRock(art,cell).sprite;
            if(data.IsExcavated || data.IsNaturalCavity) return art.Soil.sprite;
            return data.Area==CellArea.Interior ? art.WallpaperColumn(cell.X) : null;
        }
        internal static Sprite Boundary(WorldSiteArtSO art,BoundaryKind kind,BoundaryAxis axis) =>
            kind==BoundaryKind.ClosedDoor ? art.Gate : kind==BoundaryKind.OpenDoor ? art.OpenGate :
            axis==BoundaryAxis.Horizontal ? art.Floor.sprite : art.Wall.sprite;
    }
}
