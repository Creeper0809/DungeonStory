using System;
using System.Collections.Generic;
using DungeonStory.World.Content;
using DungeonStory.World.Liquids;
using DungeonStory.World.Spatial;
using UnityEngine;
using UnityEngine.Rendering;
using WorldGrid = DungeonStory.World.Spatial.Grid;

namespace DungeonStory.World.Presentation
{
    // Distant earth behind open depressions. It never creates terrain, collision or liquid.
    internal sealed class DungeonSubsurfaceView : IDisposable
    {
        private const float BankDropCells = 1f;

        private sealed class Batch
        {
            internal GameObject Root;
            internal Material Material;
            internal Mesh Mesh;
            internal readonly List<Vector3> Positions = new();
            internal readonly List<Vector4> Uv = new(), Rects = new(), Water = new();
            internal readonly List<int> Indices = new();
            internal void Clear() { Positions.Clear(); Uv.Clear(); Rects.Clear(); Water.Clear(); Indices.Clear(); }
        }
        private readonly Dictionary<Texture, Batch> batches = new();
        private readonly Transform parent;
        private readonly WorldGrid grid;
        private readonly GridCoordinates coordinates;
        private readonly ILiquidQuery liquid;
        private readonly WorldSiteArtSO art;
        private readonly Shader shader;
        private readonly (int ground, float top)[] columns;
        private long gridRevision = long.MinValue, liquidRevision = long.MinValue;
        private Matrix4x4 submittedTransform;
        private static readonly int ClockId = Shader.PropertyToID("_WaterClock");

        internal DungeonSubsurfaceView(Transform parent, WorldGrid grid, GridCoordinates coordinates,
            ILiquidQuery liquid, WorldSiteArtSO art)
        {
            this.parent = parent; this.grid = grid; this.coordinates = coordinates; this.liquid = liquid; this.art = art;
            columns = new (int, float)[grid.Width];
            shader = Resources.Load<Shader>("DungeonSubsurface");
            if (!shader) throw new InvalidOperationException("Missing DungeonSubsurface shader.");
        }

        internal void Refresh(ReadOnlySpan<float> liquidSurfaces)
        {
            var transform = parent.worldToLocalMatrix * coordinates.CellToWorld;
            if (gridRevision == grid.TerrainRevision && liquidRevision == liquid.Revision && transform == submittedTransform) return;
            foreach (var batch in batches.Values) batch.Clear();
            float aspect = coordinates.CellWidth / coordinates.CellHeight;
            float offset = art.FloorWalkOffset * aspect;
            float rise = .5f * Mathf.Min(1, aspect);
            for (int x = 0; x < columns.Length; x++)
            {
                ref var column = ref columns[x];
                if (gridRevision != grid.TerrainRevision)
                    column.ground = DungeonTerrainView.NaturalSurface(grid, x) ?? 0;
                int ground = column.ground;
                if (ground == 0)
                {
                    // Authored maps without natural rock retain their original filled backdrop.
                    column.top = art.LandscapeSurfaceRow;
                    continue;
                }
                // Only water connected to the bed can raise the bank. The water mesh has just
                // resolved those surfaces, excluding bridges, roofs and falling droplets.
                float surface = ground < grid.Height && liquid.DepthAt(new CellCoord(x, ground)) > 0
                    ? liquidSurfaces[ground * grid.Width + x] : ground;
                column.top = surface + rise;
            }
            for (int x = 0; x < columns.Length; x++)
            {
                var (ground, top) = columns[x];
                // Adjacent steps share an edge. Limit the reach at cliffs and deep cave mouths.
                float crest = top - BankDropCells;
                float left = x == 0 ? crest : crest + Mathf.Clamp((columns[x - 1].top - top) * .5f, -rise, rise);
                float right = x + 1 == columns.Length ? crest : crest + Mathf.Clamp((columns[x + 1].top - top) * .5f, -rise, rise);
                // Keep the refracting soil up to the waterline even where the grass is hidden.
                float meshTop = Mathf.Max(left, right);
                if (ground == 0) meshTop = Mathf.Max(meshTop, top);
                else if (top > ground + rise) meshTop = Mathf.Max(meshTop, top - rise + offset);
                float inset = ground > 0 ? art.SurfaceDepth * aspect : 0;
                if (meshTop <= ground - inset) continue;
                int end = Math.Min(grid.Height, Math.Max(ground + 1, Mathf.CeilToInt(meshTop)));
                for (int y = ground; y < end; y++)
                {
                    var cell = new CellCoord(x, y);
                    if (!grid.TryGetCell(cell, out var data) || data.Area != CellArea.Exterior) continue;
                    var sprite = art.SoilAt(x, y).sprite;
                    if (sprite.packed && sprite.packingRotation != SpritePackingRotation.None)
                        throw new InvalidOperationException("Subsurface soil sprites require unrotated atlas packing.");
                    var texture = sprite.texture;
                    if (!batches.TryGetValue(texture, out var batch))
                    {
                        var root = new GameObject("Distant subsurface", typeof(MeshFilter), typeof(MeshRenderer));
                        root.layer = parent.gameObject.layer; root.transform.SetParent(parent, false);
                        var material = new Material(shader) { name = "Distant earth and submerged refraction", mainTexture = texture };
                        material.SetColor("_Tint", art.SubsurfaceBackdropTint);
                        material.SetFloat("_Aspect", aspect);
                        if (art.BackdropCount > 0)
                        {
                            var bank = art.Backdrop(art.BackdropCount - 1);
                            var bankRect = bank.textureRect;
                            material.SetTexture("_BankTex", bank.texture);
                            material.SetVector("_BankRect", new Vector4(bankRect.x / bank.texture.width,
                                (bankRect.y + .5f) / bank.texture.height, bankRect.width / bank.texture.width, 1));
                        }
                        material.SetFloat("_Pixels", art.NativePixelsPerCell > 0 ? art.NativePixelsPerCell : sprite.rect.width);
                        material.SetVector("_Style", new Vector4(art.Water.RefractionPixels, art.Water.WaveSpeed,
                            art.Water.CausticStrength, art.EarthShadeDepth));
                        var renderer = root.GetComponent<MeshRenderer>(); renderer.sharedMaterial = material;
                        renderer.sortingOrder = -80; renderer.shadowCastingMode = ShadowCastingMode.Off; renderer.receiveShadows = false;
                        batch = new Batch { Root = root, Material = material, Mesh = new Mesh { name = "Open depression backdrop", indexFormat = IndexFormat.UInt32 } };
                        batch.Mesh.MarkDynamic(); root.GetComponent<MeshFilter>().sharedMesh = batch.Mesh;
                        batches.Add(texture, batch);
                    }
                    Rect rect = sprite.textureRect;
                    var bounds = new Vector4(rect.x / texture.width, rect.y / texture.height, rect.width / texture.width, rect.height / texture.height);
                    float depth = Mathf.Clamp01(liquid.DepthAt(cell));
                    float waterTop = y + depth + offset;
                    if (depth >= 1 && y + 1 < grid.Height && liquid.DepthAt(new CellCoord(x, y + 1)) > 0 &&
                        grid.GetBoundary(new BoundaryCoord(x, y + 1, BoundaryAxis.Horizontal)).TransmitsLiquid) waterTop = y + 1;
                    int start = batch.Positions.Count;
                    // The playable turf is inset below the logical cell boundary.
                    float bottom = y == ground ? -inset : 0;
                    float upper = Mathf.Min(1, meshTop - y);
                    Add(0, bottom); Add(1, bottom); Add(1, upper); Add(0, upper);
                    batch.Indices.Add(start); batch.Indices.Add(start + 1); batch.Indices.Add(start + 2);
                    batch.Indices.Add(start); batch.Indices.Add(start + 2); batch.Indices.Add(start + 3);
                    void Add(float dx, float dy)
                    {
                        batch.Positions.Add(transform.MultiplyPoint3x4(new Vector3(x + dx, y + dy, 0)));
                        batch.Uv.Add(new Vector4(dx, (dy - bottom) / (1 - bottom), x + dx, (y + dy) / aspect));
                        batch.Rects.Add(bounds);
                        float edge = dx == 0 ? left : right;
                        batch.Water.Add(new Vector4(waterTop, depth, y + dy, edge - y - dy));
                    }
                }
            }
            foreach (var batch in batches.Values)
            {
                batch.Mesh.Clear(); batch.Mesh.SetVertices(batch.Positions); batch.Mesh.SetUVs(0, batch.Uv);
                batch.Mesh.SetUVs(1, batch.Rects); batch.Mesh.SetUVs(2, batch.Water);
                batch.Mesh.SetTriangles(batch.Indices, 0, true);
                batch.Root.GetComponent<MeshRenderer>().enabled = batch.Indices.Count != 0;
            }
            gridRevision = grid.TerrainRevision; liquidRevision = liquid.Revision; submittedTransform = transform;
        }
        internal void Show(float clock, float daylight)
        {
            var tint = Color.Lerp(art.NightBackdropTint, Color.white, Mathf.Round(Mathf.Clamp01(daylight) * 100) * .01f);
            foreach (var batch in batches.Values)
            {
                batch.Material.SetFloat(ClockId, clock);
                batch.Material.SetColor("_BankTint", tint);
            }
        }
        public void Dispose()
        {
            foreach (var batch in batches.Values) { Destroy(batch.Root); Destroy(batch.Material); Destroy(batch.Mesh); }
            batches.Clear();
        }
        private static void Destroy(UnityEngine.Object value)
        { if (Application.isPlaying) UnityEngine.Object.Destroy(value); else UnityEngine.Object.DestroyImmediate(value); }
    }
}
