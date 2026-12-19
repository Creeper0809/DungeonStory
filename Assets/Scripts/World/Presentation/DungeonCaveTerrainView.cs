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
        private readonly Tilemap caves, caveEdges, caveFloors, naturalRock, waterBanks;
        private readonly Dictionary<(Tile Source, int Side), Tile> caveSlices = new();
        private readonly Dictionary<Tile, Tile> insetRocks = new();
        private readonly Dictionary<Tile, Tile> cliffGrassSlices = new();
        private readonly Dictionary<(Tile Source, int Exposure, int Variant), List<(Tile Tile, Rect Rect)>> caveMouthTiles = new();
        private readonly Dictionary<CellCoord, int> caveMouthCounts = new();
        private const int RuleAtlasCols = 8;
        private const int RuleAtlasRows = 6;
        private readonly int scenerySeed;
        private readonly int[] columnSurfaceY;
        private readonly Tile[] ruleTiles = new Tile[RuleAtlasCols * RuleAtlasRows];
        private readonly Tile[] caveNaturalTiles = new Tile[RuleAtlasCols * RuleAtlasRows];
        private readonly Tile[] caveRockNaturalTiles = new Tile[RuleAtlasCols * RuleAtlasRows];
        private readonly Tile[] caveRuinTiles = new Tile[RuleAtlasCols * RuleAtlasRows];
        private bool hasRuleTiles;
        private bool hasCaveNaturalTiles;
        private bool hasCaveRockTiles;
        private bool hasCaveRuinTiles;
        internal DungeonCaveTerrainView(WorldGrid grid, WorldSiteArtSO art, ILiquidQuery liquid,
            float tileWidth, float tileHeight, Tilemap caves, Tilemap caveEdges, Tilemap caveFloors, Tilemap naturalRock,
            Tilemap waterBanks = null, int scenerySeed = 0)
        {
            this.grid = grid; this.art = art; this.liquid = liquid;
            this.tileWidth = tileWidth; this.tileHeight = tileHeight;
            this.caves = caves; this.caveEdges = caveEdges; this.caveFloors = caveFloors;
            this.naturalRock = naturalRock; this.waterBanks = waterBanks;
            this.scenerySeed = scenerySeed;
            columnSurfaceY = ComputeColumnSurfaces(grid);
            LoadRuleTiles();
        }

        private static int[] ComputeColumnSurfaces(WorldGrid grid)
        {
            var tops = new int[grid.Width];
            for (int x = 0; x < grid.Width; x++)
            {
                int top = grid.Height - 1;
                for (int y = grid.Height - 1; y >= 0; y--)
                {
                    if (grid.TryGetCell(new CellCoord(x, y), out var c) && c.IsNaturalTerrain && c.Area == CellArea.Blocked)
                    {
                        top = y;
                        break;
                    }
                }
                tops[x] = top;
            }
            return tops;
        }

        private void LoadRuleTiles()
        {
            hasRuleTiles = LoadRuleAtlas("TerrainRuleTiles", ruleTiles);
            hasCaveNaturalTiles = LoadRuleAtlas("CaveNaturalRuleTiles", caveNaturalTiles);
            hasCaveRockTiles = LoadRuleAtlas("CaveRockNaturalRuleTiles", caveRockNaturalTiles);
            hasCaveRuinTiles = LoadRuleAtlas("CaveRuinRuleTiles", caveRuinTiles);
        }

        private static bool LoadRuleAtlas(string resourceName, Tile[] target)
        {
            var tex = Resources.Load<Texture2D>(resourceName);
            if (!tex || tex.width < RuleAtlasCols * 64 || tex.height < RuleAtlasRows * 64) return false;
            for (int r = 0; r < RuleAtlasRows; r++)
            {
                int unityY = (RuleAtlasRows - 1 - r) * 64;
                for (int c = 0; c < RuleAtlasCols; c++)
                {
                    var t = ScriptableObject.CreateInstance<Tile>();
                    t.sprite = Sprite.Create(tex, new Rect(c * 64, unityY, 64, 64), new Vector2(0.5f, 0.5f), 64f, 0, SpriteMeshType.FullRect);
                    t.colliderType = Tile.ColliderType.None;
                    t.flags = TileFlags.None;
                    target[r * RuleAtlasCols + c] = t;
                }
            }
            return true;
        }

        private Tile RuleTile(int row, int col) => ruleTiles[row * RuleAtlasCols + col];

        private Tile CaveTile(bool isRuin, bool isRock, int row, int col)
        {
            if (isRuin && hasCaveRuinTiles) return caveRuinTiles[row * RuleAtlasCols + col];
            if (isRock && hasCaveRockTiles) return caveRockNaturalTiles[row * RuleAtlasCols + col];
            return caveNaturalTiles[row * RuleAtlasCols + col];
        }

        private bool IsStoneStratum(int x, int y)
        {
            if (!hasCaveRockTiles) return false;
            int cx = Math.Clamp(x, 0, columnSurfaceY.Length - 1);
            int depth = columnSurfaceY[cx] - y;
            if (depth <= 2) return false; // top 2 cells under grass always stay warm brown soil
            float wave = Mathf.Sin((x + scenerySeed * 0.37f) * 0.24f) * 1.35f +
                         Mathf.Cos((x - scenerySeed * 0.19f) * 0.58f) * 0.65f;
            return depth >= 5.2f + wave;
        }

        private Tile SolidDeepRockTile(int x, int y)
        {
            int col = 6 + ((x % 2 + 2) % 2);
            int row = ((y % 2 + 2) % 2) == 0 ? 1 : 0;
            return caveRockNaturalTiles[row * RuleAtlasCols + col];
        }

        private bool IsAncientCaveTrace(int x, int y)
        {
            if (!hasCaveRuinTiles) return false;
            // Only untouched natural underground cavities can hold forgotten ancient ruin traces (~22%).
            // Player-excavated tunnels stay raw natural earth until the player builds real structures.
            if (!grid.TryGetCell(new CellCoord(x, y), out var c) || !c.IsNaturalCavity) return false;
            int jx = x + (CellHash(x, y, 3) - 1);
            int zx = jx >= 0 ? jx / 10 : (jx - 9) / 10;
            int zy = y >= 0 ? y / 12 : (y - 11) / 12;
            return CellHash(zx * 31 + 1013 + scenerySeed, zy * 17 + 2909 + scenerySeed, 100) < 22;
        }

        private static int CellHash(int x, int y, int count)
        {
            uint h = unchecked((uint)(x * 374761393 + y * 668265263));
            h = (h ^ (h >> 13)) * 1274126177u;
            return (int)((h ^ (h >> 16)) % (uint)count);
        }

        private bool HasBuildingAt(CellCoord c) =>
            grid.Contains(c) && (grid.GetPlacements(c).Count != 0 ||
                grid.GetBoundary(new BoundaryCoord(c.X, c.Y, BoundaryAxis.Horizontal)).IsSolid);

        private bool HasBuiltHorizontal(int x, int y) =>
            grid.GetBoundary(new BoundaryCoord(x, y, BoundaryAxis.Horizontal)).IsSolid;

        private bool HasBuiltVertical(int x, int y) =>
            grid.GetBoundary(new BoundaryCoord(x, y, BoundaryAxis.Vertical)).IsSolid;

        private bool IsOpenExterior(int x, int y, int boundaryX) =>
            !HasBuiltVertical(boundaryX, y) &&
            grid.TryGetCell(new CellCoord(x, y), out var neighbour) && neighbour.Area == CellArea.Exterior;

        private bool IsNaturalCaveCell(int x, int y) =>
            grid.TryGetCell(new CellCoord(x, y), out var c) && (c.IsExcavated || c.IsNaturalCavity) && c.Area == CellArea.Interior;

        private bool IsOpenCaveNeighbour(int x, int y, int boundaryX) =>
            !HasBuiltVertical(boundaryX, y) && IsNaturalCaveCell(x, y);

        private bool HasPondWater(int x, int y) => liquid != null && liquid.DepthAt(new CellCoord(x, y)) > 0.25f;

        private bool TrySelectCaveFloorTile(CellCoord cell, out Tile floorTile, out bool isCarvedLedge)
        {
            floorTile = null;
            isCarvedLedge = false;
            if (!hasCaveNaturalTiles || art.NativePixelsPerCell <= 0) return false;
            if (!IsNaturalCaveCell(cell.X, cell.Y + 1) || HasBuiltHorizontal(cell.X, cell.Y + 1)) return false;
            bool isRuin = IsAncientCaveTrace(cell.X, cell.Y + 1);
            bool isRock = IsStoneStratum(cell.X, cell.Y);
            bool leftCave = IsOpenCaveNeighbour(cell.X - 1, cell.Y, cell.X);
            bool rightCave = IsOpenCaveNeighbour(cell.X + 1, cell.Y, cell.X + 1);
            if (leftCave && rightCave)
            {
                isCarvedLedge = true;
                floorTile = CaveTile(isRuin, isRock, 4, 7);
            }
            else if (leftCave)
            {
                isCarvedLedge = true;
                floorTile = CaveTile(isRuin, isRock, 4, 3 + CellHash(cell.X, cell.Y, 2));
            }
            else if (rightCave)
            {
                isCarvedLedge = true;
                floorTile = CaveTile(isRuin, isRock, 4, 5 + CellHash(cell.X, cell.Y, 2));
            }
            else
            {
                floorTile = CaveTile(isRuin, isRock, 4, CellHash(cell.X, cell.Y, 3)); // natural earth / natural stone / ancient flagstone floor
            }
            return floorTile != null;
        }

        private bool TrySelectCaveLedgeTile(CellCoord cell, out Tile ledgeTile)
        {
            bool ok = TrySelectCaveFloorTile(cell, out ledgeTile, out bool isCarvedLedge);
            if (!ok || !isCarvedLedge) { ledgeTile = null; return false; }
            return true;
        }

        private bool TrySelectCeilingOverhangTile(CellCoord cell, out Tile overhangTile)
        {
            overhangTile = null;
            if (!hasCaveNaturalTiles || art.NativePixelsPerCell <= 0) return false;
            if (!IsNaturalCaveCell(cell.X, cell.Y - 1) || HasBuiltHorizontal(cell.X, cell.Y)) return false;
            bool leftCave = IsOpenCaveNeighbour(cell.X - 1, cell.Y, cell.X);
            bool rightCave = IsOpenCaveNeighbour(cell.X + 1, cell.Y, cell.X + 1);
            if (!leftCave && !rightCave) return false;
            bool isRuin = IsAncientCaveTrace(cell.X, cell.Y - 1);
            bool isRock = IsStoneStratum(cell.X, cell.Y);
            if (leftCave && rightCave) overhangTile = CaveTile(isRuin, isRock, 2, 7);
            else if (leftCave) overhangTile = CaveTile(isRuin, isRock, 2, 5);
            else overhangTile = CaveTile(isRuin, isRock, 2, 6);
            return overhangTile != null;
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
            bool carvedCaveBlock = false;
            if (data.IsNaturalTerrain && data.Area == CellArea.Blocked && !(exposed && art.NativePixelsPerCell > 0))
            {
                var rockTile = IsStoneStratum(cell.X, cell.Y)
                    ? SolidDeepRockTile(cell.X, cell.Y)
                    : LocalTerrainArt.NaturalRock(art, cell);
                bool underInterior = art.FloorTopInset > 0 &&
                    grid.TryGetCell(new CellCoord(cell.X, cell.Y + 1), out var aboveInterior) &&
                    aboveInterior.Area == CellArea.Interior;
                if (TrySelectCaveFloorTile(cell, out var caveFloorTile, out _))
                {
                    // Always back Row 4 cave floors & ledges with dark cave stone so floor ripples / chipped joints never show sky!
                    carvedCaveBlock = true;
                    naturalRock.SetTile(new TileChangeData(key, caveFloorTile, Color.white,
                        TileTransform(caveFloorTile, .5f, TilesPerFloor * .5f, 1, TilesPerFloor)), true);
                }
                else if (underInterior && rockTile && rockTile.sprite)
                {
                    if (!insetRocks.TryGetValue(rockTile, out var cropped))
                    {
                        var r = rockTile.sprite.rect;
                        int cut = Math.Min(Mathf.RoundToInt(r.height) - 1, Mathf.RoundToInt(r.height * art.FloorTopInset));
                        cropped = cut > 0 ? SliceTile(rockTile, new Rect(r.x, r.y, r.width, r.height - cut)) : rockTile;
                        insetRocks.Add(rockTile, cropped);
                    }
                    float rockInset = art.FloorTopInset * tileWidth / tileHeight;
                    float rockH = Math.Max(0.01f, TilesPerFloor - rockInset);
                    naturalRock.SetTile(new TileChangeData(key, cropped, Color.white,
                        TileTransform(cropped, .5f, rockH * .5f, 1, rockH)), true);
                }
                else if (TrySelectCeilingOverhangTile(cell, out var overhangTile))
                {
                    carvedCaveBlock = true;
                    naturalRock.SetTile(new TileChangeData(key, overhangTile, Color.white,
                        TileTransform(overhangTile, .5f, TilesPerFloor * .5f, 1, TilesPerFloor)), true);
                }
                else
                {
                    var soilTile = SelectSubsurfaceRuleTile(cell, rockTile);
                    naturalRock.SetTile(new TileChangeData(key, soilTile, Color.white,
                        TileTransform(soilTile, .5f, TilesPerFloor * .5f, 1, TilesPerFloor)), true);
                }
            }
            else naturalRock.SetTile(key, null);
            var leftCliffKey = new Vector3Int(cap.x, cap.y, 2);
            var rightCliffKey = new Vector3Int(cap.x, cap.y, 3);
            if (exposed)
            {
                var top = SelectSurfaceRuleTile(cell, art.SurfaceAt(cell.X));
                naturalRock.SetTile(Change(cap, top, art.NativePixelsPerCell > 0 ? TileTransform(top,.5f,-.5f,1,TilesPerFloor) : TileTransform(top,.5f,.5f,1,1)),true);
                naturalRock.SetTile(leftCliffKey, null);
                naturalRock.SetTile(rightCliffKey, null);
            }
            else
            {
                naturalRock.SetTile(cap, null);
                naturalRock.SetTile(leftCliffKey, null);
                naturalRock.SetTile(rightCliffKey, null);
            }
            DrawTerrainEdgeSoftening(cell, key);
            if (caveMouthCounts.Remove(cell, out int oldMouthCount))
                for (int i = 1; i <= oldMouthCount; i++) caves.SetTile(new Vector3Int(key.x, key.y, i), null);
            if ((!data.IsExcavated && !data.IsNaturalCavity) || data.Area != CellArea.Interior)
            {
                if (carvedCaveBlock)
                {
                    // Fill behind rounded rock ledges & ceiling overhangs with continuous dark cave backwall stone!
                    var bgScenery = art.UndergroundScenery;
                    var bgWall = bgScenery && bgScenery.HasTerrain ? bgScenery.WallAt(cell.X, cell.Y) : art.SoilAt(cell.X, cell.Y);
                    caves.SetTile(new TileChangeData(key, bgWall, art.SubsurfaceBackdropTint,
                        TileTransform(bgWall, .5f, TilesPerFloor * .5f, 1, TilesPerFloor)), true);
                }
                else
                {
                    caves.SetTile(key, null);
                }
                for (int side = 0; side < 8; side++)
                {
                    caveEdges.SetTile(new Vector3Int(key.x, key.y, side), null);
                    if (side < 5) caveFloors.SetTile(new Vector3Int(key.x, key.y, side), null);
                }
                return;
            }
            var scenery = art.UndergroundScenery;
            var soil = scenery && scenery.HasTerrain ? scenery.WallAt(cell.X, cell.Y) : art.SoilAt(cell.X, cell.Y);
            DrawCaveMouth(cell, key, soil);
            for (int side = 0; side < 4; side++) DrawCaveFace(key, side, soil);
            DrawCaveInteriorSoftening(cell, key);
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
                float floorInset = art.FloorTopInset > 0 &&
                    grid.TryGetCell(new CellCoord(cell.X, cell.Y - 1), out var belowSolid) &&
                    belowSolid.Area == CellArea.Blocked
                    ? art.FloorTopInset * tileWidth / tileHeight : 0f;
                float caveH = TilesPerFloor + floorInset;
                caves.SetTile(new TileChangeData(key, source, art.SubsurfaceBackdropTint,
                    TileTransform(source, .5f, (TilesPerFloor - floorInset) * .5f, 1, caveH)), true);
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
            int cellY = cell.y / TilesPerFloor;
            bool builtBoundary = side == 0 ? HasBuiltVertical(cell.x, cellY)
                : side == 1 ? HasBuiltVertical(cell.x + 1, cellY)
                : side == 2 ? HasBuiltHorizontal(cell.x, cellY)
                : HasBuiltHorizontal(cell.x, cellY + 1);
            if (builtBoundary || !grid.TryGetCell(neighbour, out var data) || data.Area != CellArea.Blocked)
            {
                faces.SetTile(key, null);
                if (side == 2) caveFloors.SetTile(lipKey, null);
                return;
            }
            if (hasCaveNaturalTiles && art.NativePixelsPerCell > 0)
            {
                bool isRuin = IsAncientCaveTrace(cell.x, cellY);
                bool isRock = IsStoneStratum(neighbour.X, neighbour.Y);
                if (side == 0 || side == 1)
                {
                    // Skip vertical wall strip beside rounded stone ledges or carved ceiling overhangs (prevents protruding edge horns!)
                    if (TrySelectCaveLedgeTile(neighbour, out _) || TrySelectCeilingOverhangTile(neighbour, out _))
                    {
                        faces.SetTile(key, null);
                        return;
                    }
                    var wallRule = CaveTile(isRuin, isRock, 0, (side == 0 ? 0 : 3) + CellHash(cell.x, cellY, 3));
                    faces.SetTile(new TileChangeData(key, wallRule, Color.white,
                        TileTransform(wallRule, .5f, TilesPerFloor * .5f, 1, TilesPerFloor)), true);
                    return;
                }
                if (side == 3)
                {
                    if (TrySelectCeilingOverhangTile(neighbour, out _))
                    {
                        faces.SetTile(key, null);
                        return;
                    }
                    var ceilRule = CaveTile(isRuin, isRock, 1, CellHash(cell.x, cellY, 3));
                    faces.SetTile(new TileChangeData(key, ceilRule, Color.white,
                        TileTransform(ceilRule, .5f, TilesPerFloor * .5f, 1, TilesPerFloor)), true);
                    return;
                }
                if (side == 2 && TrySelectCaveFloorTile(neighbour, out _, out _))
                {
                    // Natural earth/stone cavern floor or ancient flagstone tile on the blocked cell below handles the walking top!
                    caveFloors.SetTile(key, null);
                    caveFloors.SetTile(lipKey, null);
                    return;
                }
            }
            float floorInset = side == 2 ? art.FloorTopInset * tileWidth / tileHeight : 0f;
            if (side == 2 && art.UndergroundScenery && art.UndergroundScenery.HasTerrain)
            {
                var surface = art.UndergroundScenery.FloorAt(cell.x);
                float h = surface.sprite.rect.height / art.UndergroundScenery.PixelsPerCell * tileWidth / tileHeight;
                caveFloors.SetTile(new TileChangeData(key, surface, Color.white,
                    TileTransform(surface, .5f, -floorInset - h * .5f, 1, h)), true);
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
            float y = side < 2 ? TilesPerFloor * .5f : side == 2 ? -floorInset - height * .5f : TilesPerFloor - height * .5f;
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
                TileTransform(lip, .5f, -floorInset - height - lipHeight * .5f, 1, lipHeight)), true);
        }

        private Tile SelectSurfaceRuleTile(CellCoord cell, Tile fallback)
        {
            if (art.NativePixelsPerCell <= 0 || !hasRuleTiles) return fallback;
            var aboveCoord = new CellCoord(cell.X, cell.Y + 1);
            if (HasBuildingAt(aboveCoord)) return RuleTile(0, 3); // crisp architectural grass under built structures

            bool leftOpen = IsOpenExterior(cell.X - 1, cell.Y, cell.X);
            bool rightOpen = IsOpenExterior(cell.X + 1, cell.Y, cell.X + 1);
            int v3 = CellHash(cell.X, cell.Y, 3);

            if (leftOpen && rightOpen) return RuleTile(2, CellHash(cell.X, cell.Y, 2)); // 1-tile knoll (2 variants)
            if (leftOpen)
            {
                bool leftWater = HasPondWater(cell.X - 1, cell.Y);
                return RuleTile(leftWater ? 4 : 1, v3); // Row 4 lake bank shoulder / Row 1 hill shoulder
            }
            if (rightOpen)
            {
                bool rightWater = HasPondWater(cell.X + 1, cell.Y);
                return RuleTile(rightWater ? 4 : 1, 3 + v3);
            }
            return RuleTile(0, v3); // Row 0 natural meadow grass (3 variants)
        }

        private Tile SelectSubsurfaceRuleTile(CellCoord cell, Tile fallback)
        {
            if (art.NativePixelsPerCell <= 0 || !hasRuleTiles || !ReferenceEquals(fallback, art.SoilAt(cell.X, cell.Y)))
                return fallback;
            bool leftOpen = IsOpenExterior(cell.X - 1, cell.Y, cell.X) && !HasPondWater(cell.X - 1, cell.Y);
            bool rightOpen = IsOpenExterior(cell.X + 1, cell.Y, cell.X + 1) && !HasPondWater(cell.X + 1, cell.Y);
            if (leftOpen && !rightOpen) return RuleTile(2, 2 + CellHash(cell.X, cell.Y, 3)); // Row 2 cols 2..4 left cliff soil
            if (rightOpen && !leftOpen) return RuleTile(2, 5 + CellHash(cell.X, cell.Y, 3)); // Row 2 cols 5..7 right cliff soil
            return fallback;
        }

        private void DrawTerrainEdgeSoftening(CellCoord cell, Vector3Int key)
        {
            var leftKey = new Vector3Int(key.x, key.y, 6);
            var rightKey = new Vector3Int(key.x, key.y, 7);
            if (art.NativePixelsPerCell <= 0 || !hasRuleTiles)
            {
                naturalRock.SetTile(leftKey, null);
                naturalRock.SetTile(rightKey, null);
                if (waterBanks) { waterBanks.SetTile(leftKey, null); waterBanks.SetTile(rightKey, null); }
                return;
            }
            if (!grid.TryGetCell(cell, out var cur) || cur.Area != CellArea.Exterior || HasBuildingAt(cell))
            {
                naturalRock.SetTile(leftKey, null);
                naturalRock.SetTile(rightKey, null);
                if (waterBanks && (cur.Area != CellArea.Interior || (!cur.IsExcavated && !cur.IsNaturalCavity)))
                {
                    waterBanks.SetTile(leftKey, null);
                    waterBanks.SetTile(rightKey, null);
                }
                return;
            }

            bool hasNaturalFloorBelow = grid.TryGetCell(new CellCoord(cell.X, cell.Y - 1), out var below) &&
                below.IsNaturalTerrain && below.Area == CellArea.Blocked;
            bool isWater = HasPondWater(cell.X, cell.Y);
            float aspect = tileWidth / (tileHeight * TilesPerFloor);
            float walkOffsetCells = art.FloorWalkOffset * aspect;

            for (int side = 0; side < 2; side++)
            {
                var targetKey = side == 0 ? leftKey : rightKey;
                int dir = side == 0 ? -1 : 1;
                int wallX = cell.X + dir;
                int edgeX = side == 0 ? cell.X : cell.X + 1;
                if (grid.GetBoundary(new BoundaryCoord(edgeX, cell.Y, BoundaryAxis.Vertical)).IsSolid ||
                    !grid.TryGetCell(new CellCoord(wallX, cell.Y), out var wall) ||
                    !wall.IsNaturalTerrain || wall.Area != CellArea.Blocked)
                {
                    naturalRock.SetTile(targetKey, null);
                    if (waterBanks) waterBanks.SetTile(targetKey, null);
                    continue;
                }

                var wallAboveCoord = new CellCoord(wallX, cell.Y + 1);
                bool wallIsTopStep = !grid.TryGetCell(wallAboveCoord, out var wallAbove) || wallAbove.Area == CellArea.Exterior;
                bool wallHasBuilding = HasBuildingAt(wallAboveCoord);

                Tile chosen = null;
                bool useWaterBankLayer = false;
                float cy = TilesPerFloor * 0.5f;
                if (isWater)
                {
                    if (hasNaturalFloorBelow && wallIsTopStep && !wallHasBuilding && !SurfaceSubmerged(wallAboveCoord))
                    {
                        chosen = RuleTile(5, CellHash(wallX, cell.Y, 3)); // Row 5 cols 0..2 sloping pebbled lake bank!
                        useWaterBankLayer = waterBanks != null;
                        cy = TilesPerFloor * (0.5f + walkOffsetCells);
                    }
                    else if (!wallHasBuilding)
                    {
                        chosen = RuleTile(5, 3 + CellHash(wallX, cell.Y, 2)); // Row 5 cols 3..4 deep submerged pond wall
                        useWaterBankLayer = waterBanks != null;
                        cy = TilesPerFloor * 0.5f;
                    }
                }
                else if (hasNaturalFloorBelow)
                {
                    if (wallIsTopStep && !wallHasBuilding)
                    {
                        chosen = RuleTile(3, CellHash(wallX, cell.Y, 3)); // Row 3 cols 0..2 1-tile hillside slope connector!
                        cy = TilesPerFloor * (0.5f + walkOffsetCells);
                    }
                    else
                    {
                        chosen = RuleTile(3, 3 + CellHash(wallX, cell.Y, 2)); // Row 3 cols 3..4 tall-cliff foot mound
                        cy = TilesPerFloor * (0.5f + walkOffsetCells);
                    }
                }

                if (!chosen)
                {
                    naturalRock.SetTile(targetKey, null);
                    if (waterBanks) waterBanks.SetTile(targetKey, null);
                    continue;
                }

                var mat = TileTransform(chosen, .5f, cy, side == 0 ? -1f : 1f, TilesPerFloor);
                if (useWaterBankLayer)
                {
                    naturalRock.SetTile(targetKey, null);
                    waterBanks.SetTile(Change(targetKey, chosen, mat), true);
                }
                else
                {
                    if (waterBanks) waterBanks.SetTile(targetKey, null);
                    naturalRock.SetTile(Change(targetKey, chosen, mat), true);
                }
            }
        }

        private void DrawCaveInteriorSoftening(CellCoord cell, Vector3Int key)
        {
            var archKey = new Vector3Int(key.x, key.y, 5);
            var leftKey = new Vector3Int(key.x, key.y, 6);
            var rightKey = new Vector3Int(key.x, key.y, 7);
            if (!hasCaveNaturalTiles || art.NativePixelsPerCell <= 0)
            {
                caveEdges.SetTile(archKey, null);
                caveEdges.SetTile(leftKey, null);
                caveEdges.SetTile(rightKey, null);
                if (waterBanks) { waterBanks.SetTile(leftKey, null); waterBanks.SetTile(rightKey, null); }
                return;
            }

            bool isRuin = IsAncientCaveTrace(cell.X, cell.Y);

            // 1. Natural craggy cavern ceiling corners OR ancient voussoir stone vault arches!
            bool topBlocked = !HasBuiltHorizontal(cell.X, cell.Y + 1) &&
                grid.TryGetCell(new CellCoord(cell.X, cell.Y + 1), out var above) && above.Area == CellArea.Blocked;
            bool leftBlocked = !HasBuiltVertical(cell.X, cell.Y) &&
                grid.TryGetCell(new CellCoord(cell.X - 1, cell.Y), out var lc) && lc.Area == CellArea.Blocked;
            bool rightBlocked = !HasBuiltVertical(cell.X + 1, cell.Y) &&
                grid.TryGetCell(new CellCoord(cell.X + 1, cell.Y), out var rc) && rc.Area == CellArea.Blocked;

            if (topBlocked && leftBlocked && rightBlocked)
            {
                bool isRock = IsStoneStratum(cell.X, cell.Y + 1);
                var arch = CaveTile(isRuin, isRock, 2, 3 + CellHash(cell.X, cell.Y, 2));
                caveEdges.SetTile(Change(archKey, arch, TileTransform(arch, .5f, TilesPerFloor * .5f, 1, TilesPerFloor)), true);
            }
            else if (topBlocked && (leftBlocked || rightBlocked))
            {
                bool isRock = IsStoneStratum(leftBlocked ? cell.X - 1 : cell.X + 1, cell.Y + 1);
                var arch = CaveTile(isRuin, isRock, 2, CellHash(cell.X, cell.Y, 3));
                float flipX = leftBlocked ? -1f : 1f;
                caveEdges.SetTile(Change(archKey, arch, TileTransform(arch, .5f, TilesPerFloor * .5f, flipX, TilesPerFloor)), true);
            }
            else
            {
                caveEdges.SetTile(archKey, null);
            }

            // 2. Cave floor 1-tile steps (rough earth-boulder vs ancient stone stairs), corner rubble, & submerged pool banks!
            bool hasCaveFloorBelow = !HasBuiltHorizontal(cell.X, cell.Y) &&
                grid.TryGetCell(new CellCoord(cell.X, cell.Y - 1), out var below) &&
                below.IsNaturalTerrain && below.Area == CellArea.Blocked;
            bool isWater = HasPondWater(cell.X, cell.Y);
            float aspect = tileWidth / (tileHeight * TilesPerFloor);
            float walkOffsetCells = art.FloorWalkOffset * aspect;

            for (int side = 0; side < 2; side++)
            {
                var targetKey = side == 0 ? leftKey : rightKey;
                int dir = side == 0 ? -1 : 1;
                int wallX = cell.X + dir;
                int edgeX = side == 0 ? cell.X : cell.X + 1;
                if (HasBuiltVertical(edgeX, cell.Y) ||
                    !grid.TryGetCell(new CellCoord(wallX, cell.Y), out var wall) ||
                    !wall.IsNaturalTerrain || wall.Area != CellArea.Blocked)
                {
                    caveEdges.SetTile(targetKey, null);
                    if (waterBanks) waterBanks.SetTile(targetKey, null);
                    continue;
                }

                bool wallIsTopCaveStep = IsNaturalCaveCell(wallX, cell.Y + 1) && !HasBuiltHorizontal(wallX, cell.Y + 1);
                bool stepRuin = wallIsTopCaveStep ? IsAncientCaveTrace(wallX, cell.Y + 1) : isRuin;
                bool stepRock = IsStoneStratum(wallX, cell.Y);
                Tile chosen = null;
                bool useWaterBankLayer = false;
                float cy = TilesPerFloor * 0.5f;

                if (isWater)
                {
                    if (hasCaveFloorBelow && wallIsTopCaveStep && !SurfaceSubmerged(new CellCoord(wallX, cell.Y + 1)))
                    {
                        chosen = CaveTile(stepRuin, stepRock, 5, CellHash(wallX, cell.Y, 3));
                        useWaterBankLayer = waterBanks != null;
                        cy = TilesPerFloor * (0.5f + walkOffsetCells);
                    }
                    else
                    {
                        chosen = CaveTile(isRuin, stepRock, 5, 3 + CellHash(wallX, cell.Y, 2));
                        useWaterBankLayer = waterBanks != null;
                        cy = TilesPerFloor * 0.5f;
                    }
                }
                else if (hasCaveFloorBelow)
                {
                    if (wallIsTopCaveStep)
                    {
                        chosen = CaveTile(stepRuin, stepRock, 3, CellHash(wallX, cell.Y, 3));
                        cy = TilesPerFloor * (0.5f + walkOffsetCells);
                    }
                    else
                    {
                        chosen = CaveTile(isRuin, stepRock, 1, 3 + CellHash(wallX, cell.Y, 3));
                        cy = TilesPerFloor * (0.5f + walkOffsetCells);
                    }
                }

                if (!chosen)
                {
                    caveEdges.SetTile(targetKey, null);
                    if (waterBanks) waterBanks.SetTile(targetKey, null);
                    continue;
                }

                var mat = TileTransform(chosen, .5f, cy, side == 0 ? -1f : 1f, TilesPerFloor);
                if (useWaterBankLayer)
                {
                    caveEdges.SetTile(targetKey, null);
                    waterBanks.SetTile(Change(targetKey, chosen, mat), true);
                }
                else
                {
                    if (waterBanks) waterBanks.SetTile(targetKey, null);
                    caveEdges.SetTile(Change(targetKey, chosen, mat), true);
                }
            }
        }

        private void DrawCliffGrassWrap(CellCoord cell, Tile top, Vector3Int leftKey, Vector3Int rightKey)
        {
            if (art.NativePixelsPerCell <= 0 || !top || !top.sprite)
            {
                naturalRock.SetTile(leftKey, null);
                naturalRock.SetTile(rightKey, null);
                return;
            }
            bool leftOpen = grid.TryGetCell(new CellCoord(cell.X - 1, cell.Y), out var leftCell) && leftCell.Area == CellArea.Exterior;
            bool rightOpen = grid.TryGetCell(new CellCoord(cell.X + 1, cell.Y), out var rightCell) && rightCell.Area == CellArea.Exterior;
            if (!leftOpen && !rightOpen)
            {
                naturalRock.SetTile(leftKey, null);
                naturalRock.SetTile(rightKey, null);
                return;
            }
            if (!cliffGrassSlices.TryGetValue(top, out var wrap))
            {
                var r = top.sprite.rect;
                float stripW = Mathf.Max(2f, Mathf.Round(r.width * .56f));
                float stripH = Mathf.Max(2f, Mathf.Round(r.height * .15f));
                float stripX = r.x + Mathf.Round((r.width - stripW) * .5f);
                float stripY = Mathf.Clamp(r.yMax - Mathf.Round(r.height * .24f), r.y, r.yMax - stripH);
                wrap = SliceTile(top, new Rect(stripX, stripY, stripW, stripH));
                cliffGrassSlices.Add(top, wrap);
            }
            // Same Y as cap so z=2/3 draws directly over cap (z=1); cap-relative cell span is [-2, +1].
            if (leftOpen)
                naturalRock.SetTile(Change(leftKey, wrap, RotatedTileTransform(wrap, .025f, -.12f, .15f, TilesPerFloor * .54f, 90f)), true);
            else naturalRock.SetTile(leftKey, null);
            if (rightOpen)
                naturalRock.SetTile(Change(rightKey, wrap, RotatedTileTransform(wrap, .975f, -.12f, .15f, TilesPerFloor * .54f, -90f)), true);
            else naturalRock.SetTile(rightKey, null);
        }

        private Matrix4x4 RotatedTileTransform(Tile tile, float cx, float cy, float worldWidth, float worldHeight, float degrees)
        {
            var sprite = tile.sprite;
            var frame = sprite.rect.size;
            var scale = new Vector3(worldHeight * tileHeight * sprite.pixelsPerUnit / frame.x,
                worldWidth * tileWidth * sprite.pixelsPerUnit / frame.y, 1);
            var rot = Quaternion.Euler(0, 0, degrees);
            Vector3 center = (frame * .5f - sprite.pivot) / sprite.pixelsPerUnit;
            var offset = new Vector3(cx * tileWidth, cy * tileHeight, 0) - rot * Vector3.Scale(center, scale);
            return Matrix4x4.TRS(offset, rot, scale);
        }

        public void Dispose()
        {
            foreach (var slice in caveSlices.Values) DestroySlice(slice);
            caveSlices.Clear();
            foreach (var pair in insetRocks) if (pair.Value != pair.Key) DestroySlice(pair.Value);
            insetRocks.Clear();
            foreach (var slice in cliffGrassSlices.Values) DestroySlice(slice);
            cliffGrassSlices.Clear();
            foreach (var strips in caveMouthTiles.Values)
                foreach (var strip in strips) DestroySlice(strip.Tile);
            caveMouthCounts.Clear(); caveMouthTiles.Clear();
            for (int i = 0; i < ruleTiles.Length; i++) { if (ruleTiles[i]) DestroySlice(ruleTiles[i]); ruleTiles[i] = null; }
            for (int i = 0; i < caveNaturalTiles.Length; i++) { if (caveNaturalTiles[i]) DestroySlice(caveNaturalTiles[i]); caveNaturalTiles[i] = null; }
            for (int i = 0; i < caveRockNaturalTiles.Length; i++) { if (caveRockNaturalTiles[i]) DestroySlice(caveRockNaturalTiles[i]); caveRockNaturalTiles[i] = null; }
            for (int i = 0; i < caveRuinTiles.Length; i++) { if (caveRuinTiles[i]) DestroySlice(caveRuinTiles[i]); caveRuinTiles[i] = null; }
            hasRuleTiles = false;
            hasCaveNaturalTiles = false;
            hasCaveRockTiles = false;
            hasCaveRuinTiles = false;
        }

        private Matrix4x4 TileTransform(Tile tile, float x, float y, float width, float height) =>
            DungeonTerrainSprites.TileTransform(tile, x, y, width, height, tileWidth, tileHeight);

    }
}
