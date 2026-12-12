using System;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Navigation
{
    // Exterior arrivals share geometry and access checks; their visits and missions stay with their owners.
    public sealed class WorldEntrance
    {
        private readonly Grid grid;
        private readonly NavigationService navigation;
        private readonly Func<BoundaryCoord, bool> openDoor;
        public WorldEntrance(Grid grid, NavigationService navigation, Func<BoundaryCoord, bool> openDoor = null)
        {
            this.grid = grid ?? throw new ArgumentNullException(nameof(grid));
            this.navigation = navigation ?? throw new ArgumentNullException(nameof(navigation));
            this.openDoor = openDoor;
        }

        public bool TryResolve(CellCoord hint, TraversalPolicy policy, out CellCoord entry)
        {
            entry = default;
            if (!grid.Contains(hint)) return false;
            bool reachableHint = navigation.CanOccupy(hint, policy);
            int first = hint.X < grid.Width / 2 ? 0 : grid.Width - 1;
            for (int side = 0; side < 2; side++)
            {
                int x = side == 0 ? first : grid.Width - 1 - first;
                // Prefer the authored approach height, then other reachable exterior heights.
                for (int delta = 0; delta < grid.Height; delta++)
                    for (int direction = 0; direction < (delta == 0 ? 1 : 2); direction++)
                    {
                        int y = hint.Y + (direction == 0 ? delta : -delta);
                        var candidate = new CellCoord(x, y);
                        if (!CanEnter(candidate, policy)) continue;
                        if (reachableHint && candidate != hint && navigation.FindPath(candidate, hint, policy).Status != PathStatus.Success) continue;
                        entry = candidate;
                        return true;
                    }
            }
            return false;
        }

        public bool CanEnter(CellCoord entry, TraversalPolicy policy)
            => navigation.CanEnterFromOutside(entry, policy);

        // Eligibility queries never open a door. Arrival performs the command and checks its result.
        public bool TryEnter(CellCoord entry, TraversalPolicy policy)
        {
            if (!CanEnter(entry, policy)) return false;
            var edge = new BoundaryCoord(entry.X == 0 ? 0 : grid.Width, entry.Y, BoundaryAxis.Vertical);
            var boundary = grid.GetBoundary(edge);
            if (boundary.Kind == BoundaryKind.Open || boundary.Kind == BoundaryKind.OpenDoor) return true;
            if (boundary.Kind != BoundaryKind.ClosedDoor || openDoor == null || !policy.CanOpenDoors ||
                !policy.CanPass(boundary) || !CanEnter(entry, policy) || !openDoor(edge)) return false;
            return grid.GetBoundary(edge).Kind == BoundaryKind.OpenDoor && CanEnter(entry, policy);
        }

        // The logical boundary cell remains the valid landing cell until this approach finishes.
        public static double StartOffset(CellCoord entry) => entry.X == 0 ? -2 : 2;
        public static bool Advance(ref double offset, double speed, ref double seconds)
        {
            if (offset == 0) return true;
            if (!(speed > 0)) return false;
            double used = Math.Min(seconds, Math.Abs(offset) / speed);
            offset = Math.Sign(offset) * Math.Max(0, Math.Abs(offset) - used * speed);
            seconds = Math.Max(0, seconds - used);
            return offset == 0;
        }

        public static void ValidateOffset(double offset, CellCoord cell, CellCoord entry, int width)
        {
            if (!double.IsFinite(offset) || Math.Abs(offset) > 2 || offset != 0 &&
                (cell != entry || offset < 0 && entry.X != 0 || offset > 0 && entry.X != width - 1))
                throw new ArgumentException("Invalid exterior arrival progress.");
        }
    }
}
