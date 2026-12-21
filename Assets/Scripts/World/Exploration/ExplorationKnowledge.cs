using System;
using System.Collections.Generic;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Exploration
{
    internal sealed class ExplorationKnowledge
    {
        private readonly Grid grid;
        private readonly bool autoAllowSurface;
        private readonly int discoveryMinimumCells;
        private bool[] known, allowed;
        private CellData[] memories;
        private int[] visible;
        private bool lightingVisibility;
        private ushort[] liquidDepth;
        private string[] liquidIds;
        private Dictionary<int, List<RememberedFacility>> facilityMemories = new();
        private IObservedCellDetails details;
        private readonly List<RememberedFacility> facilityScratch = new();
        private readonly HashSet<int> visibleCells = new();
        // Adjacent edge memory only changes on a grid edit or when a cell becomes visible.
        private readonly bool[] pendingEdges;
        private long coveredTopology = -1;
        private readonly long[] chunkRevisions, visibilityChunkRevisions;
        private long observedLiquidRevision, observedFacilityRevision;
        private bool detailRevisionsKnown;
        private readonly int chunksWide;
        private Dictionary<BoundaryCoord, BoundaryKind> boundaries = new();
        private Dictionary<BoundaryCoord,int> doorHeights=new();
        private int maximumDoorHeight=CellBoundary.DoorOpeningHeightCells;
        private readonly Dictionary<string, Observer> observers = new(StringComparer.Ordinal);
        private readonly List<Observer> affected = new();
        internal long Revision { get; private set; }
        internal long KnowledgeRevision { get; private set; }
        internal long AllowedRevision { get; private set; }
        internal long DiscoveryRevision { get; private set; }
        internal event Action<DiscoverySnapshot> DiscoveryRecorded;
        internal event Action<RuneDropAward> RuneDropAwarded;
        private readonly Dictionary<int, (RuneDropTableDefinition drops, int seed)> ruins = new();

        internal void BindRuin(CellCoord anchor, RuneDropTableDefinition drops, int seed)
        {
            if (drops == null || !grid.TryGetCell(anchor, out var cell) || cell.Area == CellArea.Exterior ||
                !ruins.TryAdd(Index(anchor), (drops, seed)))
                throw new ArgumentException("Missing drop table, invalid or duplicate underground ruin anchor.");
        }
        private sealed class Discovery
        {
            internal long Id;
            internal DiscoveryKind Kind;
            internal CellCoord First;
            internal bool Read, Dismissed, Sent;
            // This is discovery eligibility at first observation, not the fluid's provenance.
            internal bool LiquidNotificationEligible;
            internal readonly HashSet<int> Cells = new();
            internal readonly HashSet<long> Merged = new();
            internal DiscoverySnapshot Snapshot => new(Id, Kind, First, Cells.Count, Read, Dismissed, Sent);
        }
        private Dictionary<long, Discovery> discoveries = new();
        private Dictionary<(DiscoveryKind kind, int cell), long> discoveredCells = new();
        private Dictionary<long, long> mergedDiscoveries = new();
        private long nextDiscoveryId = 1;
        private bool suppressDiscoveries;
        private sealed class Observer
        {
            internal readonly string Id;
            internal CellCoord Cell;
            internal int Radius;
            internal int EyeHeight;
            internal CellCoord Eye => new(Cell.X, Cell.Y + EyeHeight);
            internal readonly HashSet<int> Cells = new();
            internal Observer(string id, CellCoord cell, int radius, int eyeHeight) { Id = id; Cell = cell; Radius = radius; EyeHeight = eyeHeight; }
        }
        internal ExplorationKnowledge(Grid grid, bool autoAllowSurface = false, int discoveryMinimumCells = 3)
        {
            this.grid = grid;
            this.autoAllowSurface = autoAllowSurface; this.discoveryMinimumCells = discoveryMinimumCells;
            known = new bool[grid.CellCount]; allowed = new bool[grid.CellCount];
            pendingEdges = new bool[grid.CellCount];
            memories = new CellData[grid.CellCount]; visible = new int[grid.CellCount];
            liquidDepth = new ushort[grid.CellCount]; liquidIds = new string[grid.CellCount];
            chunksWide = (grid.Width + LocalExploration.ChunkSize - 1) / LocalExploration.ChunkSize;
            chunkRevisions = new long[chunksWide * ((grid.Height + LocalExploration.ChunkSize - 1) / LocalExploration.ChunkSize)];
            visibilityChunkRevisions = new long[chunkRevisions.Length];
        }
        internal long ReadVisibilityChunkRevision(int x, int y) => x >= 0 && x < chunksWide && y >= 0 && y < visibilityChunkRevisions.Length / chunksWide ? visibilityChunkRevisions[y * chunksWide + x] : -1;
        internal long ReadChunkRevision(int x, int y) => x >= 0 && x < chunksWide && y >= 0 && y < chunkRevisions.Length / chunksWide ? chunkRevisions[y * chunksWide + x] : -1;
        private void Changed(CellCoord cell, bool visibility = false)
        {
            Revision++;
            if (!grid.Contains(cell)) return;
            int chunk = cell.Y / LocalExploration.ChunkSize * chunksWide + cell.X / LocalExploration.ChunkSize;
            chunkRevisions[chunk] = Revision;
            if (visibility) visibilityChunkRevisions[chunk] = Revision;
        }
        private int Index(CellCoord cell) => cell.Y * grid.Width + cell.X;
        private CellCoord Coordinate(int index) => new(index % grid.Width, index / grid.Width);
        internal int ObserverRadius(string id) => id != null && observers.TryGetValue(id, out var observer) ? observer.Radius : 1;
        internal int ObserverEyeHeight(string id) => id != null && observers.TryGetValue(id, out var observer) ? observer.EyeHeight : 0;
        // Preview only the first unknown cell. Every preceding touched cell and boundary must be remembered clear.
        internal bool CanGainObservation(CellCoord foot, CellCoord target, int radius, Predicate<BoundaryCoord> canOpenDoor = null, int eyeHeight = 0)
        {
            if (eyeHeight < 0 || (long)foot.Y + eyeHeight >= grid.Height || Read(target) != CellKnowledge.Unknown ||
                !TryRead(foot, out var start) || start.Data.Area == CellArea.Blocked) return false;
            // Raising the origin must not skip a solid body cell or a floor between the foot and eyes.
            for (int offset = 1; offset <= eyeHeight; offset++)
            {
                var bodyCell = new CellCoord(foot.X, foot.Y + offset);
                var bodyEdge = new BoundaryCoord(foot.X, bodyCell.Y, BoundaryAxis.Horizontal);
                if (!TryRead(bodyCell, out var bodyMemory) || bodyMemory.Data.Area == CellArea.Blocked ||
                    !boundaries.TryGetValue(bodyEdge, out var bodyBoundary) || new CellBoundary(bodyBoundary).IsSolid) return false;
            }
            // Opening a requested adjacent door is a foot-level interaction, independent of the eye ray.
            if (target.Y == foot.Y && Math.Abs((long)target.X - foot.X) == 1)
            {
                var door = new BoundaryCoord(Math.Max(foot.X, target.X), foot.Y, BoundaryAxis.Vertical);
                if (boundaries.TryGetValue(door, out var doorKind) && doorKind == BoundaryKind.ClosedDoor && canOpenDoor?.Invoke(door) == true) return true;
            }
            var origin = new CellCoord(foot.X, foot.Y + eyeHeight);
            return CanGainFromSource(origin, target, radius) || eyeHeight != 0 && CanGainFromSource(foot, target, radius);
        }
        private bool CanGainFromSource(CellCoord origin, CellCoord target, int radius)
        {
            int dx = Math.Abs(target.X - origin.X), dy = Math.Abs(target.Y - origin.Y);
            if ((long)dx * dx + (long)dy * dy > (long)radius * radius) return false;
            int x = origin.X, y = origin.Y, sx = Math.Sign(target.X - x), sy = Math.Sign(target.Y - y);
            long crossX = dx == 0 ? long.MaxValue : dy, crossY = dy == 0 ? long.MaxValue : dx;
            while (x != target.X || y != target.Y)
            {
                bool moveX = crossX <= crossY, moveY = crossY <= crossX;
                if (moveX && !Step(x, y, x + sx, y)) return false;
                if (moveY && !Step(x, y, x, y + sy)) return false;
                if (moveX && moveY && (!Step(x + sx, y, x + sx, y + sy) || !Step(x, y + sy, x + sx, y + sy))) return false;
                if (moveX) { x += sx; crossX += 2L * dy; }
                if (moveY) { y += sy; crossY += 2L * dx; }
            }
            return true;
            bool Step(int fromX, int fromY, int nextX, int nextY)
            {
                var next = new CellCoord(nextX, nextY);
                if (next != target && (!TryRead(next, out var memory) || memory.Data.Area == CellArea.Blocked)) return false;
                var edge = fromX == nextX ? new BoundaryCoord(fromX, Math.Max(fromY, nextY), BoundaryAxis.Horizontal) :
                    new BoundaryCoord(Math.Max(fromX, nextX), fromY, BoundaryAxis.Vertical);
                return boundaries.TryGetValue(edge, out var kind) && ObservationBoundaryIsClear(edge, kind);
            }
        }
        private bool ObservationBoundaryIsClear(BoundaryCoord edge, BoundaryKind kind)
        {
            if (!new CellBoundary(kind).IsSolid) return true;
            if (kind != BoundaryKind.Wall || edge.Axis != BoundaryAxis.Vertical) return false;
            for (int height = 1; height < maximumDoorHeight && height <= edge.Y; height++)
            {
                var lower=new BoundaryCoord(edge.X,edge.Y-height,edge.Axis);
                if(!boundaries.TryGetValue(lower,out var below))return false;
                if(below==BoundaryKind.OpenDoor || below==BoundaryKind.Open && doorHeights.ContainsKey(lower))
                    return doorHeights.TryGetValue(lower,out int opening) && height<opening;
                if(below!=BoundaryKind.Wall)return false;
            }
            return false;
        }
        internal CellKnowledge Read(CellCoord cell) => !grid.Contains(cell) || !known[Index(cell)] ? CellKnowledge.Unknown :
            visible[Index(cell)] > 0 ? CellKnowledge.Visible : CellKnowledge.Remembered;
        internal bool IsWorkAllowed(CellCoord cell) => grid.Contains(cell) && allowed[Index(cell)];
        internal bool TryRead(CellCoord cell, out RememberedCell value)
        {
            value = default;
            if (!grid.Contains(cell) || !known[Index(cell)]) return false;
            int index = Index(cell);
            value = new RememberedCell(cell, memories[index], liquidDepth[index] / 256f, liquidIds[index]); return true;
        }
        internal bool TryReadBoundary(BoundaryCoord edge, out RememberedBoundary value)
        {
            value = default;
            if (!boundaries.TryGetValue(edge, out var kind)) return false;
            value = new RememberedBoundary(edge, kind,doorHeights.TryGetValue(edge,out int height)?height:0); return true;
        }
        internal void RememberInitialBuiltArea(IEnumerable<CellCoord> cells)
        {
            if (cells == null) throw new ArgumentNullException(nameof(cells));
            var prepared = new List<CellCoord>();
            foreach (var cell in cells)
            {
                if (!grid.TryGetCell(cell, out var data) || data.Area != CellArea.Interior || data.IsNaturalTerrain || data.IsExcavated)
                    throw new ArgumentException("Initial settlement memory must contain built interior cells.");
                prepared.Add(cell);
            }
            foreach (var cell in prepared) Observe(cell);
        }

        internal void UseLightingVisibility()
        {
            if (lightingVisibility) return;
            lightingVisibility = true;
            foreach (int index in visibleCells) Changed(Coordinate(index), visibility: true);
            visibleCells.Clear(); Array.Clear(visible, 0, visible.Length);
        }
        internal void UpdateIllumination(ReadOnlySpan<float> levels, float threshold, bool initialSurvey)
        {
            if (levels.Length != grid.CellCount || !float.IsFinite(threshold) || threshold <= 0 || threshold > 100)
                throw new ArgumentException("Invalid exploration illumination.");
            for (int i = 0; i < levels.Length; i++)
                if (!float.IsFinite(levels[i]) || levels[i] < 0 || levels[i] > 100)
                    throw new ArgumentException("Invalid illumination sample.");
            UseLightingVisibility();
            // FaceVisible reads the validated lighting field, never a neighbour's partially updated visibility.
            for (int i = 0; i < levels.Length; i++)
            {
                var cell = Coordinate(i);
                grid.TryGetCell(cell, out var data);
                bool lit = data.Area != CellArea.Blocked ? levels[i] >= threshold :
                    FaceVisible(new CellCoord(cell.X - 1, cell.Y), cell, levels, threshold) ||
                    FaceVisible(new CellCoord(cell.X + 1, cell.Y), cell, levels, threshold) ||
                    FaceVisible(new CellCoord(cell.X, cell.Y - 1), cell, levels, threshold) ||
                    FaceVisible(new CellCoord(cell.X, cell.Y + 1), cell, levels, threshold);
                if ((visible[i] > 0) == lit) continue;
                visible[i] = lit ? 1 : 0;
                if (lit) { visibleCells.Add(i); pendingEdges[i] = true; }
                else visibleCells.Remove(i);
                Changed(cell, visibility: true);
            }
            // The opening view is part of the settlement's known surroundings.
            // Only later illumination can announce newly explored territory.
            bool previous = suppressDiscoveries;
            suppressDiscoveries |= initialSurvey;
            try { RefreshVisibleCells(observeGrid: true); }
            finally { suppressDiscoveries = previous; }
        }
        private bool FaceVisible(CellCoord source, CellCoord face, ReadOnlySpan<float> levels, float threshold) =>
            grid.Contains(source) && grid.TryGetCell(source,out var data) && data.Area != CellArea.Blocked &&
            levels[Index(source)] >= threshold && grid.CanObserveCell(source,face);
        internal void UpdateObserver(string id, CellCoord cell, int radius, int eyeHeight = 0)
        {
            if (string.IsNullOrWhiteSpace(id) || !grid.Contains(cell) || radius < 1 || radius > 32 || eyeHeight < 0 || (long)cell.Y + eyeHeight >= grid.Height)
                throw new ArgumentException("Invalid exploration observer.");
            observers.TryGetValue(id, out var observer);
            if (observer != null && observer.Cell == cell && observer.Radius == radius && observer.EyeHeight == eyeHeight) return;
            if (!grid.HasLineOfSight(cell, new CellCoord(cell.X, cell.Y + eyeHeight))) throw new ArgumentException("Observer body column is obstructed.");
            if (observer != null)
            {
                observer.Cell = cell; observer.Radius = radius; observer.EyeHeight = eyeHeight;
            }
            else { observer = new Observer(id, cell, radius, eyeHeight); observers.Add(id, observer); }
            Recalculate(observer);
        }
        internal void RemoveObserver(string id)
        {
            if (id == null || !observers.TryGetValue(id, out var observer)) return;
            if (!lightingVisibility) foreach (int index in observer.Cells) { if (--visible[index] == 0) { visibleCells.Remove(index); Changed(Coordinate(index), visibility: true); } }
            observers.Remove(id);
        }
        internal void ApplyTopologyChange(GridChange change)
        {
            if (lightingVisibility && coveredTopology >= 0 && change.Revision == coveredTopology + 1)
            {
                for (int i = 0; i < change.Boundaries.Count; i++)
                {
                    var edge = change.Boundaries[i].Edge;
                    MarkEdges(new CellCoord(edge.X, edge.Y));
                    MarkEdges(edge.Axis == BoundaryAxis.Vertical
                        ? new CellCoord(edge.X - 1, edge.Y) : new CellCoord(edge.X, edge.Y - 1));
                }
                for (int i = 0; i < change.Cells.Count; i++) MarkEdges(change.Cells[i].Cell);
                coveredTopology = change.Revision;
            }
            affected.Clear();
            foreach (var observer in observers.Values)
            {
                bool touches = false;
                if (change.Cells != null) foreach (var row in change.Cells) if (Near(observer, row.Cell)) { touches = true; break; }
                if (!touches && change.Boundaries != null) foreach (var row in change.Boundaries)
                    if (Near(observer, new CellCoord(row.Edge.X, row.Edge.Y))) { touches = true; break; }
                if (!touches && change.Placement != null) for (int i = 0; i < change.Placement.Footprint.Count; i++)
                    if (Near(observer, change.Placement.GetCell(i))) { touches = true; break; }
                if (touches) affected.Add(observer);
            }
            // All affected views are invalidated before any new observation is published.
            foreach (var observer in affected)
            {
                if (!lightingVisibility) foreach (int index in observer.Cells) if (--visible[index] == 0) { visibleCells.Remove(index); Changed(Coordinate(index), visibility: true); }
                observer.Cells.Clear();
            }
            foreach (var observer in affected) Recalculate(observer);
            affected.Clear();
        }
        private void MarkEdges(CellCoord cell)
        {
            if (grid.Contains(cell)) pendingEdges[Index(cell)] = true;
        }
        private static bool Near(Observer observer, CellCoord cell) =>
            Math.Abs((long)observer.Cell.X - cell.X) <= observer.Radius + 1L &&
            cell.Y >= (long)observer.Cell.Y - observer.Radius - 1 && cell.Y <= (long)observer.Eye.Y + observer.Radius + 1;
        private void Recalculate(Observer observer)
        {
            if (!lightingVisibility) foreach (int index in observer.Cells) if (--visible[index] == 0) { visibleCells.Remove(index); Changed(Coordinate(index), visibility: true); }
            observer.Cells.Clear();
            int r = observer.Radius;
            var eye = observer.Eye;
            if (!grid.HasLineOfSight(observer.Cell, eye)) return;
            for (int y = Math.Max(0, observer.Cell.Y - r); y <= Math.Min(grid.Height - 1, eye.Y + r); y++)
                for (int x = Math.Max(0, eye.X - r); x <= Math.Min(grid.Width - 1, eye.X + r); x++)
                {
                    int dx = x - eye.X, dy = y - eye.Y;
                    var cell = new CellCoord(x, y);
                    bool seen = dx * dx + dy * dy <= r * r && grid.CanObserveCell(eye, cell);
                    if (!seen && observer.EyeHeight != 0)
                    {
                        int footDy = y - observer.Cell.Y;
                        seen = dx * dx + footDy * footDy <= r * r && grid.CanObserveCell(observer.Cell, cell);
                    }
                    if (!seen) continue;
                    int index = Index(cell);
                    observer.Cells.Add(index);
                    if (!lightingVisibility && visible[index]++ == 0) { visibleCells.Add(index); Changed(cell, visibility: true); }
                    if (!lightingVisibility || visible[index] > 0) Observe(cell, observer.Id);
                }
        }
        private void Observe(CellCoord cell, string observerId = null)
        {
            int index = Index(cell);
            grid.TryGetCell(cell, out var value);
            bool firstObservation = !known[index];
            // Exposed rock is remembered before excavation. Only its first open observation earns loot.
            bool opened = firstObservation || memories[index].Area == CellArea.Blocked;
            if (firstObservation && autoAllowSurface && (value.Area == CellArea.Exterior ||
                value.Area == CellArea.Interior && !value.IsNaturalTerrain && !value.IsExcavated))
            { allowed[index] = true; AllowedRevision++; }
            if (!known[index] || !Same(memories[index], value)) { known[index] = true; memories[index] = value; KnowledgeRevision++; Changed(cell, visibility: true); }
            // A solid cell is only an exposed face. Its far boundaries are still unknown.
            if (value.Area == CellArea.Blocked)
            {
                bool hadFacilities = facilityMemories.Remove(index);
                bool hadDetails = liquidDepth[index] != 0 || hadFacilities;
                liquidDepth[index] = 0; liquidIds[index] = null;
                if (hadDetails) Changed(cell);
                return;
            }
            RememberBoundary(new BoundaryCoord(cell.X, cell.Y, BoundaryAxis.Vertical));
            RememberBoundary(new BoundaryCoord(cell.X + 1, cell.Y, BoundaryAxis.Vertical));
            RememberBoundary(new BoundaryCoord(cell.X, cell.Y, BoundaryAxis.Horizontal));
            RememberBoundary(new BoundaryCoord(cell.X, cell.Y + 1, BoundaryAxis.Horizontal));
            if (visible[index] > 0) ObserveDetails(cell, observerId, firstObservation: firstObservation);
            if (value.IsNaturalCavity && !value.IsExcavated) RecordDiscovery(DiscoveryKind.Cavity, cell, !suppressDiscoveries, observerId);
            if (value.Terrain != TerrainKind.Ground) RecordDiscovery(DiscoveryKind.Liquid, cell, !suppressDiscoveries, observerId,
                firstObservation && value.Area == CellArea.Interior && !value.IsExcavated);
            if (opened && value.Area == CellArea.Interior && visible[index] > 0 && !suppressDiscoveries &&
                ruins.TryGetValue(index, out var ruin))
                RuneDropAwarded?.Invoke(ruin.drops.Roll(ruin.seed, FormattableString.Invariant($"ruin/{cell.X}/{cell.Y}")));
        }
        internal void BindDetails(IObservedCellDetails source)
        {
            if (source == null || details != null && !ReferenceEquals(details, source)) throw new ArgumentException("Observed cell details can only be bound once.");
            details = source;
            detailRevisionsKnown = false;
            RefreshVisibleDetails();
        }
        internal void CopyVisibleCells(List<CellCoord> destination)
        {
            if (destination == null) throw new ArgumentNullException(nameof(destination));
            foreach (int index in visibleCells) destination.Add(Coordinate(index));
        }
        internal void CopyFacilities(CellCoord cell, List<RememberedFacility> destination)
        {
            if (destination == null) throw new ArgumentNullException(nameof(destination));
            if (grid.Contains(cell) && facilityMemories.TryGetValue(Index(cell), out var values)) destination.AddRange(values);
        }
        internal void RefreshVisibleDetails()
        {
            if (details != null) RefreshVisibleCells(observeGrid: false);
        }

        private void RefreshVisibleCells(bool observeGrid)
        {
            long topology = grid.Revision;
            bool full = topology != coveredTopology;
            var source = details as IRevisionedObservedCellDetails;
            long liquids = source?.LiquidRevision ?? 0;
            long facilities = source?.FacilityRevision ?? 0;
            bool readFacilities = details != null && (!detailRevisionsKnown || facilities != observedFacilityRevision);
            bool readLiquid = details != null && (!detailRevisionsKnown || liquids != observedLiquidRevision);
            if (!observeGrid && !readFacilities && !readLiquid) return;
            // Keep discovery order and refresh both sides of changed edges, including merges across openings.
            foreach (int i in visibleCells)
            {
                if (observeGrid && (full || pendingEdges[i]))
                {
                    Observe(Coordinate(i));
                    pendingEdges[i] = false;
                }
                else if ((readFacilities || readLiquid) && memories[i].Area != CellArea.Blocked)
                    ObserveDetails(Coordinate(i), onlyLiquid: !readFacilities);
            }
            if (observeGrid) coveredTopology = topology;
            observedLiquidRevision = liquids;
            observedFacilityRevision = facilities;
            detailRevisionsKnown = source != null;
        }

        private void ObserveDetails(CellCoord cell, string observerId = null, bool onlyLiquid = false, bool firstObservation = false)
        {
            // Both callers have already checked visibility and excluded solid faces.
            if (details == null) return;
            int index = Index(cell);
            var liquid = details.ReadLiquid(cell);
            if (onlyLiquid && liquid.Depth == 0 && liquidDepth[index] == 0) return;
            if (!float.IsFinite(liquid.Depth) || liquid.Depth < 0 || liquid.Depth > 255.99609375f || liquid.Depth > 0 && string.IsNullOrWhiteSpace(liquid.LiquidId))
                throw new ArgumentException("Invalid observed liquid from provider.");
            ushort depth = (ushort)Math.Round(liquid.Depth * 256f, MidpointRounding.AwayFromZero);
            string liquidId = depth == 0 ? null : liquid.LiquidId;
            bool changed = liquidDepth[index] != depth || liquidIds[index] != liquidId;
            if (onlyLiquid && !changed) return;
            if (!onlyLiquid) changed |= ObserveFacilities(cell, index);
            liquidDepth[index] = depth; liquidIds[index] = liquidId;
            if (changed) Changed(cell);
            if (depth > 0) RecordDiscovery(DiscoveryKind.Liquid, cell, !suppressDiscoveries, observerId,
                firstObservation && IsUndergroundWaterCandidate(memories[index], liquid.Depth));
        }

        private bool ObserveFacilities(CellCoord cell, int index)
        {
            facilityScratch.Clear(); details.CollectFacilities(cell, facilityScratch);
            for (int position = 0; position < facilityScratch.Count; position++)
            {
                var facility = facilityScratch[position];
                if (facility == null || !grid.Contains(facility.Anchor)) throw new ArgumentException("Invalid observed facility from provider.");
                for (int previous = 0; previous < position; previous++) if (facilityScratch[previous].Id == facility.Id) throw new ArgumentException("Duplicate observed facility.");
                bool touches = false;
                foreach (var occupied in facility.OccupiedCells)
                {
                    if (!grid.Contains(occupied)) throw new ArgumentException("Observed facility footprint is outside this map.");
                    if (occupied == cell) touches = true;
                }
                if (!touches) throw new ArgumentException("Observed facility does not occupy its observation cell.");
            }
            facilityMemories.TryGetValue(index, out var before);
            bool same = (before?.Count ?? 0) == facilityScratch.Count;
            if (same && before != null) for (int i = 0; i < before.Count; i++) if (!SameFacility(before[i], facilityScratch[i])) { same = false; break; }
            if (same) return false;
            if (facilityScratch.Count == 0) facilityMemories.Remove(index);
            else facilityMemories[index] = new List<RememberedFacility>(facilityScratch);
            return true;
        }
        private static bool SameFacility(RememberedFacility a, RememberedFacility b)
        {
            if (a.Id != b.Id || a.DefinitionId != b.DefinitionId || a.Anchor != b.Anchor || a.Rotation != b.Rotation || a.OccupiedCells.Count != b.OccupiedCells.Count) return false;
            for (int i = 0; i < a.OccupiedCells.Count; i++) if (a.OccupiedCells[i] != b.OccupiedCells[i]) return false;
            return true;
        }
        private static bool IsUndergroundWaterCandidate(CellData cell, float depth) =>
            !cell.IsExcavated && cell.Area == CellArea.Interior &&
            (cell.Terrain != TerrainKind.Ground || cell.IsNaturalCavity && depth >= .25f);

        private void RecordDiscovery(DiscoveryKind kind, CellCoord cell, bool notify, string observerId = null, bool liquidNotificationEligible = true)
        {
            int index = Index(cell);
            bool exists = discoveredCells.TryGetValue((kind, index), out long existingId);
            Discovery group = exists ? discoveries[existingId] : null;
            bool eligible = group?.LiquidNotificationEligible ?? liquidNotificationEligible;
            bool changed = !exists;
            Join(new CellCoord(cell.X - 1, cell.Y)); Join(new CellCoord(cell.X + 1, cell.Y));
            Join(new CellCoord(cell.X, cell.Y - 1)); Join(new CellCoord(cell.X, cell.Y + 1));
            if (group == null)
            {
                if (nextDiscoveryId == long.MaxValue) throw new InvalidOperationException("Discovery IDs exhausted.");
                group = new Discovery { Id = nextDiscoveryId++, Kind = kind, First = cell, LiquidNotificationEligible = eligible };
                discoveries.Add(group.Id, group);
            }
            if (!exists) { group.Cells.Add(index); discoveredCells.Add((kind, index), group.Id); }
            if (!notify || kind == DiscoveryKind.Liquid && !group.LiquidNotificationEligible)
            { changed |= !group.Sent || !group.Read || !group.Dismissed; group.Sent = true; group.Read = true; group.Dismissed = true; }
            if (changed) DiscoveryRevision++;
            if (notify && !group.Sent && group.Cells.Count >= discoveryMinimumCells)
            {
                string witness = ResolveObserver(index, observerId);
                group.Sent = true;
                DiscoveryRecorded?.Invoke(new DiscoverySnapshot(group.Id, group.Kind, group.First, group.Cells.Count, group.Read, group.Dismissed, group.Sent, witness, cell));
            }
            void Join(CellCoord neighbour)
            {
                if (!grid.Contains(neighbour) || !discoveredCells.TryGetValue((kind, Index(neighbour)), out long id)) return;
                var edge = neighbour.X != cell.X ? new BoundaryCoord(Math.Max(cell.X, neighbour.X), cell.Y, BoundaryAxis.Vertical) :
                    new BoundaryCoord(cell.X, Math.Max(cell.Y, neighbour.Y), BoundaryAxis.Horizontal);
                if (!boundaries.TryGetValue(edge, out var boundary) || new CellBoundary(boundary).IsSolid) return;
                var other = discoveries[id];
                if (kind == DiscoveryKind.Liquid && other.LiquidNotificationEligible != eligible) return;
                if (group == null) { group = other; return; }
                if (group == other) return;
                changed = true;
                if (other.Id < group.Id) { var swap = group; group = other; other = swap; }
                foreach (int merged in other.Cells) { group.Cells.Add(merged); discoveredCells[(kind, merged)] = group.Id; }
                if (other.Sent)
                {
                    if (group.Sent) { group.Read &= other.Read; group.Dismissed &= other.Dismissed; }
                    else { group.Read = other.Read; group.Dismissed = other.Dismissed; }
                }
                group.Sent |= other.Sent;
                group.Merged.Add(other.Id); mergedDiscoveries[other.Id] = group.Id;
                foreach (long merged in other.Merged) { group.Merged.Add(merged); mergedDiscoveries[merged] = group.Id; }
                discoveries.Remove(other.Id);
            }
        }
        private string ResolveObserver(int index, string preferred)
        {
            if (preferred != null)
            {
                if (!observers.TryGetValue(preferred, out var source) || !source.Cells.Contains(index))
                    throw new InvalidOperationException("Discovery source does not observe its recorded cell.");
                return preferred;
            }
            // A liquid/detail refresh is not tied to a moved observer. Choose one actual covering observer only when notifying.
            string selected = null;
            foreach (var observer in observers.Values)
                if (observer.Cells.Contains(index) && (selected == null || string.CompareOrdinal(observer.Id, selected) < 0)) selected = observer.Id;
            return selected ?? (lightingVisibility ? null : throw new InvalidOperationException("A discovery notification requires a current observer."));
        }
        internal void CopyDiscoveries(List<DiscoverySnapshot> destination)
        {
            if (destination == null) throw new ArgumentNullException(nameof(destination));
            foreach (var group in discoveries.Values) destination.Add(group.Snapshot);
        }
        internal bool ChangeDiscoveryState(long id, bool dismiss)
        {
            if (mergedDiscoveries.TryGetValue(id, out long merged)) id = merged;
            if (!discoveries.TryGetValue(id, out var group)) return false;
            if (group.Read && (!dismiss || group.Dismissed)) return true;
            group.Read = true; group.Dismissed |= dismiss; DiscoveryRevision++; return true;
        }
        private void RememberBoundary(BoundaryCoord edge)
        {
            var actual = grid.GetBoundary(edge);
            var kind = actual.Kind;
            if (boundaries.TryGetValue(edge, out var before) && before == kind)
            {
                // A bare passage and an aperture left by a removed door both have kind Open.
                if (kind != BoundaryKind.Open && kind != BoundaryKind.OpenDoor && kind != BoundaryKind.ClosedDoor) return;
                doorHeights.TryGetValue(edge, out int oldHeight);
                if (oldHeight == actual.OpeningHeight) return;
            }
            boundaries[edge] = kind; KnowledgeRevision++;
            if(actual.OpeningHeight>0)
            {doorHeights[edge]=actual.OpeningHeight;maximumDoorHeight=Math.Max(maximumDoorHeight,Math.Min(grid.Height,actual.OpeningHeight));}
            else doorHeights.Remove(edge);
            Changed(new CellCoord(edge.X, edge.Y));
            Changed(edge.Axis == BoundaryAxis.Vertical ? new CellCoord(edge.X - 1, edge.Y) : new CellCoord(edge.X, edge.Y - 1));
        }
        private static bool Same(CellData a, CellData b) => a.Terrain == b.Terrain && a.Area == b.Area && a.IsExcavated == b.IsExcavated && a.IsNaturalTerrain == b.IsNaturalTerrain;
        internal bool TrySetWorkAccess(IEnumerable<CellCoord> cells, bool permit, out string failure)
        {
            failure = null;
            if (cells == null) { failure = "Missing work area."; return false; }
            var pending = new HashSet<int>();
            foreach (var cell in cells)
            {
                if (!grid.Contains(cell) || !known[Index(cell)]) { failure = "Work access requires an explored cell."; return false; }
                pending.Add(Index(cell));
            }
            if (pending.Count == 0) { failure = "Work area is empty."; return false; }
            bool changed = false;
            foreach (int index in pending) if (allowed[index] != permit) { allowed[index] = permit; changed = true; Changed(Coordinate(index)); }
            if (changed) AllowedRevision++;
            return true;
        }
        internal void RevealLegacyWorld()
        {
            suppressDiscoveries = true;
            for (int i = 0; i < known.Length; i++) { Observe(Coordinate(i)); allowed[i] = true; }
            // Legacy maps exposed every boundary, including both sides of solid terrain.
            for (int y = 0; y < grid.Height; y++) for (int x = 0; x <= grid.Width; x++) RememberBoundary(new BoundaryCoord(x, y, BoundaryAxis.Vertical));
            for (int y = 0; y <= grid.Height; y++) for (int x = 0; x < grid.Width; x++) RememberBoundary(new BoundaryCoord(x, y, BoundaryAxis.Horizontal));
            AllowedRevision++; Revision++;
            suppressDiscoveries = false;
        }
        internal ExplorationCheckpoint Capture()
        {
            var cells = new List<SavedExploredCell>();
            for (int i = 0; i < known.Length; i++) if (known[i])
            {
                var m = memories[i]; var c = Coordinate(i);
                cells.Add(new SavedExploredCell { x = c.X, y = c.Y, terrain = (int)m.Terrain, area = (int)m.Area, excavated = m.IsExcavated, natural = m.IsNaturalTerrain, workAllowed = allowed[i] });
            }
            var edges = new List<SavedExploredBoundary>();
            foreach (var pair in boundaries) edges.Add(new SavedExploredBoundary { x = pair.Key.X, y = pair.Key.Y, axis = (int)pair.Key.Axis, kind = (int)pair.Value,
                openingHeight=doorHeights.TryGetValue(pair.Key,out int height)?height:0 });
            var result = new ExplorationCheckpoint { width = grid.Width, height = grid.Height, cells = cells.ToArray(), boundaries = edges.ToArray(), detailVersion = 2, liquidDiscoveryVersion = 1, nextDiscoveryId = nextDiscoveryId };
            var facilityRecords = new List<SavedRememberedFacility>();
            var facilityIds = new Dictionary<RememberedFacility, int>();
            foreach (var row in result.cells)
            {
                int index = Index(new CellCoord(row.x, row.y));
                row.liquidDepth256 = liquidDepth[index]; row.liquidId = liquidIds[index];
                if (!facilityMemories.TryGetValue(index, out var values)) continue;
                row.facilities = new int[values.Count];
                for (int i = 0; i < values.Count; i++)
                {
                    var value = values[i];
                    if (!facilityIds.TryGetValue(value, out int id))
                    {
                        id = facilityRecords.Count + 1; facilityIds.Add(value, id);
                        var footprint = new SavedSurveyCell[value.OccupiedCells.Count];
                        for (int j = 0; j < footprint.Length; j++) footprint[j] = new SavedSurveyCell { x = value.OccupiedCells[j].X, y = value.OccupiedCells[j].Y };
                        facilityRecords.Add(new SavedRememberedFacility { memoryId = id, id = value.Id, definitionId = value.DefinitionId,
                            anchorX = value.Anchor.X, anchorY = value.Anchor.Y, rotation = value.Rotation, cells = footprint });
                    }
                    row.facilities[i] = id;
                }
            }
            result.facilities = facilityRecords.ToArray();
            var discoveryRecords = new List<SavedDiscovery>();
            foreach (var group in discoveries.Values)
            {
                var members = new SavedSurveyCell[group.Cells.Count]; int slot = 0;
                foreach (int cell in group.Cells) { var c = Coordinate(cell); members[slot++] = new SavedSurveyCell { x = c.X, y = c.Y }; }
                var merged = new long[group.Merged.Count]; group.Merged.CopyTo(merged);
                discoveryRecords.Add(new SavedDiscovery { id = group.Id, kind = (int)group.Kind, firstX = group.First.X, firstY = group.First.Y,
                    read = group.Read, dismissed = group.Dismissed, notificationSent = group.Sent,
                    liquidNotificationEligible = group.LiquidNotificationEligible, mergedIds = merged, cells = members });
            }
            result.discoveries = discoveryRecords.ToArray();
            return result;
        }
        internal void Restore(ExplorationCheckpoint data, Predicate<string> facilityDefinitionExists = null, Predicate<string> liquidKindExists = null)
        {
            if (data == null || data.width != grid.Width || data.height != grid.Height || data.cells == null || data.boundaries == null)
                throw new ArgumentException("Missing exploration data or map dimensions differ.");
            foreach (var row in data.cells)
            {
                if (row == null) throw new ArgumentException("Missing exploration cell.");
                var cell = new CellCoord(row.x, row.y);
                if (!grid.Contains(cell) || known[Index(cell)] || row.terrain < 0 || row.terrain > (int)TerrainKind.DeepWater || row.area < 0 || row.area > (int)CellArea.Blocked ||
                    row.excavated && (row.terrain != (int)TerrainKind.Ground || row.area != (int)CellArea.Interior) ||
                    row.natural && (row.terrain != (int)TerrainKind.Ground || row.area == (int)CellArea.Exterior)) throw new ArgumentException("Invalid or duplicate exploration cell.");
                int index = Index(cell); known[index] = true; allowed[index] = row.workAllowed;
                memories[index] = new CellData((TerrainKind)row.terrain, (CellArea)row.area, row.excavated, row.natural);
            }
            foreach (var row in data.boundaries)
            {
                if (row == null || row.axis < 0 || row.axis > 1 || row.kind < 0 || row.kind > (int)BoundaryKind.Roof)
                    throw new ArgumentException("Invalid remembered boundary.");
                var edge = new BoundaryCoord(row.x, row.y, (BoundaryAxis)row.axis);
                bool valid = edge.Axis == BoundaryAxis.Vertical ? edge.X >= 0 && edge.X <= grid.Width && edge.Y >= 0 && edge.Y < grid.Height : edge.X >= 0 && edge.X < grid.Width && edge.Y >= 0 && edge.Y <= grid.Height;
                if (!valid || !boundaries.TryAdd(edge, (BoundaryKind)row.kind)) throw new ArgumentException("Invalid or duplicate remembered boundary.");
                bool isDoor=row.kind==(int)BoundaryKind.OpenDoor || row.kind==(int)BoundaryKind.ClosedDoor;
                bool isOpening=row.kind==(int)BoundaryKind.Open && edge.Axis==BoundaryAxis.Vertical && row.openingHeight>0;
                if(isDoor?row.openingHeight<1:!isOpening && row.openingHeight!=0)throw new ArgumentException("Invalid remembered opening height.");
                if(isDoor || isOpening){doorHeights.Add(edge,row.openingHeight);maximumDoorHeight=Math.Max(maximumDoorHeight,Math.Min(grid.Height,row.openingHeight));}
                var a = edge.Axis == BoundaryAxis.Vertical ? new CellCoord(edge.X - 1, edge.Y) : new CellCoord(edge.X, edge.Y - 1);
                var b = new CellCoord(edge.X, edge.Y);
                if (Read(a) == CellKnowledge.Unknown && Read(b) == CellKnowledge.Unknown) throw new ArgumentException("Remembered boundary has no explored face.");
            }
            if (!data.initialized && !autoAllowSurface && (data.cells.Length != 0 || data.boundaries.Length != 0))
            {
                // Observations may exist before the first resident living area is permitted.
                foreach (bool permit in allowed) if (permit) throw new ArgumentException("Uninitialized map has permitted work cells.");
            }
            RestoreDetails(data, facilityDefinitionExists, liquidKindExists);
        }
        private void RestoreDetails(ExplorationCheckpoint data, Predicate<string> definitionExists, Predicate<string> liquidKindExists)
        {
            if (data.detailVersion != 2) throw new ArgumentException("Missing or unsupported observation memory version.");
            if (data.liquidDiscoveryVersion < 0 || data.liquidDiscoveryVersion > 1) throw new ArgumentException("Unsupported liquid discovery version.");
            if (data.facilities == null || data.discoveries == null || data.nextDiscoveryId < 1) throw new ArgumentException("Missing observation memory records.");
            var facilities = new Dictionary<int, RememberedFacility>();
            foreach (var row in data.facilities)
            {
                if (row == null || row.memoryId < 1 || row.cells == null || !grid.Contains(new CellCoord(row.anchorX, row.anchorY)) ||
                    definitionExists != null && !definitionExists(row.definitionId)) throw new ArgumentException("Missing or invalid remembered facility definition.");
                var footprint = new CellCoord[row.cells.Length];
                for (int i = 0; i < footprint.Length; i++)
                {
                    var cell = row.cells[i];
                    if (cell == null || !grid.Contains(new CellCoord(cell.x, cell.y))) throw new ArgumentException("Invalid remembered facility footprint.");
                    footprint[i] = new CellCoord(cell.x, cell.y);
                }
                var value = new RememberedFacility(row.id, row.definitionId, new CellCoord(row.anchorX, row.anchorY), row.rotation, footprint);
                if (!facilities.TryAdd(row.memoryId, value)) throw new ArgumentException("Duplicate facility memory ID.");
            }
            var used = new HashSet<int>();
            foreach (var row in data.cells)
            {
                if (row.liquidDepth256 < 0 || row.liquidDepth256 > ushort.MaxValue || row.liquidDepth256 > 0 && string.IsNullOrWhiteSpace(row.liquidId) ||
                    row.liquidDepth256 == 0 && !string.IsNullOrEmpty(row.liquidId) || row.facilities == null ||
                    row.liquidDepth256 > 0 && liquidKindExists != null && !liquidKindExists(row.liquidId))
                    throw new ArgumentException("Invalid remembered liquid or missing facility references.");
                var cell = new CellCoord(row.x, row.y); int index = Index(cell);
                if (row.area == (int)CellArea.Blocked && (row.liquidDepth256 > 0 || row.facilities.Length > 0)) throw new ArgumentException("Solid face contains interior observation details.");
                liquidDepth[index] = (ushort)row.liquidDepth256; liquidIds[index] = row.liquidId;
                var ids = new HashSet<string>(StringComparer.Ordinal);
                foreach (int id in row.facilities)
                {
                    if (!facilities.TryGetValue(id, out var facility) || !ids.Add(facility.Id)) throw new ArgumentException("Missing or duplicate facility memory reference.");
                    bool touches = false; foreach (var occupied in facility.OccupiedCells) if (occupied == cell) touches = true;
                    if (!touches) throw new ArgumentException("Facility memory is attached to the wrong observed cell.");
                    if (!facilityMemories.TryGetValue(index, out var values)) facilityMemories[index] = values = new List<RememberedFacility>();
                    values.Add(facility); used.Add(id);
                }
            }
            if (used.Count != facilities.Count) throw new ArgumentException("Unreferenced facility memory.");
            long maximum = 0;
            foreach (var row in data.discoveries)
            {
                if (row == null || row.id < 1 || row.kind < 0 || row.kind > (int)DiscoveryKind.Liquid || row.cells == null || row.cells.Length == 0 ||
                    row.mergedIds == null || row.dismissed && !row.read || discoveries.ContainsKey(row.id)) throw new ArgumentException("Invalid discovery record.");
                var group = new Discovery { Id = row.id, Kind = (DiscoveryKind)row.kind, First = new CellCoord(row.firstX, row.firstY), Read = row.read, Dismissed = row.dismissed, Sent = row.notificationSent,
                    LiquidNotificationEligible = row.liquidNotificationEligible };
                foreach (var cell in row.cells)
                {
                    if (cell == null || !grid.Contains(new CellCoord(cell.x, cell.y))) throw new ArgumentException("Invalid discovery coordinate.");
                    int index = Index(new CellCoord(cell.x, cell.y));
                    if (!known[index] || !group.Cells.Add(index) || !discoveredCells.TryAdd((group.Kind, index), group.Id)) throw new ArgumentException("Unknown or duplicate discovery membership.");
                }
                if (!grid.Contains(group.First) || !group.Cells.Contains(Index(group.First)) || !group.Sent && group.Cells.Count >= discoveryMinimumCells)
                    throw new ArgumentException("Discovery first observation or notification state is invalid.");
                ValidateConnected(group);
                if (group.Kind == DiscoveryKind.Liquid)
                {
                    if (data.liquidDiscoveryVersion == 0)
                    {
                        int candidates = 0;
                        foreach (int index in group.Cells)
                            if (IsUndergroundWaterCandidate(memories[index], liquidDepth[index] / 256f)) candidates++;
                        group.LiquidNotificationEligible = candidates >= discoveryMinimumCells;
                    }
                    if (!group.LiquidNotificationEligible) { group.Sent = true; group.Read = true; group.Dismissed = true; }
                }
                foreach (long alias in row.mergedIds)
                {
                    if (alias < 1 || alias == group.Id || !group.Merged.Add(alias) || !mergedDiscoveries.TryAdd(alias, group.Id)) throw new ArgumentException("Invalid merged discovery ID.");
                    maximum = Math.Max(maximum, alias);
                }
                maximum = Math.Max(maximum, group.Id); discoveries.Add(group.Id, group);
            }
            foreach (long alias in mergedDiscoveries.Keys) if (discoveries.ContainsKey(alias)) throw new ArgumentException("Merged discovery ID is still active.");
            if (data.nextDiscoveryId <= maximum) throw new ArgumentException("Invalid discovery ID sequence.");
            nextDiscoveryId = data.nextDiscoveryId;
            for (int index = 0; index < known.Length; index++) if (known[index])
            {
                var memory = memories[index];
                if (memory.IsNaturalCavity && !memory.IsExcavated && !discoveredCells.ContainsKey((DiscoveryKind.Cavity, index)) ||
                    (memory.Terrain != TerrainKind.Ground && memory.Area != CellArea.Blocked || liquidDepth[index] > 0) && !discoveredCells.ContainsKey((DiscoveryKind.Liquid, index)))
                    throw new ArgumentException("Observed discovery facts are missing from the discovery ledger.");
            }
        }
        private void ValidateConnected(Discovery group)
        {
            var remaining = new HashSet<int>(group.Cells); var pending = new Queue<int>();
            remaining.Remove(Index(group.First)); pending.Enqueue(Index(group.First));
            while (pending.Count > 0)
            {
                var cell = Coordinate(pending.Dequeue());
                Visit(new CellCoord(cell.X - 1, cell.Y)); Visit(new CellCoord(cell.X + 1, cell.Y));
                Visit(new CellCoord(cell.X, cell.Y - 1)); Visit(new CellCoord(cell.X, cell.Y + 1));
            }
            if (remaining.Count != 0) throw new ArgumentException("Discovery group is disconnected.");
            void Visit(CellCoord cell) { if (grid.Contains(cell) && remaining.Remove(Index(cell))) pending.Enqueue(Index(cell)); }
        }
        internal void ReplaceWith(ExplorationKnowledge other)
        {
            known = other.known; allowed = other.allowed; memories = other.memories; boundaries = other.boundaries;
            doorHeights=other.doorHeights;maximumDoorHeight=other.maximumDoorHeight;
            visible = other.visible; observers.Clear(); affected.Clear();
            visibleCells.Clear(); liquidDepth = other.liquidDepth; liquidIds = other.liquidIds; facilityMemories = other.facilityMemories;
            discoveries = other.discoveries; discoveredCells = other.discoveredCells; mergedDiscoveries = other.mergedDiscoveries; nextDiscoveryId = other.nextDiscoveryId;
            Revision++; KnowledgeRevision++; AllowedRevision++;
            DiscoveryRevision++;
            coveredTopology = -1;
            detailRevisionsKnown = false;
            for (int i = 0; i < chunkRevisions.Length; i++) visibilityChunkRevisions[i] = chunkRevisions[i] = Revision;
        }
    }
}
