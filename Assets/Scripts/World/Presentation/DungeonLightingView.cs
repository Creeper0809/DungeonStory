using System;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Spatial;
using Unity.Burst;
using UnityEngine;
using UnityEngine.Rendering;
using WorldGrid = DungeonStory.World.Spatial.Grid;

namespace DungeonStory.World.Presentation
{
    // A disposable projection of the published environment field; never advances light or owns sources.
    [BurstCompile]
    internal sealed class DungeonLightingView : IDisposable
    {
        private static readonly Unity.Profiling.ProfilerMarker BeginMarker = new("DungeonLighting.BeginCamera");
        private static readonly Unity.Profiling.ProfilerMarker FieldMarker = new("DungeonLighting.Field");
        private static readonly int Enabled = Shader.PropertyToID("_DungeonLightEnabled"),
            Field = Shader.PropertyToID("_DungeonLightField"), Mapping = Shader.PropertyToID("_DungeonWorldToCell"),
            Size = Shader.PropertyToID("_DungeonLightSize"), Dark = Shader.PropertyToID("_DungeonDarkTint"),
            Warm = Shader.PropertyToID("_DungeonWarmTint"), Outside = Shader.PropertyToID("_DungeonOutsideTint");
        private static readonly int SurfaceParams = Shader.PropertyToID("_DungeonSurfaceParams"),
            SurfaceMoon = Shader.PropertyToID("_DungeonSurfaceMoon"), SurfaceWarm = Shader.PropertyToID("_DungeonSurfaceWarm"),
            SurfaceTime = Shader.PropertyToID("_DungeonSurfaceTime");
        private readonly GridWorldBehaviour host;
        private readonly WorldGrid grid;
        private readonly EnvironmentSimulation environment;
        private readonly WorldSiteArtSO art;
        private readonly WorldSurfaceBloom bloom;
        private readonly DoorwayLightSpill doorwaySpill;
        private readonly FlameLightProjection flameLight;
        internal CelestialLightProjection Sky { get; }
        private readonly Matrix4x4 worldToCell;
        private readonly float actorLightLift;
        private readonly Texture2D texture;
        private readonly Texture2D terrainSurface;
        private readonly Texture2D directLight;
        private readonly Color[] directPixels;
        private long directRevision = -1;
        private readonly float[] surfaceHeights;
        private readonly bool[] dirtyColumns;
        private readonly Color32[] pixels;
        private readonly float[] warmA, warmB;
        private readonly int[] pendingCells;
        private readonly bool[] queuedCells;
        private int pendingCount;
        private long lightRevision = -1;
        private bool initialize = true;
        private double surfaceSeconds;
        private int surfaceFrame = -1;
        internal void InvalidateTerrain(GridChange change)
        {
            Sky.Invalidate(change);
            doorwaySpill.Invalidate(change);
            if (initialize) return;
            if (change.Kind == GridChangeKind.Cells)
                for (int i = 0; i < change.Cells.Count; i++) QueueCell(change.Cells[i].Cell.X, change.Cells[i].Cell.Y);
            else if (change.Kind == GridChangeKind.Boundary)
                for (int i = 0; i < change.Boundaries.Count; i++)
                {
                    var edge = change.Boundaries[i].Edge;
                    if (edge.Axis == BoundaryAxis.Vertical)
                    {
                        int span = Math.Max(1, grid.OpeningHeightUpperBound);
                        for (int dy = 0; dy < span; dy++)
                        {
                            QueueCell(edge.X, edge.Y + dy);
                            QueueCell(edge.X - 1, edge.Y + dy);
                        }
                    }
                    else
                    {
                        QueueCell(edge.X, edge.Y);
                        QueueCell(edge.X, edge.Y - 1);
                    }
                }
        }

        private void QueueCell(int x, int y)
        {
            if ((uint)x >= (uint)grid.Width || (uint)y >= (uint)grid.Height) return;
            int index = y * grid.Width + x;
            if (queuedCells[index]) return;
            queuedCells[index] = true; pendingCells[pendingCount++] = index;
        }

        internal DungeonLightingView(GridWorldBehaviour host, WorldGrid grid, EnvironmentSimulation environment,
            GridCoordinates mapping, WorldSiteArtSO art)
        {
            this.host = host; this.grid = grid; this.environment = environment; this.art = art;
            bloom = new WorldSurfaceBloom(host.WorldCamera, art.SurfaceLighting);
            Sky = new CelestialLightProjection(grid, art);
            flameLight = new FlameLightProjection(grid);
            worldToCell = mapping.CellToWorld.inverse;
            actorLightLift = -art.FloorWalkOffset * mapping.CellWidth / mapping.CellHeight;
            if (!environment.TryGetChannel(EnvironmentChannels.Light, out _))
                throw new InvalidOperationException("World lighting requires the light environment channel.");
            doorwaySpill = new DoorwayLightSpill(host.transform, grid, environment, mapping, art);
            texture = new Texture2D(grid.Width, grid.Height, TextureFormat.RGBA32, false, true)
                { name = "Published dungeon light", filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
            terrainSurface = new Texture2D(grid.Width, 1, TextureFormat.RFloat, false, true)
                { name = "Terrain surface heights", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            directLight = new Texture2D(grid.Width, grid.Height, TextureFormat.RGBAHalf, false, true)
                { name = "Direct lamp offsets", filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
            directPixels = new Color[grid.CellCount];
            surfaceHeights = new float[grid.Width]; dirtyColumns = new bool[grid.Width];
            pixels = new Color32[grid.CellCount];
            warmA = new float[grid.CellCount];
            warmB = new float[grid.CellCount];
            pendingCells = new int[grid.CellCount]; queuedCells = new bool[grid.CellCount];
            RenderPipelineManager.beginCameraRendering += BeginCamera;
            RenderPipelineManager.endCameraRendering += EndCamera;
        }

        private void BeginCamera(ScriptableRenderContext context, Camera camera)
        {
            using var timing = BeginMarker.Auto();
            if (host == null || camera != host.WorldCamera) return;
#if DUNGEONSTORY_GRID_RENDERED_QA
            using var cpu = new GridFrameTelemetry.CpuScope(GridFrameTelemetry.CpuPart.CameraLighting);
#endif
            Shader.SetGlobalFloat(Enabled, 0);
            if (!host.isActiveAndEnabled || !host.HomePresentationVisible) return;
            bloom.Begin();
            Sky.Refresh(host.World.Calendar, host.World.Weather.LightMultiplier, spreadSunlight: true);
            Sky.Bind();
            flameLight.Bind(host.World.Facilities);
            Refresh();
            BindDirectLight();
            Shader.SetGlobalTexture(Field, texture);
            Shader.SetGlobalTexture("_DungeonTerrainSurface", terrainSurface);
            Shader.SetGlobalFloat("_DungeonEarthShadeDepth", art.EarthShadeDepth);
            Shader.SetGlobalVector("_DungeonEarthContact", new Vector4(art.EarthContactShade, art.SurfaceDepth, art.NativePixelsPerCell, 0));
            Shader.SetGlobalMatrix(Mapping, worldToCell);
            Shader.SetGlobalFloat("_DungeonActorLightLift", actorLightLift);
            Shader.SetGlobalVector(Size, new Vector4(grid.Width, grid.Height, 1f / grid.Width, 1f / grid.Height));
            Shader.SetGlobalColor(Dark, art.UnlitSurfaceTint.linear);
            Shader.SetGlobalColor(Warm, art.InteriorLightTint.linear);
            float outdoor = host.World.Calendar.Enabled ? host.World.Calendar.OutdoorLight * host.World.Weather.LightMultiplier
                : host.EnvironmentInputs.OutdoorLight;
            Shader.SetGlobalColor(Outside, Color.Lerp(art.UnlitSurfaceTint.linear, Color.white, Mathf.Clamp01(outdoor / LightScale)));
            var surface = art.SurfaceLighting;
            if (surfaceFrame != Time.frameCount)
            {
                surfaceSeconds += Time.unscaledDeltaTime * Mathf.Min(host.SimulationSpeed, 1);
                surfaceFrame = Time.frameCount;
            }
            // Daylight is a continuous solar curve, not a binary day/night flag.
            // Moon rim fades in during twilight and is fully absent through daytime.
            float night = host.World.Calendar.Enabled
                ? 1 - Mathf.SmoothStep(0, 1, Mathf.Clamp01(host.World.Calendar.Daylight * 4)) : 0;
            doorwaySpill.Refresh(night, outdoor);
            float day = host.World.Calendar.Enabled ? Mathf.SmoothStep(0, 1, host.World.Calendar.Daylight) : 0;
            day *= Mathf.Clamp01(host.World.Weather.LightMultiplier);
            float horizon = Mathf.SmoothStep(0, 1, Mathf.Clamp01(Sky.Direction.y * 4));
            night *= horizon;
            Shader.SetGlobalVector("_DungeonDayLook", new Vector4(surface.DaylightWarmth * day,
                surface.DaylightContrast * day, day, surface.Enabled && surface.MetalStrength > 0 ? surface.MetalPeak : 0));
            Color sunlight = surface.SunTint.linear;
            Shader.SetGlobalVector("_DungeonSurfaceSun", new Vector4(sunlight.r, sunlight.g, sunlight.b,
                surface.Enabled ? surface.SunStrength * day : 0));
            Shader.SetGlobalVector(SurfaceParams, surface.Enabled ? new Vector4(
                surface.MoonStrength * night * Mathf.Clamp01(host.World.Weather.LightMultiplier),
                surface.LampStrength, surface.MetalStrength, 1 / surface.GlintSeconds) : Vector4.zero);
            Shader.SetGlobalColor(SurfaceMoon, surface.MoonTint.linear);
            Shader.SetGlobalColor(SurfaceWarm, surface.WarmTint.linear);
            // Bounded clock prevents precision loss in long sessions. Pause and repeated camera renders do not advance it.
            Shader.SetGlobalFloat(SurfaceTime, (float)(surfaceSeconds % (surface.GlintSeconds * 1024)));
            Shader.SetGlobalFloat(Enabled, 1);
        }

        private unsafe void Refresh()
        {
            using var timing = FieldMarker.Auto();
            long revision = environment.GetChannelRevision(EnvironmentChannels.Light);
            if (revision == lightRevision && pendingCount == 0 && !initialize) return;
            if (initialize || pendingCount > 0)
            {
                bool surfaceChanged = initialize;
                if (initialize) Array.Fill(dirtyColumns, true);
                else for (int i = 0; i < pendingCount; i++) dirtyColumns[pendingCells[i] % grid.Width] = true;
                for (int x = 0; x < grid.Width; x++)
                    if (dirtyColumns[x])
                    {
                        float height = DungeonTerrainView.LandscapeSurface(grid, art, x);
                        surfaceChanged |= surfaceHeights[x] != height;
                        surfaceHeights[x] = height; dirtyColumns[x] = false;
                    }
                if (surfaceChanged) { terrainSurface.SetPixelData(surfaceHeights, 0); terrainSurface.Apply(false, false); }
            }
            if (!environment.Query.TryGetCellValues(EnvironmentChannels.Light, out var levels) || levels.Length != pixels.Length)
                throw new InvalidOperationException("World lighting requires bulk light-field lookup.");
            bool fieldChanged = initialize;
            bool topologyChanged = initialize;
            if (initialize)
                for (int i = 0; i < pixels.Length; i++) UpdateTopology(i, levels[i]);
            else
            {
                for (int p = 0; p < pendingCount; p++)
                {
                    int i = pendingCells[p];
                    queuedCells[i] = false;
                    if (UpdateTopology(i, levels[i])) { fieldChanged = true; topologyChanged = true; }
                }
                if (revision != lightRevision)
                {
                    fixed (float* light = levels)
                    fixed (Color32* destination = pixels)
                        fieldChanged |= UpdateBrightness(light, destination, pixels.Length) != 0;
                }
            }
            if (topologyChanged) { DiffuseWarmth(); fieldChanged = true; }
            // The reusable Color32 buffer already matches the linear RGBA32 texture.
            if (fieldChanged) { texture.SetPixelData(pixels, 0); texture.Apply(false, false); }
            lightRevision = revision; initialize = false; pendingCount = 0;
        }

        internal const float LightScale = 80f;
        private static byte Quantize(float light) => (byte)Mathf.RoundToInt(Mathf.Clamp01(light / LightScale) * 255);

        [BurstCompile(FloatMode = FloatMode.Strict, FloatPrecision = FloatPrecision.High)]
        private static unsafe int UpdateBrightness([NoAlias] float* light, [NoAlias] Color32* destination, int count)
        {
            int changed = 0;
            for (int i = 0; i < count; i++)
            {
                byte value = Quantize(light[i]);
                changed |= destination[i].r ^ value;
                destination[i].r = value;
            }
            return changed;
        }

        private bool UpdateTopology(int i, float level)
        {
            int x = i % grid.Width, y = i / grid.Width;
            var cell = new CellCoord(x, y);
            bool valid = environment.Query.TryGetValue(EnvironmentChannels.Light, cell, out _);
            int edges = 0;
            if (IsSolidVerticalEdge(x, y)) edges |= 1;
            if (IsSolidVerticalEdge(x + 1, y)) edges |= 2;
            if (grid.GetBoundary(new BoundaryCoord(x, y, BoundaryAxis.Horizontal)).IsSolid) edges |= 4;
            if (grid.GetBoundary(new BoundaryCoord(x, y + 1, BoundaryAxis.Horizontal)).IsSolid) edges |= 8;
            grid.TryGetCell(cell, out var data);
            var previous = pixels[i];
            var current = new Color32(Quantize(level), data.Area == CellArea.Exterior ? (byte)0 : (byte)255,
                (byte)edges, valid ? (byte)255 : (byte)0);
            pixels[i] = current;
            return previous.r != current.r || previous.g != current.g || previous.b != current.b || previous.a != current.a;
        }

        // Match the door opening height used by line-of-sight and traversal so light blends smoothly
        // across the full height of an open doorway instead of treating upper doorway rows as a solid wall.
        private bool IsSolidVerticalEdge(int x, int y)
        {
            var edge = grid.GetBoundary(new BoundaryCoord(x, y, BoundaryAxis.Vertical));
            if (!edge.IsSolid) return false;
            if (edge.Kind != BoundaryKind.Wall) return true;
            int upper = grid.OpeningHeightUpperBound;
            for (int offset = 1; offset < upper && y >= offset; offset++)
            {
                var below = grid.GetBoundary(new BoundaryCoord(x, y - offset, BoundaryAxis.Vertical));
                if (below.Kind == BoundaryKind.OpenDoor || (below.Kind == BoundaryKind.Open && below.OpeningHeight > 0))
                    return offset >= below.OpeningHeight;
                if (below.Kind != BoundaryKind.Wall) break;
            }
            return true;
        }

        // Smoothly diffuse outdoor/indoor light color across open edges (never through walls or closed doors)
        // so light spills and mixes naturally over several cells around an open doorway.
        private void DiffuseWarmth()
        {
            int width = grid.Width, height = grid.Height, count = pixels.Length;
            for (int i = 0; i < count; i++)
            {
                grid.TryGetCell(new CellCoord(i % width, i / width), out var data);
                warmA[i] = data.Area == CellArea.Exterior ? 0f : 1f;
            }
            float[] src = warmA, dst = warmB;
            const int passes = 6;
            for (int pass = 0; pass < passes; pass++)
            {
                for (int i = 0; i < count; i++)
                {
                    if (pixels[i].a == 0) { dst[i] = src[i]; continue; }
                    byte e = pixels[i].b;
                    float sum = src[i] * 1.5f;
                    float weight = 1.5f;
                    int x = i % width, y = i / width;
                    if ((e & 1) == 0 && x > 0 && pixels[i - 1].a != 0) { sum += src[i - 1]; weight += 1f; }
                    if ((e & 2) == 0 && x + 1 < width && pixels[i + 1].a != 0) { sum += src[i + 1]; weight += 1f; }
                    if ((e & 4) == 0 && y > 0 && pixels[i - width].a != 0) { sum += src[i - width]; weight += 1f; }
                    if ((e & 8) == 0 && y + 1 < height && pixels[i + width].a != 0) { sum += src[i + width]; weight += 1f; }
                    dst[i] = sum / weight;
                }
                (src, dst) = (dst, src);
            }
            for (int i = 0; i < count; i++)
                pixels[i].g = (byte)Mathf.RoundToInt(Mathf.Clamp01(src[i]) * 255f);
        }

        private void BindDirectLight()
        {
            long revision = environment.ReadDirectLight(out var origins, out var strengths);
            if (revision != directRevision)
            {
                for (int i = 0; i < directPixels.Length; i++)
                {
                    var source = origins[i];
                    directPixels[i] = strengths[i] > 0
                        ? new Color(source.X - i % grid.Width, source.Y - i / grid.Width, strengths[i] / 100f, 1)
                        : Color.clear;
                }
                directLight.SetPixels(directPixels);
                directLight.Apply(false, false);
                directRevision = revision;
            }
            Shader.SetGlobalTexture("_DungeonDirectLight", directLight);
        }

        private void EndCamera(ScriptableRenderContext context, Camera camera)
        {
            if (camera == host.WorldCamera) bloom.End();
            Shader.SetGlobalFloat(Enabled, 0);
        }
        public void Dispose()
        {
            RenderPipelineManager.beginCameraRendering -= BeginCamera;
            RenderPipelineManager.endCameraRendering -= EndCamera;
            Shader.SetGlobalFloat(Enabled, 0);
            bloom.Dispose();
            doorwaySpill.Dispose();
            Sky.Dispose();
            flameLight.Dispose();
            if (Application.isPlaying) UnityEngine.Object.Destroy(texture); else UnityEngine.Object.DestroyImmediate(texture);
            if (Application.isPlaying) UnityEngine.Object.Destroy(terrainSurface); else UnityEngine.Object.DestroyImmediate(terrainSurface);
            if (Application.isPlaying) UnityEngine.Object.Destroy(directLight); else UnityEngine.Object.DestroyImmediate(directLight);
        }
    }
}
