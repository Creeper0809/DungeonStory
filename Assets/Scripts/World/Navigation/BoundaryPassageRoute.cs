using System;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Navigation
{
    // A synchronous read-only preview. ExtraCost is in centiseconds; no boundary is changed.
    public interface IBoundaryPassagePlan
    {
        bool TryRead(BoundaryCoord edge, out CellBoundary opened, out long extraCost);
    }

    public sealed class BoundaryPassageRoute
    {
        public PathResult Approach { get; }
        public BoundaryCoord Obstacle { get; }
        public CellCoord Destination { get; }
        public long TotalCost { get; }

        internal BoundaryPassageRoute(PathResult approach, BoundaryCoord obstacle, CellCoord destination, long totalCost)
        {
            if (approach == null || approach.Status != PathStatus.Success || totalCost < approach.Cost)
                throw new ArgumentException("A passage route requires a traversable approach and valid total cost.");
            Approach = approach; Obstacle = obstacle; Destination = destination; TotalCost = totalCost;
        }
    }
}
