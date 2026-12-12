using System;
using System.Collections.Generic;
using DungeonStory.World.Spatial;
namespace DungeonStory.World.Navigation
{
    public interface ITerrainPassagePlan
    {
        bool TryRead(CellCoord cell,out CellData excavated,out long workCentiseconds);
    }
    public sealed class TerrainPassageRoute
    {
        public PathResult Approach { get; }
        public CellCoord Obstacle { get; }
        public CellCoord Destination { get; }
        public long TotalCost { get; }
        public IReadOnlyList<CellCoord> WorkCells { get; }
        internal TerrainPassageRoute(PathResult approach,CellCoord obstacle,CellCoord destination,long totalCost,CellCoord[] work)
        {Approach=approach;Obstacle=obstacle;Destination=destination;TotalCost=totalCost;WorkCells=Array.AsReadOnly((CellCoord[])work.Clone());}
    }
}
