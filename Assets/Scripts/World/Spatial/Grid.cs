using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace DungeonStory.World.Spatial
{
    //////////////////////////////
    // 타입 정의 영역
    //////////////////////////////
    // Owns logical cell state. Unity views never receive the writable array.
    public sealed class Grid
    {
        private readonly CellData[] cells;
        private readonly Dictionary<string, PlacementRecord> placements = new Dictionary<string, PlacementRecord>(StringComparer.Ordinal);
        private readonly List<PlacementRecord>[] occupied;
        private readonly ReadOnlyCollection<PlacementRecord>[] occupiedViews;
        private readonly CellBoundary[] vertical, horizontal;
        private int maximumDoorOpeningHeight=CellBoundary.DoorOpeningHeightCells;
        public int OpeningHeightUpperBound => maximumDoorOpeningHeight;
        private static readonly IReadOnlyList<PlacementRecord> EmptyPlacements = Array.Empty<PlacementRecord>();
        public long Revision { get; private set; }
        // Cell geometry and horizontal boundaries affect the walk surface. Vertical doors do not.
        public long TerrainRevision { get; private set; }
        public long PlacementRevision { get; private set; }
        internal long ServiceConnectionRevision { get; private set; }
        internal long StandingRevision { get; private set; }
        internal long TraversalRevision { get; private set; }
        public IReadOnlyCollection<PlacementRecord> Placements => placements.Values;
        public int Width { get; }
        public int Height { get; }
        public int CellCount => cells.Length;

        internal Grid(int width, int height, CellData initialCell)
        {
            if (width <= 0) throw new ArgumentOutOfRangeException(nameof(width));
            if (height <= 0) throw new ArgumentOutOfRangeException(nameof(height));
            if (!Enum.IsDefined(typeof(TerrainKind), initialCell.Terrain)
                || !Enum.IsDefined(typeof(CellArea), initialCell.Area)
                || initialCell.IsExcavated && (initialCell.Terrain != TerrainKind.Ground || initialCell.Area != CellArea.Interior)
                || initialCell.IsNaturalTerrain && (initialCell.Terrain != TerrainKind.Ground || initialCell.Area == CellArea.Exterior))
                throw new ArgumentException("Unknown terrain or area.", nameof(initialCell));
            cells = new CellData[checked(width * height)];
            Width = width;
            Height = height;
            occupied = new List<PlacementRecord>[cells.Length];
            occupiedViews = new ReadOnlyCollection<PlacementRecord>[cells.Length];
            vertical = new CellBoundary[checked((width + 1) * height)];
            horizontal = new CellBoundary[checked(width * (height + 1))];
            for (int x = 0; x < width; x++) horizontal[x] = new CellBoundary(BoundaryKind.Floor);
            for (int i = 0; i < cells.Length; i++) cells[i] = initialCell;
        }

        internal static Grid FromGeometry(int width, int height, CellData[] cells, IReadOnlyList<BoundaryEdit> edges,
            IReadOnlyList<PlacementRequest> placements)
        {
            if (width <= 0 || height <= 0 || cells == null || cells.LongLength != (long)width * height)
                throw new ArgumentException("Invalid grid dimensions.");
            if (edges == null) throw new ArgumentNullException(nameof(edges));
            if (placements == null) throw new ArgumentNullException(nameof(placements));

            var grid = new Grid(width, height, new CellData(TerrainKind.Ground, CellArea.Interior));
            grid.RestoreCells(cells);
            if (!grid.TryChangeBoundaries(edges, out _, out var edgeError))
                throw new ArgumentException("Invalid boundary: " + edgeError);

            var pending = new List<PlacementRequest>(placements);
            while (pending.Count > 0)
            {
                int before = pending.Count;
                for (int i = before - 1; i >= 0; i--)
                {
                    if (grid.TryApplyPlacement(pending[i], out _, out var error)) pending.RemoveAt(i);
                    else if (error != GridFailure.Unsupported) throw new ArgumentException("Invalid placement: " + error);
                }
                if (pending.Count == before) throw new ArgumentException("Placement support is missing or cyclic.");
            }
            return grid;
        }

        private void RestoreCells(CellData[] values)
        {
            if (values == null || values.Length != cells.Length) throw new ArgumentException("Cell count does not match layout.");
            foreach (var cell in values)
                if (!Enum.IsDefined(typeof(TerrainKind), cell.Terrain) || !Enum.IsDefined(typeof(CellArea), cell.Area)
                    || cell.IsExcavated && (cell.Terrain != TerrainKind.Ground || cell.Area != CellArea.Interior)
                    || cell.IsNaturalTerrain && (cell.Terrain != TerrainKind.Ground || cell.Area == CellArea.Exterior))
                    throw new ArgumentException("Unknown or inconsistent saved cell kind.");
            Array.Copy(values, cells, cells.Length);
        }
        //////////////////////////////
        // 조회 API 영역
        //////////////////////////////
        public bool Contains(CellCoord cell) => (uint)cell.X < (uint)Width
            && (uint)cell.Y < (uint)Height;

        internal bool CanExcavate(CellCoord cell, out GridFailure failure)
        {
            failure = GridFailure.None;
            if (!TryGetCell(cell, out var value)) failure = GridFailure.OutOfBounds;
            else if (value.Area != CellArea.Blocked || value.Terrain != TerrainKind.Ground) failure = GridFailure.NotBuildable;
            else if (GetPlacements(cell).Count != 0) failure = GridFailure.Occupied;
            else if (cell.Y + 1 < Height && !GetBoundary(new BoundaryCoord(cell.X, cell.Y + 1, BoundaryAxis.Horizontal)).SupportsAttachment)
                foreach (var occupant in GetPlacements(new CellCoord(cell.X, cell.Y + 1)))
                    if ((occupant.Footprint.Support & SupportRequirement.Floor) != 0)
                    { failure = GridFailure.WouldRemoveSupport; break; }
            return failure == GridFailure.None;
        }
        internal bool TryExcavate(CellCoord cell, out GridChange change, out GridFailure failure)
        {
            change = default;
            if (!CanExcavate(cell, out failure)) return false;
            int index = cell.Y * Width + cell.X;
            var before = cells[index];
            cells[index] = new CellData(before.Terrain, CellArea.Interior, isExcavated: true, isNaturalTerrain: true);
            StandingRevision++; TraversalRevision++;
            TerrainRevision++;
            change = new GridChange(++Revision, new CellDelta(cell, before, cells[index]));
            return true;
        }
        internal bool HasNaturalSupport(CellCoord cell) => cell.Y > 0 &&
            TryGetCell(new CellCoord(cell.X, cell.Y - 1), out var below) && below.Area == CellArea.Blocked;

        // Loose objects need a physical support, independent of character size or access permissions.
        public CellCoord FindDropLanding(CellCoord cell)
        {
            if (!TryGetCell(cell, out var current)) throw new ArgumentOutOfRangeException(nameof(cell));
            if (current.Area == CellArea.Blocked) return cell;
            while (cell.Y > 0)
            {
                if (GetBoundary(new BoundaryCoord(cell.X, cell.Y, BoundaryAxis.Horizontal)).IsSolid || HasNaturalSupport(cell)) break;
                var below = new CellCoord(cell.X, cell.Y - 1);
                var placements = GetPlacements(below);
                bool support = false;
                for (int i = 0; i < placements.Count; i++) support |= placements[i].Footprint.ProvidesSupport;
                if (support) break;
                cell = below;
            }
            return cell;
        }

        public bool TryGetCell(CellCoord position, out CellData cell)
        {
            if (!Contains(position)) { cell = default; return false; }
            cell = cells[position.Y * Width + position.X];
            return true;
        }

        // Cast between cell centres. At an exact corner, every touched cell and boundary must be clear.
        public bool HasLineOfSight(CellCoord observer, CellCoord target)
            => TraceSight(observer, target, false);

        // Observation discovers an exposed solid face and respects the full physical opening of an open door.
        public bool CanObserveCell(CellCoord observer, CellCoord target)
            => TraceSight(observer, target, true);

        private bool TraceSight(CellCoord observer, CellCoord target, bool exposeTarget)
        {
            if (!Contains(observer) || !Contains(target) || cells[observer.Y * Width + observer.X].Area == CellArea.Blocked)
                return false;
            int x = observer.X, y = observer.Y;
            int stepX = Math.Sign(target.X - x), stepY = Math.Sign(target.Y - y);
            int dx = Math.Abs(target.X - x), dy = Math.Abs(target.Y - y);
            // Compare the next vertical and horizontal crossing times with a common integer denominator.
            long crossX = dx == 0 ? long.MaxValue : dy;
            long crossY = dy == 0 ? long.MaxValue : dx;
            while (x != target.X || y != target.Y)
            {
                bool moveX = crossX <= crossY;
                bool moveY = crossY <= crossX;
                if (moveX && !SightStepIsClear(x, y, x + stepX, y, exposeTarget && x + stepX == target.X && y == target.Y, exposeTarget)) return false;
                if (moveY && !SightStepIsClear(x, y, x, y + stepY, exposeTarget && x == target.X && y + stepY == target.Y, exposeTarget)) return false;
                if (moveX && moveY &&
                    (!SightStepIsClear(x + stepX, y, x + stepX, y + stepY, exposeTarget && x + stepX == target.X && y + stepY == target.Y, exposeTarget) ||
                     !SightStepIsClear(x, y + stepY, x + stepX, y + stepY, exposeTarget && x + stepX == target.X && y + stepY == target.Y, exposeTarget))) return false;
                if (moveX) { x += stepX; crossX += 2L * dy; }
                if (moveY) { y += stepY; crossY += 2L * dx; }
            }
            return true;
        }

        private bool SightStepIsClear(int x, int y, int nextX, int nextY, bool exposeTarget = false, bool observeDoorways = false)
        {
            if (!exposeTarget && cells[nextY * Width + nextX].Area == CellArea.Blocked) return false;
            var edge = x == nextX
                ? horizontal[Math.Max(y, nextY) * Width + x]
                : vertical[y * (Width + 1) + Math.Max(x, nextX)];
            if (!edge.IsSolid) return true;
            if (!observeDoorways || x == nextX || edge.Kind != BoundaryKind.Wall) return false;
            // The lower door owns the same opening height used by character traversal.
            int column = Math.Max(x, nextX);
            for (int offset = 1; offset < maximumDoorOpeningHeight && y >= offset; offset++)
            {
                var below = vertical[(y - offset) * (Width + 1) + column];
                if (below.Kind == BoundaryKind.OpenDoor || below.Kind==BoundaryKind.Open && below.OpeningHeight>0) return offset<below.OpeningHeight;
                if (below.Kind != BoundaryKind.Wall) break;
            }
            return false;
        }

        public bool TryGetPlacement(string id, out PlacementRecord placement)
        {
            placement = null;
            return id != null && placements.TryGetValue(id, out placement);
        }
        public IReadOnlyList<PlacementRecord> GetPlacements(CellCoord cell)
        {
            if (!Contains(cell)) throw new ArgumentOutOfRangeException(nameof(cell));
            return occupiedViews[cell.Y * Width + cell.X] ?? EmptyPlacements;
        }
        public IEnumerable<BoundaryCoord> SolidBoundaries()
        {
            for (int i = 0; i < BoundaryCount; i++)
                if (GetBoundary(i).IsSolid) yield return BoundaryAt(i);
        }
        public bool ContainsBoundary(BoundaryCoord edge) => edge.Axis == BoundaryAxis.Vertical
            ? edge.X >= 0 && edge.X <= Width && edge.Y >= 0 && edge.Y < Height
            : edge.Axis == BoundaryAxis.Horizontal && edge.X >= 0 && edge.X < Width && edge.Y >= 0 && edge.Y <= Height;
        // Stable indexes for derived connection caches; layout dimensions do not change in place.
        internal int BoundaryCount => vertical.Length + horizontal.Length;
        internal int BoundaryIndex(BoundaryCoord edge) => edge.Axis == BoundaryAxis.Vertical
            ? edge.Y * (Width + 1) + edge.X : vertical.Length + edge.Y * Width + edge.X;
        internal BoundaryCoord BoundaryAt(int index) => index < vertical.Length
            ? new BoundaryCoord(index % (Width + 1), index / (Width + 1), BoundaryAxis.Vertical)
            : new BoundaryCoord((index - vertical.Length) % Width, (index - vertical.Length) / Width, BoundaryAxis.Horizontal);
        internal int CellBoundaryIndex(int cell, int direction)
        {
            int x = cell % Width, y = cell / Width;
            return direction < 2 ? y * (Width + 1) + x + direction
                : vertical.Length + (y + direction - 2) * Width + x;
        }
        internal void AdjacentCells(int boundary, out int a, out int b)
        {
            var edge = BoundaryAt(boundary);
            if (edge.Axis == BoundaryAxis.Vertical)
            { a = edge.X == 0 ? -1 : edge.Y * Width + edge.X - 1; b = edge.X == Width ? -1 : edge.Y * Width + edge.X; }
            else
            { a = edge.Y == 0 ? -1 : (edge.Y - 1) * Width + edge.X; b = edge.Y == Height ? -1 : edge.Y * Width + edge.X; }
        }
        internal bool HasEnvironment(int cell) => cell >= 0 && cells[cell].Area != CellArea.Blocked;
        internal bool HasEnvironment(CellCoord cell) => Contains(cell) && HasEnvironment(cell.Y * Width + cell.X);
        internal CellBoundary GetBoundary(int index) => index < vertical.Length ? vertical[index] : horizontal[index - vertical.Length];
        public CellBoundary GetBoundary(BoundaryCoord edge)
        {
            if (!ContainsBoundary(edge)) throw new ArgumentOutOfRangeException(nameof(edge));
            return edge.Axis == BoundaryAxis.Vertical ? vertical[edge.Y * (Width + 1) + edge.X] : horizontal[edge.Y * Width + edge.X];
        }
        public bool CanPlace(PlacementRequest request, out GridFailure failure)
        {
            failure = PlacementRules.EvaluatePlacement(this, request);
            return failure == GridFailure.None;
        }
        internal bool TryApplyPlacement(PlacementRequest request, out GridChange change, out GridFailure failure)
        {
            change = default;
            if (!CanPlace(request, out failure)) return false;
            var record = new PlacementRecord(request);
            // All rule checks finish before the first write.
            for (int i = 0; i < record.Footprint.Count; i++)
            {
                CellCoord cell = record.GetCell(i);
                int index = cell.Y * Width + cell.X;
                if (occupied[index] == null)
                {
                    occupied[index] = new List<PlacementRecord>();
                    occupiedViews[index] = occupied[index].AsReadOnly();
                }
                occupied[index].Add(record);
            }
            placements.Add(record.Id, record);
            InvalidateStanding(record);
            PlacementRevision++;
            change = new GridChange(++Revision, GridChangeKind.Placement, record);
            return true;
        }
        internal bool TryRemovePlacement(string id, out GridChange change, out GridFailure failure)
        {
            change = default;
            failure = PlacementRules.EvaluateRemoval(this, id);
            if (failure != GridFailure.None) return false;
            var record = placements[id];
            for (int i = 0; i < record.Footprint.Count; i++)
            {
                CellCoord cell = record.GetCell(i);
                occupied[cell.Y * Width + cell.X].Remove(record);
            }
            placements.Remove(id);
            InvalidateStanding(record);
            PlacementRevision++;
            change = new GridChange(++Revision, GridChangeKind.Removal, record);
            return true;
        }
        //////////////////////////////
        // 경계 변경 API 영역 — 최종 배치 전체 검증 후 한 번 반영
        //////////////////////////////
        public bool CanChangeBoundaries(IReadOnlyList<BoundaryEdit> edits, out GridFailure failure) =>
            PrepareBoundaryChanges(edits, out _, out _, out failure);
        private bool PrepareBoundaryChanges(IReadOnlyList<BoundaryEdit> edits, out List<BoundaryDelta> deltas,
            out BoundaryImpact impact, out GridFailure failure)
        {
            deltas = null; impact = BoundaryImpact.None; failure = GridFailure.None;
            if (edits == null) { failure = GridFailure.InvalidRequest; return false; }
            var proposed = new Dictionary<BoundaryCoord, CellBoundary>(edits.Count);
            deltas = new List<BoundaryDelta>();
            foreach (var edit in edits)
            {
                var edge = edit.Edge; var value = edit.Value;
                if (!ContainsBoundary(edge)) { failure = GridFailure.OutOfBounds; return false; }
                bool horizontalKind = value.Kind == BoundaryKind.Floor || value.Kind == BoundaryKind.Roof;
                bool verticalKind = value.Kind == BoundaryKind.Wall;
                bool door = value.Kind == BoundaryKind.ClosedDoor || value.Kind == BoundaryKind.OpenDoor;
                if ((horizontalKind && edge.Axis != BoundaryAxis.Horizontal) || (verticalKind && edge.Axis != BoundaryAxis.Vertical)
                    || door && value.Profile.Axis!=edge.Axis
                    || value.Kind==BoundaryKind.Open && value.Profile.Id!=null && value.Profile.Axis!=edge.Axis
                    || !proposed.TryAdd(edge, value)) { failure = GridFailure.InvalidRequest; return false; }
                if(door && edge.Axis==BoundaryAxis.Horizontal && !CanUseHorizontalOpening(edge,out failure))return false;
                var before = GetBoundary(edge);
                if (before.Equals(value)) continue;
                var delta = new BoundaryDelta(edge, before, value); deltas.Add(delta); impact |= delta.Impact;
            }
            if (!PlacementRules.CanChangeBoundaries(this, deltas, proposed)) { failure = GridFailure.WouldRemoveSupport; return false; }
            return true;
        }

        // The opening itself must remove physical support, both when planned and when operated.
        public bool CanUseHorizontalOpening(BoundaryCoord edge,out GridFailure failure)
        {
            failure=GridFailure.None;
            if(edge.Axis!=BoundaryAxis.Horizontal || !ContainsBoundary(edge) || edge.Y<=0 || edge.Y>=Height)
                failure=GridFailure.OutOfBounds;
            else
            {
                var above=new CellCoord(edge.X,edge.Y);var below=new CellCoord(edge.X,edge.Y-1);
                if(!TryGetCell(above,out var upper) || !TryGetCell(below,out var lower) ||
                    upper.Area==CellArea.Blocked || lower.Area==CellArea.Blocked)failure=GridFailure.NotBuildable;
                else
                {
                    foreach(var item in GetPlacements(below))
                        if(item.Footprint.ProvidesSupport || item.Footprint.BlocksMovement){failure=GridFailure.Occupied;break;}
                    if(failure==GridFailure.None)foreach(var item in GetPlacements(above))
                        if(item.Footprint.BlocksMovement){failure=GridFailure.Occupied;break;}
                }
            }
            return failure==GridFailure.None;
        }

        internal bool TryChangeBoundary(BoundaryCoord edge, CellBoundary value, out GridChange change, out GridFailure failure)
            => TryChangeBoundaries(new[] { new BoundaryEdit(edge, value) }, out change, out failure);
        internal bool TryChangeBoundaries(IReadOnlyList<BoundaryEdit> edits, out GridChange change, out GridFailure failure)
        {
            change = default;
            if (!PrepareBoundaryChanges(edits, out var deltas, out var impact, out failure)) return false;
            if (deltas.Count == 0) { change = new GridChange(Revision, GridChangeKind.Boundary); return true; }
            foreach (var delta in deltas)
            {
                var edge = delta.Edge;
                if (edge.Axis == BoundaryAxis.Vertical)
                {
                    vertical[edge.Y * (Width + 1) + edge.X] = delta.After;
                    maximumDoorOpeningHeight=Math.Max(maximumDoorOpeningHeight,Math.Min(Height,delta.After.OpeningHeight));
                }
                else horizontal[edge.Y * Width + edge.X] = delta.After;
            }
            TraversalRevision++;
            foreach (var delta in deltas)
                if (delta.Before.ConnectsServices != delta.After.ConnectsServices)
                { ServiceConnectionRevision++; break; }
            foreach (var delta in deltas)
                if (delta.Edge.Axis == BoundaryAxis.Horizontal && delta.Before.SupportsAttachment != delta.After.SupportsAttachment)
                { StandingRevision++; break; }
            foreach (var delta in deltas)
                if (delta.Edge.Axis == BoundaryAxis.Horizontal) { TerrainRevision++; break; }
            change = new GridChange(++Revision, deltas, impact);
            return true;
        }

        private void InvalidateStanding(PlacementRecord placement)
        {
            if (!placement.Footprint.BlocksMovement && !placement.Footprint.ProvidesSupport) return;
            StandingRevision++;
            TraversalRevision++;
        }
    }
}
