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
        private readonly float[] surfaceHeights;
        private readonly bool[] dirtyColumns;
        private readonly Color32[] pixels;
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
                    QueueCell(edge.X, edge.Y);
                    QueueCell(edge.X - (edge.Axis == BoundaryAxis.Vertical ? 1 : 0),
                        edge.Y - (edge.Axis == BoundaryAxis.Horizontal ? 1 : 0));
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
            surfaceHeights = new float[grid.Width]; dirtyColumns = new bool[grid.Width];
            pixels = new Color32[grid.CellCount];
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
            Shader.SetGlobalColor(Outside, Color.Lerp(art.UnlitSurfaceTint.linear, Color.white, Mathf.Clamp01(outdoor / 80f)));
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
            if (initialize)
                for (int i = 0; i < pixels.Length; i++) UpdateTopology(i, levels[i]);
            else
            {
                for (int p = 0; p < pendingCount; p++)
                {
                    int i = pendingCells[p];
                    queuedCells[i] = false;
                    fieldChanged |= UpdateTopology(i, levels[i]);
                }
                if (revision != lightRevision)
                {
                    fixed (float* light = levels)
                    fixed (Color32* destination = pixels)
                        fieldChanged |= UpdateBrightness(light, destination, pixels.Length) != 0;
                }
            }
            // The reusable Color32 buffer already matches the linear RGBA32 texture.
            if (fieldChanged) { texture.SetPixelData(pixels, 0); texture.Apply(false, false); }
            lightRevision = revision; initialize = false; pendingCount = 0;
        }

        private static byte Quantize(float light) => (byte)Mathf.RoundToInt(Mathf.Clamp01(light / 80f) * 255);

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
            if (grid.GetBoundary(new BoundaryCoord(x, y, BoundaryAxis.Vertical)).IsSolid) edges |= 1;
            if (grid.GetBoundary(new BoundaryCoord(x + 1, y, BoundaryAxis.Vertical)).IsSolid) edges |= 2;
            if (grid.GetBoundary(new BoundaryCoord(x, y, BoundaryAxis.Horizontal)).IsSolid) edges |= 4;
            if (grid.GetBoundary(new BoundaryCoord(x, y + 1, BoundaryAxis.Horizontal)).IsSolid) edges |= 8;
            grid.TryGetCell(cell, out var data);
            var previous = pixels[i];
            var current = new Color32(Quantize(level), data.Area == CellArea.Exterior ? (byte)0 : (byte)255,
                (byte)edges, valid ? (byte)255 : (byte)0);
            pixels[i] = current;
            return previous.r != current.r || previous.g != current.g || previous.b != current.b || previous.a != current.a;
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
        }
    }
}
