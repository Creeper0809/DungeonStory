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
    // Owns authored building geometry, its cached pixel slices, and door presentation.
    internal sealed class DungeonBuildingBoundaryView : IDisposable
    {
        private readonly Matrix4x4 floorTransform, roofTransform, wallTransform;
        private readonly Matrix4x4 closedDoorTransform, openDoorTransform;
        private readonly Vector2 doorOverlapSize;
        private readonly int doorNeighbourColumns;
        private readonly Dictionary<int, DoorDisplay> doorDisplays = new();
        private readonly struct DoorDisplay
        {
            internal readonly Matrix4x4 Closed, Open;
            internal readonly Rect Bounds;
            internal readonly float HeightScale, WallTop;
            internal DoorDisplay(Matrix4x4 closed, Matrix4x4 open, Rect bounds, float heightScale, float wallTop)
            { Closed = closed; Open = open; Bounds = bounds; HeightScale = heightScale; WallTop = wallTop; }
        }
        private int DoorNeighbourRows => Math.Min(grid.Height, Mathf.CeilToInt(
            doorOverlapSize.y / (tileHeight * TilesPerFloor) *
            Math.Max(1, grid.OpeningHeightUpperBound / (float)CellBoundary.DoorOpeningHeightCells)));
        private Tile doorTile;
        // Closed slabs cover actors; open doors fold onto the rear wall behind actors.
        // Terrain follows the grid normal; symbol meshes reverse that normal toward the camera.
        private const float DoorDepth=-.34f;
        private const float OpenDoorDepth=-.10f;
        private readonly Material doorMaterial, openDoorMaterial;
        private readonly Material wallMaterial;
        private Tile openDoorTile;
        private Tile wallFoot;
        private readonly HashSet<BoundaryCoord> stairOpenings = new();
        private const int AuthoredStairColumns = 3;
        private readonly Dictionary<Rect, Tile> stairSlices = new();
        private Tile floorLeft, floorRight, floorLip;
        private readonly Dictionary<Rect, Tile> surfaceEndSlices = new();
        private readonly Dictionary<Rect, Tile> roofShingleSlices = new();
        private readonly Tilemap stairRims;
        private readonly Tilemap roofShingles;
        private readonly Tile roofShingleTile;
        private readonly Material roofShingleMaterial;
        private Matrix4x4 wallFootTransform;
        private readonly Dictionary<Rect, Tile> wallEnds = new();
        private readonly Dictionary<(Sprite Sprite, int Left, int Right, int Bottom), (Tile Left, Tile Right)> doorCaps = new();
        private readonly Dictionary<(Sprite Column, int Span, int Row, int Height), Tile> croppedHalls = new();
        private readonly Dictionary<CellCoord, List<Vector3Int>> extraHallTiles = new();
        private readonly HashSet<CellCoord> dirtyHallGroups = new();

        private readonly Material wallpaperMaterial;
        private const int TilesPerFloor = DungeonTerrainView.TilesPerFloor;
        private readonly WorldGrid grid;
        private readonly WorldSiteArtSO art;
        private readonly float tileWidth, tileHeight;
        private readonly Tilemap hallway, ground, walls, stairs, slopeStairs, slopeBacking, doorMap, openDoorMap;
        private readonly DungeonOpenStairView openStairs;
        private readonly HashSet<CellCoord> slopeBackingCells = new();
        private readonly Dictionary<BoundaryCoord, SpriteRenderer> doors = new();
        private readonly Action<BoundaryCoord> invalidateBoundary;
        internal Tilemap Ground => ground;
        internal DungeonBuildingBoundaryView(WorldGrid grid, WorldSiteArtSO art, float tileWidth, float tileHeight,
            Func<string, int, int, TilemapRenderer.Mode, Tilemap> map, Material floorMaterial, Action<BoundaryCoord> invalidateBoundary)
        {
            this.grid = grid; this.art = art; this.tileWidth = tileWidth; this.tileHeight = tileHeight;
            this.invalidateBoundary = invalidateBoundary;
            try
            {
                var lightingShader = Resources.Load<Shader>("LitTerrain");
                wallMaterial = new Material(lightingShader) { name = "Continuous wall faces" };
                wallMaterial.SetFloat("_WallSurface", 1);
                wallpaperMaterial = new Material(lightingShader) { name = "Recessed interior walls" };
                wallpaperMaterial.SetFloat("_SurfaceShade", art.WallpaperLightScale);
                wallpaperMaterial.SetFloat("_StencilRef", 1f);
                wallpaperMaterial.SetFloat("_StencilComp", (float)UnityEngine.Rendering.CompareFunction.NotEqual);
                hallway = map("Hallway", 0, 64, TilemapRenderer.Mode.SRPBatch);
                hallway.GetComponent<TilemapRenderer>().sharedMaterial = wallpaperMaterial;
                hallway.transform.SetAsFirstSibling();
                ground = map("Ground", 3, 64, TilemapRenderer.Mode.SRPBatch);
                ground.GetComponent<TilemapRenderer>().sharedMaterial = floorMaterial;
                // Keep floor slabs in front of open stairs (-0.085f) and behind roof shingles (-0.089f) and walls (-0.09f).
                ground.transform.localPosition = new Vector3(0, 0, -0.088f);
                roofShingleMaterial = new Material(lightingShader) { name = "Pitched roof shingles" };
                roofShingleMaterial.SetFloat("_SurfaceShade", 1f);
                roofShingles = map("Roof shingles", 3, 64, TilemapRenderer.Mode.SRPBatch);
                roofShingles.GetComponent<TilemapRenderer>().sharedMaterial = roofShingleMaterial;
                // Behind structural walls (-0.09f) so stepped tower walls cut cleanly in front of lower roofs,
                // and in front of ground (-0.088f) so shingles cap the roof slab cleanly.
                roofShingles.transform.localPosition = new Vector3(0, 0, -0.089f);
                var shingleSprite = Resources.Load<Sprite>("RoofShingles");
                if (shingleSprite)
                {
                    roofShingleTile = ScriptableObject.CreateInstance<Tile>();
                    roofShingleTile.sprite = shingleSprite;
                }
                walls = map("Wall", 4, 64, TilemapRenderer.Mode.SRPBatch);
                walls.GetComponent<TilemapRenderer>().sharedMaterial = wallMaterial;
                // Keep structural walls in front of room-finish backwall panels (-0.075f) and behind furniture (-0.10f).
                walls.transform.localPosition = new Vector3(0, 0, -0.09f);
                stairs = map("BuildingBack", 2, 64, TilemapRenderer.Mode.SRPBatch);
                openStairs = new DungeonOpenStairView(stairs.transform.parent, art, tileWidth, tileHeight * TilesPerFloor);
                stairRims = map("Stair foreground rims", 9, 64, TilemapRenderer.Mode.SRPBatch);
                slopeStairs = map("Sloped stairs", 5, 64, TilemapRenderer.Mode.SRPBatch);
                slopeBacking = map("Slope cut backing", 0, 64, TilemapRenderer.Mode.SRPBatch);
                stairRims.transform.localPosition = new Vector3(0, 0, -.36f);
                doorMap = map("Doors", 8, 64, TilemapRenderer.Mode.Chunk);
                doorMaterial=new Material(Resources.Load<Shader>("LayeredCharacter")){name="Door depth cutout"};
                doorMaterial.SetFloat("_WallSurface", 1);
                // The slab is drawn below the logical floor by the authored cutaway thickness.
                doorMaterial.SetFloat("_LightCellOffsetY", art.SurfaceDepth * tileWidth / (tileHeight * TilesPerFloor));
                doorMap.GetComponent<TilemapRenderer>().sharedMaterial=doorMaterial;
                openDoorMap = map("Open doors", 8, 64, TilemapRenderer.Mode.Chunk);
                openDoorMaterial = new Material(doorMaterial) { name = "Open door room lighting" };
                // An unfolded leaf lies inside a room, rather than straddling a wall boundary.
                openDoorMaterial.SetFloat("_WallSurface", 2);
                openDoorMaterial.SetFloat("_WallHalfWidth", art.NativePixelsPerCell > 0
                    ? art.Wall.sprite.rect.width / art.NativePixelsPerCell * .5f : 0);
                openDoorMap.GetComponent<TilemapRenderer>().sharedMaterial = openDoorMaterial;
                doorTile = ScriptableObject.CreateInstance<Tile>();
                doorTile.sprite = art.Gate;
                openDoorTile = ScriptableObject.CreateInstance<Tile>(); openDoorTile.sprite = art.OpenGate;
                var sprite = art.Gate;
                float density = art.NativePixelsPerCell > 0 ? art.NativePixelsPerCell : sprite.rect.width;
                float scale = tileWidth * sprite.pixelsPerUnit / density;
                var foot = new Vector2(sprite.rect.width * .5f, sprite.rect.height * art.GateBottomPadding) - sprite.pivot;
                var offset = -(Vector3)(foot * (tileWidth / density));
                offset.y -= art.SurfaceDepth * tileWidth;
                offset.z = DoorDepth;
                var doorScale = new Vector3(scale, scale, 1);
                closedDoorTransform = Matrix4x4.TRS(offset, Quaternion.identity, doorScale);
                offset.z = OpenDoorDepth;
                openDoorTransform = Matrix4x4.TRS(offset, art.HasOpenGate ? Quaternion.identity : Quaternion.Euler(0, 70, 0), doorScale);
                var minimum = new Vector2(float.PositiveInfinity, float.PositiveInfinity);
                var maximum = new Vector2(float.NegativeInfinity, float.NegativeInfinity);
                for (int state = 0; state < 2; state++)
                {
                    var pose = state == 0 ? closedDoorTransform : openDoorTransform;
                    for (int corner = 0; corner < 4; corner++)
                    {
                        var bounds = (state == 0 ? art.Gate : art.OpenGate).bounds;
                        var point = pose.MultiplyPoint3x4(new Vector3(corner % 2 == 0 ? bounds.min.x : bounds.max.x,
                            corner < 2 ? bounds.min.y : bounds.max.y, 0));
                        minimum = Vector2.Min(minimum, point);
                        maximum = Vector2.Max(maximum, point);
                    }
                }
                doorOverlapSize = maximum - minimum;
                doorNeighbourColumns = Math.Min(grid.Width, Mathf.CeilToInt(doorOverlapSize.x / tileWidth));
                // The same six-pixel beam caps a floor or a roof. Adjacent beams share the same top plane.
                float squareHeight = tileWidth / tileHeight;
                floorTransform = roofTransform = TileTransform(art.Floor, .5f, -.5f * squareHeight, 1, squareHeight);
                wallTransform = TileTransform(art.Wall, 0, .5f, tileHeight / tileWidth, 1);
                if (art.NativePixelsPerCell > 0)
                {
                    float floorHeight = art.Floor.sprite.rect.height / art.NativePixelsPerCell * squareHeight;
                    float floorInset = art.FloorTopInset * squareHeight;
                    roofTransform = TileTransform(art.Floor,.5f,-floorHeight*.5f,1,floorHeight);
                    floorTransform = TileTransform(art.Floor,.5f,-floorInset-floorHeight*.5f,1,floorHeight);
                    wallTransform = TileTransform(art.Wall,0,TilesPerFloor*.5f,art.Wall.sprite.rect.width/art.NativePixelsPerCell,TilesPerFloor);
                    if (art.SurfaceDepthPixels > 0)
                    {
                        var footRect = art.Wall.sprite.rect;
                        int footPixels = Math.Min(Mathf.RoundToInt(footRect.height), art.SurfaceDepthPixels + art.FloorTopInsetPixels);
                        if (art.SurfaceDepthPixels > footRect.height)
                            throw new InvalidOperationException("Surface depth exceeds the wall artwork height.");
                        footRect.height = footPixels;
                        wallFoot = SliceTile(art.Wall, footRect);
                        float depth = (footPixels / art.NativePixelsPerCell) * squareHeight;
                        wallFootTransform = TileTransform(wallFoot, 0, -depth * .5f,
                            footRect.width / art.NativePixelsPerCell, depth);
                    }
                }
            }
            catch { Dispose(); throw; }
        }

        internal bool TryPickDoor(Vector3 world, out BoundaryCoord edge)
        {
            edge = default;
            if (doorMap == null) return false;
            var local = doorMap.transform.InverseTransformPoint(world);
            float best = float.PositiveInfinity;
            foreach (var entry in doors)
            {
                bool open = grid.GetBoundary(entry.Key).Kind == BoundaryKind.OpenDoor;
                var display = GetDoorDisplay(entry.Key);
                var pose = open ? display.Open : display.Closed;
                var sprite = open ? art.OpenGate : art.Gate;
                var relative = local - new Vector3(entry.Key.X*tileWidth, entry.Key.Y*tileHeight*TilesPerFloor, 0);
                var point = pose.inverse.MultiplyPoint3x4(relative);
                var bounds = sprite.bounds;
                if (point.y < bounds.min.y || point.y > bounds.max.y) continue;
                if (open ? point.x < bounds.min.x || point.x > bounds.max.x : Mathf.Abs(relative.x) > (art.NativePixelsPerCell > 0 ? art.Wall.sprite.rect.width / art.NativePixelsPerCell : 1) * tileWidth * .5f) continue;
                float distance = Mathf.Abs(relative.x);
                if (distance >= best) continue;
                best = distance; edge = entry.Key;
            }
            return best < float.PositiveInfinity;
        }

        // One foot-anchored transform supplies drawing, clipping, picking and overlap.
        // Height two preserves the original artwork transform exactly.
        private DoorDisplay GetDoorDisplay(BoundaryCoord edge)
        {
            int height = grid.GetBoundary(edge).OpeningHeight;
            if (doorDisplays.TryGetValue(height, out var display)) return display;
            var sprite = art.Gate;
            float density = art.NativePixelsPerCell > 0 ? art.NativePixelsPerCell : sprite.rect.width;
            float heightScale = height / (float)CellBoundary.DoorOpeningHeightCells;
            var adjust = Matrix4x4.Translate(Vector3.up * (art.SurfaceDepth * tileWidth * (heightScale - 1)))
                * Matrix4x4.Scale(new Vector3(1, heightScale, 1));
            var closed = adjust * closedDoorTransform;
            var open = adjust * openDoorTransform;
            var minimum = new Vector2(float.PositiveInfinity, float.PositiveInfinity);
            var maximum = new Vector2(float.NegativeInfinity, float.NegativeInfinity);
            for (int state = 0; state < 2; state++)
            {
                var pose = state == 0 ? closed : open;
                var bounds = (state == 0 ? art.Gate : art.OpenGate).bounds;
                for (int corner = 0; corner < 4; corner++)
                {
                    var point = pose.MultiplyPoint3x4(new Vector3(corner % 2 == 0 ? bounds.min.x : bounds.max.x,
                        corner < 2 ? bounds.min.y : bounds.max.y, 0));
                    minimum = Vector2.Min(minimum, point); maximum = Vector2.Max(maximum, point);
                }
            }
            float wallTop = (sprite.rect.height / density - art.SurfaceDepth
                + sprite.rect.height * (1 - art.GateBottomPadding) / density * (heightScale - 1)) * tileWidth / tileHeight;
            display = new DoorDisplay(closed, open, Rect.MinMaxRect(minimum.x, minimum.y, maximum.x, maximum.y), heightScale, wallTop);
            doorDisplays.Add(height, display);
            return display;
        }

        internal void ReadBoundaries()
        {
            // SolidBoundaries omits open doors. Visit the domain once and submit only authored geometry.
            var hallTiles = new List<TileChangeData>();
            var floorTiles = new List<TileChangeData>();
            for (int y = 0; y <= grid.Height; y++)
            {
                bool hasFloor = false;
                for (int x = 0; x < grid.Width; x++)
                {
                    var kind = grid.GetBoundary(new BoundaryCoord(x, y, BoundaryAxis.Horizontal)).Kind;
                    hasFloor |= HasHallBase(x, y);
                    if (kind == BoundaryKind.Open) continue;
                    if (!IsNaturalGroundEdge(x, y, kind)) DrawHorizontalSurface(x, y, floorTiles);
                }
                if (hasFloor)
                    for (int x = 0; x < grid.Width; x += art.WallpaperColumnCount)
                        DrawHallGroup(x, y, hallTiles);
            }
            for (int y = 0; y < grid.Height; y++)
            for (int x = 0; x <= grid.Width; x++)
            {
                var edge = new BoundaryCoord(x, y, BoundaryAxis.Vertical);
                var kind = grid.GetBoundary(edge).Kind;
                if (kind == BoundaryKind.Wall)
                {
                    DrawWall(edge);
                }
                else if (IsDoor(kind)) UpdateDoor(edge, kind);
                UpdateWallFoot(edge);
            }
            if (floorTiles.Count > 0) ground.SetTiles(floorTiles.ToArray(), true);
            if (hallTiles.Count > 0) hallway.SetTiles(hallTiles.ToArray(), true);
#if DUNGEONSTORY_GRID_RENDERED_QA
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_TERRAIN_AB") == "1")
            {
                float columnWidth = art.Hallway.sprite.rect.width;
                int singleColumnTiles = 0;
                foreach (var change in hallTiles)
                    singleColumnTiles += Mathf.RoundToInt(((Tile)change.tile).sprite.rect.width / columnWidth);
                Debug.Log($"Wallpaper tile geometry: {grid.Width}x{grid.Height}, single-column {singleColumnTiles}, submitted {hallTiles.Count}.");
            }
#endif
        }

        private bool IsAboveGroundRow(int y)
        {
            for (int x = 0; x < grid.Width; x++)
                if (grid.TryGetCell(new CellCoord(x, y), out var c) && c.Area == CellArea.Exterior) return true;
            return false;
        }

        // Adjacent authored atlas columns can share one quad while their floor and ceiling agree.
        private void DrawHallGroup(int start, int y, List<TileChangeData> initial)
        {
            bool aboveGround = IsAboveGroundRow(y);
            int end = Math.Min(grid.Width, start + art.WallpaperColumnCount);
            int anchor = start;
            int rows = HallRows(start, y, aboveGround);
            for (int x = start + 1; x < end; x++)
            {
                int nextRows = HallRows(x, y, aboveGround);
                if (nextRows == rows && (rows == 0 || art.CanJoinWallpaperColumns(x - 1, x, aboveGround))) continue;
                if (rows > 0) DrawHall(anchor, y, x - anchor, rows, initial, aboveGround);
                anchor = x;
                rows = nextRows;
            }
            if (rows > 0) DrawHall(anchor, y, end - anchor, rows, initial, aboveGround);
        }

        private int HallRows(int x, int y, bool aboveGround)
        {
            if (!HasHallBase(x, y)) return 0;
            float cellHeight = tileHeight * TilesPerFloor;
            var sprite = art.WallpaperColumn(x, aboveGround);
            float pixel = tileWidth / sprite.rect.width;
            int sourceRows = Mathf.RoundToInt(sprite.rect.height);
            int top = y;
            while (grid.TryGetCell(new CellCoord(x, top), out var data) &&
                data.Area == CellArea.Interior && data.Terrain == TerrainKind.Ground && !data.IsExcavated && !data.IsNaturalCavity)
            {
                top++;
                if (!IsOpenSurface(grid.GetBoundary(new BoundaryCoord(x, top, BoundaryAxis.Horizontal)).Kind)) break;
            }
            int rows = Mathf.RoundToInt((top - y) * cellHeight / pixel);
            // A sandbox column may have no upper boundary. Its floor gets one normal-height backdrop.
            if (top == grid.Height && IsOpenSurface(grid.GetBoundary(new BoundaryCoord(x, top, BoundaryAxis.Horizontal)).Kind))
                rows = Math.Min(rows, sourceRows);
            return rows;
        }

        private bool HasHallBase(int x, int y)
        {
            if (!grid.TryGetCell(new CellCoord(x, y), out var cell) ||
                cell.Area != CellArea.Interior || cell.Terrain != TerrainKind.Ground || cell.IsExcavated || cell.IsNaturalCavity) return false;
            var boundary=grid.GetBoundary(new BoundaryCoord(x,y,BoundaryAxis.Horizontal));
            return boundary.Kind==BoundaryKind.Floor||boundary.Kind==BoundaryKind.ClosedDoor;
        }

        private bool IsNaturalGroundEdge(int x, int y, BoundaryKind kind) => y == 0 && kind == BoundaryKind.Floor &&
            grid.TryGetCell(new CellCoord(x, y), out var cell) && cell.Area != CellArea.Interior;

        private void DrawHall(int x, int y, int span, int rows, List<TileChangeData> initial, bool aboveGround)
        {
            var col = art.WallpaperColumn(x, aboveGround);
            int sourceRows = Mathf.RoundToInt(col.rect.height);
            int floorDrop = art.FloorTopInset > 0
                ? Math.Min(sourceRows, Mathf.RoundToInt(art.FloorTopInset * col.rect.width))
                : 0;
            if (floorDrop > 0)
                PaintHall(x, y, span, -floorDrop, floorDrop, HallSlice(x, span, 0, floorDrop, aboveGround), initial, -1, aboveGround);
            if (rows == sourceRows)
            {
                PaintHall(x, y, span, 0, rows, HallSlice(x, span, 0, rows, aboveGround), initial, 0, aboveGround);
                return;
            }
            int lower = Math.Min(art.WallpaperBaseRows, (rows + 1) / 2);
            int upper = Math.Min(art.WallpaperCorniceRows, rows - lower);
            PaintHall(x, y, span, 0, lower, HallSlice(x, span, 0, lower, aboveGround), initial, 0, aboveGround);
            int painted = lower, section = 1;
            int bodyEnd = rows - upper;
            int bodyRows = sourceRows - art.WallpaperBaseRows - art.WallpaperCorniceRows;
            while (painted < bodyEnd)
            {
                int count = Math.Min(bodyRows, bodyEnd - painted);
                PaintHall(x, y, span, painted, count, HallSlice(x, span, art.WallpaperBaseRows, count, aboveGround), initial, section++, aboveGround);
                painted += count;
            }
            if (upper > 0)
                PaintHall(x, y, span, painted, upper, HallSlice(x, span, sourceRows - upper, upper, aboveGround), initial, section, aboveGround);
        }

        private void PaintHall(int x, int y, int span, int painted, int count, Tile tile, List<TileChangeData> initial, int section, bool aboveGround)
        {
            float pixel = tileWidth / art.WallpaperColumn(x, aboveGround).rect.width;
            float bottom = painted * pixel / tileHeight;
            int keyY = Mathf.FloorToInt(bottom);
            // Tall logical cells can contain several wallpaper sections in one subtile.
            // Cell depth is zero, so a unique slot preserves their common drawing plane.
            var key = new Vector3Int(x, y * TilesPerFloor + keyY, section);
            float height = count * pixel / tileHeight;
            var change = Change(key, tile, TileTransform(tile, span * .5f, bottom - keyY + height * .5f, span, height));
            if (initial != null) initial.Add(change);
            else hallway.SetTile(change, true);
            if (painted == 0) return;
            var cell = new CellCoord(x, y);
            if (!extraHallTiles.TryGetValue(cell, out var extra)) extraHallTiles.Add(cell, extra = new List<Vector3Int>());
            extra.Add(key);
        }

        private Tile HallSlice(int x, int span, int row, int height, bool aboveGround)
        {
            var source = art.WallpaperColumn(x, aboveGround);
            if (span == 1 && source == art.Hallway.sprite && row == 0 && height == source.rect.height) return art.Hallway;
            var key = (source, span, row, height);
            if (croppedHalls.TryGetValue(key, out var tile)) return tile;
            var rect = source.rect;
            rect.width *= span;
            rect.y += row;
            rect.height = height;
            var sprite = Sprite.Create(source.texture, rect, new Vector2(.5f, .5f), source.pixelsPerUnit, 0, SpriteMeshType.FullRect);
            sprite.name = source.name;
            tile = ScriptableObject.CreateInstance<Tile>();
            tile.sprite = sprite;
            tile.colliderType = Tile.ColliderType.None;
            croppedHalls.Add(key, tile);
            return tile;
        }

        private void ClearHall(int x, int y)
        {
            var cell = new CellCoord(x, y);
            if (extraHallTiles.Remove(cell, out var extra))
                foreach (var pos in extra) hallway.SetTile(pos, null);
            var key = new Vector3Int(x, y * TilesPerFloor, 0);
            if (hallway.HasTile(key)) hallway.SetTile(key, null);
        }

        internal void RefreshChangedHallGroups()
        {
            foreach (var anchor in dirtyHallGroups)
            {
                int end = Math.Min(grid.Width, anchor.X + art.WallpaperColumnCount);
                for (int x = anchor.X; x < end; x++) ClearHall(x, anchor.Y);
            }
            foreach (var anchor in dirtyHallGroups) DrawHallGroup(anchor.X, anchor.Y, null);
            dirtyHallGroups.Clear();
        }

        internal void UpdateBoundary(BoundaryCoord edge, CellBoundary? previous = null)
        {
            invalidateBoundary(edge);
            var current = grid.GetBoundary(edge);
            var kind = current.Kind;
            var pos = new Vector3Int(edge.X, edge.Y * TilesPerFloor, 0);
            if (edge.Axis == BoundaryAxis.Horizontal)
            {
                for (int x = edge.X-1; x <= edge.X+1; x++) DrawHorizontalSurface(x, edge.Y);
                if (stairOpenings.Contains(edge)) DrawStairOpening(edge);
                // A ceiling caps the full thickness of either adjoining wall.
                if (edge.Y > 0)
                    for (int x = edge.X; x <= edge.X + 1; x++)
                    {
                        DrawWall(new BoundaryCoord(x, edge.Y - 1, BoundaryAxis.Vertical));
                        for (int y = Math.Max(0, edge.Y - DoorNeighbourRows - 1); y < edge.Y; y++)
                        {
                            var doorway = new BoundaryCoord(x, y, BoundaryAxis.Vertical);
                            if (doors.ContainsKey(doorway)) DrawDoor(doorway, grid.GetBoundary(doorway).Kind);
                        }
                    }
                // A new or removed ceiling also changes the clearance of the floor directly below.
                int anchor = edge.X - edge.X % art.WallpaperColumnCount;
                dirtyHallGroups.Add(new CellCoord(anchor, edge.Y));
                for (int y = edge.Y - 1; y >= 0; y--)
                {
                    var lower = grid.GetBoundary(new BoundaryCoord(edge.X, y, BoundaryAxis.Horizontal)).Kind;
                    if (HasHallBase(edge.X, y)) dirtyHallGroups.Add(new CellCoord(anchor, y));
                    if (!IsOpenSurface(lower)) break;
                }
                return;
            }
            if (previous is CellBoundary before && before.OpeningHeight == current.OpeningHeight)
            {
                // Door poses share their opening, wall clipping and floor end caps.
                if (IsDoor(before.Kind) && IsDoor(kind))
                {
                    UpdateDoor(edge, kind);
                    return;
                }
                if (current.OpeningHeight == 0 && IsWallOrOpen(before.Kind) && IsWallOrOpen(kind))
                {
                    UpdateWallSegment(edge);
                    return;
                }
            }
            for (int row = 0; row < TilesPerFloor; row++)
            {
                var tile = pos + Vector3Int.up * row;
                if (walls.HasTile(tile)) walls.SetTile(tile, null);
            }
            UpdateDoor(edge, kind);
            for (int y = edge.Y; y <= edge.Y+1; y++)
                for (int x = edge.X-1; x <= edge.X; x++) DrawHorizontalSurface(x,y);
            for (int y = edge.Y; y < Math.Min(grid.Height, edge.Y + Math.Max(DoorNeighbourRows + 2,grid.OpeningHeightUpperBound)); y++)
            {
                var affected = new BoundaryCoord(edge.X, y, BoundaryAxis.Vertical);
                DrawWall(affected);
                UpdateWallFoot(affected);
            }
        }

        private static bool IsWallOrOpen(BoundaryKind kind) => kind == BoundaryKind.Wall || kind == BoundaryKind.Open;

        private void UpdateWallSegment(BoundaryCoord edge)
        {
            DrawWall(edge);
            UpdateWallFoot(edge);
            // A wall without a doorway affects only the foot of the next wall.
            if (edge.Y + 1 < grid.Height)
                UpdateWallFoot(new BoundaryCoord(edge.X, edge.Y + 1, BoundaryAxis.Vertical));
            if (art.NativePixelsPerCell <= 0) return;
            for (int y = edge.Y; y <= edge.Y + 1; y++)
            {
                bool left = HasDrawnSurface(edge.X - 1, y);
                bool right = HasDrawnSurface(edge.X, y);
                // Only an exposed slab end can gain or lose a wall cap here.
                if (left != right) DrawHorizontalSurface(left ? edge.X - 1 : edge.X, y);
            }
        }

        private static bool IsOpenSurface(BoundaryKind kind)=>kind==BoundaryKind.Open||kind==BoundaryKind.OpenDoor;
        private bool HasDrawnSurface(int x, int y)
        {
            if (x < 0 || x >= grid.Width || y < 0 || y > grid.Height) return false;
            var kind = grid.GetBoundary(new BoundaryCoord(x,y,BoundaryAxis.Horizontal)).Kind;
            return grid.GetBoundary(new BoundaryCoord(x,y,BoundaryAxis.Horizontal)).IsSolid && !IsNaturalGroundEdge(x,y,kind);
        }

        private bool SurfaceMeetsWall(int x, int y)
        {
            for (int row = y-1; row <= y; row++)
            {
                if (row < 0 || row >= grid.Height) continue;
                var kind = grid.GetBoundary(new BoundaryCoord(x,row,BoundaryAxis.Vertical)).Kind;
                if (kind == BoundaryKind.Wall || IsDoor(kind)) return true;
            }
            return false;
        }

        private void DrawHorizontalSurface(int x, int y, List<TileChangeData> pending = null)
        {
            if (x < 0 || x >= grid.Width || y < 0 || y > grid.Height) return;
            var key = new Vector3Int(x,y*TilesPerFloor,0);
            SubmitSurface(Change(key+new Vector3Int(0,0,1),null,Matrix4x4.identity),pending);
            SubmitSurface(Change(key+new Vector3Int(0,0,2),null,Matrix4x4.identity),pending);
            if (!HasDrawnSurface(x,y))
            {
                SubmitSurface(Change(key,null,Matrix4x4.identity),pending);
                ClearRoofShingles(key);
                return;
            }
            int halfWall = Mathf.RoundToInt(art.Wall.sprite.rect.width*.5f);
            int left = art.NativePixelsPerCell>0 && !HasDrawnSurface(x-1,y) && SurfaceMeetsWall(x,y) ? halfWall : 0;
            int right = art.NativePixelsPerCell>0 && !HasDrawnSurface(x+1,y) && SurfaceMeetsWall(x+1,y) ? halfWall : 0;
            bool isRoof = grid.GetBoundary(new BoundaryCoord(x, y, BoundaryAxis.Horizontal)).Kind == BoundaryKind.Roof;
            if (isRoof) DrawRoofShingles(key, left, right);
            else ClearRoofShingles(key);
            if (left+right == 0 || stairOpenings.Contains(new BoundaryCoord(x,y,BoundaryAxis.Horizontal)))
            { SubmitSurface(Change(key,art.Floor,isRoof ? roofTransform : floorTransform),pending); return; }
            var source = art.Floor.sprite.rect;
            int split = Mathf.FloorToInt(source.width*.5f), extension=left+right;
            float topInset = isRoof ? 0 : art.FloorTopInset * tileWidth / tileHeight;
            // Keep both authored end faces intact. Repeat a short central strip at native
            // pixel size so the slab covers the outer wall faces without stretching its art.
            DrawSurfacePiece(key,0,split,-left,topInset,pending);
            DrawSurfacePiece(key+new Vector3Int(0,0,1),Mathf.FloorToInt((source.width-extension)*.5f),extension,split-left,topInset,pending);
            DrawSurfacePiece(key+new Vector3Int(0,0,2),split,(int)source.width-split,split+right,topInset,pending);
        }

        private void DrawSurfacePiece(Vector3Int key, int sourceX, int width, int destinationX, float topInset, List<TileChangeData> pending)
        {
            var source=art.Floor.sprite.rect;
            var rect=new Rect(source.x+sourceX,source.y,width,source.height);
            if (!surfaceEndSlices.TryGetValue(rect,out var tile))
            { tile=SliceTile(art.Floor,rect);surfaceEndSlices.Add(rect,tile); }
            float height=source.height/art.NativePixelsPerCell*tileWidth/tileHeight;
            SubmitSurface(Change(key,tile,TileTransform(tile,(destinationX+width*.5f)/art.NativePixelsPerCell,
                -topInset-height*.5f,width/art.NativePixelsPerCell,height)),pending);
        }

        private void ClearRoofShingles(Vector3Int key)
        {
            if (!roofShingles) return;
            roofShingles.SetTile(key, null);
            roofShingles.SetTile(key + new Vector3Int(0, 0, 1), null);
            roofShingles.SetTile(key + new Vector3Int(0, 0, 2), null);
        }

        private void DrawRoofShingles(Vector3Int key, int left, int right)
        {
            ClearRoofShingles(key);
            if (!roofShingleTile || art.NativePixelsPerCell <= 0) return;
            var source = roofShingleTile.sprite.rect;
            float density = art.NativePixelsPerCell;
            float height = source.height / density * tileWidth / tileHeight;
            // Overlap top 8px of the roof slab cleanly so shingles crown the roof with exact +-halfWall alignment!
            float centerY = (source.height * 0.5f - 8f) / density * tileWidth / tileHeight;
            roofShingles.SetTile(Change(key, roofShingleTile,
                TileTransform(roofShingleTile, 0.5f, centerY, 1f, height)), true);
            if (left > 0)
            {
                var rect = new Rect(source.x, source.y, left, source.height);
                if (!roofShingleSlices.TryGetValue(rect, out var slice))
                    roofShingleSlices.Add(rect, slice = SliceTile(roofShingleTile, rect));
                roofShingles.SetTile(Change(key + new Vector3Int(0, 0, 1), slice,
                    TileTransform(slice, -left * 0.5f / density, centerY, left / density, height)), true);
            }
            if (right > 0)
            {
                var rect = new Rect(source.xMax - right, source.y, right, source.height);
                if (!roofShingleSlices.TryGetValue(rect, out var slice))
                    roofShingleSlices.Add(rect, slice = SliceTile(roofShingleTile, rect));
                roofShingles.SetTile(Change(key + new Vector3Int(0, 0, 2), slice,
                    TileTransform(slice, 1f + right * 0.5f / density, centerY, right / density, height)), true);
            }
        }

        private void SubmitSurface(TileChangeData tile, List<TileChangeData> pending)
        {
            if (pending != null) pending.Add(tile);
            else ground.SetTile(tile,true);
        }

        // A tall authored doorway replaces the wall imagery inside its bounds.
        // Collision and opening permissions remain with the logical boundary.
        private float WallBottomAboveDoors(BoundaryCoord edge)
        {
            float bottom = edge.Y * TilesPerFloor;
            if (art.NativePixelsPerCell <= 0) return bottom;
            for (int below = 1; below <= Math.Min(edge.Y, Math.Max(DoorNeighbourRows + 1,grid.OpeningHeightUpperBound)); below++)
            {
                var lower=grid.GetBoundary(new BoundaryCoord(edge.X,edge.Y-below,BoundaryAxis.Vertical));
                if (IsDoor(lower.Kind))
                    bottom = Math.Max(bottom, (edge.Y - below) * TilesPerFloor +
                        GetDoorDisplay(new BoundaryCoord(edge.X, edge.Y - below, BoundaryAxis.Vertical)).WallTop);
                else if(lower.Kind==BoundaryKind.Open && lower.OpeningHeight>0)
                    bottom = Math.Max(bottom,(edge.Y-below+lower.OpeningHeight)*TilesPerFloor);
            }
            return bottom;
        }

        private void DrawWall(BoundaryCoord edge)
        {
            var key = new Vector3Int(edge.X, edge.Y * TilesPerFloor, 0);
            walls.SetTile(key + new Vector3Int(0, 0, 2), null);
            if (grid.GetBoundary(edge).Kind != BoundaryKind.Wall) { walls.SetTile(key, null); return; }
            if (art.NativePixelsPerCell <= 0)
            {
                for (int row = 0; row < TilesPerFloor; row++) walls.SetTile(Change(key + Vector3Int.up * row, art.Wall, wallTransform), true);
                return;
            }
            float bottom = WallBottomAboveDoors(edge) - key.y;
            if (bottom >= TilesPerFloor) { walls.SetTile(key, null); return; }
            bool continuesAbove = edge.Y + 1 < grid.Height &&
                grid.GetBoundary(new BoundaryCoord(edge.X, edge.Y + 1, BoundaryAxis.Vertical)).Kind == BoundaryKind.Wall;
            float left = WallTopUnderSurface(edge.X - 1, edge.Y + 1);
            float right = WallTopUnderSurface(edge.X, edge.Y + 1);
            float top = continuesAbove ? Math.Max(left, right) : Math.Min(left, right);
            if (bottom <= 0 && top == TilesPerFloor)
            { walls.SetTile(Change(key, art.Wall, wallTransform), true); return; }
            // Keep stepped tower walls continuous when a lower roof abuts only one side;
            // trim freestanding corners cleanly under their roof end cap.
            DrawWallSlice(key, 0, 1, bottom, top);
        }

        private float WallTopUnderSurface(int column, int y)
        {
            if (column < 0 || column >= grid.Width || y > grid.Height) return TilesPerFloor;
            var kind = grid.GetBoundary(new BoundaryCoord(column, y, BoundaryAxis.Horizontal)).Kind;
            if ((kind != BoundaryKind.Floor && kind != BoundaryKind.Roof && kind != BoundaryKind.ClosedDoor) || IsNaturalGroundEdge(column, y, kind)) return TilesPerFloor;
            return Mathf.Max(0, TilesPerFloor - art.Floor.sprite.rect.height / art.NativePixelsPerCell * tileWidth / tileHeight);
        }

        private void DrawWallSlice(Vector3Int key, float left, float right, float bottom, float top)
        {
            var source = art.Wall.sprite.rect;
            int x0 = Mathf.RoundToInt(source.width * left), x1 = Mathf.RoundToInt(source.width * right);
            int y0 = Mathf.RoundToInt(source.height * bottom / TilesPerFloor), y1 = Mathf.RoundToInt(source.height * top / TilesPerFloor);
            if (x1 <= x0 || y1 <= y0) { walls.SetTile(key, null); return; }
            var rect = new Rect(source.x + x0, source.y + y0, x1 - x0, y1 - y0);
            if (!wallEnds.TryGetValue(rect, out var end))
            { end = SliceTile(art.Wall, rect); wallEnds.Add(rect, end); }
            // Source-pixel crop, with matching placement; never squeeze the remaining stones.
            float width = rect.width / art.NativePixelsPerCell;
            float height = rect.height / source.height * TilesPerFloor;
            walls.SetTile(Change(key, end, TileTransform(end,
                ((x0 + x1) * .5f - source.width * .5f) / art.NativePixelsPerCell,
                (y0 + y1) * .5f / source.height * TilesPerFloor, width, height)), true);
        }

        private void UpdateWallFoot(BoundaryCoord edge)
        {
            if (!wallFoot) return;
            var key = new Vector3Int(edge.X, edge.Y * TilesPerFloor, 1);
            bool end = grid.GetBoundary(edge).Kind == BoundaryKind.Wall &&
                WallBottomAboveDoors(edge) <= edge.Y * TilesPerFloor &&
                (edge.Y == 0 || grid.GetBoundary(new BoundaryCoord(edge.X, edge.Y - 1, BoundaryAxis.Vertical)).Kind != BoundaryKind.Wall);
            if (end) walls.SetTile(Change(key, wallFoot, wallFootTransform), true);
            else walls.SetTile(key, null);
        }

        private static bool IsDoor(BoundaryKind kind) => kind == BoundaryKind.OpenDoor || kind == BoundaryKind.ClosedDoor;
        private void UpdateDoor(BoundaryCoord edge, BoundaryKind kind)
        {
            if (edge.Axis!=BoundaryAxis.Vertical||!IsDoor(kind))
            {
                if (!doors.Remove(edge, out var oldDoor)) return;
                if (oldDoor) DestroyObject(oldDoor.gameObject);
                else
                {
                    var oldPos = new Vector3Int(edge.X, edge.Y * TilesPerFloor, 0);
                    doorMap.SetTile(oldPos, null);
                    openDoorMap.SetTile(oldPos, null);
                    doorMap.SetTile(oldPos + new Vector3Int(0,0,1), null);
                    openDoorMap.SetTile(oldPos + new Vector3Int(0,0,1), null);
                }
                RefreshDoorNeighbours(edge);
                return;
            }
            if (!doors.ContainsKey(edge))
            {
                doors.Add(edge, null);
                RefreshDoorNeighbours(edge);
            }
            else DrawDoor(edge, kind);
        }

        private bool DoorBoundsOverlap(BoundaryCoord a, BoundaryCoord b)
        {
            Rect Bounds(BoundaryCoord edge)
            {
                var bounds = GetDoorDisplay(edge).Bounds;
                bounds.position += new Vector2(edge.X * tileWidth, edge.Y * tileHeight * TilesPerFloor);
                return bounds;
            }
            return Bounds(a).Overlaps(Bounds(b));
        }

        private void RefreshDoorNeighbours(BoundaryCoord edge)
        {
            for (int y = -DoorNeighbourRows; y <= DoorNeighbourRows; y++)
            for (int x = -doorNeighbourColumns; x <= doorNeighbourColumns; x++)
            {
                var other = new BoundaryCoord(edge.X + x, edge.Y + y, BoundaryAxis.Vertical);
                if (doors.ContainsKey(other)) DrawDoor(other, grid.GetBoundary(other).Kind);
            }
        }

        private void DrawDoor(BoundaryCoord edge, BoundaryKind kind)
        {
            var display = GetDoorDisplay(edge);
            var pose = kind == BoundaryKind.OpenDoor ? display.Open : display.Closed;
            var appearance = DoorUnderSurfaces(edge, kind == BoundaryKind.OpenDoor ? openDoorTile : doorTile, out var rightAppearance);
            // Overlapping transparent sprites retain their original per-door sorting. Disjoint
            // doors share the tilemap's cached geometry and require no per-frame sprite submission.
            bool overlaps = false;
            for (int y = -DoorNeighbourRows; y <= DoorNeighbourRows && !overlaps; y++)
            for (int x = -doorNeighbourColumns; x <= doorNeighbourColumns; x++)
            {
                if (x == 0 && y == 0) continue;
                var other = new BoundaryCoord(edge.X + x, edge.Y + y, BoundaryAxis.Vertical);
                if (doors.ContainsKey(other) && DoorBoundsOverlap(edge, other)) { overlaps = true; break; }
            }
            var pos = new Vector3Int(edge.X, edge.Y * TilesPerFloor, 0);
            var door = doors[edge];
            if (!overlaps)
            {
                if (door) { DestroyObject(door.gameObject); doors[edge] = null; }
                var selectedMap = kind == BoundaryKind.OpenDoor ? openDoorMap : doorMap;
                var otherMap = kind == BoundaryKind.OpenDoor ? doorMap : openDoorMap;
                otherMap.SetTile(pos, null);
                otherMap.SetTile(pos + new Vector3Int(0,0,1), null);
                selectedMap.SetTile(Change(pos + new Vector3Int(0,0,1), rightAppearance,
                    pose), true);
                selectedMap.SetTile(Change(pos, appearance,
                    pose), true);
                return;
            }
            doorMap.SetTile(pos, null);
            openDoorMap.SetTile(pos, null);
            doorMap.SetTile(pos + new Vector3Int(0,0,1), null);
            openDoorMap.SetTile(pos + new Vector3Int(0,0,1), null);
            if (!door)
            {
                var sprite = art.Gate;
                float density = art.NativePixelsPerCell > 0 ? art.NativePixelsPerCell : sprite.rect.width;
                float fullHeight = tileWidth * sprite.rect.height / density;
                float height = fullHeight / tileHeight;
                door = MakeSprite(doorMap.transform, "Door", sprite,
                    new Vector2(edge.X, edge.Y * TilesPerFloor), 1, height, 8);
                door.sharedMaterial=doorMaterial;
                doors[edge] = door;
            }
            door.sprite = appearance ? appearance.sprite : null;
            door.sharedMaterial = kind == BoundaryKind.OpenDoor ? openDoorMaterial : doorMaterial;
            door.transform.localPosition = new Vector3(edge.X * tileWidth, edge.Y * TilesPerFloor * tileHeight, 0)
                + pose.MultiplyPoint3x4(Vector3.zero);
            door.transform.localRotation = pose.rotation;
            door.transform.localScale = pose.lossyScale;
            var half = door.transform.Find("Ceiling slice");
            if (rightAppearance && !half)
            {
                var child = new GameObject("Ceiling slice", typeof(SpriteRenderer));
                child.transform.SetParent(door.transform, false); half = child.transform;
            }
            if (half)
            {
                var renderer = half.GetComponent<SpriteRenderer>();
                renderer.sprite = rightAppearance ? rightAppearance.sprite : null;
                renderer.sharedMaterial = door.sharedMaterial;
                renderer.sortingLayerID = door.sortingLayerID; renderer.sortingOrder = door.sortingOrder;
            }
        }

        private Tile DoorUnderSurfaces(BoundaryCoord edge, Tile original, out Tile rightTile)
        {
            rightTile = null;
            if (art.NativePixelsPerCell <= 0) return original;
            var source = original.sprite;
            float heightScale = GetDoorDisplay(edge).HeightScale;
            int width = Mathf.RoundToInt(source.rect.width), height = Mathf.RoundToInt(source.rect.height);
            int Top(int column)
            {
                int top = height;
                for (int y = edge.Y + 1; y <= Math.Min(grid.Height, edge.Y + DoorNeighbourRows + 1); y++)
                {
                    float cap = WallTopUnderSurface(column, y);
                    if (cap == TilesPerFloor) continue;
                    float local = ((y - edge.Y - 1) * TilesPerFloor + cap) * tileHeight / tileWidth;
                    top = Math.Min(top, Mathf.RoundToInt((local + art.SurfaceDepth) * art.NativePixelsPerCell / heightScale + height * art.GateBottomPadding));
                }
                return Mathf.Clamp(top, 0, height);
            }
            int left = Top(edge.X - 1), right = Top(edge.X);
            // On a split-level doorway (one side has no floor slab at edge.Y), trim the bottom 8px sill cutaway
            // so the yellow door baseplate never protrudes past the retaining stone wall below.
            bool splitLevel = HasDrawnSurface(edge.X - 1, edge.Y) != HasDrawnSurface(edge.X, edge.Y);
            int bottom = splitLevel ? Math.Min(8, Math.Max(0, height - 1)) : 0;
            if (left == height && right == height && bottom == 0) return original;
            var key = (source, left, right, bottom);
            if (!doorCaps.TryGetValue(key, out var pair))
            {
                Tile Slice(int x, int span, int top)
                {
                    int sliceH = top - bottom;
                    if (sliceH <= 0) return null;
                    var rect = new Rect(source.rect.x + x, source.rect.y + bottom, span, sliceH);
                    // Preserve the original pivot in each rectangle: no stretch or pixel resampling.
                    var pivot = new Vector2((source.pivot.x - x) / span, (source.pivot.y - bottom) / sliceH);
                    var sprite = Sprite.Create(source.texture, rect, pivot, source.pixelsPerUnit, 0, SpriteMeshType.FullRect);
                    sprite.name = source.name;
                    var tile = ScriptableObject.CreateInstance<Tile>(); tile.sprite = sprite; return tile;
                }
                int middle = Mathf.RoundToInt(source.pivot.x);
                pair = left == right ? (Slice(0, width, left), null)
                    : (Slice(0, middle, left), Slice(middle, width-middle, right));
                doorCaps.Add(key, pair);
            }
            rightTile = pair.Right;
            return pair.Left;
        }

        // Navigation owns links separately from grid boundary revisions. Call when its link revision changes.
        internal void RefreshStairs(IEnumerable<TraversalLink> links, SlopedTerrainCutouts slopeCutouts)
        {
            slopeCutouts.Restore();
            slopeCutouts.SetLinks(links);
            stairs.ClearAllTiles();
            slopeStairs.ClearAllTiles();
            slopeBacking.ClearAllTiles();
            slopeBackingCells.Clear();
            var old = new List<BoundaryCoord>(stairOpenings);
            stairOpenings.Clear(); stairRims.ClearAllTiles();
            foreach (var link in links)
            {
                if (link.IsSlope)
                {
                    if (!art.SlopedStair) throw new InvalidOperationException("Site art has no sloped stair tile.");
                    var lower = link.From.Y < link.To.Y ? link.From : link.To;
                    var upper = link.From.Y > link.To.Y ? link.From : link.To;
                    int x = Math.Min(lower.X, upper.X);
                    var key = new Vector3Int(x, lower.Y * TilesPerFloor, 1);
                    float density = art.NativePixelsPerCell > 0 ? art.NativePixelsPerCell : art.SlopedStair.sprite.pixelsPerUnit;
                    float height = art.SlopedStair.sprite.rect.height / density * tileWidth / tileHeight;
                    var transform = TileTransform(art.SlopedStair, 1, height * .5f - art.SlopedStairFootPixels / density * tileWidth / tileHeight + art.FloorWalkOffset * tileWidth / tileHeight,
                        upper.X > lower.X ? 1 : -1, height);
                    slopeStairs.SetTile(Change(key, art.SlopedStair, transform), true);
                    var support = new CellCoord(upper.X, upper.Y - 1);
                    slopeBackingCells.Add(support);
                    DrawSlopeBacking(support);
                    continue;
                }
                if (link.Kind != TraversalKind.Stairs) continue;
                // A 1-cell split-level step climbs beside a solid upper floor and doorway
                // rather than cutting a vertical floor hatch through the upper slab.
                if (Math.Abs(link.To.Y - link.From.Y) == 1 && Math.Abs(link.To.X - link.From.X) == 1) continue;
                for (int y = Math.Min(link.From.Y, link.To.Y) + 1; y <= Math.Max(link.From.Y, link.To.Y); y++)
                {
                    long start = (long)link.StairColumnAt(y) - (link.OpeningWidth - 1) / 2;
                    for (int x = (int)Math.Max(0, start); x < Math.Min(grid.Width, start + link.OpeningWidth); x++)
                        stairOpenings.Add(new BoundaryCoord(x,y,BoundaryAxis.Horizontal));
                }
            }
            openStairs.Rebuild(links);
            foreach (var edge in old) UpdateBoundary(edge);
            foreach (var edge in stairOpenings) UpdateBoundary(edge);
            RefreshChangedHallGroups();
            slopeCutouts.Apply();
        }

        private void DrawSlopeBacking(CellCoord support)
        {
            var key = new Vector3Int(support.X, support.Y * TilesPerFloor, 0);
            if (!grid.TryGetCell(support, out var cell) || !cell.IsNaturalTerrain || cell.Area != CellArea.Blocked)
            { slopeBacking.SetTile(key, null); return; }
            var scenery = art.UndergroundScenery;
            var tile = scenery && scenery.HasTerrain ? scenery.WallAt(support.X, support.Y) : art.SoilAt(support.X, support.Y);
            // The cut face reveals the same recessed cave wall as neighbouring open cells,
            // rather than the distant, rectangular underground earth backdrop.
            slopeBacking.SetTile(new TileChangeData(key, tile, art.SubsurfaceBackdropTint,
                TileTransform(tile, .5f, TilesPerFloor * .5f, 1, TilesPerFloor)), true);
        }

        private void DrawStairOpening(BoundaryCoord edge)
        {
            var key = new Vector3Int(edge.X, edge.Y * TilesPerFloor, 0);
            for (int i = 0; i < 3; i++) stairRims.SetTile(key + new Vector3Int(0, 0, i), null);
            if (grid.GetBoundary(edge).Kind != BoundaryKind.Floor) return;
            // Open wooden staircases render behind the native floor slab (sortingOrder 2 < ground 3),
            // so keep the lit floor continuous without unlit foreground stairRims overlapping adjoining walls.
            DrawHorizontalSurface(edge.X, edge.Y);
        }

        private void DrawStairLanding(CellCoord endpoint, bool lower, int openingWidth)
        {
            var key = new Vector3Int(endpoint.X, endpoint.Y * TilesPerFloor, 0);
            if (!lower && stairs.HasTile(key)) return;
            var footprint = art.StairLandingBounds(endpoint.X, endpoint.Y, tileWidth, tileHeight * TilesPerFloor, openingWidth);
            var source = art.StairLandingPixels(lower);
            float height = footprint.height * TilesPerFloor;
            if (openingWidth == AuthoredStairColumns)
            {
                if (!stairSlices.TryGetValue(source, out var original))
                    stairSlices.Add(source, original = SliceTile(art.Stair, source));
                stairs.SetTile(Change(key, original, TileTransform(original, .5f, height*.5f, footprint.width, height)), true);
                return;
            }
            // Keep the authored three-cell density: narrow stairs crop the centre,
            // wider stairs retain their end columns and repeat the centre column.
            int start = endpoint.X - (openingWidth - 1) / 2;
            for (int x = Math.Max(0, start); x < Math.Min((long)grid.Width, (long)start + openingWidth); x++)
            {
                int column = openingWidth == 1 ? 1 : x == start ? 0 : (long)x == (long)start + openingWidth - 1 ? 2 : 1;
                int left = Mathf.RoundToInt(source.width * column / AuthoredStairColumns), right = Mathf.RoundToInt(source.width * (column + 1) / AuthoredStairColumns);
                var pixels = new Rect(source.x + left, source.y, right - left, source.height);
                if (!stairSlices.TryGetValue(pixels, out var tile))
                    stairSlices.Add(pixels, tile = SliceTile(art.Stair, pixels));
                stairs.SetTile(Change(new Vector3Int(x, key.y, 0), tile, TileTransform(tile, .5f, height*.5f, 1, height)), true);
            }
        }

        internal void RefreshSlopeBacking(CellCoord cell)
        {
            if (slopeBackingCells.Contains(cell)) DrawSlopeBacking(cell);
        }

        internal void MarkHallGroupsDirty(CellCoord cell)
        {
            int anchor = cell.X - cell.X % art.WallpaperColumnCount;
            for (int y = 0; y < grid.Height; y++) dirtyHallGroups.Add(new CellCoord(anchor, y));
        }

        public void Dispose()
        {
            doors.Clear();
            doorDisplays.Clear();
            DestroySlice(wallFoot);
            foreach (var slice in stairSlices.Values) DestroySlice(slice);
            stairSlices.Clear();
            DestroySlice(floorLeft); DestroySlice(floorRight); DestroySlice(floorLip);
            foreach (var slice in surfaceEndSlices.Values) DestroySlice(slice);
            surfaceEndSlices.Clear();
            foreach (var slice in roofShingleSlices.Values) DestroySlice(slice);
            roofShingleSlices.Clear();
            DestroyAsset(roofShingleTile);
            DestroyAsset(roofShingleMaterial);
            foreach (var end in wallEnds.Values) DestroySlice(end);
            wallEnds.Clear();
            foreach (var cap in doorCaps.Values) { DestroySlice(cap.Left); DestroySlice(cap.Right); }
            doorCaps.Clear();
            DestroyAsset(doorTile); DestroyAsset(openDoorTile);
            openStairs?.Dispose();
            DestroyAsset(doorMaterial); DestroyAsset(openDoorMaterial);
            DestroyAsset(wallpaperMaterial); DestroyAsset(wallMaterial);
            foreach (var tile in croppedHalls.Values) DestroySlice(tile);
            croppedHalls.Clear();
        }

        private Matrix4x4 TileTransform(Tile tile, float x, float y, float width, float height) =>
            DungeonTerrainSprites.TileTransform(tile, x, y, width, height, tileWidth, tileHeight);

        private SpriteRenderer MakeSprite(Transform parent, string name, Sprite sprite, Vector2 center,
            float width, float height, int order) =>
            DungeonTerrainSprites.MakeSprite(parent, name, sprite, center, width, height, order, tileWidth, tileHeight, art.Material);

    }
}
