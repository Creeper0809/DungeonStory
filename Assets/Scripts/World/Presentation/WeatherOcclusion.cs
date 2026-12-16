using System;
using DungeonStory.World.Spatial;
using UnityEngine;
using WorldGrid = DungeonStory.World.Spatial.Grid;

namespace DungeonStory.World.Presentation
{
    // Derived geometry only. A swept test prevents strong wind from skipping a thin wall.
    internal sealed class WeatherOcclusion
    {
        private readonly WorldGrid grid;
        private readonly int[] roofs;
        private readonly bool[] isRoofBoundary;
        private readonly bool[] valid;
        private readonly Func<int, int> surfaceAt;
        private readonly int[] surfaces;
        private readonly bool[] surfaceValid;
        internal int Revision { get; private set; }

        internal WeatherOcclusion(WorldGrid grid, Func<int, int> surfaceAt)
        {
            this.grid = grid; this.surfaceAt = surfaceAt ?? throw new ArgumentNullException(nameof(surfaceAt));
            roofs = new int[grid.Width]; isRoofBoundary = new bool[grid.Width]; valid = new bool[grid.Width];
            surfaces = new int[grid.Width]; surfaceValid = new bool[grid.Width];
        }

        internal void Invalidate(BoundaryCoord edge)
        {
            Revision++;
            if (edge.Axis == BoundaryAxis.Horizontal && (uint)edge.X < (uint)valid.Length)
            { valid[edge.X] = false; surfaceValid[edge.X] = false; }
        }

        internal int Surface(int x)
        {
            x = Math.Clamp(x, 0, grid.Width - 1);
            if (!surfaceValid[x]) { surfaces[x] = surfaceAt(x); surfaceValid[x] = true; }
            return surfaces[x];
        }

        internal int Roof(int x)
        {
            if ((uint)x >= (uint)grid.Width) return 0;
            if (valid[x]) return roofs[x];
            int top = 0;
            bool roofEdge = false;
            for (int y = grid.Height; y >= 0; y--)
            {
                var boundary = grid.GetBoundary(new BoundaryCoord(x, y, BoundaryAxis.Horizontal));
                if (boundary.IsSolid ||
                    y > 0 && grid.TryGetCell(new CellCoord(x, y - 1), out var cell) && cell.Area == CellArea.Blocked)
                {
                    top = y;
                    roofEdge = boundary.Kind == BoundaryKind.Roof;
                    break;
                }
            }
            valid[x] = true;
            isRoofBoundary[x] = roofEdge;
            return roofs[x] = top;
        }

        internal float VisualRoof(int x, float floorOffset)
        {
            if ((uint)x >= (uint)grid.Width) return 0f;
            int top = Roof(x);
            return isRoofBoundary[x] ? top : top + floorOffset;
        }

        internal int RoofBetween(float left, float right)
        {
            int top = 0, end = Math.Min(grid.Width-1, Mathf.FloorToInt(right));
            for (int x = Math.Max(0, Mathf.FloorToInt(left)); x <= end; x++) top = Math.Max(top, Roof(x));
            return top;
        }

        internal float VisualRoofBetween(float left, float right, float floorOffset)
        {
            int start = Math.Max(0, Mathf.FloorToInt(left));
            int end = Math.Min(grid.Width - 1, Mathf.FloorToInt(right));
            if (start > end) return 0f;
            float top = float.NegativeInfinity;
            for (int x = start; x <= end; x++)
            {
                float y = VisualRoof(x, floorOffset);
                if (y > top) top = y;
            }
            return top;
        }

        internal bool HitsWall(float fromX, float fromY, float toX, float toY, float radius, float length)
        {
            int first = Math.Max(0, Mathf.CeilToInt(Mathf.Min(fromX, toX)-radius));
            int last = Math.Min(grid.Width, Mathf.FloorToInt(Mathf.Max(fromX, toX)+radius));
            float dx = toX-fromX;
            for (int x = first; x <= last; x++)
            {
                float a = dx == 0 ? 0 : Mathf.Clamp01((x-radius-fromX)/dx);
                float b = dx == 0 ? 1 : Mathf.Clamp01((x+radius-fromX)/dx);
                float ya = Mathf.Lerp(fromY, toY, a), yb = Mathf.Lerp(fromY, toY, b);
                int low = Math.Max(0, Mathf.FloorToInt(Mathf.Min(ya, yb)-length));
                int high = Math.Min(grid.Height-1, Mathf.FloorToInt(Mathf.Max(ya, yb)));
                for (int y = low; y <= high; y++)
                    if (grid.GetBoundary(new BoundaryCoord(x, y, BoundaryAxis.Vertical)).IsSolid ||
                        grid.TryGetCell(new CellCoord(x, y), out var rightCell) && rightCell.Area == CellArea.Blocked ||
                        grid.TryGetCell(new CellCoord(x - 1, y), out var leftCell) && leftCell.Area == CellArea.Blocked) return true;
            }
            return false;
        }
    }
}
