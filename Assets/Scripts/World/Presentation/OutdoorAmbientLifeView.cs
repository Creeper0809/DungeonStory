using System;
using System.Collections.Generic;
using DungeonStory.World.Content;
using DungeonStory.World.Spatial;
using UnityEngine;
using UnityEngine.Rendering;
using WorldGrid = DungeonStory.World.Spatial.Grid;

namespace DungeonStory.World.Presentation
{
    // Cosmetic living outdoor nature (butterflies, seasonal petals, dusk fireflies, distant sky birds).
    // Zero per-frame allocations; all motion runs deterministically on GPU from _DungeonAmbientTime.
    internal sealed class OutdoorAmbientLifeView : IDisposable
    {
        private static readonly int CellMappingId = Shader.PropertyToID("_LifeCellToWorld");
        private static readonly int StateId = Shader.PropertyToID("_LifeState");

        // Official 32-color palette butterfly hues (#f7d789, #fdf3ed, #609dcc, #db93a9, #e4a46c)
        private static readonly Color[] ButterflyColors =
        {
            new Color(247f / 255f, 215f / 255f, 137f / 255f, 1f),
            new Color(253f / 255f, 243f / 255f, 237f / 255f, 1f),
            new Color( 96f / 255f, 157f / 255f, 204f / 255f, 1f),
            new Color(219f / 255f, 147f / 255f, 169f / 255f, 1f),
            new Color(228f / 255f, 164f / 255f, 108f / 255f, 1f),
        };

        private readonly WorldGrid grid;
        private readonly GridCoordinates mapping;
        private readonly WorldSiteArtSO art;
        private readonly GameObject root;
        private readonly Mesh mesh;
        private readonly MeshRenderer renderer;
        private readonly Material material;
        private readonly List<Vector3> vertices = new(1024);
        private readonly List<Vector4> uvs = new(1024);
        private readonly List<Color> colors = new(1024);
        private readonly List<int> indices = new(1536);
        private long terrainRevision = long.MinValue;
        private float pixelsPerCell;

        internal OutdoorAmbientLifeView(Transform parent, WorldGrid grid, GridCoordinates mapping, WorldSiteArtSO art)
        {
            this.grid = grid;
            this.mapping = mapping;
            this.art = art;
            pixelsPerCell = art.NativePixelsPerCell > 0 ? art.NativePixelsPerCell : 64f;

            var shader = Resources.Load<Shader>("OutdoorAmbientLife");
            if (!shader) throw new InvalidOperationException("Missing OutdoorAmbientLife shader.");
            material = new Material(shader) { name = "Outdoor ambient wildlife and petals" };
            root = new GameObject("Outdoor ambient life", typeof(MeshFilter), typeof(MeshRenderer))
            {
                layer = parent.gameObject.layer
            };
            root.transform.SetParent(parent, false);
            mesh = new Mesh { name = "Outdoor ambient life quads", indexFormat = IndexFormat.UInt32 };
            root.GetComponent<MeshFilter>().sharedMesh = mesh;
            renderer = root.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            // Render cleanly above terrain, foliage, and crops while staying below UI overlays.
            renderer.sortingOrder = 14;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            material.SetMatrix(CellMappingId, mapping.CellToWorld);
            Rebuild();
        }

        internal void Show(float daylight, float precipitationIntensity, bool visible)
        {
            bool active = visible && root && root.activeInHierarchy;
            renderer.enabled = active;
            if (!active) return;
            if (terrainRevision != grid.TerrainRevision) Rebuild();
            float clearWx = Mathf.Clamp01(1f - precipitationIntensity * 2.2f);
            material.SetVector(StateId, new Vector4(Mathf.Clamp01(daylight), clearWx, grid.Width + 16f, pixelsPerCell));
        }

        private void Rebuild()
        {
            terrainRevision = grid.TerrainRevision;
            vertices.Clear();
            uvs.Clear();
            colors.Clear();
            indices.Clear();

            var toLocal = root.transform.worldToLocalMatrix * mapping.CellToWorld;
            float px = 1f / pixelsPerCell;

            int skySurfaceSum = 0;
            int skySurfaceCount = 0;

            for (int x = 1; x < grid.Width - 1; x++)
            {
                int surfaceY = FindOpenSkySurface(x);
                if (surfaceY < 0) continue;
                skySurfaceSum += surfaceY;
                skySurfaceCount++;

                uint h = Hash(x, surfaceY, 17u);
                float seed0 = (h & 65535u) / 65536f;
                float seed1 = ((h >> 16) & 65535u) / 65536f;

                // 1. Butterflies fluttering over exterior grass, wildflowers & outdoor farms (~38% of open columns)
                if (seed0 < 0.38f)
                {
                    float bx = x + 0.5f;
                    float by = surfaceY + 0.65f + seed1 * 1.45f;
                    var col = ButterflyColors[(int)(Hash(x, surfaceY, 91u) % (uint)ButterflyColors.Length)];
                    AddQuad(toLocal, new Vector2(bx, by), 7f * px, 5f * px, 0f, seed0 * 0.7f + seed1 * 0.3f, col);
                }

                // 2. Drifting seasonal petals / dandelion seeds across open exterior yards (~45% of open columns)
                if (seed1 < 0.45f)
                {
                    float pxPos = x + 0.5f;
                    float pyPos = surfaceY + 1.8f + seed0 * 4.8f;
                    AddQuad(toLocal, new Vector2(pxPos, pyPos), 3f * px, 2f * px, 1f, fracSeed(x, surfaceY, 131u), Color.white);
                }

                // 3. Dusk/Night fireflies bobbing gently near wildflowers & shrubs (~35% of open columns)
                if (fracSeed(x, surfaceY, 211u) < 0.35f)
                {
                    float fx = x + 0.5f;
                    float fy = surfaceY + 0.45f + fracSeed(x, surfaceY, 223u) * 1.25f;
                    AddQuad(toLocal, new Vector2(fx, fy), 5f * px, 5f * px, 2f, fracSeed(x, surfaceY, 239u), Color.white);
                }
            }

            // 4. Distant sky bird flocks gliding high across the mountain skyline
            if (skySurfaceCount > 0)
            {
                float avgSurface = (float)skySurfaceSum / skySurfaceCount;
                float midX = grid.Width * 0.5f;
                // 3 small flocks of 2-3 birds at staggered altitudes above the stronghold & mountains
                for (int flock = 0; flock < 3; flock++)
                {
                    float baseAlt = avgSurface + 6.8f + flock * 2.1f;
                    float baseSeed = 0.13f + flock * 0.31f;
                    int count = flock == 1 ? 3 : 2;
                    for (int b = 0; b < count; b++)
                    {
                        float ox = (b - 1) * 1.15f;
                        float oy = (b % 2 == 0 ? 0.35f : -0.25f);
                        AddQuad(toLocal, new Vector2(midX + ox, baseAlt + oy), 7f * px, 4f * px, 3f,
                            (baseSeed + b * 0.017f) % 1f, Color.white);
                    }
                }
            }

            mesh.Clear();
            mesh.SetVertices(vertices);
            mesh.SetUVs(0, uvs);
            mesh.SetColors(colors);
            mesh.SetTriangles(indices, 0);
            mesh.RecalculateBounds();
        }

        private int FindOpenSkySurface(int x)
        {
            // Find topmost exterior cell standing over natural terrain (including outdoor farmland!) with open sky above.
            int y = grid.Height - 1;
            while (y > 0 && (!grid.TryGetCell(new CellCoord(x, y - 1), out var below) || below.Area != CellArea.Blocked)) y--;
            if (y <= 0) return -1;
            var cell = new CellCoord(x, y);
            if (!grid.TryGetCell(cell, out var ground) || ground.Area != CellArea.Exterior) return -1;
            if (!grid.TryGetCell(new CellCoord(x, y - 1), out var support) || !support.IsNaturalTerrain) return -1;
            // Ensure no roof overhead blocking open sky
            for (int cy = y; cy < grid.Height; cy++)
            {
                if (!grid.TryGetCell(new CellCoord(x, cy), out var above) || above.Area != CellArea.Exterior) return -1;
                if (grid.GetBoundary(new BoundaryCoord(x, cy + 1, BoundaryAxis.Horizontal)).IsSolid) return -1;
            }
            return y;
        }

        private void AddQuad(Matrix4x4 toLocal, Vector2 center, float w, float h, float kind, float seed, Color col)
        {
            float hw = w * 0.5f, hh = h * 0.5f;
            int first = vertices.Count;
            vertices.Add(toLocal.MultiplyPoint3x4(new Vector3(center.x - hw, center.y - hh, 0f)));
            vertices.Add(toLocal.MultiplyPoint3x4(new Vector3(center.x + hw, center.y - hh, 0f)));
            vertices.Add(toLocal.MultiplyPoint3x4(new Vector3(center.x + hw, center.y + hh, 0f)));
            vertices.Add(toLocal.MultiplyPoint3x4(new Vector3(center.x - hw, center.y + hh, 0f)));
            uvs.Add(new Vector4(0f, 0f, kind, seed));
            uvs.Add(new Vector4(1f, 0f, kind, seed));
            uvs.Add(new Vector4(1f, 1f, kind, seed));
            uvs.Add(new Vector4(0f, 1f, kind, seed));
            colors.Add(col); colors.Add(col); colors.Add(col); colors.Add(col);
            indices.Add(first); indices.Add(first + 2); indices.Add(first + 1);
            indices.Add(first); indices.Add(first + 3); indices.Add(first + 2);
        }

        private static uint Hash(int x, int y, uint salt)
        {
            uint h = unchecked((uint)x * 73856093u ^ (uint)y * 19349663u ^ salt * 83492791u);
            h ^= h >> 13;
            h *= 1274126177u;
            return h ^ (h >> 16);
        }

        private static float fracSeed(int x, int y, uint salt) => (Hash(x, y, salt) & 65535u) / 65536f;

        public void Dispose()
        {
            if (mesh) UnityEngine.Object.Destroy(mesh);
            if (material) UnityEngine.Object.Destroy(material);
            if (root) UnityEngine.Object.Destroy(root);
        }
    }
}
