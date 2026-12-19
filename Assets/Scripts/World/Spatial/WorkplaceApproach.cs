using System;

namespace DungeonStory.World.Spatial
{
    public readonly struct WorkplaceApproach
    {
        public readonly string Id;
        public readonly long Revision;
        public readonly CellCoord Origin;
        public readonly Footprint Shape;
        public readonly CellCoord? StandingCell;

        public WorkplaceApproach(string id, long revision, CellCoord origin, Footprint shape, CellCoord? standingCell = null)
        {
            if (string.IsNullOrWhiteSpace(id)) throw new ArgumentException("Missing workplace address.", nameof(id));
            if (revision <= 0) throw new ArgumentOutOfRangeException(nameof(revision));
            Id = id; Revision = revision; Origin = origin;
            Shape = shape ?? throw new ArgumentNullException(nameof(shape));
            if (standingCell is CellCoord stand && (shape.BlocksMovement ||
                !shape.ContainsOffset(new CellCoord(stand.X - origin.X, stand.Y - origin.Y))))
                throw new ArgumentException("The working position must be on the walkable footprint.", nameof(standingCell));
            StandingCell = standingCell;
        }
    }
}
