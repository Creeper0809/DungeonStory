using System;
using System.Collections.Generic;
using DungeonStory.World.ResourceSites;
using DungeonStory.World.Content;
using DungeonStory.World.Spatial;
using UnityEngine;
using WorldGrid = DungeonStory.World.Spatial.Grid;

namespace DungeonStory.World.Presentation
{
    internal sealed class DungeonResourceSiteView : IDisposable
    {
        private readonly WorldGrid grid;
        private readonly IReadOnlyList<ResourceSiteView> sites;
        private readonly GridCoordinates coordinates;
        private readonly WorldSiteArtSO terrainArt;
        private readonly Transform parent;
        private readonly ItemSpriteBatch batch;
        private readonly WorldPropArtSO propArt;
        private long revision = long.MinValue;
        private Matrix4x4 submittedTransform;

        internal DungeonResourceSiteView(Transform parent, WorldGrid grid, GridCoordinates coordinates, IReadOnlyList<ResourceSiteView> sites, WorldSiteArtSO terrainArt)
        {
            this.grid = grid; this.coordinates = coordinates; this.sites = sites;
            this.terrainArt = terrainArt;
            this.parent = parent;
            propArt = WorldPropArtSO.Load();
            batch = new ItemSpriteBatch(parent, "Natural resource sites");
            Refresh();
        }

        internal void Refresh()
        {
            var transform = parent.worldToLocalMatrix * coordinates.CellToWorld;
            var depthAxis = parent.worldToLocalMatrix.MultiplyVector(-coordinates.Normal);
            transform.SetColumn(2,new Vector4(depthAxis.x,depthAxis.y,depthAxis.z,0));
            if (revision == grid.TerrainRevision && transform == submittedTransform) return;
            batch.Begin();
            foreach (var site in sites)
            {
                // A permanent site survives excavation, but its hidden rock does not reveal it.
                if (!grid.TryGetCell(site.Cell, out var cell) || cell.Area == CellArea.Blocked && !site.PumpOnlyLiquid) continue;
                var surface = site.Cell;
                if (site.PumpOnlyLiquid && cell.Area == CellArea.Blocked)
                {
                    surface = new CellCoord(site.Cell.X,site.Cell.Y+1);
                    if (!grid.TryGetCell(surface,out var air) || air.Area == CellArea.Blocked) continue;
                }
                var sprite = propArt.Read((site.EmitsLiquid || site.PumpOnlyLiquid) ? WorldPropKind.Spring : WorldPropKind.Deposit);
                float x = site.Cell.X + .5f;
                float y = surface.Y + DungeonTerrainView.WalkingOffset(grid,terrainArt,surface.X,surface.Y) *
                    coordinates.CellWidth / coordinates.CellHeight + (sprite.pivot.y - 2) * propArt.PixelSize;
                batch.Add(sprite, new Vector2(x, y), propArt.PixelSize, .13f, new Color32(255,255,255,255), transform);
            }
            batch.End();
            revision = grid.TerrainRevision; submittedTransform = transform;
        }

        public void Dispose() => batch.Dispose();
    }
}
