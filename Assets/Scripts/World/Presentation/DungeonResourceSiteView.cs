using System;
using System.Collections.Generic;
using DungeonStory.World.Content;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using UnityEngine;
using UnityEngine.Rendering;
using WorldGrid = DungeonStory.World.Spatial.Grid;

namespace DungeonStory.World.Presentation
{
    // Shows natural springs and unexcavated resource deposits directly on their authored cells,
    // with GPU-animated pixel-art upwelling ripples and splashing droplets on every groundwater spring.
    internal sealed class DungeonResourceSiteView : IDisposable
    {
        private readonly GridWorld world;
        private readonly GridCoordinates coordinates;
        private readonly WorldSiteArtSO terrainArt;
        private readonly WorldPropArtSO propArt;
        private readonly Transform parent;
        private readonly ItemSpriteBatch batch, glow;
        private readonly GameObject springMotionRoot;
        private readonly Mesh springMotionMesh;
        private readonly Material springMotionMaterial;
        private readonly MeshRenderer springMotionRenderer;
        private readonly List<Vector3> motionVerts = new(32);
        private readonly List<Vector4> motionUvs = new(32);
        private readonly List<int> motionIndices = new(48);
        private long revision = -1;
        private Matrix4x4 submittedTransform;

        internal DungeonResourceSiteView(Transform parent, GridWorld world, GridCoordinates coordinates, WorldSiteArtSO terrainArt)
        {
            this.parent = parent; this.world = world; this.coordinates = coordinates; this.terrainArt = terrainArt;
            propArt = WorldPropArtSO.Load();
            // Sit cleanly above ground terrain tiles while remaining behind characters and built facilities.
            batch = new ItemSpriteBatch(parent, "Natural resource sites", "LocalWorldSprite", 2);
            glow = new ItemSpriteBatch(parent, "Natural resource site glow", "OreGlow", 3);

            var motionShader = Resources.Load<Shader>("GroundwaterSpringMotion");
            if (motionShader)
            {
                springMotionMaterial = new Material(motionShader) { name = "Groundwater spring live motion" };
                springMotionRoot = new GameObject("Groundwater spring motion", typeof(MeshFilter), typeof(MeshRenderer))
                {
                    layer = parent.gameObject.layer
                };
                springMotionRoot.transform.SetParent(parent, false);
                springMotionMesh = new Mesh { name = "Groundwater spring quads" };
                springMotionRoot.GetComponent<MeshFilter>().sharedMesh = springMotionMesh;
                springMotionRenderer = springMotionRoot.GetComponent<MeshRenderer>();
                springMotionRenderer.sharedMaterial = springMotionMaterial;
                springMotionRenderer.sortingOrder = 3;
                springMotionRenderer.shadowCastingMode = ShadowCastingMode.Off;
                springMotionRenderer.receiveShadows = false;
            }
            Refresh();
        }

        internal static bool IsMineral(GridWorld world, string resourceKind)
        {
            if (world == null || string.IsNullOrEmpty(resourceKind)) return false;
            foreach (var definition in world.Construction.Ground.HarvestDefinitions)
                if (definition.Item == resourceKind) return definition.ExcavatesTerrain;
            return false;
        }

        internal static bool TryReadSurface(WorldGrid grid, DungeonStory.World.ResourceSites.ResourceSiteView site, out CellCoord surface)
        {
            surface = site.Cell;
            if (!grid.TryGetCell(site.Cell, out var deposit)) return false;
            if (deposit.Area == CellArea.Blocked)
            {
                if (!site.PumpOnlyLiquid) return false;
                surface = new CellCoord(site.Cell.X, site.Cell.Y + 1);
                return grid.TryGetCell(surface, out var air) && air.Area != CellArea.Blocked;
            }
            return site.PumpOnlyLiquid || deposit.Area == CellArea.Exterior || deposit.IsExcavated;
        }

        internal void Refresh()
        {
            var grid = world.Grid;
            var transform = parent.worldToLocalMatrix * coordinates.CellToWorld;
            var depthAxis = parent.worldToLocalMatrix.MultiplyVector(-coordinates.Normal);
            transform.SetColumn(2, new Vector4(depthAxis.x, depthAxis.y, depthAxis.z, 0));
            if (revision == grid.TerrainRevision && transform == submittedTransform) return;
            batch.Begin();
            glow.Begin();
            motionVerts.Clear();
            motionUvs.Clear();
            motionIndices.Clear();

            float px = terrainArt.NativePixelsPerCell > 0 ? 1f / terrainArt.NativePixelsPerCell : 1f / 64f;
            float quadW = 56f * px;
            float quadH = 40f * px;

            foreach (var site in world.NaturalResourceSites)
            {
                if (!TryReadSurface(grid, site, out var surface)) continue;
                bool liquid = site.EmitsLiquid || site.PumpOnlyLiquid;
                // The finite seam is drawn by the harvest layer inside the rock.
                // Excavation clears the artwork but leaves the extractor's site intact.
                if (!liquid && (grid.TryGetCell(site.Cell, out var rock) && rock.IsExcavated ||
                    world.Construction.Ground.TryReadNode(site.Cell, out var node) &&
                    node.ExcavatesTerrain && node.Item == site.ResourceKind)) continue;
                var sprite = propArt.Read(liquid ? WorldPropKind.Spring : WorldPropKind.Deposit);
                float x = site.Cell.X + .5f;
                float walkY = surface.Y + DungeonTerrainView.WalkingOffset(grid, terrainArt, surface.X, surface.Y) *
                    coordinates.CellWidth / coordinates.CellHeight;
                float y = walkY + (sprite.pivot.y - (liquid ? 5 : 2)) * propArt.PixelSize;
                var pivot = new Vector2(x, y);
                batch.Add(sprite, pivot, propArt.PixelSize, .13f, new Color32(255, 255, 255, 255), transform);
                if (liquid && springMotionMesh)
                {
                    // Place 56x40 live bubbling & droplet quad directly over the sunken spring basin.
                    float bottomY = walkY - 2f * px;
                    float leftX = x - quadW * 0.5f;
                    uint h = unchecked((uint)(site.Cell.X * 73856093 ^ site.Cell.Y * 19349663));
                    float seed = (h & 1023u) / 1024f;
                    int b = motionVerts.Count;
                    motionVerts.Add(transform.MultiplyPoint3x4(new Vector3(leftX, bottomY, .125f)));
                    motionVerts.Add(transform.MultiplyPoint3x4(new Vector3(leftX + quadW, bottomY, .125f)));
                    motionVerts.Add(transform.MultiplyPoint3x4(new Vector3(leftX + quadW, bottomY + quadH, .125f)));
                    motionVerts.Add(transform.MultiplyPoint3x4(new Vector3(leftX, bottomY + quadH, .125f)));
                    motionUvs.Add(new Vector4(0, 0, seed, 0));
                    motionUvs.Add(new Vector4(1, 0, seed, 0));
                    motionUvs.Add(new Vector4(1, 1, seed, 0));
                    motionUvs.Add(new Vector4(0, 1, seed, 0));
                    motionIndices.Add(b); motionIndices.Add(b + 1); motionIndices.Add(b + 2);
                    motionIndices.Add(b); motionIndices.Add(b + 2); motionIndices.Add(b + 3);
                }
                if (!liquid && IsMineral(world, site.ResourceKind))
                {
                    var center = pivot + (sprite.rect.size * .5f - sprite.pivot) * propArt.PixelSize;
                    glow.AddPaddedEffect(sprite, center, propArt.PixelSize, .13f, transform, new Vector2(x, surface.Y + .5f));
                }
            }
            batch.End();
            glow.End();
            if (springMotionMesh)
            {
                springMotionMesh.Clear();
                if (motionVerts.Count > 0)
                {
                    springMotionMesh.SetVertices(motionVerts);
                    springMotionMesh.SetUVs(0, motionUvs);
                    springMotionMesh.SetTriangles(motionIndices, 0);
                    springMotionMesh.RecalculateBounds();
                }
                springMotionRenderer.enabled = motionVerts.Count > 0;
            }
            revision = grid.TerrainRevision; submittedTransform = transform;
        }

        public void Dispose()
        {
            batch.Dispose();
            glow.Dispose();
            if (springMotionRoot) UnityEngine.Object.Destroy(springMotionRoot);
            if (springMotionMesh) UnityEngine.Object.Destroy(springMotionMesh);
            if (springMotionMaterial) UnityEngine.Object.Destroy(springMotionMaterial);
        }
    }
}
