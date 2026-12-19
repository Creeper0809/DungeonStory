using System;
using System.Collections.Generic;
using DungeonStory.World.Exploration;
using DungeonStory.World.Navigation;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using UnityEngine;

namespace DungeonStory.World.Presentation
{
    // Both map views use the same bottom-up image. Each cell has a centre and four drawable edges.
    internal sealed class LocalMapTerrain : IDisposable
    {
        private const int Scale = 3;
        private const int Chunk = LocalExploration.ChunkSize;
        private static readonly Color32 Unseen = new(9, 14, 21, 255);
        private static readonly Color32 Sky = new(33, 67, 74, 255);
        private static readonly Color32 Grass = new(148, 199, 99, 255);
        private static readonly Color32 Turf = new(89, 138, 75, 255);
        private static readonly Color32 Soil = new(142, 99, 68, 255);
        private static readonly Color32 Stone = new(93, 81, 79, 255);
        private static readonly Color32 Cave = new(55, 52, 73, 255);
        private static readonly Color32 Room = new(94, 79, 66, 255);
        private static readonly Color32 Water = new(49, 121, 173, 255);
        private static readonly Color32 Waterline = new(90, 177, 206, 255);
        private static readonly Color32 Masonry = new(205, 188, 151, 255);
        private static readonly Color32 Door = new(227, 143, 77, 255);
        private static readonly Color32 Passage = new(115, 180, 151, 255);
        private static readonly Color32 Steps = new(232, 188, 111, 255);

        private readonly Dictionary<CellCoord, bool> climbing = new();
        private GridWorld source;
        private long revision, liquidRevision, linkRevision;
        private Color32[] pixels;
        internal Texture2D Texture { get; private set; }

        internal void Refresh(GridWorld world)
        {
            if (world == null) throw new ArgumentNullException(nameof(world));
            var knowledge = world.Exploration;
            long current = knowledge?.Revision ?? world.Grid.Revision;
            long liquids = knowledge == null ? world.Liquids?.Revision ?? -1 : -1;
            bool linksChanged = source != world || linkRevision != world.Navigation.Revision;
            if (!linksChanged && revision == current && liquidRevision == liquids) return;

            int width = world.Grid.Width, height = world.Grid.Height;
            if (source != world)
            {
                Dispose();
                Texture = new Texture2D(width * Scale, height * Scale, TextureFormat.RGBA32, false)
                {
                    name = "Local map terrain", filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp
                };
                pixels = new Color32[Texture.width * Texture.height];
                source = world;
            }
            if (linksChanged) IndexClimbs(world);
            bool full = linksChanged || knowledge == null || current < revision;
            bool changed = false;
            Span<Color32> tile = stackalloc Color32[Scale * Scale];
            for (int y0 = 0; y0 < height; y0 += Chunk)
            for (int x0 = 0; x0 < width; x0 += Chunk)
            {
                if (!full && knowledge.ReadChunkRevision(x0 / Chunk, y0 / Chunk) <= revision) continue;
                int right = Math.Min(width, x0 + Chunk), top = Math.Min(height, y0 + Chunk);
                // An observed sky or water change also affects the surface in the row just below it.
                for (int y = full ? y0 : Math.Max(0, y0 - 1); y < top; y++)
                for (int x = x0; x < right; x++)
                {
                    PaintCell(new CellCoord(x, y), tile);
                    int start = (y * Scale * width + x) * Scale;
                    for (int row = 0; row < Scale; row++)
                    for (int col = 0; col < Scale; col++)
                    {
                        int index = start + row * width * Scale + col;
                        var color = tile[row * Scale + col];
                        var old = pixels[index];
                        if (old.r == color.r && old.g == color.g && old.b == color.b && old.a == color.a) continue;
                        pixels[index] = color;
                        changed = true;
                    }
                }
            }
            if (changed)
            {
                Texture.SetPixelData(pixels, 0);
                Texture.Apply(false, false);
            }
            revision = current;
            liquidRevision = liquids;
            linkRevision = world.Navigation.Revision;
        }

        private void IndexClimbs(GridWorld world)
        {
            climbing.Clear();
            foreach (var link in world.Navigation.Links)
            {
                if (link.Kind != TraversalKind.Stairs && !link.IsSlope) continue;
                int top = Math.Max(link.From.Y, link.To.Y);
                bool rope = link.InstalledItem != null && link.From.Y > link.To.Y;
                for (int y = Math.Min(link.From.Y, link.To.Y); y <= top; y++)
                    climbing[new CellCoord(link.StairColumnAt(y), y)] = rope;
            }
        }

        private bool Read(CellCoord cell, out CellData data, out float depth)
        {
            // In a settlement with exploration even the cell above a known face must come from memory.
            if (source.Exploration != null)
            {
                bool known = source.Exploration.TryReadRemembered(cell, out var memory);
                data = memory.Data;
                depth = memory.LiquidDepth;
                return known;
            }
            bool inside = source.Grid.TryGetCell(cell, out data);
            depth = inside ? source.Liquids?.DepthAt(cell) ?? 0 : 0;
            return inside;
        }

        private void PaintCell(CellCoord cell, Span<Color32> tile)
        {
            if (!Read(cell, out var data, out float depth)) { tile.Fill(Unseen); return; }
            bool visible = LocalExplorationVisibility.CanInspect(source, cell);
            int x = cell.X, y = cell.Y;
            if (data.Area == CellArea.Blocked)
            {
                tile.Fill(Stone);
                if (Read(new CellCoord(x, y + 1), out var above, out float water) && above.Area == CellArea.Exterior)
                {
                    tile.Fill(Soil);
                    if (WaterRows(above, water) == 0)
                    {
                        tile.Slice(3, 3).Fill(Turf);
                        tile.Slice(6, 3).Fill(Grass);
                    }
                }
            }
            else
            {
                tile.Fill(data.Area == CellArea.Exterior ? Sky : data.IsNaturalCavity || data.IsExcavated ? Cave : Room);
                int rows = WaterRows(data, depth);
                if (rows > 0)
                {
                    tile.Slice(0, Scale * rows).Fill(Water);
                    if (rows < Scale || !Read(new CellCoord(x, y + 1), out var above, out float water) || WaterRows(above, water) == 0)
                        tile.Slice(Scale * (rows - 1), Scale).Fill(Waterline);
                }
                PaintEdge(new BoundaryCoord(x, y, BoundaryAxis.Horizontal), tile, 0, 1);
                PaintEdge(new BoundaryCoord(x, y + 1, BoundaryAxis.Horizontal), tile, 6, 1);
                PaintEdge(new BoundaryCoord(x, y, BoundaryAxis.Vertical), tile, 0, 3);
                PaintEdge(new BoundaryCoord(x + 1, y, BoundaryAxis.Vertical), tile, 2, 3);
                // Navigation has no last-seen records. Never expose current links through fog.
                if (visible && climbing.TryGetValue(cell, out bool rope))
                {
                    tile[1] = tile[4] = tile[7] = Steps;
                    if (!rope) tile[3] = tile[5] = Steps;
                }
            }
            if (visible) return;
            for (int i = 0; i < tile.Length; i++)
            {
                var c = tile[i];
                tile[i] = new Color32((byte)(c.r / 2), (byte)(c.g / 2), (byte)(c.b / 2), 255);
            }
        }

        private static int WaterRows(CellData data, float depth) => data.Terrain == TerrainKind.DeepWater ? Scale :
            data.Terrain == TerrainKind.ShallowWater ? 1 : Mathf.RoundToInt(Mathf.Clamp01(depth) * Scale);

        private void PaintEdge(BoundaryCoord edge, Span<Color32> tile, int start, int stride)
        {
            BoundaryKind kind;
            if (source.Exploration == null) kind = source.Grid.GetBoundary(edge).Kind;
            else if (source.Exploration.TryReadRememberedBoundary(edge, out var remembered)) kind = remembered.Boundary.Kind;
            else return;
            if (kind == BoundaryKind.Open) return;
            var color = kind == BoundaryKind.ClosedDoor ? Door : kind == BoundaryKind.OpenDoor ? Passage : Masonry;
            tile[start] = tile[start + 2 * stride] = color;
            if (kind != BoundaryKind.OpenDoor) tile[start + stride] = color;
        }

        public void Dispose()
        {
            if (Texture != null) UnityEngine.Object.Destroy(Texture);
            Texture = null;
            pixels = null;
            source = null;
            climbing.Clear();
        }
    }
}
