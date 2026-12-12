using System;
using System.Collections.Generic;

namespace DungeonStory.World.Spatial
{
    //////////////////////////////
    // 타입 정의 영역
    //////////////////////////////
    public enum OccupancyLayer : byte { Structure, FloorOverlay, WallFixture, CeilingFixture, Utility }
    [Flags] public enum SupportRequirement : byte { None = 0, Floor = 1, Wall = 2, Ceiling = 4 }
    public enum GridFailure { None, InvalidRequest, OutOfBounds, Occupied, Unsupported, WouldRemoveSupport, DuplicateId, NotFound, NotBuildable, FacilityInUse }
    public enum GridChangeKind { Placement, Removal, Boundary, Cells }

    public readonly struct CellDelta
    {
        public CellCoord Cell { get; }
        public CellData Before { get; }
        public CellData After { get; }
        internal CellDelta(CellCoord cell, CellData before, CellData after) { Cell = cell; Before = before; After = after; }
    }

    public readonly struct GridChange
    {
        public long Revision { get; }
        public GridChangeKind Kind { get; }
        public IReadOnlyList<BoundaryDelta> Boundaries { get; }
        public IReadOnlyList<CellDelta> Cells { get; }
        public BoundaryImpact Impact { get; }
        public PlacementRecord Placement { get; }
        internal GridChange(long revision, GridChangeKind kind, PlacementRecord placement = null)
        { Placement = placement; Revision = revision; Kind = kind; Boundaries = Array.Empty<BoundaryDelta>(); Cells = Array.Empty<CellDelta>(); Impact = BoundaryImpact.None; }
        internal GridChange(long revision, List<BoundaryDelta> boundaries, BoundaryImpact impact)
        { Placement = null; Revision = revision; Kind = GridChangeKind.Boundary; Boundaries = boundaries.AsReadOnly(); Cells = Array.Empty<CellDelta>(); Impact = impact; }
        internal GridChange(long revision, CellDelta cell)
        { Placement = null; Revision = revision; Kind = GridChangeKind.Cells; Boundaries = Array.Empty<BoundaryDelta>();
            Cells = Array.AsReadOnly(new[] { cell }); Impact = BoundaryImpact.All; }
    }

    public sealed class Footprint
    {
        private readonly CellCoord[] offsets;
        public int Count => offsets.Length;
        public OccupancyLayer Layer { get; }
        public SupportRequirement Support { get; }
        public bool ProvidesSupport { get; }
        public bool BlocksMovement { get; }
        public int MaxX { get; }
        public int MaxY { get; }

        public Footprint(IReadOnlyList<CellCoord> cells, OccupancyLayer layer,
            SupportRequirement support = SupportRequirement.Floor, bool providesSupport = false, bool blocksMovement = false)
        {
            if (cells == null || cells.Count == 0) throw new ArgumentException("A footprint requires cells.");
            if (!Enum.IsDefined(typeof(OccupancyLayer), layer) || ((int)support & ~7) != 0)
                throw new ArgumentException("Unknown placement rule.");
            offsets = new CellCoord[cells.Count];
            var unique = new HashSet<CellCoord>();
            for (int i = 0; i < cells.Count; i++)
            {
                CellCoord cell = cells[i];
                if (cell.X < 0 || cell.Y < 0 || !unique.Add(cell))
                    throw new ArgumentException("Footprint offsets must be nonnegative and unique.");
                offsets[i] = cell;
                MaxX = Math.Max(MaxX, cell.X);
                MaxY = Math.Max(MaxY, cell.Y);
            }
            Layer = layer;
            Support = support;
            ProvidesSupport = providesSupport;
            BlocksMovement = blocksMovement;
        }
        public bool HasSameShapeAndRules(Footprint other)
        {
            if (other == null || Layer != other.Layer || Count != other.Count || Support != other.Support ||
                BlocksMovement != other.BlocksMovement || ProvidesSupport != other.ProvidesSupport) return false;
            for (int i = 0; i < Count; i++)
            {
                if (GetOffset(i) == other.GetOffset(i)) continue;
                // Editing the order of authored offsets does not change the occupied shape.
                var remaining = new HashSet<CellCoord>();
                for (int j = i; j < Count; j++) remaining.Add(GetOffset(j));
                for (int j = i; j < other.Count; j++)
                    if (!remaining.Remove(other.GetOffset(j))) return false;
                return true;
            }
            return true;
        }
        public CellCoord GetOffset(int index) => offsets[index];
        internal bool ContainsOffset(CellCoord offset) => Array.IndexOf(offsets, offset) >= 0;
    }

    public readonly struct PlacementRequest
    {
        public string Id { get; }
        public CellCoord Origin { get; }
        public Footprint Footprint { get; }
        public bool AllowsWaterPlacement { get; }
        public PlacementRequest(string id, CellCoord origin, Footprint footprint, bool allowsWaterPlacement = false)
        { Id = id; Origin = origin; Footprint = footprint; AllowsWaterPlacement = allowsWaterPlacement; }
    }

    public sealed class PlacementRecord
    {
        public string Id { get; }
        public CellCoord Origin { get; }
        public Footprint Footprint { get; }
        internal PlacementRecord(PlacementRequest request)
        { Id = request.Id; Origin = request.Origin; Footprint = request.Footprint; }
        public CellCoord GetCell(int index)
        {
            CellCoord offset = Footprint.GetOffset(index);
            return new CellCoord(checked(Origin.X + offset.X), checked(Origin.Y + offset.Y));
        }
    }
}
