using static DungeonStory.World.Presentation.DungeonTerrainSprites;
using DungeonStory.World.Content;
using System;
using System.Collections.Generic;
using DungeonStory.World.Navigation;
using DungeonStory.World.Liquids;
using DungeonStory.World.Spatial;
using UnityEngine;
using UnityEngine.Tilemaps;
using WorldGrid = DungeonStory.World.Spatial.Grid;

namespace DungeonStory.World.Presentation
{
    // Owns natural rock, excavated backdrops and cave cut-face artwork caches.
    internal sealed class DungeonCaveTerrainView : IDisposable
    {
        private const int TilesPerFloor = DungeonTerrainView.TilesPerFloor;
        private readonly WorldGrid grid;
        private readonly WorldSiteArtSO art;
        private readonly ILiquidQuery liquid;
        private readonly float tileWidth, tileHeight;
        private readonly Tilemap caves, caveEdges, caveFloors, naturalRock;
        private readonly Dictionary<(Tile Source, int Side), Tile> caveSlices = new();
        private readonly Dictionary<(Tile Source, int Exposure, int Variant), List<(Tile Tile, Rect Rect)>> caveMouthTiles = new();
        private readonly Dictionary<CellCoord, int> caveMouthCounts = new();
        internal DungeonCaveTerrainView(WorldGrid grid, WorldSiteArtSO art, ILiquidQuery liquid,
            float tileWidth, float tileHeight, Tilemap caves, Tilemap caveEdges, Tilemap caveFloors, Tilemap naturalRock)
        {
            this.grid = grid; this.art = art; this.liquid = liquid;
            this.tileWidth = tileWidth; this.tileHeight = tileHeight;
            this.caves = caves; this.caveEdges = caveEdges; this.caveFloors = caveFloors; this.naturalRock = naturalRock;
        }

        internal bool SurfaceSubmerged(CellCoord cell) => liquid != null &&
            liquid.DepthAt(cell) > -art.FloorWalkOffset * tileWidth / (tileHeight * TilesPerFloor);

        internal void DrawCave(CellCoord cell)
        {
            if (!grid.TryGetCell(cell, out var data)) return;
            var key = new Vector3Int(cell.X, cell.Y * TilesPerFloor, 0);
            var cap = key + new Vector3Int(0, TilesPerFloor - 1, 1);
            bool exposed = data.IsNaturalTerrain && data.Area == CellArea.Blocked &&
                (!grid.TryGetCell(new CellCoord(cell.X, cell.Y + 1), out var above) || above.Area == CellArea.Exterior) &&
                !SurfaceSubmerged(new CellCoord(cell.X, cell.Y + 1));
            if (data.IsNaturalTerrain && data.Area == CellArea.Blocked && !(exposed && art.NativePixelsPerCell > 0))
                naturalRock.SetTile(new TileChangeData(key, LocalTerrainArt.NaturalRock(art,cell), Color.white,
                    TileTransform(art.Soil, .5f, TilesPerFloor * .5f, 1, TilesPerFloor)), true);
            else naturalRock.SetTile(key, null);
            if (exposed)
            {
                var top = art.SurfaceAt(cell.X);
                naturalRock.SetTile(Change(cap, top, art.NativePixelsPerCell > 0 ? TileTransform(top,.5f,-.5f,1,TilesPerFloor) : TileTransform(top,.5f,.5f,1,1)),true);
            }
            else naturalRock.SetTile(cap, null);
            if (caveMouthCounts.Remove(cell, out int oldMouthCount))
                for (int i = 1; i <= oldMouthCount; i++) caves.SetTile(new Vector3Int(key.x, key.y, i), null);
            if ((!data.IsExcavated && !data.IsNaturalCavity) || data.Area != CellArea.Interior)
            {
                caves.SetTile(key, null);
                for (int side = 0; side < 5; side++)
                {
                    caveEdges.SetTile(new Vector3Int(key.x, key.y, side), null);
                    caveFloors.SetTile(new Vector3Int(key.x, key.y, side), null);
                }
                return;
            }
            var scenery = art.UndergroundScenery;
            var soil = scenery && scenery.HasTerrain ? scenery.WallAt(cell.X, cell.Y) : art.SoilAt(cell.X, cell.Y);
            DrawCaveMouth(cell, key, soil);
            for (int side = 0; side < 4; side++) DrawCaveFace(key, side, soil);
        }

        private void DrawCaveMouth(CellCoord cell, Vector3Int key, Tile source)
        {
            int exposure = 0;
            for (int side = 0; side < 4; side++)
            {
                var neighbour = new CellCoord(cell.X + (side == 0 ? -1 : side == 1 ? 1 : 0),
                    cell.Y + (side == 2 ? -1 : side == 3 ? 1 : 0));
                if (grid.TryGetCell(neighbour, out var data) && data.Area == CellArea.Exterior)
                    exposure |= 1 << side;
            }
            if (exposure == 0)
            {
                caves.SetTile(new TileChangeData(key, source, art.SubsurfaceBackdropTint,
                    TileTransform(source, .5f, TilesPerFloor * .5f, 1, TilesPerFloor)), true);
                return;
            }
            caves.SetTile(key, null);
            int variant = (cell.X * 3 + cell.Y * 5) & 7;
            var cacheKey = (source, exposure, variant);
            if (!caveMouthTiles.TryGetValue(cacheKey, out var strips))
            {
                strips = new List<(Tile, Rect)>();
                var frame = source.sprite.rect;
                int width = Mathf.RoundToInt(frame.width), height = Mathf.RoundToInt(frame.height);
                int step = Math.Max(1, Mathf.RoundToInt(width / 16f));
                // Crop the existing pixel page into opaque strips. No texture readback or
                // runtime Sprite geometry mutation is required, including editor restoration.
                for (int y = 0; y < height; y += step)
                {
                    int run = -1;
                    for (int column = 0; column <= (width + step - 1) / step; column++)
                    {
                        int x = Math.Min(column * step, width);
                        bool filled = x < width &&
                            ((exposure & 1) == 0 || x >= Cut(y / step, variant)) &&
                            ((exposure & 2) == 0 || x < width - Cut(y / step, variant + 11)) &&
                            ((exposure & 4) == 0 || y >= Cut(x / step, variant + 23)) &&
                            ((exposure & 8) == 0 || y < height - Cut(x / step, variant + 37));
                        if (filled && run < 0) run = x;
                        if (filled || run < 0) continue;
                        var rect = new Rect(run, y, x - run, Math.Min(step, height - y));
                        strips.Add((SliceTile(source, new Rect(frame.x + rect.x, frame.y + rect.y, rect.width, rect.height)), rect));
                        run = -1;
                    }
                }
                caveMouthTiles.Add(cacheKey, strips);
                int Cut(int along, int seed)
                {
                    uint value = unchecked((uint)(along * 374761393 + seed * 668265263));
                    value = (value ^ (value >> 13)) * 1274126177u;
                    return step * (1 + (int)((value ^ (value >> 16)) % 3));
                }
            }
            var size = source.sprite.rect.size;
            for (int i = 0; i < strips.Count; i++)
            {
                var strip = strips[i]; var r = strip.Rect;
                float distance = float.MaxValue;
                if ((exposure & 1) != 0) distance = Mathf.Min(distance, r.center.x);
                if ((exposure & 2) != 0) distance = Mathf.Min(distance, size.x - r.center.x);
                if ((exposure & 4) != 0) distance = Mathf.Min(distance, r.center.y);
                if ((exposure & 8) != 0) distance = Mathf.Min(distance, size.y - r.center.y);
                var tint = art.SubsurfaceBackdropTint;
                // Three native-pixel bands soften the mouth without blurring the rock art.
                tint.a *= distance < size.x * .125f ? .35f : distance < size.x * .25f ? .7f : 1f;
                caves.SetTile(new TileChangeData(new Vector3Int(key.x, key.y, i + 1), strip.Tile, tint,
                    TileTransform(strip.Tile, r.center.x / size.x, r.center.y / size.y * TilesPerFloor,
                        r.width / size.x, r.height / size.y * TilesPerFloor)), true);
            }
            caveMouthCounts[cell] = strips.Count;
        }

        private void DrawCaveFace(Vector3Int cell, int side, Tile soil)
        {
            var neighbour = new CellCoord(cell.x + (side == 0 ? -1 : side == 1 ? 1 : 0),
                cell.y / TilesPerFloor + (side == 2 ? -1 : side == 3 ? 1 : 0));
            var key = new Vector3Int(cell.x, cell.y, side);
            var lipKey = new Vector3Int(cell.x, cell.y, 4);
            var faces = side == 2 ? caveFloors : caveEdges;
            if (!grid.TryGetCell(neighbour, out var data) || data.Area != CellArea.Blocked)
            {
                faces.SetTile(key, null);
                if (side == 2) caveFloors.SetTile(lipKey, null);
                return;
            }
            if (side == 2 && art.UndergroundScenery && art.UndergroundScenery.HasTerrain)
            {
                var surface = art.UndergroundScenery.FloorAt(cell.x);
                float h = surface.sprite.rect.height / art.UndergroundScenery.PixelsPerCell * tileWidth / tileHeight;
                caveFloors.SetTile(new TileChangeData(key, surface, Color.white,
                    TileTransform(surface, .5f, -h * .5f, 1, h)), true);
                caveFloors.SetTile(lipKey, null); // The original sprite already includes the front face.
                return;
            }
            // Crop source pixels instead of squeezing a whole earth cell into a thin border.
            float density = art.NativePixelsPerCell > 0 ? art.NativePixelsPerCell : soil.sprite.rect.width;
            int edgePixels = Math.Max(1, Mathf.RoundToInt(density / 16));
            int topPixels = Math.Max(edgePixels, art.SurfaceDepthPixels);
            var source = soil.sprite.rect;
            int cropPixels = Math.Min(Mathf.RoundToInt(source.height), side == 2 ? topPixels : edgePixels);
            if (!caveSlices.TryGetValue((soil, side), out var tile))
            {
                var crop = source;
                if (side < 2)
                {
                    crop.width = Math.Min(edgePixels, source.width);
                    if (side == 1) crop.x = source.xMax - crop.width;
                }
                else
                {
                    crop.height = cropPixels;
                    crop.y = side == 2 ? source.yMax - crop.height : source.y;
                }
                caveSlices.Add((soil, side), tile = SliceTile(soil, crop));
            }
            float width = side < 2 ? tile.sprite.rect.width / density : 1;
            float height = side < 2 ? TilesPerFloor : cropPixels / density * tileWidth / tileHeight;
            float x = side == 0 ? width * .5f : side == 1 ? 1 - width * .5f : .5f;
            float y = side < 2 ? TilesPerFloor * .5f : side == 2 ? -height * .5f : TilesPerFloor - height * .5f;
            var tint = side == 2 ? new Color(.88f, .80f, .68f, 1) : new Color(.58f, .49f, .39f, 1);
            faces.SetTile(new TileChangeData(key, tile, tint,
                TileTransform(tile, x, y, width, height)), true);
            if (side != 2) return;
            if (!caveSlices.TryGetValue((soil, 4), out var lip))
            {
                var crop = source;
                crop.height = Math.Min(edgePixels, source.height);
                crop.y = source.yMax - crop.height;
                caveSlices.Add((soil, 4), lip = SliceTile(soil, crop));
            }
            float lipHeight = lip.sprite.rect.height / density * tileWidth / tileHeight;
            caveFloors.SetTile(new TileChangeData(lipKey, lip, new Color(.48f, .38f, .29f, 1),
                TileTransform(lip, .5f, -height - lipHeight * .5f, 1, lipHeight)), true);
        }

        public void Dispose()
        {
            foreach (var slice in caveSlices.Values) DestroySlice(slice);
            caveSlices.Clear();
            foreach (var strips in caveMouthTiles.Values)
                foreach (var strip in strips) DestroySlice(strip.Tile);
            caveMouthCounts.Clear(); caveMouthTiles.Clear();
        }

        private Matrix4x4 TileTransform(Tile tile, float x, float y, float width, float height) =>
            DungeonTerrainSprites.TileTransform(tile, x, y, width, height, tileWidth, tileHeight);

    }
}
