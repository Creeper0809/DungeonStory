using System;
using DungeonStory.World.Environment;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Industry
{
    public abstract class DefenseArea
    {
        internal abstract bool Contains(RoomMap rooms, IDefenseEmplacement node, CellCoord cell, double x, double y);
        public static DefenseArea Room { get; } = new Interior();
        public static DefenseArea Circle(int radius) => radius > 0 ? new Radius(radius) : throw new ArgumentOutOfRangeException(nameof(radius));
        public static DefenseArea Rectangle(int width, int height) => width > 0 && height > 0
            ? new Box(width, height) : throw new ArgumentOutOfRangeException("Rectangle dimensions must be positive.");

        private sealed class Interior : DefenseArea
        {
            internal override bool Contains(RoomMap rooms, IDefenseEmplacement node, CellCoord cell, double x, double y) =>
                rooms.TryGetRoom(node.Cell, out var origin) && !origin.IsExterior &&
                rooms.TryGetRoom(cell, out var other) && origin.Id == other.Id;
        }

        private sealed class Radius : DefenseArea
        {
            private readonly double squared;
            internal Radius(int radius) => squared = (double)radius * radius;
            internal override bool Contains(RoomMap rooms, IDefenseEmplacement node, CellCoord cell, double x, double y)
            {
                double dx = x - node.Cell.X, dy = y - node.Cell.Y;
                return dx * dx + dy * dy <= squared;
            }
        }

        private sealed class Box : DefenseArea
        {
            private readonly int width, height;
            internal Box(int width, int height) { this.width = width; this.height = height; }
            internal override bool Contains(RoomMap rooms, IDefenseEmplacement node, CellCoord cell, double x, double y)
            {
                int dx = cell.X - node.Cell.X, dy = cell.Y - node.Cell.Y;
                // Transform to the facility's local axes before applying the centered cell footprint.
                (int u, int v) = (node.Rotation & 3) switch { 1 => (dy, -dx), 2 => (-dx, -dy), 3 => (-dy, dx), _ => (dx, dy) };
                return u >= -(width / 2) && u <= (width - 1) / 2 && v >= -(height / 2) && v <= (height - 1) / 2;
            }
        }
    }

    // Subscriptions describe the simulation input a condition consumes. Room edits and
    // restore never produce movement edges.
    public abstract class DefenseTrigger
    {
        internal abstract bool UsesCrossings { get; }
        internal virtual bool FiresOnEdge(DefenseArea area, RoomMap rooms, IDefenseEmplacement node,
            CellCoord previous, CellCoord next) => false;
        public static DefenseTrigger Presence { get; } = new WhileOccupied();
        public static DefenseTrigger Entry { get; } = new OnEntry();
        private sealed class WhileOccupied : DefenseTrigger
        {
            internal override bool UsesCrossings => false;
        }
        private sealed class OnEntry : DefenseTrigger
        {
            internal override bool UsesCrossings => true;
            internal override bool FiresOnEdge(DefenseArea area, RoomMap rooms, IDefenseEmplacement node,
                CellCoord previous, CellCoord next) =>
                area.Contains(rooms, node, next, next.X, next.Y) &&
                !area.Contains(rooms, node, previous, previous.X, previous.Y);
        }
    }

    public abstract class DefenseTarget
    {
        internal virtual bool UsesEntrant => false;
        internal virtual bool SelectsAll => false;
        internal abstract double Score(CellCoord origin, float x, float y, CellCoord goal);
        public static DefenseTarget Nearest { get; } = new NearestToFacility();
        public static DefenseTarget Frontmost { get; } = new ClosestToGoal();
        public static DefenseTarget Activating { get; } = new EnteringActor();
        public static DefenseTarget All { get; } = new Everyone();
        private sealed class NearestToFacility : DefenseTarget
        {
            internal override double Score(CellCoord origin, float x, float y, CellCoord goal)
            {
                double dx = x - origin.X, dy = y - origin.Y;
                return dx * dx + dy * dy;
            }
        }
        private sealed class ClosestToGoal : DefenseTarget
        {
            internal override double Score(CellCoord origin, float x, float y, CellCoord goal) =>
                Math.Abs(x - goal.X) + Math.Abs(y - goal.Y);
        }
        private abstract class Unranked : DefenseTarget
        {
            internal sealed override double Score(CellCoord origin, float x, float y, CellCoord goal) => 0;
        }
        private sealed class EnteringActor : Unranked { internal override bool UsesEntrant => true; }
        private sealed class Everyone : Unranked { internal override bool SelectsAll => true; }
    }
}
