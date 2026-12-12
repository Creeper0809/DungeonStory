using System;
using System.Collections.Generic;
using DungeonStory.World.Navigation;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Battlefields
{
    public sealed class BattlefieldLayout
    {
        public int Width { get; }
        public int Height { get; }
        public IReadOnlyList<CellData> Cells { get; }
        public IReadOnlyList<BoundaryEdit> Boundaries { get; }
        public IReadOnlyList<TraversalLink> Links { get; }
        public IReadOnlyList<CellCoord> Standing { get; }
        public IReadOnlyList<CellCoord> Cover { get; }

        public BattlefieldLayout(int width, int height, IReadOnlyList<CellData> cells,
            IReadOnlyList<BoundaryEdit> boundaries, IReadOnlyList<TraversalLink> links,
            IReadOnlyList<CellCoord> standing, IReadOnlyList<CellCoord> cover)
        {
            if (width <= 0 || height <= 0) throw new ArgumentOutOfRangeException(nameof(width));
            Width = width; Height = height;
            Cells = Copy(cells, nameof(cells));
            Boundaries = Copy(boundaries, nameof(boundaries));
            Links = Copy(links, nameof(links));
            Standing = Copy(standing, nameof(standing));
            Cover = Copy(cover, nameof(cover));
            if (Cells.Count != checked(width * height)) throw new ArgumentException("Battlefield cells must match its dimensions.", nameof(cells));
            foreach (var cell in Cells)
                if (!Enum.IsDefined(typeof(TerrainKind), cell.Terrain) || !Enum.IsDefined(typeof(CellArea), cell.Area))
                    throw new ArgumentException("Invalid battlefield cell.", nameof(cells));
            var edges = new HashSet<BoundaryCoord>();
            foreach (var edit in Boundaries)
                if (!ContainsBoundary(edit.Edge) || !edges.Add(edit.Edge))
                    throw new ArgumentException("Out-of-bounds or duplicate battlefield boundary.", nameof(boundaries));
            var floor = new HashSet<CellCoord>();
            foreach (var cell in Standing)
                if (!Contains(cell) || Cells[cell.Y * Width + cell.X].Area == CellArea.Blocked || !floor.Add(cell))
                    throw new ArgumentException("Out-of-bounds, blocked or duplicate battlefield standing cell.", nameof(standing));
            var covered = new HashSet<CellCoord>();
            foreach (var cell in Cover)
                if (!floor.Contains(cell) || !covered.Add(cell))
                    throw new ArgumentException("Battlefield cover must name distinct standing cells.", nameof(cover));
            var ids = new HashSet<string>(StringComparer.Ordinal);
            var steps = new HashSet<(CellCoord From, CellCoord To)>();
            foreach (var link in Links)
                if (link == null || !floor.Contains(link.From) || !floor.Contains(link.To) || !ids.Add(link.Id) ||
                    !steps.Add((link.From, link.To)) || link.Bidirectional && !steps.Add((link.To, link.From)))
                    throw new ArgumentException("Missing, overlapping or out-of-bounds battlefield traversal link.", nameof(links));
        }

        private bool Contains(CellCoord cell) => (uint)cell.X < Width && (uint)cell.Y < Height;
        internal bool ContainsBoundary(BoundaryCoord edge) => edge.Axis == BoundaryAxis.Vertical
            ? (uint)edge.X <= Width && (uint)edge.Y < Height
            : edge.Axis == BoundaryAxis.Horizontal && (uint)edge.X < Width && (uint)edge.Y <= Height;

        private static IReadOnlyList<T> Copy<T>(IReadOnlyList<T> source, string parameter)
        {
            if (source == null) throw new ArgumentNullException(parameter);
            var copy = new T[source.Count];
            for (int i = 0; i < copy.Length; i++) copy[i] = source[i];
            return Array.AsReadOnly(copy);
        }
    }
}
