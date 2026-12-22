using System;
using System.Collections.Generic;
using DungeonStory.World.Navigation;
using DungeonStory.World.Spatial;
using DungeonStory.World.Battlefields;

namespace DungeonStory.World.Expeditions
{
    public sealed class AssaultNoise
    {
        public string Capacity { get; }
        public double Range { get; }
        public AssaultNoise(string capacity, double range)
        {
            if (string.IsNullOrWhiteSpace(capacity) || !double.IsFinite(range) || range <= 0)
                throw new ArgumentException("An assault sound needs a sensory capacity and a positive range.");
            Capacity = capacity;
            Range = range;
        }

        public bool IsAudible(CellCoord observer, CellCoord source, double sensitivity)
        {
            if (!double.IsFinite(sensitivity) || sensitivity <= 0) return false;
            double dx = (double)observer.X - source.X, dy = (double)observer.Y - source.Y;
            double reach = sensitivity * Range;
            return dx * dx + dy * dy <= reach * reach;
        }
    }

    public sealed class FortLayout
    {
        public int Width { get; }
        public int Height { get; }
        public IReadOnlyList<FortGate> Gates { get; }
        internal bool UsesLegacyGate { get; }
        private readonly Dictionary<string, FortGate> gatesById = new(StringComparer.Ordinal);
        private readonly Dictionary<CellCoord, FortGate> levers = new();
        private readonly HashSet<BoundaryCoord> gateEdges = new();
        public bool TryGetGateFor(FortEntrance entry, out FortGate gate)
        {
            gate = null;
            if (entry == null) return false;
            if (entry.GateId != null) return gatesById.TryGetValue(entry.GateId, out gate);
            if (UsesLegacyGate && (entry.RequiresGate || entry.TargetsGate)) { gate = Gates[0]; return true; }
            return false;
        }
        public FortGate GateFor(FortEntrance entry) => TryGetGateFor(entry, out var gate)
            ? gate : throw new ArgumentException("The fortress entrance has no registered gate: " + entry?.Id);
        private FortGate SingleGate => Gates.Count == 1 ? Gates[0]
            : throw new InvalidOperationException("A single-gate query requires exactly one fortress gate.");
        public bool TryGetLever(CellCoord cell, out FortGate gate) => levers.TryGetValue(cell, out gate);
        internal bool TryGetGate(string id, out FortGate gate) => gatesById.TryGetValue(id, out gate);
        public CellCoord GateOutside => SingleGate.Outside;
        public CellCoord GateInside => SingleGate.Inside;
        public CellCoord Lever => SingleGate.Lever;
        public CellCoord Objective { get; }
        public CellCoord PatrolStart { get; }
        public CellCoord PatrolEnd { get; }
        public int PatrolSight { get; }
        public AssaultNoise AssaultSound { get; }
        public double PatrolStepSeconds { get; }
        public double PatrolDwellSeconds { get; }
        public double SoldierStepSeconds { get; }
        internal IReadOnlyList<FortEntrance> Entrances { get; }
        public IReadOnlyList<TraversalLink> Stairs { get; }
        public IReadOnlyList<BoundaryCoord> Walls { get; }

        private readonly HashSet<CellCoord> floors, cover;
        private readonly CellData[] cells;
        private readonly IReadOnlyDictionary<(int Revision, CellCoord Cell), CellCoord> previousPositions;
        internal int Revision { get; }
        private readonly Dictionary<string, CellCoord> entrances = new(StringComparer.Ordinal);
        private readonly Dictionary<(CellCoord, CellCoord), TraversalLink> stairSteps = new();
        private readonly (Grid Grid, NavigationService Navigation) closed, opened;
        internal static readonly TraversalPolicy Walker = new(canOpenDoors: false);

        public FortLayout(int width, int height, IReadOnlyList<CellCoord> floors, BoundaryCoord[] walls, TraversalLink[] stairs,
            CellCoord[] cover, CellCoord gateOutside, CellCoord gateInside, CellCoord lever, CellCoord objective,
            CellCoord patrolStart, CellCoord patrolEnd, int patrolSight, double patrolStepSeconds,
            double patrolDwellSeconds, double soldierStepSeconds, FortEntrance[] entries, IReadOnlyList<CellArea> shell = null, int revision = 0, IReadOnlyDictionary<(int Revision, CellCoord Cell), CellCoord> previousPositions = null, FortGate[] gates = null, bool usesLegacyPatrol = true, AssaultNoise assaultSound = null)
        {
            if (width <= 0 || height <= 0 || floors == null || walls == null || stairs == null || cover == null ||
                entries == null || patrolSight < 1 || !FortDefinition.Positive(patrolStepSeconds) ||
                !FortDefinition.Positive(patrolDwellSeconds) || !FortDefinition.Positive(soldierStepSeconds))
                throw new ArgumentException("Missing fortress geometry or invalid movement settings.");
            if (revision < 0) throw new ArgumentException("Unsupported fortress layout revision.");
            Revision = revision;
            this.previousPositions = previousPositions == null ? null : new Dictionary<(int Revision, CellCoord Cell), CellCoord>(previousPositions);
            Width = width; Height = height;
            this.floors = new HashSet<CellCoord>();
            foreach (var cell in floors)
                if ((uint)cell.X >= width || (uint)cell.Y >= height || !this.floors.Add(cell))
                    throw new ArgumentException("Duplicate or out-of-bounds fortress floor " + cell);
            cells = new CellData[checked(width * height)];
            if (shell != null && shell.Count != cells.Length)
                throw new ArgumentException("The fortress shell must match the map dimensions.");
            for (int i = 0; i < cells.Length; i++)
            {
                bool isFloor = this.floors.Contains(new CellCoord(i % width, i / width));
                var area = shell != null ? shell[i] : isFloor ? CellArea.Interior : CellArea.Exterior;
                if (!Enum.IsDefined(typeof(CellArea), area) || isFloor && area == CellArea.Blocked)
                    throw new ArgumentException($"Invalid fortress volume at ({i % width},{i / width}).");
                cells[i] = new CellData(TerrainKind.Ground, area);
            }
            UsesLegacyGate = gates == null;
            Gates = Array.AsReadOnly(UsesLegacyGate
                ? new[] { new FortGate("main", gateOutside, gateInside, lever) } : (FortGate[])gates.Clone());
            foreach (var gate in Gates)
                if (gate == null || !IsFloor(gate.Outside) || !IsFloor(gate.Inside) || !IsFloor(gate.Lever) ||
                    !gatesById.TryAdd(gate.Id, gate) || !levers.TryAdd(gate.Lever, gate) || !gateEdges.Add(gate.Edge))
                    throw new ArgumentException("Invalid, duplicate or overlapping fortress gate.");
            Objective = objective;
            AssaultSound = assaultSound;
            PatrolStart = patrolStart; PatrolEnd = patrolEnd; PatrolSight = patrolSight;
            PatrolStepSeconds = patrolStepSeconds; PatrolDwellSeconds = patrolDwellSeconds; SoldierStepSeconds = soldierStepSeconds;
            if (!IsFloor(objective) ||
                usesLegacyPatrol && (!IsFloor(patrolStart) || !IsFloor(patrolEnd) || patrolStart == patrolEnd))
                throw new ArgumentException("Invalid fortress gate, objective, lever or patrol posts.");
            this.cover = new HashSet<CellCoord>();
            foreach (var cell in cover)
                if (!IsFloor(cell) || !this.cover.Add(cell)) throw new ArgumentException("Invalid fortress cover " + cell);
            Cover = Array.AsReadOnly((CellCoord[])cover.Clone());
            Walls = Array.AsReadOnly((BoundaryCoord[])walls.Clone());
            Stairs = Array.AsReadOnly((TraversalLink[])stairs.Clone());
            foreach (var stair in Stairs)
            {
                if (stair == null || stair.Kind != TraversalKind.Stairs || !IsFloor(stair.From) || !IsFloor(stair.To) ||
                    !stairSteps.TryAdd((stair.From, stair.To), stair) ||
                    stair.Bidirectional && !stairSteps.TryAdd((stair.To, stair.From), stair))
                    throw new ArgumentException("Invalid or overlapping fortress stair.");
            }
            Entrances = Array.AsReadOnly((FortEntrance[])entries.Clone());
            if (this.previousPositions != null)
                foreach (var position in this.previousPositions)
                    if (position.Key.Revision < 0 || position.Key.Revision == Revision || !IsFloor(position.Value)) throw new ArgumentException("Legacy fortress cell maps outside a floor.");
            closed = CreateGeometryQueries(false);
            opened = CreateGeometryQueries(true);
            if (usesLegacyPatrol && (!Reachable(closed, patrolStart, patrolEnd) || !Reachable(closed, patrolEnd, patrolStart)))
                throw new ArgumentException("Disconnected fortress patrol or objective.");
            foreach (var gate in Gates)
                if (!Reachable(opened, gate.Lever, objective)) throw new ArgumentException("Disconnected fortress gate: " + gate.Id);
            foreach (var entry in Entrances)
            {
                if (entry == null || !entrances.TryAdd(entry.Id, entry.Cell) || !IsFloor(entry.Cell) ||
                    entry.GuardStrength > 0 && !IsFloor(entry.GuardCell) ||
                    entry.GateId != null && !gatesById.ContainsKey(entry.GateId) ||
                    (entry.RequiresGate || entry.TargetsGate) && !TryGetGateFor(entry, out _) ||
                    !Reachable(opened, entry.Cell, objective) || entry.TargetsGate && !Reachable(closed, entry.Cell, GateFor(entry).Lever) ||
                    entry.RequiresGate && (Reachable(closed, entry.Cell, objective) || !Reachable(closed, entry.Cell, GateFor(entry).Outside)))
                    throw new ArgumentException("Invalid fortress approach or gate access: " + entry?.Id);
            }
        }

        public bool TryGetCell(CellCoord cell, out CellData value)
        {
            value = default;
            if ((uint)cell.X >= Width || (uint)cell.Y >= Height) return false;
            value = cells[cell.Y * Width + cell.X];
            return true;
        }
        public CellBoundary GetBoundary(BoundaryCoord edge) => closed.Grid.GetBoundary(edge);

        internal CellCoord RestorePosition(CellCoord saved, int revision)
        {
            if (revision == Revision) return saved;
            if (previousPositions != null && previousPositions.TryGetValue((revision, saved), out var relocated))
                return relocated;
            throw new ArgumentException($"Cannot restore fortress layout {revision} at {saved} into layout {Revision}.");
        }

        public bool IsFloor(CellCoord cell) => floors.Contains(cell);
        public bool IsCover(CellCoord cell) => cover.Contains(cell);
        public IReadOnlyList<CellCoord> Cover { get; }
        public CellCoord EntranceCell(string id) => entrances[id];

        public bool CanStep(CellCoord from, CellCoord to, bool gateOpen) =>
            CanStep(from, to, Geometry(gateOpen).Navigation);

        internal bool CanStep(CellCoord from, CellCoord to, NavigationService navigation)
        {
            if (!IsFloor(from) || !IsFloor(to)) return false;
            return navigation.IsStepCurrent(Step(from, to), Walker);
        }
        internal TraversalStep Step(CellCoord from, CellCoord to)
        {
            stairSteps.TryGetValue((from, to), out var stair);
            return new TraversalStep(from, to, stair);
        }
        internal bool TrySpendStep(CellCoord from, CellCoord to, double secondsPerCell, ref double elapsed)
        {
            double duration = StepDuration(from, to, secondsPerCell);
            if (elapsed + 1e-9 < duration) return false;
            elapsed = Math.Max(0, elapsed - duration);
            return true;
        }
        internal double StepDuration(CellCoord from, CellCoord to, double secondsPerCell) =>
            secondsPerCell * (Step(from, to).Link?.Cost ?? Walker.WalkCost) / Walker.WalkCost;

        internal bool CrossesInward(CellCoord from, CellCoord to)
        {
            foreach (var gate in Gates) if (from == gate.Outside && to == gate.Inside) return true;
            return false;
        }
        private (Grid Grid, NavigationService Navigation) Geometry(bool gateOpen) => gateOpen ? opened : closed;
        internal bool CanReachWithGateClosed(CellCoord from, CellCoord to) =>
            Reachable(closed, from, to) && Reachable(closed, to, from);
        private static bool Reachable((Grid Grid, NavigationService Navigation) world, CellCoord from, CellCoord to) =>
            world.Navigation.FindPath(from, to, Walker).Status == PathStatus.Success;

        // Both validation and live sites use these exact authored boundaries.
        private BoundaryEdit[] GeometryBoundaries(bool open)
        {
            var boundaries = new List<BoundaryEdit>();
            for (int x = 0; x < Width; x++)
            {
                // Grid supplies bottom support by default. Only authored entrances and floors are walkable.
                if (!IsFloor(new CellCoord(x, 0)))
                    boundaries.Add(new BoundaryEdit(new BoundaryCoord(x, 0, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Open)));
                for (int y = 1; y <= Height; y++)
                {
                    bool belowInside = cells[(y - 1) * Width + x].Area == CellArea.Interior;
                    bool meetsSky = y == Height || cells[y * Width + x].Area != CellArea.Interior;
                    if (belowInside && meetsSky && !IsFloor(new CellCoord(x, y)))
                        boundaries.Add(new BoundaryEdit(new BoundaryCoord(x, y, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Roof)));
                }
            }
            foreach (var floor in floors)
                boundaries.Add(new BoundaryEdit(new BoundaryCoord(floor.X, floor.Y, BoundaryAxis.Horizontal),
                    new CellBoundary(BoundaryKind.Floor)));
            var shellWalls = new HashSet<BoundaryCoord>(Walls);
            for (int y = 0; y < Height; y++)
            for (int x = 0; x <= Width; x++)
            {
                bool left = x > 0 && cells[y * Width + x - 1].Area == CellArea.Interior;
                bool right = x < Width && cells[y * Width + x].Area == CellArea.Interior;
                if (left == right) continue;
                // Insertion points inside a solid shell need no opening through the masonry.
                // A physical exterior approach can retain its authored entrance.
                int outsideX = left ? x : x - 1;
                bool exterior = outsideX < 0 || outsideX >= Width ||
                    cells[y * Width + outsideX].Area == CellArea.Exterior;
                bool entrance = false;
                if (exterior)
                    foreach (var entry in Entrances)
                        if (entry != null && entry.Cell.Y == y &&
                            (entry.Cell.X == x && right || entry.Cell.X == x - 1 && left))
                            entrance = true;
                if (!entrance) shellWalls.Add(new BoundaryCoord(x, y, BoundaryAxis.Vertical));
            }
            foreach (var wall in shellWalls)
                if (!gateEdges.Contains(wall)) boundaries.Add(new BoundaryEdit(wall, new CellBoundary(BoundaryKind.Wall)));
            foreach (var gate in Gates)
                boundaries.Add(new BoundaryEdit(gate.Edge, new CellBoundary(open ? BoundaryKind.OpenDoor : BoundaryKind.ClosedDoor)));
            return boundaries.ToArray();
        }
        private (Grid Grid, NavigationService Navigation) CreateGeometryQueries(bool open) =>
            WorldGridSimulation.CreateGeometryQueries(Width, Height, cells, GeometryBoundaries(open), Stairs);

        internal BattlefieldLayout Battlefield(bool open) => new(Width, Height, cells, GeometryBoundaries(open),
            Stairs, new List<CellCoord>(floors), new List<CellCoord>(cover));
    }

    internal sealed class FortBattlefield
    {
        private readonly FortLayout layout;
        internal readonly BattlefieldMap Terrain;
        internal FortBattlefield(FortLayout layout)
        { this.layout = layout ?? throw new ArgumentNullException(nameof(layout)); Terrain = new BattlefieldMap(layout.Battlefield(false)); }

        private readonly Dictionary<string, double> unfinished = new(StringComparer.Ordinal);
        internal bool IsOpen(FortGate gate) => Grid.GetBoundary(gate.Edge).Kind == BoundaryKind.OpenDoor;
        internal bool GateOpen => layout.Gates.Count == 1 ? IsOpen(layout.Gates[0])
            : throw new InvalidOperationException("A single-gate query requires exactly one fortress gate.");
        internal double Progress(FortGate gate) => IsOpen(gate) ? 1 : unfinished.TryGetValue(gate.Id, out var progress) ? progress : 0;
        internal bool WorkGate(FortGate gate, double work)
        {
            if (IsOpen(gate)) return false;
            double progress = Progress(gate) + work;
            if (progress < 1) { unfinished[gate.Id] = progress; return false; }
            OpenGate(gate);
            return true;
        }
        internal void AbandonUnfinishedWork() => unfinished.Clear();
        internal bool CanStep(CellCoord from, CellCoord to) =>
            Terrain.CanStep(from, to);

        internal Grid Grid => Terrain.Grid;
        internal void OpenGate(FortGate gate)
        {
            if (IsOpen(gate)) return;
            if (!Terrain.TryOpenDoor(gate.Edge, out var failure))
                throw new InvalidOperationException("Could not open fortress gate: " + failure);
            unfinished.Remove(gate.Id);
        }
        internal IReadOnlyList<CellCoord> Route(CellCoord from, CellCoord to)
        {
            return Terrain.Route(from, to);
        }
        internal bool CanSee(CellCoord observer, CellCoord target, int facing, int range)
        {
            return Terrain.CanSee(observer, target, facing, range);
        }
    }
}
