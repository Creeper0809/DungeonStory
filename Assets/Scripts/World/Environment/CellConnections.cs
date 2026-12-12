using System;
using DungeonStory.World.Spatial;
using WorldGrid = DungeonStory.World.Spatial.Grid;

namespace DungeonStory.World.Environment
{
    // Compact list of heat-conducting room boundaries. Edits touch only the affected slots.
    internal sealed class CellConnections
    {
        internal readonly struct Link
        {
            public readonly int Boundary, A, B;
            public readonly double Factor;
            public Link(int boundary, int a, int b, double factor) { Boundary = boundary; A = a; B = b; Factor = factor; }
        }
        private readonly WorldGrid grid;
        private readonly int[] positions;
        private Link[] links;
        private int linkCount;
        internal ReadOnlySpan<Link> Links => new ReadOnlySpan<Link>(links, 0, linkCount);
        internal CellConnections(WorldGrid grid)
        {
            this.grid = grid;
            links = Array.Empty<Link>();
            positions = new int[grid.BoundaryCount];
            Array.Fill(positions, -1);
            for (int edge = 0; edge < positions.Length; edge++) Update(edge);
        }
        internal void Apply(GridChange change)
        {
            foreach (var delta in change.Boundaries) Update(grid.BoundaryIndex(delta.Edge));
            foreach (var delta in change.Cells)
            {
                int cell = delta.Cell.Y * grid.Width + delta.Cell.X;
                for (int direction = 0; direction < 4; direction++) Update(grid.CellBoundaryIndex(cell, direction));
            }
        }
        private void Update(int boundary)
        {
            grid.AdjacentCells(boundary, out int a, out int b);
            var face = grid.GetBoundary(boundary);
            double factor = face.HeatConductance;
            bool valid = face.SeparatesRooms && factor > 0 && (a < 0 || grid.HasEnvironment(a)) && (b < 0 || grid.HasEnvironment(b));
            int position = positions[boundary];
            if (position >= 0)
            {
                if (valid) { links[position] = new Link(boundary, a, b, factor); return; }
                int last = --linkCount; links[position] = links[last]; positions[links[position].Boundary] = position;
                positions[boundary] = -1;
            }
            else if (valid)
            {
                if (linkCount == links.Length) Array.Resize(ref links, (int)Math.Min(positions.Length, Math.Max(16L, 2L * linkCount)));
                positions[boundary] = linkCount; links[linkCount++] = new Link(boundary, a, b, factor);
            }
        }
    }
}
