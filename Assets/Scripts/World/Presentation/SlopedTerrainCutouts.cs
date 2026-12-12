using System;
using System.Collections.Generic;
using DungeonStory.World.Navigation;
using UnityEngine;
using UnityEngine.Tilemaps;

namespace DungeonStory.World.Presentation
{
    // Derived terrain imagery only. Navigation and the solid-cell ledger retain their authority.
    internal sealed class SlopedTerrainCutouts : IDisposable
    {
        private readonly Tilemap[] maps;
        private readonly float cellWidth, rowHeight, walkingOffset;
        private readonly List<TraversalLink> slopes = new();
        private readonly Dictionary<(Tilemap Map, Vector3Int Key), TileChangeData> originals = new();
        private readonly List<(Tilemap Map, Vector3Int Key)> fragments = new();
        private readonly HashSet<(Tilemap Map, Vector3Int Key)> visited = new();
        private readonly Dictionary<(Tile Tile, Rect Rect), Tile> slices = new();

        internal SlopedTerrainCutouts(float cellWidth, float rowHeight, float walkingOffset, params Tilemap[] maps)
        { this.cellWidth = cellWidth; this.rowHeight = rowHeight; this.walkingOffset = walkingOffset; this.maps = maps; }

        internal void SetLinks(IEnumerable<TraversalLink> links)
        {
            slopes.Clear();
            foreach (var link in links) if (link.IsSlope) slopes.Add(link);
        }

        // Restore before terrain edits so a changed/removed tile can never resurrect an old cutout.
        internal void Restore()
        {
            foreach (var entry in fragments) entry.Map.SetTile(entry.Key, null);
            foreach (var entry in originals) entry.Key.Map.SetTile(entry.Value, true);
            fragments.Clear(); originals.Clear();
        }

        internal void Apply()
        {
            visited.Clear();
            foreach (var slope in slopes)
            {
                int bottom = Math.Min(slope.From.Y, slope.To.Y), left = Math.Min(slope.From.X, slope.To.X);
                foreach (var map in maps)
                    for (int x = left; x <= left + 1; x++)
                        for (int y = bottom - 1; y <= bottom + 1; y++)
                            for (int z = 0; z < 5; z++)
                            {
                                Cut(map, new Vector3Int(x, y * DungeonTerrainView.TilesPerFloor, z));
                                if (z == 1) Cut(map, new Vector3Int(x, y * DungeonTerrainView.TilesPerFloor + 2, z));
                            }
            }
        }

        private void Cut(Tilemap map, Vector3Int key)
        {
            if (!visited.Add((map, key)) || map.GetTile(key) is not Tile tile || !tile.sprite) return;
            var sprite = tile.sprite;
            var pose = map.GetTransformMatrix(key);
            var frame = sprite.rect;
            float dx = pose.m00 / sprite.pixelsPerUnit, dy = pose.m11 / sprite.pixelsPerUnit;
            if (dx <= 0 || dy <= 0) return;
            float x0 = key.x * cellWidth + pose.m03 - sprite.pivot.x * dx;
            float y0 = key.y * rowHeight + pose.m13 - sprite.pivot.y * dy;
            int width = Mathf.RoundToInt(frame.width), height = Mathf.RoundToInt(frame.height);
            int HeightAt(int column)
            {
                float x = x0 + (column + .5f) * dx;
                int keep = height;
                foreach (var slope in slopes)
                {
                    var lower = slope.From.Y < slope.To.Y ? slope.From : slope.To;
                    var upper = slope.From.Y > slope.To.Y ? slope.From : slope.To;
                    float a = (lower.X + .5f) * cellWidth, b = (upper.X + .5f) * cellWidth;
                    if (x < Math.Min(a, b) || x >= Math.Max(a, b)) continue;
                    // Only the supporting ledge, never a ceiling above the staircase.
                    float upperY = upper.Y * rowHeight * DungeonTerrainView.TilesPerFloor;
                    if (y0 >= upperY || y0 + height * dy > upperY + .001f) continue;
                    float t = (x - a) / (b - a);
                    float surface = (lower.Y + t) * rowHeight * DungeonTerrainView.TilesPerFloor + walkingOffset * cellWidth;
                    keep = Math.Min(keep, Mathf.Clamp(Mathf.FloorToInt((surface - y0) / dy + .001f), 0, height));
                }
                return keep;
            }
            bool changed = false;
            for (int x = 0; x < width && !changed; x++) changed = HeightAt(x) < height;
            if (!changed) return;
            var color = map.GetColor(key);
            originals.Add((map, key), new TileChangeData(key, tile, color, pose));
            map.SetTile(key, null);
            int index = 0;
            for (int x = 0; x < width;)
            {
                int keep = HeightAt(x), end = x + 1;
                while (end < width && HeightAt(end) == keep) end++;
                if (keep > 0)
                {
                    var rect = new Rect(frame.x + x, frame.y, end - x, keep);
                    if (!slices.TryGetValue((tile, rect), out var slice))
                    {
                        slice = ScriptableObject.CreateInstance<Tile>();
                        slice.sprite = Sprite.Create(sprite.texture, rect, Vector2.zero, sprite.pixelsPerUnit, 0, SpriteMeshType.FullRect);
                        slice.name = tile.name + " slope slice";
                        slices.Add((tile, rect), slice);
                    }
                    var fragment = new Vector3Int(key.x, key.y, 64 + key.z * 512 + index++);
                    var transform = pose;
                    transform.m03 = x0 + x * dx - key.x * cellWidth;
                    transform.m13 = y0 - key.y * rowHeight;
                    map.SetTile(new TileChangeData(fragment, slice, color, transform), true);
                    fragments.Add((map, fragment));
                }
                x = end;
            }
        }

        public void Dispose()
        {
            foreach (var tile in slices.Values)
            {
                if (Application.isPlaying) { UnityEngine.Object.Destroy(tile.sprite); UnityEngine.Object.Destroy(tile); }
                else { UnityEngine.Object.DestroyImmediate(tile.sprite); UnityEngine.Object.DestroyImmediate(tile); }
            }
            slices.Clear(); originals.Clear(); fragments.Clear(); slopes.Clear(); visited.Clear();
        }
    }
}
