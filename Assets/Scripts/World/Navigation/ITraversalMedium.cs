using System.Collections.Generic;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Navigation
{
    // A dynamic medium is independent of structural support and does not own Grid cells.
    public interface ITraversalMedium
    {
        // Thin surface wetness does not require wading. Owners must invalidate
        // traversal when this depth boundary is crossed in either direction.
        const int WadingDepthPercent = 5;
        long TraversalRevision { get; }
        // Live read-only coordinates with positive depth. No grid-sized polling is required.
        IReadOnlyList<CellCoord> OccupiedCells { get; }
        float DepthAt(CellCoord cell);
    }
}
