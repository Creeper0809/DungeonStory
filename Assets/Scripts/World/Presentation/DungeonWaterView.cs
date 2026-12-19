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
    // Reads committed liquid state. Animation and geometry never change water quantities.
    internal sealed class DungeonWaterView : IDisposable
    {
        private readonly ILiquidQuery liquid;
        private readonly ILiquidPollutionQuery pollution;
        private readonly int height;
        private readonly WorldGrid grid;
        private readonly ISurfacePrecipitationQuery snow;
        private readonly float snowPixelHeight;
        private readonly WorldSiteArtSO art;
        private readonly float offset, aspect, pixelWidth;
        private readonly GridCoordinates coordinates;
        private readonly GameObject root;
        private readonly Mesh mesh;
        private readonly Material material;
        private readonly Texture2D liquidColors;
        private readonly Dictionary<string, float> materialCoordinates = new(StringComparer.Ordinal);
        private readonly MeshRenderer renderer;
        private readonly DungeonSubsurfaceView subsurface;
        private readonly List<Vector3> vertices = new();
        private readonly List<Color32> colors = new();
        private readonly List<int> triangles = new();
        private readonly List<Vector4> uv = new(), banks = new();
        private readonly List<Vector2> materialUv = new();
        private readonly float[] surfaces, outdoorSurfaces;
        private readonly int[] surfaceVersions, outdoorRows;
        private int surfaceVersion;
        private readonly GameObject rippleRoot;
        private readonly Mesh rippleMesh;
        private readonly MeshRenderer rippleRenderer;
        private readonly List<Vector3> rippleVertices = new(384);
        private readonly List<Vector4> rippleUv = new(384), rippleData = new(384);
        private readonly List<Color32> rippleColors = new(384);
        private readonly List<int> rippleIndices = new(576);
        private struct Ripple { internal CellCoord Cell; internal float X, Surface, Born, Radius, Strength; }
        private readonly Ripple[] ripples = new Ripple[96];
        private int cursor, lastFrame = -1;
        private float clock, lastSimSeconds = -1f;
        private static readonly int ClockId = Shader.PropertyToID("_WaterClock"), PixelId = Shader.PropertyToID("_WaterPixel"),
            GlintId = Shader.PropertyToID("_WaterGlint"), StyleId = Shader.PropertyToID("_WaterStyle");
        private readonly int scenerySeed;
        private int snowEpisode;
        private bool hadVisibleSnow;
        private long revision = long.MinValue, snowRevision = long.MinValue, gridRevision = long.MinValue;
        private Matrix4x4 submittedTransform;
        internal float BackdropSnowCoverage { get; private set; }

        internal DungeonWaterView(Transform parent, WorldGrid grid, GridCoordinates coordinates, ILiquidQuery liquid,
            ISurfacePrecipitationQuery snow, WorldSiteArtSO art, int scenerySeed = 0)
        {
            this.liquid = liquid ?? throw new ArgumentNullException(nameof(liquid));
            pollution = liquid as ILiquidPollutionQuery;
            this.grid = grid ?? throw new ArgumentNullException(nameof(grid));
            this.art = art ?? throw new ArgumentNullException(nameof(art));
            this.scenerySeed = scenerySeed;
            int colorWidth = Math.Max(1, liquid.Materials.Count);
            if (colorWidth > SystemInfo.maxTextureSize) throw new InvalidOperationException("Liquid palette exceeds this graphics device's texture size.");
            var palette = new Color32[colorWidth * 2];
            for (int i = 0; i < liquid.Materials.Count; i++)
            {
                string kind = liquid.Materials[i].FluidKind;
                var surface = art.RequireLiquidSurface(kind);
                palette[i] = surface.shallow; palette[colorWidth + i] = surface.deep;
                materialCoordinates.Add(kind, (i + .5f) / colorWidth);
            }
            subsurface = new DungeonSubsurfaceView(parent, grid, coordinates, liquid, art);
            float artPixelsPerCell = art.NativePixelsPerCell > 0 ? art.NativePixelsPerCell : art.WallpaperColumn(0).rect.width;
            aspect = coordinates.CellWidth / coordinates.CellHeight; pixelWidth = 1 / artPixelsPerCell;
            offset = art.FloorWalkOffset * aspect;
            height = grid.Height; this.coordinates = coordinates; this.snow = snow;
            snowPixelHeight = coordinates.CellWidth / coordinates.CellHeight / artPixelsPerCell;
            var shader = Resources.Load<Shader>("DungeonWater");
            if (!shader) throw new InvalidOperationException("Missing DungeonWater shader.");
            material = new Material(shader) { name = "Terrain water" };
            liquidColors = new Texture2D(colorWidth, 2, TextureFormat.RGBA32, false, true)
                { name = "Liquid surface palette", filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
            liquidColors.SetPixels32(palette); liquidColors.Apply(false, true);
            material.SetTexture("_LiquidColors", liquidColors);
            root = new GameObject("Terrain water", typeof(MeshFilter), typeof(MeshRenderer)) { layer = parent.gameObject.layer };
            root.transform.SetParent(parent, false);
            mesh = new Mesh { name = "Committed terrain water", indexFormat = IndexFormat.UInt32 }; mesh.MarkDynamic();
            root.GetComponent<MeshFilter>().sharedMesh = mesh;
            renderer = root.GetComponent<MeshRenderer>(); renderer.sharedMaterial = material;
            renderer.sortingOrder = 12; renderer.shadowCastingMode = ShadowCastingMode.Off; renderer.receiveShadows = false;
            surfaces = new float[grid.CellCount]; surfaceVersions = new int[grid.CellCount];
            outdoorSurfaces = new float[grid.Width]; outdoorRows = new int[grid.Width];
            rippleRoot = new GameObject("Water contact ripples", typeof(MeshFilter), typeof(MeshRenderer)) { layer = parent.gameObject.layer };
            rippleRoot.transform.SetParent(parent, false);
            rippleMesh = new Mesh { name = "Bounded water contact ripples" }; rippleMesh.MarkDynamic();
            rippleRoot.GetComponent<MeshFilter>().sharedMesh = rippleMesh;
            rippleRenderer = rippleRoot.GetComponent<MeshRenderer>(); rippleRenderer.sharedMaterial = material;
            rippleRenderer.sortingOrder = 13; rippleRenderer.shadowCastingMode = ShadowCastingMode.Off; rippleRenderer.receiveShadows = false;
            rippleRenderer.enabled = false;
            material.SetVector(PixelId, new Vector4(pixelWidth, snowPixelHeight, aspect, 0));
            material.SetVector(StyleId, new Vector4(art.Water.DepthFade, art.Water.GlintStrength, offset, 0));
            material.SetVector("_WaterMotion", new Vector4(art.Water.WavePixels, art.Water.WaveSpeed, art.Water.CausticStrength, 0));
            Refresh();
        }

        internal void Refresh()
        {
            var transform = root.transform.worldToLocalMatrix * coordinates.CellToWorld;
            // Retained rain changes the precipitation query before it deposits a liquid unit.
            // Only visible snow/ice needs a geometry rebuild for the surface revision.
            long visibleSnowRevision = snow != null && (snow.SnowCells.Count != 0 || snow.IceCells.Count!=0) ? snow.Revision : 0;
            if (revision == liquid.Revision && snowRevision == visibleSnowRevision &&
                gridRevision == grid.Revision && transform == submittedTransform) return;
#if DUNGEONSTORY_GRID_RENDERED_QA
            using var cpu = new GridFrameTelemetry.CpuScope(GridFrameTelemetry.CpuPart.GridViewRebuild);
#endif
            vertices.Clear(); colors.Clear(); triangles.Clear(); uv.Clear(); banks.Clear(); materialUv.Clear();
            surfaceVersion++;
            Array.Fill(outdoorSurfaces, float.NegativeInfinity);
            var occupied = liquid.OccupiedCells;
            for (int i = 0; i < occupied.Count; i++)
            {
                var cell = occupied[i];
                int x = cell.X, y = cell.Y;
                float depth = liquid.DepthAt(cell);
                depth = Mathf.Clamp01(depth);
                float surface = SurfaceAt(cell);
                if (y + depth > outdoorSurfaces[x]) { outdoorSurfaces[x] = y + depth; outdoorRows[x] = y; }
                var edge = new Vector4(SolidBank(x - 1, y, new BoundaryCoord(x, y, BoundaryAxis.Vertical)) ? 1 : 0,
                    SolidBank(x + 1, y, new BoundaryCoord(x + 1, y, BoundaryAxis.Vertical)) ? 1 : 0,
                    SolidBank(x, y - 1, new BoundaryCoord(x, y, BoundaryAxis.Horizontal)) ? 1 : 0, x);
                double concentration = pollution?.PollutionConcentrationAt(cell) ?? 0;
                // Mass per water unit controls appearance continuously; it never changes water depth.
                float murk = (float)(concentration / (.1 + concentration)) * .90f;
                var tint = new Color(.43f, .30f, .10f, murk);
                Quad(x, y + offset, x + 1, y + depth + offset, tint, transform, surface + offset, 0, edge,
                    materialCoordinates[liquid.FluidAt(cell)]);
            }
            subsurface.Refresh(surfaces);
            AppendDryWaste(transform);
            AppendIce(transform);
            AppendSnow(transform);
            mesh.Clear(); mesh.SetVertices(vertices); mesh.SetColors(colors); mesh.SetUVs(0, uv); mesh.SetUVs(1, banks);
            mesh.SetUVs(2, materialUv); mesh.SetTriangles(triangles, 0, true);
            renderer.enabled = vertices.Count != 0;
            revision = liquid.Revision; snowRevision = visibleSnowRevision; gridRevision = grid.Revision; submittedTransform = transform;
        }

        private bool SolidBank(int x, int y, BoundaryCoord edge) => !grid.Contains(new CellCoord(x, y)) ||
            !grid.GetBoundary(edge).TransmitsLiquid || grid.TryGetCell(new CellCoord(x, y), out var cell) && cell.Area == CellArea.Blocked;

        private float SurfaceAt(CellCoord cell)
        {
            int index = cell.Y * grid.Width + cell.X;
            if (surfaceVersions[index] == surfaceVersion) return surfaces[index];
            int row = cell.Y;
            string kind = liquid.FluidAt(cell);
            float top;
            while (true)
            {
                int slot = row * grid.Width + cell.X;
                if (surfaceVersions[slot] == surfaceVersion) { top = surfaces[slot]; break; }
                float depth = Mathf.Clamp01(liquid.DepthAt(new CellCoord(cell.X, row)));
                if (depth < 1 || row + 1 == height || liquid.FluidAt(new CellCoord(cell.X, row + 1)) != kind ||
                    !grid.GetBoundary(new BoundaryCoord(cell.X, row + 1, BoundaryAxis.Horizontal)).TransmitsLiquid)
                { top = row + depth; break; }
                row++;
            }
            for (int y = cell.Y; y <= row; y++)
            { int slot = y * grid.Width + cell.X; surfaces[slot] = top; surfaceVersions[slot] = surfaceVersion; }
            return top;
        }

        // Rain uses this column cache after Refresh; the weather view still tests walls and roofs.
        internal bool TryRainSurface(float x, float roof, out float surface)
        {
            int column = Mathf.FloorToInt(x);
            surface = (uint)column < (uint)outdoorSurfaces.Length ? outdoorSurfaces[column] + offset : float.NegativeInfinity;
            // Occlusion is logical geometry; the floor-depth offset belongs only to rendering.
            return (uint)column < (uint)outdoorSurfaces.Length && outdoorSurfaces[column] > roof;
        }

        internal void RainImpact(float x)
        {
            int column = Mathf.FloorToInt(x);
            if ((uint)column >= (uint)outdoorRows.Length) return;
            AddRipple(new CellCoord(column, outdoorRows[column]), x, art.Water.RainRadius, .6f);
        }

        internal SurfaceDetailView SurfaceDetails { private get; set; }
        internal float SurfaceWetnessAt(CellCoord cell) => SurfaceDetails?.WetnessAt(cell) ?? 0;
        internal bool IsRainExposed(CellCoord cell) => SurfaceDetails?.IsRainExposed(cell) ?? false;
        internal float SwimmingSurface(CellCoord cell) => SurfaceAt(cell) + offset;

        internal CellCoord CastTarget(CellCoord edge, int direction)
        {
            // Stop at the far bank or a barrier, even if another pool is within casting range.
            string kind = liquid.FluidAt(edge);
            for (int reach = 1; reach < 4; reach++)
            {
                var next = new CellCoord(edge.X + direction, edge.Y);
                if (!grid.Contains(next) || liquid.DepthAt(next) <= .15f || liquid.FluidAt(next) != kind) break;
                var wall = grid.GetBoundary(new BoundaryCoord(Math.Max(next.X, edge.X), edge.Y, BoundaryAxis.Vertical));
                if (wall.IsSolid || !wall.TransmitsLiquid) break;
                edge = next;
            }
            return edge;
        }

        internal void FloatImpact(CellCoord cell, float x, float radiusScale, float strength) =>
            AddRipple(cell, x, art.Water.FootRadius * radiusScale, strength);
        internal float WaterFloorSurface(CellCoord cell)
        {
            int row = cell.Y;
            while (row > 0 &&
                   grid.GetBoundary(new BoundaryCoord(cell.X, row, BoundaryAxis.Horizontal)).TransmitsLiquid &&
                   grid.TryGetCell(new CellCoord(cell.X, row - 1), out var below) &&
                   below.Area != CellArea.Blocked)
            {
                row--;
            }
            // Water pixels clip at exact cell boundary `row` above solid bedrock (DungeonKnowledgeClip),
            // so clip submerged swimming bodies at the exact same `row` line (top of the brown floor plank).
            return row;
        }
        internal float BankSurface(CellCoord cell) => cell.Y +
            DungeonTerrainView.WalkingOffset(grid, art, cell.X, cell.Y) * aspect;
        internal void SwimContact(CellCoord cell, float x, float direction, bool strong)
        {
            x=Mathf.Clamp(x,cell.X+.025f,cell.X+.975f);
            AddRipple(cell,x,art.Water.FootRadius*(strong?1.8f:1.3f),strong?1.3f:.9f);
            SurfaceDetails?.SwimSplash(new Vector2(x,SwimmingSurface(cell)),direction,strong);
        }

        internal void Footstep(Vector2 foot, string actor = null, bool landing = false)
        {
            SurfaceDetails?.Footstep(foot, actor, landing);
            var cell = new CellCoord(Mathf.FloorToInt(foot.x), Mathf.FloorToInt(foot.y - offset + .03f));
            if (!grid.Contains(cell)) return;
            if (Mathf.Abs(foot.y - offset - cell.Y) > .08f) return;
            float depth = liquid.DepthAt(cell);
            if (depth <= 0 || depth > .6f) return;
            AddRipple(cell, foot.x, art.Water.FootRadius, landing?1.3f:1);
        }

        private void AddRipple(CellCoord cell, float x, float radius, float strength)
        {
            float depth = Mathf.Clamp01(liquid.DepthAt(cell));
            if (depth <= 0) return;
            ripples[cursor] = new Ripple { Cell = cell, X = x, Surface = cell.Y + depth + offset,
                Born = clock, Radius = radius, Strength = strength };
            cursor = (cursor + 1) % ripples.Length;
        }

        internal void Show(float daylight, float speed, float simulatedSeconds = -1f)
        {
            using var sample = WaterMarker.Auto();
            if (lastFrame != Time.frameCount)
            {
                if (speed > 0f) clock += Time.unscaledDeltaTime * Mathf.Min(speed, 1);
                else if (simulatedSeconds >= 0f && lastSimSeconds >= 0f && simulatedSeconds > lastSimSeconds)
                    clock += Mathf.Min(simulatedSeconds - lastSimSeconds, 0.25f);
                if (simulatedSeconds >= 0f) lastSimSeconds = simulatedSeconds;
                lastFrame = Time.frameCount;
            }
            material.SetFloat(ClockId, clock);
            subsurface.Show(clock, daylight);
            material.SetColor(GlintId, Color.Lerp(art.Water.MoonlightGlint, art.Water.DaylightGlint, daylight));
            rippleVertices.Clear(); rippleUv.Clear(); rippleData.Clear(); rippleColors.Clear(); rippleIndices.Clear();
            var transform = rippleRoot.transform.worldToLocalMatrix * coordinates.CellToWorld;
            for (int i = 0; i < ripples.Length; i++)
            {
                ref var r = ref ripples[i];
                float phase = (clock - r.Born) / art.Water.RippleLifetime;
                if (r.Strength <= 0 || phase >= 1) continue;
                float depth = Mathf.Clamp01(liquid.DepthAt(r.Cell));
                if (depth <= 0 || Mathf.Abs(r.Cell.Y + depth + offset - r.Surface) > snowPixelHeight * 2)
                { r.Strength = 0; continue; }
                float radius = r.Radius * (.25f + phase * .75f), ry = Mathf.Max(snowPixelHeight * 2, radius * .22f * aspect);
                float left = r.X - radius, right = r.X + radius;
                // Clip at actual same-height water, including boundaries inside the basin.
                if (!ConnectedSurface(r.Cell, -1, depth)) left = Mathf.Max(left, r.Cell.X);
                if (!ConnectedSurface(r.Cell, 1, depth)) right = Mathf.Min(right, r.Cell.X + 1);
                float bottom = Mathf.Max(r.Cell.Y + offset, r.Surface - ry * 2), top = r.Surface;
                int first = rippleVertices.Count;
                var data = new Vector4(r.X, r.Surface - ry, radius, ry);
                var tint = new Color(1, 1, 1, (1 - phase) * r.Strength);
                RippleVertex(left, bottom, r.Surface, data, tint, transform); RippleVertex(right, bottom, r.Surface, data, tint, transform);
                RippleVertex(right, top, r.Surface, data, tint, transform); RippleVertex(left, top, r.Surface, data, tint, transform);
                rippleIndices.Add(first); rippleIndices.Add(first + 1); rippleIndices.Add(first + 2);
                rippleIndices.Add(first); rippleIndices.Add(first + 2); rippleIndices.Add(first + 3);
            }
            if (rippleVertices.Count == 0) { rippleRenderer.enabled = false; return; }
            rippleMesh.Clear(); rippleMesh.SetVertices(rippleVertices); rippleMesh.SetColors(rippleColors);
            rippleMesh.SetUVs(0, rippleUv); rippleMesh.SetUVs(1, rippleData); rippleMesh.SetTriangles(rippleIndices, 0, true);
            rippleRenderer.enabled = true;
        }
        private void RippleVertex(float x, float y, float surface, Vector4 data, Color32 tint, Matrix4x4 transform)
        {
            rippleVertices.Add(transform.MultiplyPoint3x4(new Vector3(x, y, -.314f)));
            rippleUv.Add(new Vector4(x, y, surface, 2)); rippleData.Add(data); rippleColors.Add(tint);
        }
        private static readonly Unity.Profiling.ProfilerMarker WaterMarker = new("DungeonWater.Show");
        private bool ConnectedSurface(CellCoord cell, int direction, float depth)
        {
            var next = new CellCoord(cell.X + direction, cell.Y);
            return grid.Contains(next) && grid.GetBoundary(new BoundaryCoord(cell.X + (direction > 0 ? 1 : 0), cell.Y, BoundaryAxis.Vertical)).TransmitsLiquid &&
                liquid.DepthAt(next) > 0 && Mathf.Abs(liquid.DepthAt(next) - depth) <= snowPixelHeight * 2;
        }

        private void AppendDryWaste(Matrix4x4 transform)
        {
            if (pollution == null) return;
            var cells = pollution.PollutedCells;
            for (int i = 0; i < cells.Count; i++)
            {
                var cell = cells[i];
                if (liquid.UnitsAt(cell) != 0 || !grid.TryGetCell(cell, out var data) || data.Area == CellArea.Blocked) continue;
                double mass = pollution.PollutionMassAt(cell);
                if (mass <= 0) continue;
                float foot = BankSurface(cell);
                // A small stepped mound sits on the same support height used by walking figures.
                float center = cell.X + .5f;
                float px = pixelWidth, py = snowPixelHeight;
                float left = Mathf.Round((center - px * 6) / px) * px;
                float bottom = Mathf.Round(foot / py) * py;
                var shadow = new Color32(58, 40, 22, 240);
                var body = new Color32(99, 65, 29, 255);
                var light = new Color32(127, 87, 40, 255);
                Quad(left, bottom, left + px * 12, bottom + py * 2, shadow, transform);
                Quad(left + px, bottom + py, left + px * 11, bottom + py * 3, body, transform);
                Quad(left + px * 3, bottom + py * 3, left + px * 10, bottom + py * 4, body, transform);
                Quad(left + px * 5, bottom + py * 4, left + px * 8, bottom + py * 5, body, transform);
                Quad(left + px * 3, bottom + py * 2, left + px * 6, bottom + py * 3, light, transform);
            }
        }

        private void AppendIce(Matrix4x4 transform)
        {
            if (snow == null || snow.IceCells.Count == 0) return;
            var palette = art.RequireLiquidSurface(snow.FluidKind);
            Color shade = Color.Lerp(palette.shallow, art.Water.DaylightGlint, .55f); shade.a = 1;
            Color light = Color.Lerp(art.Water.DaylightGlint, Color.white, .4f); light.a = 1;
            var tint = new Color32(
                (byte)Mathf.RoundToInt(Mathf.Clamp01(shade.r) * 255),
                (byte)Mathf.RoundToInt(Mathf.Clamp01(shade.g) * 255),
                (byte)Mathf.RoundToInt(Mathf.Clamp01(shade.b) * 255),
                (byte)Mathf.RoundToInt(Mathf.Clamp01(light.r) * 255));
            foreach (var support in snow.IceCells)
            {
                if (!grid.TryGetCell(support, out var data) || data.Area == CellArea.Blocked) continue;
                float coverage = (float)snow.IceCoverageAt(support); if (coverage <= 0) continue;
                int row = support.Y;
                while (row + 1 < height && liquid.DepthAt(new CellCoord(support.X, row)) >= 1 &&
                    grid.GetBoundary(new BoundaryCoord(support.X, row + 1, BoundaryAxis.Horizontal)).TransmitsLiquid &&
                    grid.TryGetCell(new CellCoord(support.X, row + 1), out var above) && above.Area != CellArea.Blocked) row++;
                float bottom = Mathf.Round((row + Mathf.Clamp01(liquid.DepthAt(new CellCoord(support.X, row))) + offset) / snowPixelHeight) * snowPixelHeight;
                float width = Mathf.Clamp(Mathf.Ceil(coverage / pixelWidth) * pixelWidth, pixelWidth, 1);
                float left = Mathf.Round((support.X + (1 - width) * .5f) / pixelWidth) * pixelWidth;
                float right = Mathf.Min(support.X + 1, left + width);
                float iceHeight = snowPixelHeight * 4;
                // Single shader-driven 1x ice crust quad (kind = 4): 1px edge border, sunlit skim & diagonal sheen.
                Quad(left, bottom - snowPixelHeight, right, bottom + iceHeight - snowPixelHeight, tint, transform,
                    bottom, 4, new Vector4(left, right, bottom - snowPixelHeight, bottom + iceHeight - snowPixelHeight));
            }
        }
        private bool TrySnowColumnSurface(CellCoord support, out int row, out float bottom, out float ceiling, out float visible, out bool overLiquid)
        {
            row = support.Y; bottom = 0; ceiling = height; visible = 0; overLiquid = false;
            if (!grid.TryGetCell(support, out var data) || data.Area == CellArea.Blocked) return false;
            float thickness = snow.SnowDepthAt(support);
            if (!float.IsFinite(thickness) || thickness <= 0) return false;
            // Lift only through the same connected water column, respecting roofs and floors.
            while (row + 1 < height && liquid.DepthAt(new CellCoord(support.X, row)) >= 1 &&
                grid.GetBoundary(new BoundaryCoord(support.X, row + 1, BoundaryAxis.Horizontal)).TransmitsLiquid &&
                grid.TryGetCell(new CellCoord(support.X, row + 1), out var above) && above.Area != CellArea.Blocked)
                row++;
            float waterDepth = Mathf.Clamp01(liquid.DepthAt(new CellCoord(support.X, row)));
            overLiquid = waterDepth > snowPixelHeight * 4f;
            float baseOffset = waterDepth > 0
                ? offset
                : DungeonTerrainView.WalkingOffset(grid, art, support.X, row) * aspect;
            bottom = Mathf.Round((row + waterDepth + baseOffset) / snowPixelHeight) * snowPixelHeight;
            for (int y = row + 1; y < height; y++)
                if (!grid.GetBoundary(new BoundaryCoord(support.X, y, BoundaryAxis.Horizontal)).TransmitsLiquid ||
                    grid.TryGetCell(new CellCoord(support.X, y), out var upper) && upper.Area == CellArea.Blocked)
                { ceiling = y; break; }
            float top = Mathf.Min(ceiling, bottom + thickness);
            if (top <= bottom) return false;
            // Concave display thickness curve keeps light-to-medium snowfall readable as fluffy 1x drifts
            // while still growing continuously with real snow depth and clamping strictly below ceilings.
            float visualThickness = Mathf.Max(thickness, Mathf.Sqrt(thickness * .14f));
            visible = Mathf.Min(ceiling - bottom, Mathf.Max(snowPixelHeight * 3f, Mathf.Ceil(visualThickness / snowPixelHeight) * snowPixelHeight));
            return visible > 0;
        }
        private bool HasConnectedSnowNeighbor(CellCoord support, int row, float bottom, int direction)
        {
            int nx = support.X + direction;
            if (nx < 0 || nx >= grid.Width) return false;
            int wallX = direction > 0 ? support.X + 1 : support.X;
            if (!grid.GetBoundary(new BoundaryCoord(wallX, row, BoundaryAxis.Vertical)).TransmitsLiquid) return false;
            var neighbor = new CellCoord(nx, support.Y);
            if (TrySnowColumnSurface(neighbor, out _, out float nbBottom, out _, out _, out _) &&
                Mathf.Abs(nbBottom - bottom) <= snowPixelHeight * 2)
                return true;
            // Also check when neighbor snow sits directly on the lifted water/step row.
            if (row != support.Y)
            {
                var lifted = new CellCoord(nx, row);
                if (TrySnowColumnSurface(lifted, out _, out float liftedBottom, out _, out _, out _) &&
                    Mathf.Abs(liftedBottom - bottom) <= snowPixelHeight * 2)
                    return true;
            }
            return false;
        }
        private float SnowPatternSeed(int surfaceBand)
        {
            unchecked
            {
                uint h = (uint)scenerySeed;
                h ^= (uint)surfaceBand * 2654435761u;
                h ^= (uint)snowEpisode * 2246822519u;
                h ^= h >> 15; h *= 2246822519u;
                h ^= h >> 13; h *= 3266489917u;
                h ^= h >> 16;
                return (h & 0xFFFFu) * (512f / 65536f);
            }
        }
        private void AppendSnow(Matrix4x4 transform)
        {
            BackdropSnowCoverage = 0;
            if (snow == null) { hadVisibleSnow = false; return; }
            var cells = snow.SnowCells;
            if (cells.Count == 0) { hadVisibleSnow = false; return; }
            float coverageSum = 0;
            int coverageCount = 0;
            float fullCoverageDepth = snowPixelHeight * 6;
            var white = new Color32(255, 255, 255, 255);
            for (int i = 0; i < cells.Count; i++)
            {
                var support = cells[i];
                if (!TrySnowColumnSurface(support, out int row, out float bottom, out float ceiling, out float visible, out bool overLiquid))
                    continue;
                if (!hadVisibleSnow) { snowEpisode++; hadVisibleSnow = true; }
                coverageSum += Mathf.Clamp01(visible / fullCoverageDepth);
                coverageCount++;
                bool leftConn = HasConnectedSnowNeighbor(support, row, bottom, -1);
                bool rightConn = HasConnectedSnowNeighbor(support, row, bottom, 1);
                float connMask = (leftConn ? 1f : 0f) + (rightConn ? 2f : 0f);
                // Wavy scalloped snow eaves hang below dry/damp ground and roof fascias, never into open liquid ponds.
                float eaveMax = overLiquid ? 0f : Mathf.Clamp(visible * .85f + snowPixelHeight * 2f, snowPixelHeight * 4f, snowPixelHeight * 7f);
                float quadBottom = bottom - eaveMax - snowPixelHeight * 4f;
                float quadTop = Mathf.Min(ceiling, bottom + visible + snowPixelHeight * 6f);
                if (quadTop <= quadBottom) continue;
                float patternSeed = SnowPatternSeed(Mathf.RoundToInt(bottom));
                // Single shader-driven 1x snow quad per cell (kind = 3):
                // uv.z = baseline bottom; data = (cellX, visibleThickness, connMask, ceiling);
                // materialUv = (eaveMax, patternSeed).
                Quad(support.X, quadBottom, support.X + 1, quadTop, white, transform,
                    bottom, 3, new Vector4(support.X, visible, connMask, ceiling), eaveMax, patternSeed);
            }
            if (coverageCount > 0) BackdropSnowCoverage = Mathf.Clamp01(coverageSum / coverageCount);
            else hadVisibleSnow = false;
        }

        private void Quad(float left, float bottom, float right, float top, Color32 color, Matrix4x4 transform,
            float surface = 0, float kind = 1, Vector4 edge = default, float materialCoordinate = .5f, float materialExtra = 0)
        {
            // Liquid water (kind 0) and ice crust (kind 4) draw in front of standing characters (-0.144..-0.300)
            // so submerged legs & bodies visibly soak inside translucent water, while staying behind foreground frames (-0.317) & closed doors (-0.340).
            float z = (kind < .5f || kind > 3.5f) ? -.312f : 0f;
            int first = vertices.Count;
            vertices.Add(transform.MultiplyPoint3x4(new Vector3(left, bottom, z)));
            vertices.Add(transform.MultiplyPoint3x4(new Vector3(right, bottom, z)));
            vertices.Add(transform.MultiplyPoint3x4(new Vector3(right, top, z)));
            vertices.Add(transform.MultiplyPoint3x4(new Vector3(left, top, z)));
            uv.Add(new Vector4(left, bottom, surface, kind)); uv.Add(new Vector4(right, bottom, surface, kind));
            uv.Add(new Vector4(right, top, surface, kind)); uv.Add(new Vector4(left, top, surface, kind));
            for (int i = 0; i < 4; i++) banks.Add(edge);
            for (int i = 0; i < 4; i++) colors.Add(color);
            for (int i = 0; i < 4; i++) materialUv.Add(new Vector2(materialCoordinate, materialExtra));
            triangles.Add(first); triangles.Add(first + 1); triangles.Add(first + 2);
            triangles.Add(first); triangles.Add(first + 2); triangles.Add(first + 3);
        }

        public void Dispose()
        { subsurface.Dispose(); Destroy(root); Destroy(mesh); Destroy(rippleRoot); Destroy(rippleMesh); Destroy(material); Destroy(liquidColors); }
        private static void Destroy(UnityEngine.Object value)
        { if (Application.isPlaying) UnityEngine.Object.Destroy(value); else UnityEngine.Object.DestroyImmediate(value); }
    }
}
