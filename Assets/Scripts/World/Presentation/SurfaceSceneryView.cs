using System;
using System.Collections.Generic;
using DungeonStory.World.Content;
using DungeonStory.World.Construction;
using DungeonStory.World.Liquids;
using DungeonStory.World.Spatial;
using UnityEngine;
using UnityEngine.Tilemaps;

namespace DungeonStory.World.Presentation
{
    // Decorative plants follow flat ground runs and support 1x1, 2x1, and 3x1 spans without overhanging ledges.
    internal sealed class SurfaceSceneryView : IDisposable
    {
        private readonly Spatial.Grid grid;
        private readonly ILiquidQuery liquid;
        private readonly GroundResourceField ground;
        private readonly IReadOnlyList<DungeonStory.World.ResourceSites.ResourceSiteView> resourceSites;
        private readonly WorldContentCatalogSO content;
        private readonly WorldSiteArtSO art;
        private readonly GridCoordinates coordinates;
        private readonly GameObject root;
        private readonly Material material;
        private readonly Tilemap map;
        private readonly Dictionary<Sprite, Tile> tiles = new();
        private readonly int[] surfaceRows;
        private readonly bool[] blockedColumns;
        private readonly bool[] bankColumns;
        private readonly TileChangeData[] drawn;
        private long revision = -1;
        private readonly bool[] changedColumns;
        private bool hasChangedColumns;
        private long liquidRevision = -1;
        private long groundRevision = -1;

        internal SurfaceSceneryView(Transform parent, Spatial.Grid grid, GridCoordinates coordinates, WorldSiteArtSO art,
            ILiquidQuery liquid, GroundResourceField ground, WorldContentCatalogSO content = null,
            IReadOnlyList<DungeonStory.World.ResourceSites.ResourceSiteView> resourceSites = null)
        {
            this.grid = grid; this.coordinates = coordinates; this.art = art;
            this.liquid = liquid; this.ground = ground; this.content = content; this.resourceSites = resourceSites;
            changedColumns = new bool[grid.Width];
            surfaceRows = new int[grid.Width];
            blockedColumns = new bool[grid.Width];
            bankColumns = new bool[grid.Width];
            drawn = new TileChangeData[grid.Width];
            root = new GameObject("Surface scenery", typeof(UnityEngine.Grid)); root.transform.SetParent(parent, false);
            var child = new GameObject("Meadow and shore props", typeof(Tilemap), typeof(TilemapRenderer)); child.transform.SetParent(root.transform, false);
            root.layer = child.layer = parent.gameObject.layer;
            map = child.GetComponent<Tilemap>(); map.tileAnchor = Vector3.zero;
            var renderer = child.GetComponent<TilemapRenderer>(); renderer.mode = TilemapRenderer.Mode.SRPBatch;
            material = new Material(art.Material) { shader = Resources.Load<Shader>("LocalWorldSprite") };
            renderer.sharedMaterial = material; renderer.sortingOrder = 2;
            Refresh();
        }

        internal void MarkChange(GridChange change)
        {
            if (change.Revision != revision + 1) return; // A gap forces a full refresh.
            revision = change.Revision;
            for (int i = 0; i < change.Cells.Count; i++) Mark(change.Cells[i].Cell.X);
            for (int i = 0; i < change.Boundaries.Count; i++)
            {
                var edge = change.Boundaries[i];
                if (edge.Edge.Axis == BoundaryAxis.Horizontal && edge.Before.IsSolid != edge.After.IsSolid) Mark(edge.Edge.X);
            }
            var placement = change.Placement;
            if (placement != null)
                for (int i = 0; i < placement.Footprint.Count; i++) Mark(placement.GetCell(i).X);
        }

        private void Mark(int column)
        {
            if (column <= 0 || column >= grid.Width - 1) return;
            changedColumns[column] = true;
            hasChangedColumns = true;
        }

        internal void Refresh()
        {
            long currentLiquidRevision = liquid?.Revision ?? 0;
            bool full = revision != grid.Revision;
            bool waterChanged = liquidRevision != currentLiquidRevision;
            bool resourcesChanged = groundRevision != ground.Revision;
            if (!full && !hasChangedColumns && !waterChanged && !resourcesChanged) return;
            hasChangedColumns = false;
            revision = grid.Revision; liquidRevision = currentLiquidRevision;
            groundRevision = ground.Revision;
            if (art.NativePixelsPerCell <= 0) return;

            int width = grid.Width;
            for (int x = 1; x < width - 1; x++)
            {
                if (full || changedColumns[x])
                {
                    changedColumns[x] = false;
                    surfaceRows[x] = FindSurface(x);
                }
                blockedColumns[x] = false;
                bankColumns[x] = false;
            }

            // Compute eligibility, bank status, and standing-resource horizontal clearance so decorative flora
            // never clips into wide ground resources (fallen logs, boulders, ruins, hollow logs, etc.).
            for (int x = 1; x < width - 1; x++)
            {
                int y = surfaceRows[x];
                if (y < 0) { blockedColumns[x] = true; continue; }
                var cell = new CellCoord(x, y);
                if (liquid != null && liquid.DepthAt(cell) > .08f) { blockedColumns[x] = true; continue; }
                if (resourceSites != null)
                {
                    bool onSite = false;
                    for (int s = 0; s < resourceSites.Count; s++)
                    {
                        var sc = resourceSites[s].Cell;
                        if (sc.X == x && (sc.Y == y || sc.Y + 1 == y)) { onSite = true; break; }
                    }
                    if (onSite) { blockedColumns[x] = true; continue; }
                }
                if (ground.TryReadNode(cell, out var resource) && !resource.ExcavatesTerrain)
                {
                    blockedColumns[x] = true;
                    var profile = content ? content.FindHarvestAppearance(resource.DefinitionId) : null;
                    int leftClear = profile ? profile.GroundLeftClearanceCells : 0;
                    int rightClear = profile ? profile.GroundRightClearanceCells : 0;
                    for (int dx = -leftClear; dx <= rightClear; dx++)
                    {
                        int nx = x + dx;
                        if (nx > 0 && nx < width - 1 && surfaceRows[nx] == y) blockedColumns[nx] = true;
                    }
                    continue;
                }
                if (liquid != null)
                {
                    bool bank = false;
                    for (int dx = -2; dx <= 2 && !bank; dx++)
                        for (int dy = -2; dy <= 0; dy++)
                        {
                            var nearby = new CellCoord(x + dx, y + dy);
                            if (grid.Contains(nearby) && liquid.DepthAt(nearby) > .15f) { bank = true; break; }
                        }
                    bankColumns[x] = bank;
                }
            }

            var transform = map.transform.worldToLocalMatrix * coordinates.CellToWorld;
            int cursor = 1;
            Sprite lastSprite = null;
            while (cursor < width - 1)
            {
                if (blockedColumns[cursor])
                {
                    Clear(cursor);
                    lastSprite = null;
                    cursor++;
                    continue;
                }

                // Walk a maximal contiguous flat run of matching height and bank type.
                int y = surfaceRows[cursor];
                bool bank = bankColumns[cursor];
                int runStart = cursor;
                int runEnd = cursor;
                while (runEnd + 1 < width - 1 && !blockedColumns[runEnd + 1] &&
                    surfaceRows[runEnd + 1] == y && bankColumns[runEnd + 1] == bank)
                    runEnd++;

                int count = art.SceneryCount(bank);
                if (count == 0)
                {
                    for (int x = runStart; x <= runEnd; x++) Clear(x);
                    cursor = runEnd + 1;
                    lastSprite = null;
                    continue;
                }

                int xPos = runStart;
                while (xPos <= runEnd)
                {
                    int remaining = runEnd - xPos + 1;
                    uint hash = MixHash(xPos, y);
                    if ((hash & 1023) / 1024f > (bank ? .85f : art.SceneryDensity))
                    {
                        Clear(xPos);
                        lastSprite = null;
                        xPos++;
                        continue;
                    }

                    Sprite sprite = ChooseSprite(bank, count, remaining, hash, lastSprite, out int span);
                    if (!sprite)
                    {
                        Clear(xPos);
                        lastSprite = null;
                        xPos++;
                        continue;
                    }

                    bool flip = ((hash >> 20) & 1u) != 0u;
                    // Give 1x1 single plants subtle organic jitter only when not pinned against a cliff/edge.
                    float jitter = 0f;
                    if (span == 1 && xPos > runStart && xPos < runEnd)
                        jitter = (((hash >> 14) & 31u) / 31f - .5f) * .22f;

                    DrawScenery(xPos, y, span, sprite, flip, jitter, transform);
                    for (int k = 1; k < span; k++) Clear(xPos + k);
                    lastSprite = sprite;
                    xPos += span;
                }

                cursor = runEnd + 1;
            }
        }

        private Sprite ChooseSprite(bool bank, int count, int maxSpan, uint hash, Sprite previous, out int chosenSpan)
        {
            // Count available sprites per span bucket (1, 2, 3+ cells) directly from sprite pixel widths.
            int c1 = 0, c2 = 0, c3 = 0;
            for (int i = 0; i < count; i++)
            {
                var s = art.ScenerySprite(bank, i);
                if (!s) throw new InvalidOperationException("Missing surface scenery sprite on " + art.name);
                int sp = SpriteSpanCells(s);
                if (sp > maxSpan) continue;
                if (sp >= 3) c3++;
                else if (sp == 2) c2++;
                else c1++;
            }

            // Strongly prefer multi-cell (3x1 / 2x1) patches on flat runs to break up the 1-tile grid look.
            int desiredTier = 1;
            int roll = (int)((hash >> 10) % 100u);
            if (maxSpan >= 3 && c3 > 0)
            {
                if (roll < 60) desiredTier = 3;
                else if (c2 > 0 && roll < 86) desiredTier = 2;
                else if (c1 > 0) desiredTier = 1;
                else desiredTier = c2 > 0 ? 2 : 3;
            }
            else if (maxSpan >= 2 && c2 > 0)
            {
                if (roll < 70 || c1 == 0) desiredTier = 2;
                else desiredTier = 1;
            }
            else if (c1 == 0)
            {
                chosenSpan = 1;
                return null;
            }

            int tierCount = desiredTier >= 3 ? c3 : (desiredTier == 2 ? c2 : c1);
            int pick = (int)((hash >> 17) % (uint)tierCount);
            Sprite fallback = null;
            int seen = 0;
            for (int i = 0; i < count; i++)
            {
                var s = art.ScenerySprite(bank, i);
                int sp = SpriteSpanCells(s);
                bool matches = desiredTier >= 3 ? (sp >= 3 && sp <= maxSpan) : (sp == desiredTier);
                if (!matches) continue;
                if (seen == pick)
                {
                    if (s == previous && tierCount > 1)
                    {
                        // Avoid stamping the exact same sprite back-to-back.
                        fallback = s;
                        pick = (pick + 1) % tierCount;
                        seen = 0;
                        i = -1;
                        previous = null;
                        continue;
                    }
                    chosenSpan = sp;
                    return s;
                }
                seen++;
            }
            if (fallback) { chosenSpan = SpriteSpanCells(fallback); return fallback; }
            chosenSpan = 1;
            return null;
        }

        private int SpriteSpanCells(Sprite sprite) =>
            Mathf.Max(1, Mathf.RoundToInt(sprite.rect.width / art.NativePixelsPerCell));

        private void DrawScenery(int x, int y, int span, Sprite sprite, bool flip, float jitter, Matrix4x4 transform)
        {
            if (!tiles.TryGetValue(sprite, out var tile))
            {
                tile = ScriptableObject.CreateInstance<Tile>();
                tile.sprite = sprite; tile.colliderType = Tile.ColliderType.None; tile.flags = TileFlags.None;
                tiles.Add(sprite, tile);
            }
            float scale = sprite.pixelsPerUnit / art.NativePixelsPerCell;
            var key = new Vector3Int(x, y, 0);
            var point = new Vector3(x + span * .5f + jitter, y + art.FloorWalkOffset, -.06f);
            var pose = Matrix4x4.Translate(-(Vector3)key) * transform *
                Matrix4x4.TRS(point, Quaternion.identity, new Vector3(flip ? -scale : scale, scale, 1));
            var previous = drawn[x];
            if (previous.tile == tile && previous.position == key && previous.transform == pose) return;
            if (previous.tile && previous.position != key) Clear(x);
            var change = new TileChangeData(key, tile, Color.white, pose);
            map.SetTile(change, true);
            drawn[x] = change;
        }

        private static uint MixHash(int x, int y)
        {
            uint h = unchecked((uint)(x * 73856093 ^ y * 19349663));
            h ^= h >> 13;
            h *= 1274126177u;
            h ^= h >> 16;
            return h;
        }

        private int FindSurface(int x)
        {
            int y = grid.Height - 1;
            while (y > 0 && (!grid.TryGetCell(new CellCoord(x, y - 1), out var below) || below.Area != CellArea.Blocked)) y--;
            var cell = new CellCoord(x, y);
            return y > 0 && grid.TryGetCell(cell, out var ground) && ground.Area == CellArea.Exterior &&
                grid.TryGetCell(new CellCoord(x, y - 1), out var support) && support.IsNaturalTerrain &&
                grid.GetPlacements(cell).Count == 0 && !grid.GetBoundary(new BoundaryCoord(x, y, BoundaryAxis.Horizontal)).IsSolid ? y : -1;
        }

        private void Clear(int x)
        {
            if (!drawn[x].tile) return;
            map.SetTile(drawn[x].position, null);
            drawn[x] = default;
        }

        public void Dispose()
        {
            UnityEngine.Object.Destroy(root);
            UnityEngine.Object.Destroy(material);
            foreach (var tile in tiles.Values) UnityEngine.Object.Destroy(tile);
            tiles.Clear();
        }
    }
}
