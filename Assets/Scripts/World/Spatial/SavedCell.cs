using System;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Persistence
{
    [Serializable] public struct SavedCell
    {
        public int x, y;
        public SavedCell(CellCoord cell) { x = cell.X; y = cell.Y; }
        public CellCoord Coordinate => new CellCoord(x, y);
    }
}
