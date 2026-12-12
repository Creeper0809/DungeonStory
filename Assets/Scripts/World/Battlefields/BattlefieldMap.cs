using System;
using System.Collections.Generic;
using DungeonStory.World.Navigation;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Battlefields
{
    public sealed class BattlefieldMap
    {
        private static readonly TraversalPolicy walker = new(canOpenDoors: false);
        private readonly BattlefieldLayout layout;
        private readonly WorldGridSimulation terrain;
        private readonly HashSet<CellCoord> standing, cover;
        private readonly Dictionary<(CellCoord From, CellCoord To), TraversalLink> links = new();
        public Grid Grid => terrain.Grid;
        public double TemperatureAt(CellCoord cell)
        {
            if (!terrain.Environment.Query.TryGetValue(Environment.EnvironmentChannels.Temperature, cell, out float value))
                throw new ArgumentOutOfRangeException(nameof(cell), "Battlefield storage has no temperature.");
            return value;
        }

        public BattlefieldMap(BattlefieldLayout layout)
        {
            this.layout = layout ?? throw new ArgumentNullException(nameof(layout));
            standing = new HashSet<CellCoord>(layout.Standing);
            cover = new HashSet<CellCoord>(layout.Cover);
            var cells = new CellData[layout.Cells.Count];
            for (int i = 0; i < cells.Length; i++) cells[i] = layout.Cells[i];
            terrain = new WorldGridSimulation(layout.Width, layout.Height, cells, layout.Boundaries,
                Array.Empty<PlacementRequest>(), Array.Empty<Environment.GasDefinition>());
            foreach (var link in layout.Links)
            {
                if (!terrain.TryAddTraversalLink(link, out var reason)) throw new ArgumentException("Invalid battlefield traversal link: " + reason);
                links.Add((link.From, link.To), link);
                if (link.Bidirectional) links.Add((link.To, link.From), link);
            }
        }

        public bool IsWalkable(CellCoord cell) => standing.Contains(cell);
        public bool IsCover(CellCoord cell) => cover.Contains(cell);
        public bool CanStep(CellCoord from, CellCoord to) => IsWalkable(from) && IsWalkable(to) &&
            terrain.Navigation.IsStepCurrent(Step(from, to), walker);

        public bool CanSee(CellCoord observer, CellCoord target, int facing, int range)
        {
            if (!IsWalkable(observer) || !IsWalkable(target)) return false;
            if (observer == target) return true;
            long dx = (long)target.X - observer.X, dy = (long)target.Y - observer.Y;
            return !IsCover(target) && range > 0 && dx * Math.Sign(facing) > 0 &&
                dx * dx + dy * dy <= (long)range * range && Grid.HasLineOfSight(observer, target);
        }

        public bool TryFindPosition(CellCoord from,Predicate<CellCoord> matches,out CellCoord destination)
        {
            destination=default;
            return IsWalkable(from) && terrain.Navigation.FindNearest(from,walker,cell=>IsWalkable(cell) && matches(cell),out destination).Status==PathStatus.Success;
        }

        public IReadOnlyList<CellCoord> Route(CellCoord from, CellCoord to)
        {
            if (!IsWalkable(from) || !IsWalkable(to)) return null;
            var path = terrain.Navigation.FindPath(from, to, walker);
            if (path.Status != PathStatus.Success) return null;
            var cells = new CellCoord[path.Steps.Count];
            for (int i = 0; i < cells.Length; i++) cells[i] = path.Steps[i].To;
            return Array.AsReadOnly(cells);
        }

        public double StepDuration(CellCoord from, CellCoord to, double secondsPerCell)
        {
            if (!double.IsFinite(secondsPerCell) || secondsPerCell <= 0) throw new ArgumentOutOfRangeException(nameof(secondsPerCell));
            return secondsPerCell * (Step(from, to).Link?.Cost ?? walker.WalkCost) / walker.WalkCost;
        }

        public bool TryOpenDoor(BoundaryCoord edge, out string reason)
        {
            if (!layout.ContainsBoundary(edge)) { reason = "Door boundary is outside the battlefield."; return false; }
            var boundary = Grid.GetBoundary(edge);
            if (boundary.Kind == BoundaryKind.OpenDoor) { reason = null; return true; }
            if (boundary.Kind != BoundaryKind.ClosedDoor) { reason = "Battlefield boundary is not a door."; return false; }
            if (!terrain.TryChangeBoundaries(new[] { new BoundaryEdit(edge, boundary.WithDoorOpen(true)) }, out _, out var failure))
            { reason = "Cannot open battlefield door: " + failure; return false; }
            reason = null; return true;
        }

        private TraversalStep Step(CellCoord from, CellCoord to)
        {
            links.TryGetValue((from, to), out var link);
            return new TraversalStep(from, to, link);
        }
    }
}
