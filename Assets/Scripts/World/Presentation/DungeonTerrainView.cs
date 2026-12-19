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
    // Tilemap Y has three addressable subtiles per logical cell. A room can span several logical cells.
    internal sealed class DungeonTerrainView : IDisposable
    {
        internal const int TilesPerFloor = 3;
        private readonly ILiquidQuery liquid;
        private long bankLiquidRevision = long.MinValue;
        private HashSet<CellCoord> wetBanks = new(), nextWetBanks = new();

        internal float WalkingOffset(CellCoord cell) => WalkingOffset(grid, art, cell.X, cell.Y);

        internal static float WalkingOffset(WorldGrid grid, WorldSiteArtSO palette, float x, float y, NavigationService navigation = null)
        {
            if (palette.FloorWalkOffset == 0) return 0;
            if (navigation?.HasSlopeAt(new CellCoord(Mathf.RoundToInt(x), Mathf.RoundToInt(y))) == true)
                return palette.FloorWalkOffset;
            int left = Mathf.FloorToInt(x), bottom = Mathf.FloorToInt(y);
            float tx = x - left, ty = y - bottom;
            float low = Read(left, bottom);
            if (tx > 0) low = Mathf.Lerp(low, Read(left + 1, bottom), tx);
            if (ty == 0) return low;
            float high = Read(left, bottom + 1);
            if (tx > 0) high = Mathf.Lerp(high, Read(left + 1, bottom + 1), tx);
            return Mathf.Lerp(low, high, ty);

            float Read(int cx, int cy)
            {
                if (!grid.TryGetCell(new CellCoord(cx, cy), out var cell)) return 0;
                bool naturalSupport = cy == 0 && cell.Area == CellArea.Exterior ||
                    grid.TryGetCell(new CellCoord(cx, cy - 1), out var below) && below.IsNaturalTerrain && below.Area == CellArea.Blocked;
                return naturalSupport || navigation?.HasSlopeAt(new CellCoord(cx, cy)) == true || grid.GetBoundary(new BoundaryCoord(cx, cy, BoundaryAxis.Horizontal)).Kind == BoundaryKind.Floor
                    ? palette.FloorWalkOffset : 0;
            }
        }

        private readonly WorldGrid grid;
        private readonly WorldSiteArtSO art;
        private readonly GameObject terrain;
        private readonly Tilemap caves, caveEdges, caveFloors, naturalRock, waterBanks;
        private readonly Material terrainMaterial, earthMaterial, floorMaterial;
        private readonly DungeonBuildingBoundaryView building;
        private readonly DungeonCaveTerrainView caveTerrain;
        private readonly Tilemap earthBackdrop;
        private SlopedTerrainCutouts slopeCutouts;
        private readonly float tileWidth, tileHeight;
        private readonly List<SpriteRenderer> backdropRenderers = new();
        private readonly List<Material> backdropMaterials = new();
        private BackdropCoverageView backdropCoverage;
        internal void BindVisibility(UnityEngine.Rendering.CommandBuffer commands, Camera camera)
        {
            if(backdropCoverage!=null)
            {
                backdropCoverage.Show(camera);
                backdropCoverage.BindVisibility(commands);
            }
            else commands.SetGlobalVector("_DungeonVisibilityLandscape",new Vector4(0,0,LandscapeHorizon(grid,art),1));
        }
        private readonly int scenerySeed;
        private readonly bool concealLocalTerrain;
        private int daylightLevel = -1;
        private DungeonPrecipitationView precipitation;
        private Color seasonSkyTint = Color.white;
        internal void ShowWeather(DungeonStory.World.Environment.WeatherReading weather, Camera camera, float speed,
            DungeonWaterView water = null, float simulatedSeconds = -1f, float snowCoverageOverride = -1f)
        {
            if (art.NativePixelsPerCell > 0 && camera != null)
            {
                camera.backgroundColor = art.SkyColor * Color.Lerp(art.NightBackdropTint, seasonSkyTint, Mathf.Max(0, daylightLevel) * .01f);
                backdropCoverage?.Show(camera);
            }
            float snowCov = snowCoverageOverride >= 0f ? snowCoverageOverride : (water?.BackdropSnowCoverage ?? 0);
            backdropCoverage?.SetSnowCoverage(snowCov);
            precipitation.Show(weather, camera, speed, water, simulatedSeconds);
        }
        internal void ShowDaylight(float daylight, Color? skyTint = null)
        {
            var nextTint = skyTint ?? Color.white;
            int level = Mathf.RoundToInt(Mathf.Clamp01(daylight) * 100);
            if (daylightLevel == level && seasonSkyTint == nextTint) return;
            daylightLevel = level;
            seasonSkyTint = nextTint;
            var color = Color.Lerp(art.NightBackdropTint, seasonSkyTint, level * .01f);
            foreach (var renderer in backdropRenderers) renderer.color = color;
            backdropCoverage?.SetTint(color);
            for (int i = 0; i < backdropMaterials.Count; i++)
            {
                // Retain subtle minimum atmospheric separation (depth >= 0.30) on all backdrop layers behind the playable ground.
                float depth = 1f - 0.70f * (i / (float)Math.Max(1, art.BackdropCount - 1));
                float day = level * .01f;
                backdropMaterials[i].SetVector("_Haze", new Vector4(
                    art.Atmosphere.DistantHaze * depth * day,
                    Mathf.Lerp(1, art.Atmosphere.DistantSaturation, depth * day), 0, 0));
            }
        }
        private bool disposed;

        internal DungeonTerrainView(GameObject root, WorldGrid grid, GridCoordinates mapping, WorldSiteArtSO palette = null,
            ILiquidQuery liquid = null, int scenerySeed = 0, bool concealLocalTerrain=false)
        {
            this.grid = grid;
            this.liquid = liquid;
            this.scenerySeed = scenerySeed;
            this.concealLocalTerrain=concealLocalTerrain;
            art = WorldSiteArtSO.Resolve(palette);
            tileWidth = mapping.CellWidth;
            tileHeight = mapping.CellHeight / TilesPerFloor;
            AlignRoot(root.transform, mapping);
            if (!root.TryGetComponent<UnityEngine.Grid>(out var unityGrid)) unityGrid = root.AddComponent<UnityEngine.Grid>();
            unityGrid.cellSize = new Vector3(tileWidth, tileHeight, 0);
            terrain = Child(root.transform, "Dungeon Terrain");
            try
            {
                var lightingShader = Resources.Load<Shader>("LitTerrain");
                if (!lightingShader) throw new InvalidOperationException("Missing terrain lighting shader.");
                terrainMaterial = new Material(lightingShader) { name = "Dungeon surfaces" };
                floorMaterial = new Material(lightingShader) { name = "Continuous horizontal surfaces" };
                floorMaterial.SetFloat("_HorizontalSurface", 1);
                earthMaterial = new Material(lightingShader) { name = "Continuous earth depth" };
                earthMaterial.SetFloat("_EarthSurface", 1);
                caves = Map("Excavated earth", 0);
                naturalRock = Map("Natural rock", 1);
                naturalRock.GetComponent<TilemapRenderer>().sharedMaterial = earthMaterial;
                waterBanks = Map("Water banks", 13);
                waterBanks.GetComponent<TilemapRenderer>().sharedMaterial = earthMaterial;
                earthBackdrop = Map("Outside earth", 1);
                earthBackdrop.GetComponent<TilemapRenderer>().sharedMaterial = earthMaterial;
                caveEdges = Map("Earth cut faces", 1);
                caveFloors = Map("Cave walking surfaces", 2);
                caveFloors.GetComponent<TilemapRenderer>().sharedMaterial = floorMaterial;
                building = new DungeonBuildingBoundaryView(grid, art, tileWidth, tileHeight, Map, floorMaterial,
                    edge => precipitation?.InvalidateBoundary(edge));
                caveTerrain = new DungeonCaveTerrainView(grid, art, liquid, tileWidth, tileHeight,
                    caves, caveEdges, caveFloors, naturalRock, waterBanks, scenerySeed);
                float backdropPixelsPerCell = BuildBackdrop();
                BuildSoil();
                building.ReadBoundaries();
                for (int y = 0; y < grid.Height; y++)
                for (int x = 0; x < grid.Width; x++) caveTerrain.DrawCave(new CellCoord(x, y));
                slopeCutouts = new SlopedTerrainCutouts(tileWidth, tileHeight, art.FloorWalkOffset,
                    building.Ground, naturalRock, caveFloors, caveEdges);
                precipitation = new DungeonPrecipitationView(terrain.transform, grid, mapping, art, backdropPixelsPerCell);
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        private static void AlignRoot(Transform root, GridCoordinates mapping)
        {
            var world = mapping.CellToWorld * Matrix4x4.Scale(new Vector3(1 / mapping.CellWidth, 1 / mapping.CellHeight, 1));
            var local = root.parent ? root.parent.worldToLocalMatrix * world : world;
            // A rotated grid under an independently scaled parent can require local shear.
            // Keep its world TRS directly in that case. The caller owns the root's lifetime.
            if (root.parent && !Orthogonal(local))
            {
                root.SetParent(null, false);
                local = world;
            }
            Vector3 x = local.GetColumn(0), y = local.GetColumn(1), z = local.GetColumn(2);
            float zScale = z.magnitude;
            if (Vector3.Dot(Vector3.Cross(x, y), z) < 0) { z = -z; zScale = -zScale; }
            root.localPosition = local.GetColumn(3);
            root.localRotation = Quaternion.LookRotation(z, y);
            root.localScale = new Vector3(x.magnitude, y.magnitude, zScale);
        }

        private static bool Orthogonal(Matrix4x4 m)
        {
            Vector3 x = ((Vector3)m.GetColumn(0)).normalized;
            Vector3 y = ((Vector3)m.GetColumn(1)).normalized;
            Vector3 z = ((Vector3)m.GetColumn(2)).normalized;
            return Math.Abs(Vector3.Dot(x, y)) < .00001f && Math.Abs(Vector3.Dot(x, z)) < .00001f &&
                Math.Abs(Vector3.Dot(y, z)) < .00001f;
        }

        internal void RefreshCells(HashSet<CellCoord> cells)
        {
            slopeCutouts?.Restore();
            foreach (var cell in cells)
            {
                caveTerrain.DrawCave(cell);
                building.RefreshSlopeBacking(cell);
                caveTerrain.DrawCave(new CellCoord(cell.X - 1, cell.Y));
                caveTerrain.DrawCave(new CellCoord(cell.X + 1, cell.Y));
                caveTerrain.DrawCave(new CellCoord(cell.X, cell.Y - 1));
                caveTerrain.DrawCave(new CellCoord(cell.X, cell.Y + 1));
                caveTerrain.DrawCave(new CellCoord(cell.X - 1, cell.Y - 1));
                caveTerrain.DrawCave(new CellCoord(cell.X + 1, cell.Y - 1));
                caveTerrain.DrawCave(new CellCoord(cell.X - 1, cell.Y + 1));
                caveTerrain.DrawCave(new CellCoord(cell.X + 1, cell.Y + 1));
                building.UpdateBoundary(new BoundaryCoord(cell.X, cell.Y, BoundaryAxis.Horizontal));
                building.UpdateBoundary(new BoundaryCoord(cell.X, cell.Y + 1, BoundaryAxis.Horizontal));
                building.UpdateBoundary(new BoundaryCoord(cell.X, cell.Y, BoundaryAxis.Vertical));
                building.UpdateBoundary(new BoundaryCoord(cell.X + 1, cell.Y, BoundaryAxis.Vertical));
                building.MarkHallGroupsDirty(cell);
            }
            building.RefreshChangedHallGroups();
            slopeCutouts?.Apply();
        }

        internal void RefreshWetBanks()
        {
            if (liquid == null || bankLiquidRevision == liquid.Revision) return;
            nextWetBanks.Clear();
            var cells = liquid.OccupiedCells;
            for (int i = 0; i < cells.Count; i++)
            {
                var support = new CellCoord(cells[i].X, cells[i].Y - 1);
                if (grid.TryGetCell(support, out var data) && data.IsNaturalTerrain && data.Area == CellArea.Blocked &&
                    caveTerrain.SurfaceSubmerged(cells[i]))
                    nextWetBanks.Add(support);
            }
            if (!wetBanks.SetEquals(nextWetBanks))
            {
                slopeCutouts?.Restore();
                foreach (var cell in wetBanks) if (!nextWetBanks.Contains(cell)) caveTerrain.DrawCave(cell);
                foreach (var cell in nextWetBanks) if (!wetBanks.Contains(cell)) caveTerrain.DrawCave(cell);
                slopeCutouts?.Apply();
            }
            (wetBanks, nextWetBanks) = (nextWetBanks, wetBanks);
            bankLiquidRevision = liquid.Revision;
        }

        internal void RefreshBoundary(BoundaryCoord edge)
        {
            bool cutsChanged = edge.Axis == BoundaryAxis.Horizontal;
            if (cutsChanged) slopeCutouts?.Restore();
            building.UpdateBoundary(edge);
            building.RefreshChangedHallGroups();
            if (cutsChanged) slopeCutouts?.Apply();
        }

        internal void RefreshBoundaries(Dictionary<BoundaryCoord, CellBoundary> edges)
        {
            bool cutsChanged = false;
            foreach (var edge in edges.Keys) if (edge.Axis == BoundaryAxis.Horizontal) { cutsChanged = true; break; }
            if (cutsChanged) slopeCutouts?.Restore();
            foreach (var edge in edges) building.UpdateBoundary(edge.Key, edge.Value);
            building.RefreshChangedHallGroups();
            if (cutsChanged) slopeCutouts?.Apply();
        }

        internal bool TryPickDoor(Vector3 world, out BoundaryCoord edge) => building.TryPickDoor(world, out edge);

        internal void RefreshStairs(IEnumerable<TraversalLink> links) => building.RefreshStairs(links, slopeCutouts);

        private void BuildSoil()
        {
            if (art.NativePixelsPerCell > 0)
            {
                // Seeded coverage owns exterior ground. Do not cover its hills with a flat finite tile apron.
                if (art.BackdropTrees) return;
                var native = new List<TileChangeData>();
                for(int x=-grid.Width; x<2*grid.Width; x++)
                {
                    int surfaceCell = LandscapeSurface(Math.Clamp(x,0,grid.Width-1));
                    for(int depth=1;depth<=Math.Max(12,grid.Width);depth++)
                    {
                        int y=surfaceCell-depth;
                        if(x>=0&&x<grid.Width&&y>=0) continue;
                        var tile=depth==1?art.SurfaceAt(x):art.SoilAt(x,y);
                        native.Add(Change(new Vector3Int(x,y*TilesPerFloor,0),tile,TileTransform(tile,.5f,TilesPerFloor*.5f,1,TilesPerFloor)));
                    }
                }
                earthBackdrop.SetTiles(native.ToArray(),true);
                return;
            }
            int left = -grid.Width, right = 2 * grid.Width;
            var changes = new List<TileChangeData>();
            var surface = TileTransform(art.Surface, .5f, .5f, 1, 1);
            var soil = TileTransform(art.Soil, .5f, .5f, 1, 1);
            for (int x = left; x < right; x++)
            {
                int surfaceRow = LandscapeSurface(Math.Max(0, Math.Min(grid.Width - 1, x))) * TilesPerFloor;
                for (int depth = 1; depth <= 5; depth++)
                {
                    int y = surfaceRow - depth;
                    if (x >= 0 && x < grid.Width && y >= 0) continue;
                    changes.Add(Change(new Vector3Int(x, y, 0), depth == 1 ? art.Surface : art.Soil, depth == 1 ? surface : soil));
                }
                // Within the map, only the earth below its lowest logical row is implicit.
                if (surfaceRow > 0 && x >= 0 && x < grid.Width)
                    for (int y = -1; y >= -5; y--) changes.Add(Change(new Vector3Int(x, y, 0), art.Soil, soil));
            }
            earthBackdrop.SetTiles(changes.ToArray(), true);
        }

        private float BuildBackdrop()
        {
            var background = Child(terrain.transform, "Background").transform;
            var shader = Resources.Load<Shader>("DungeonBackdrop");
            if (!shader) throw new InvalidOperationException("Missing dungeon backdrop shader.");
            for (int i = 0; i < art.BackdropCount; i++)
            {
                var material = new Material(shader) { name = "Backdrop depth " + i };
                material.SetColor("_Sky", art.SkyColor.linear);
                backdropMaterials.Add(material);
            }
            if(art.NativePixelsPerCell>0)
            {
                // Surface geometry is shared with the surrounding landscape. Visibility still
                // masks underground cells; hiding terrain must not replace the edge height.
                var mapSurface=new int[grid.Width];
                var dryLand=new bool[grid.Width];
                for(int x=0;x<grid.Width;x++)
                {
                    mapSurface[x]=LandscapeSurface(x);
                    var surface=new CellCoord(x,mapSurface[x]);
                    dryLand[x]=grid.TryGetCell(surface,out var cell) && cell.Area==CellArea.Exterior &&
                        (liquid==null || liquid.DepthAt(surface)<=.08);
                }
                backdropCoverage = new BackdropCoverageView(background, art, backdropMaterials, tileWidth, tileHeight * TilesPerFloor,
                    LandscapeHorizon(grid, art) * TilesPerFloor * tileHeight, grid.Width * tileWidth * .5f, scenerySeed, grid.Width,mapSurface,dryLand);
                return art.NativePixelsPerCell;
            }
            float height = grid.Height * TilesPerFloor;
            float surfaceRow = LandscapeHorizon(grid,art) * TilesPerFloor;
            float backdropHeight = Math.Max(height * 1.5f + 6, (grid.Width + 4) * tileWidth / tileHeight * .9f);
            float groundHalfWidth = grid.Width * 1.5f;
            for (int i = 0; i < art.BackdropCount; i++)
            {
                var sprite = art.Backdrop(i);
                float width = backdropHeight * tileHeight / tileWidth * sprite.bounds.size.x / sprite.bounds.size.y;
                int repeats = Mathf.CeilToInt(grid.Width / (2 * width)) + 1;
                groundHalfWidth = Mathf.Max(groundHalfWidth, (repeats + .5f) * width);
                for (int k = -repeats; k <= repeats; k++)
                {
                    var view = MakeSprite(background, sprite.name, sprite, new Vector2(grid.Width * .5f + k * width, height * .5f + surfaceRow),
                        width, backdropHeight, -100 + i);
                    view.sharedMaterial = backdropMaterials[i]; backdropRenderers.Add(view);
                }
            }
            MakeSprite(background, "Subsoil", art.Soil.sprite,
                new Vector2(grid.Width * .5f, -1 - backdropHeight * .5f),
                groundHalfWidth * 2, backdropHeight, -1);
            if (surfaceRow > 0)
            {
                float outsideWidth = groundHalfWidth - grid.Width * .5f;
                MakeSprite(background, "Left earth", art.Soil.sprite,
                    new Vector2(-outsideWidth * .5f, surfaceRow * .5f - 1), outsideWidth, surfaceRow, -1);
                MakeSprite(background, "Right earth", art.Soil.sprite,
                    new Vector2(grid.Width + outsideWidth * .5f, surfaceRow * .5f - 1), outsideWidth, surfaceRow, -1);
            }
            return art.Backdrop(art.BackdropCount-1).rect.height / (backdropHeight * tileHeight / tileWidth);
        }

        private int LandscapeSurface(int x) => LandscapeSurface(grid, art, x);
        // An elevated map edge must not raise the entire forest and bury the lower dry ground.
        internal static int LandscapeHorizon(WorldGrid grid, WorldSiteArtSO art) =>
            Math.Min(LandscapeSurface(grid,art,0),LandscapeSurface(grid,art,grid.Width-1));
        internal static int LandscapeSurface(WorldGrid grid, WorldSiteArtSO art, int x) =>
            NaturalSurface(grid, x) ?? art.LandscapeSurfaceRow;

        internal static int? NaturalSurface(WorldGrid grid, int x)
        {
            for (int y = grid.Height - 1; y >= 0; y--)
                if (grid.TryGetCell(new CellCoord(x, y), out var cell) && cell.IsNaturalTerrain && cell.Area == CellArea.Blocked)
                    return y + 1;
            return null;
        }

        private Tilemap Map(string name, int order, int chunkCells = 64,
            TilemapRenderer.Mode mode = TilemapRenderer.Mode.SRPBatch)
        {
            var obj = Child(terrain.transform, name);
            var map = obj.AddComponent<Tilemap>();
            map.tileAnchor = Vector3.zero;
            var renderer = obj.AddComponent<TilemapRenderer>();
            // The shared URP sprite material can use SRP batching; ordinary Chunk mode cannot.
            // Doors retain their existing tile/standalone-renderer overlap ordering.
            renderer.mode = mode;
            // A logical floor spans three art rows. 64 logical cells reduce static draw
            // submissions while a fully occupied chunk stays below 65,536 quad vertices.
            var chunk = renderer.chunkSize;
            renderer.chunkSize = new Vector3Int(chunkCells, chunkCells * TilesPerFloor, chunk.z);
            renderer.sharedMaterial = terrainMaterial;
            renderer.sortingOrder = order;
            return map;
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            slopeCutouts?.Dispose();
            precipitation?.Dispose();
            backdropCoverage?.Dispose();
            foreach (var material in backdropMaterials) DestroyAsset(material);
            backdropMaterials.Clear();
            if (terrain) DestroyObject(terrain);
            building?.Dispose();
            caveTerrain?.Dispose();
            DestroyAsset(terrainMaterial); DestroyAsset(earthMaterial); DestroyAsset(floorMaterial);
        }

        private Matrix4x4 TileTransform(Tile tile, float x, float y, float width, float height) =>
            DungeonTerrainSprites.TileTransform(tile, x, y, width, height, tileWidth, tileHeight);

        internal SpriteRenderer MakeSprite(Transform parent, string name, Sprite sprite, Vector2 center,
            float width, float height, int order) =>
            DungeonTerrainSprites.MakeSprite(parent, name, sprite, center, width, height, order, tileWidth, tileHeight, art.Material);

    }
}
