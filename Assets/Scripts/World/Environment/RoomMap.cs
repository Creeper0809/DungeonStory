using System;
using System.Collections;
using System.Collections.Generic;
using DungeonStory.World.Spatial;
using WorldGrid = DungeonStory.World.Spatial.Grid;

namespace DungeonStory.World.Environment
{
    public readonly struct RoomInfo
    {
        public int Id { get; }
        public int CellCount { get; }
        public bool IsExterior { get; }
        // Physical enclosure is independent of the authored ambient-area classification.
        public bool IsEnclosed { get; }
        internal RoomInfo(int id, int cellCount, bool isExterior, bool isEnclosed)
        { Id = id; CellCount = cellCount; IsExterior = isExterior; IsEnclosed = isEnclosed; }
    }

    // An immutable horizontal interval. Its two endpoints are inclusive grid cell indexes.
    internal readonly struct RoomStrip
    {
        public readonly int Start, End;
        public int Length => End - Start + 1;
        public RoomStrip(int start, int end) { Start = start; End = end; }
    }

    public sealed class RoomRegion : IReadOnlyList<int>
    {
        public RoomInfo Info { get; }
        public IReadOnlyList<int> Cells => this;
        private readonly List<RoomStrip> strips;
        internal int StripCount => strips.Count;
        internal RoomStrip GetStrip(int index) => strips[index];
        private int[] cumulative;
        internal RoomRegion(RoomInfo info, List<RoomStrip> strips)
        {
            Info = info; this.strips = strips;
        }
        public int Count => Info.CellCount;
        public int this[int index]
        {
            get
            {
                if ((uint)index >= Count) throw new ArgumentOutOfRangeException(nameof(index));
                if (index == 0) return strips[0].Start;
                if (cumulative == null)
                {
                    var ends = new int[strips.Count];
                    int count = 0;
                    for (int i = 0; i < ends.Length; i++) ends[i] = count += strips[i].Length;
                    cumulative = ends;
                }
                int row = Array.BinarySearch(cumulative, index + 1);
                if (row < 0) row = ~row;
                return strips[row].End - (cumulative[row] - 1 - index);
            }
        }
        public IEnumerator<int> GetEnumerator()
        {
            foreach (var strip in strips)
                for (int cell = strip.Start; cell <= strip.End; cell++) yield return cell;
        }
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    public sealed class RoomChange
    {
        internal static readonly RoomChange Empty = new RoomChange(null, new List<RoomRegion>(), new List<RoomRegion>());
        private readonly WorldGrid grid;
        private IReadOnlyList<int> boundaries;
        public IReadOnlyList<RoomRegion> Previous { get; }
        public IReadOnlyList<RoomRegion> Current { get; }
        // Preserve the full public change footprint for consumers that actually request it.
        public IReadOnlyList<int> Boundaries
        {
            get
            {
                if (boundaries != null) return boundaries;
                var edges = new List<int>(); var seen = new HashSet<int>();
                foreach (var region in Previous) foreach (int cell in region.Cells)
                    for (int direction = 0; direction < 4; direction++)
                    {
                        int edge = grid.CellBoundaryIndex(cell, direction);
                        if (seen.Add(edge)) edges.Add(edge);
                    }
                return boundaries = edges.AsReadOnly();
            }
        }
        internal RoomChange(WorldGrid grid, List<RoomRegion> previous, List<RoomRegion> current)
        { this.grid = grid; Previous = previous.AsReadOnly(); Current = current.AsReadOnly(); }
        internal bool ContainsCurrentRoom(int id)
        { foreach (var region in Current) if (region.Info.Id == id) return true; return false; }
    }

    public sealed class RoomMap
    {
        private readonly WorldGrid grid;
        private readonly int width, height, horizontalBase;
        // Only strip starts own room IDs. Resolving a cell is two indexed reads.
        private readonly int[] startAt, endAtStart, owner, exteriorPrefix;
        private readonly int[] closedPrefix;
        private readonly List<RoomRegion> slots = new List<RoomRegion>();
        private readonly Stack<int> freeSlots = new Stack<int>();
        private readonly HashSet<int> affected = new HashSet<int>(), rows = new HashSet<int>(), seams = new HashSet<int>();
        private int[] serviceParents = Array.Empty<int>(), serviceSizes = Array.Empty<int>();
        private long serviceGridRevision = -1, serviceRoomRevision = -1;
        private int serviceCapacity = -1;
        public long Revision { get; private set; }
        public int Count { get; private set; }
        internal int CellCount => grid.CellCount;
        public int LastRebuiltCellCount { get; private set; }
        internal int Capacity => slots.Count;
        internal RoomRegion Region(int id) => slots[id];
        internal int RoomId(int cell) => cell < 0 || startAt[cell] < 0 ? -1 : owner[startAt[cell]];
        internal RoomStrip StripAt(int cell) => new RoomStrip(startAt[cell], endAtStart[startAt[cell]]);

        internal RoomMap(WorldGrid grid)
        {
            this.grid = grid ?? throw new ArgumentNullException(nameof(grid));
            width = grid.Width; height = grid.Height; horizontalBase = (width + 1) * height;
            startAt = new int[grid.CellCount]; endAtStart = new int[grid.CellCount]; owner = new int[grid.CellCount];
            exteriorPrefix = new int[grid.CellCount + 1]; Array.Fill(owner, -1);
            closedPrefix = new int[(width + 1) * (height + 1)];
            for (int cell = 0; cell < grid.CellCount; cell++)
            {
                grid.TryGetCell(new CellCoord(cell % width, cell / width), out var data);
                exteriorPrefix[cell + 1] = exteriorPrefix[cell] + (data.Area == CellArea.Exterior ? 1 : 0);
            }
            for (int y = 0; y <= height; y++) RefreshSeam(y);
            for (int y = 0; y < height; y++) RefreshRow(y);
            for (int cell = 0; cell < grid.CellCount; cell++)
                if (startAt[cell] == cell && owner[cell] < 0) BuildRegion(cell);
            Revision++;
        }

        //////////////////////////////
        // 조회 API 영역
        //////////////////////////////
        public bool TryGetRoom(CellCoord cell, out RoomInfo room)
        {
            room = default;
            if (!grid.Contains(cell)) return false;
            int id = RoomId(cell.Y * width + cell.X);
            if (id < 0) return false;
            room = slots[id].Info; return true;
        }
        public bool AreInSameRoom(CellCoord a, CellCoord b)
        {
            if (!grid.Contains(a) || !grid.Contains(b)) return false;
            int id = RoomId(a.Y * width + a.X);
            return id >= 0 && id == RoomId(b.Y * width + b.X);
        }

        // Service doors connect separate rooms without changing their environmental ownership.
        public bool AreServiceConnected(CellCoord a, CellCoord b)
        {
            if (!grid.Contains(a) || !grid.Contains(b)) return false;
            int left = RoomId(a.Y * width + a.X), right = RoomId(b.Y * width + b.X);
            if (left < 0 || right < 0) return false;
            if (left == right) return true;
            RefreshServiceConnections();
            return ServiceRoot(left) == ServiceRoot(right);
        }

        private void RefreshServiceConnections()
        {
            if (serviceGridRevision == grid.ServiceConnectionRevision && serviceRoomRevision == Revision && serviceCapacity == Capacity) return;
            if (serviceParents.Length < Capacity)
            {
                Array.Resize(ref serviceParents, Capacity);
                Array.Resize(ref serviceSizes, Capacity);
            }
            for (int id = 0; id < Capacity; id++)
            {
                serviceParents[id] = slots[id] == null ? -1 : id;
                serviceSizes[id] = 1;
            }
            for (int edge = 0; edge < grid.BoundaryCount; edge++)
            {
                if (!grid.GetBoundary(edge).ConnectsServices) continue;
                grid.AdjacentCells(edge, out int a, out int b);
                int left = RoomId(a), right = RoomId(b);
                if (left < 0 || right < 0) continue;
                left = ServiceRoot(left); right = ServiceRoot(right);
                if (left == right) continue;
                if (serviceSizes[left] < serviceSizes[right]) (left, right) = (right, left);
                serviceParents[right] = left;
                serviceSizes[left] += serviceSizes[right];
            }
            serviceGridRevision = grid.ServiceConnectionRevision;
            serviceRoomRevision = Revision;
            serviceCapacity = Capacity;
        }

        private int ServiceRoot(int id)
        {
            while (serviceParents[id] != id)
            {
                serviceParents[id] = serviceParents[serviceParents[id]];
                id = serviceParents[id];
            }
            return id;
        }

        public bool IsExterior(CellCoord cell)
        {
            if (!TryGetRoom(cell, out var room)) throw new ArgumentOutOfRangeException(nameof(cell));
            return room.IsExterior;
        }

        // A vertical wall splits a strip. Horizontal boundaries join adjacent rows wherever
        // their strips overlap across at least one open edge.
        private void RefreshRow(int y)
        {
            int limit = (y + 1) * width;
            for (int cell = y * width; cell < limit;)
            {
                if (!grid.HasEnvironment(cell)) { startAt[cell++] = -1; continue; }
                int start = cell++;
                while (cell < limit && grid.HasEnvironment(cell) && !grid.GetBoundary(cell + y).SeparatesRooms) cell++;
                Array.Fill(startAt, start, start, cell - start);
                endAtStart[start] = cell - 1;
            }
        }
        private void RefreshSeam(int y)
        {
            int row = y * (width + 1), first = horizontalBase + y * width;
            for (int x = 0; x < width; x++)
                closedPrefix[row + x + 1] = closedPrefix[row + x] + (grid.GetBoundary(first + x).SeparatesRooms ? 1 : 0);

        }

        internal RoomChange Apply(GridChange change)
        {
            affected.Clear(); rows.Clear(); seams.Clear();
            LastRebuiltCellCount = change.Cells.Count;
            foreach (var delta in change.Boundaries)
            {
                if ((delta.Impact & BoundaryImpact.Rooms) == 0) continue;
                grid.AdjacentCells(grid.BoundaryIndex(delta.Edge), out int a, out int b);
                int left = RoomId(a), right = RoomId(b);
                if (left >= 0) affected.Add(left);
                if (right >= 0) affected.Add(right);
                if (delta.Edge.Axis == BoundaryAxis.Vertical) rows.Add(delta.Edge.Y);
                else seams.Add(delta.Edge.Y);
            }
            // Excavation only changes Blocked to Interior, so the Exterior prefix remains valid.
            foreach (var delta in change.Cells)
            {
                int cell = delta.Cell.Y * width + delta.Cell.X;
                rows.Add(delta.Cell.Y);
                // Newly opened cells have no old room. Include every adjacent old room,
                // including strips that will merge horizontally when this row is rebuilt.
                for (int direction = 0; direction < 4; direction++)
                {
                    grid.AdjacentCells(grid.CellBoundaryIndex(cell, direction), out int a, out int b);
                    int left = RoomId(a), right = RoomId(b);
                    if (left >= 0) affected.Add(left);
                    if (right >= 0) affected.Add(right);
                }
            }
            if (affected.Count == 0 && change.Cells.Count == 0) return RoomChange.Empty;
            var previous = new List<RoomRegion>(affected.Count); var current = new List<RoomRegion>();
            foreach (int id in affected)
            {
                var region = slots[id]; previous.Add(region); slots[id] = null; freeSlots.Push(id); Count--;
                LastRebuiltCellCount += region.Count;
            }
            foreach (int row in rows) RefreshRow(row);
            foreach (int seam in seams) RefreshSeam(seam);
            // Old strips can now span several new strips, or end in the middle of one.
            foreach (var region in previous) for (int i = 0; i < region.StripCount; i++)
            {
                var old = region.GetStrip(i);
                for (int c = old.Start; c <= old.End; c = endAtStart[startAt[c]] + 1) owner[startAt[c]] = -1;
            }
            foreach (var delta in change.Cells)
            {
                int cell = delta.Cell.Y * width + delta.Cell.X;
                owner[startAt[cell]] = -1;
            }
            foreach (var region in previous) for (int i = 0; i < region.StripCount; i++)
            {
                var old = region.GetStrip(i);
                for (int c = old.Start; c <= old.End; c = endAtStart[startAt[c]] + 1)
                    if (owner[startAt[c]] < 0) current.Add(BuildRegion(startAt[c]));
            }
            foreach (var delta in change.Cells)
            {
                int cell = delta.Cell.Y * width + delta.Cell.X;
                if (owner[startAt[cell]] < 0) current.Add(BuildRegion(startAt[cell]));
            }
            Revision++; return new RoomChange(grid, previous, current);
        }
        private RoomRegion BuildRegion(int seed)
        {
            int id = freeSlots.Count > 0 ? freeSlots.Pop() : slots.Count;
            if (id == slots.Count) slots.Add(null);
            var strips = new List<RoomStrip>();
            owner[seed] = id; strips.Add(new RoomStrip(seed, endAtStart[seed]));
            int count = 0; bool outside = false, authoredExterior = false;
            for (int i = 0; i < strips.Count; i++)
            {
                var strip = strips[i]; int y = strip.Start / width, x = strip.Start - y * width, end = x + strip.Length;
                count += strip.Length;
                authoredExterior |= exteriorPrefix[strip.End + 1] != exteriorPrefix[strip.Start];
                outside |= x == 0 && !grid.GetBoundary(strip.Start + y).SeparatesRooms
                    || end == width && !grid.GetBoundary(strip.End + y + 1).SeparatesRooms;
                VisitRow(y - 1, y, x, end); VisitRow(y + 1, y + 1, x, end);
            }
            var region = new RoomRegion(new RoomInfo(id, count, outside || authoredExterior, !outside), strips);
            slots[id] = region; Count++; return region;

            void VisitRow(int neighborY, int seamY, int x, int end)
            {
                int seam = seamY * (width + 1);
                if (closedPrefix[seam + end] - closedPrefix[seam + x] == end - x) return;
                if ((uint)neighborY >= height) { outside = true; return; }
                int row = neighborY * width;
                while (x < end)
                {
                    int start = startAt[row + x];
                    if (start < 0) { x++; continue; }
                    int next = Math.Min(endAtStart[start] - row + 1, end);
                    if (owner[start] < 0 && closedPrefix[seam + next] - closedPrefix[seam + x] < next - x)
                    {
                        owner[start] = id; strips.Add(new RoomStrip(start, endAtStart[start]));
                    }
                    x = next;
                }
            }
        }
        internal ReadOnlySpan<int> StripStarts => startAt;
        internal ReadOnlySpan<int> StripOwners => owner;
    }
}
