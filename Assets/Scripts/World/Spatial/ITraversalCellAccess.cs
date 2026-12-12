namespace DungeonStory.World.Spatial
{
    public enum TraversalAccessScope { GeneralWork, Survey, Emergency, CareReturn }

    // Local knowledge is read-only here; its owner advances Revision on every access change.
    public interface ITraversalCellAccess
    {
        long Revision { get; }
        bool Allows(string residentId, CellCoord cell, TraversalAccessScope scope);
    }
}
