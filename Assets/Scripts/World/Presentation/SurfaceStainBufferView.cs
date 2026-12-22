using System;
using DungeonStory.World.Environment;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using UnityEngine;
using UnityEngine.Rendering;
using WorldGrid = DungeonStory.World.Spatial.Grid;

namespace DungeonStory.World.Presentation
{
    // GPU Persistent World-Space Surface Stain & Erosion Buffer (RGBA8: R=blood, G=soot, B=acid, A=frost).
    // Pure presentation GPU simulation: never owns combat, trap, or terrain domain state.
    internal sealed class SurfaceStainBufferView : IDisposable
    {
        private const int MaxStampsPerFrame = 32;
        private const int TexelsPerCell = 16;

        private static readonly int StainFieldId = Shader.PropertyToID("_DungeonStainField");
        private static readonly int StainSizeId = Shader.PropertyToID("_DungeonStainSize");
        private static readonly int StainTexSizeId = Shader.PropertyToID("_DungeonStainTexSize");
        private static readonly int StainEnabledId = Shader.PropertyToID("_DungeonStainEnabled");
        private static readonly int GridSizeId = Shader.PropertyToID("_StainGridSize");
        private static readonly int TexSizeId = Shader.PropertyToID("_StainTexSize");
        private static readonly int StampCountId = Shader.PropertyToID("_StainStampCount");
        private static readonly int StampPosRadId = Shader.PropertyToID("_StainStampPosRad");
        private static readonly int StampColorId = Shader.PropertyToID("_StainStampColor");
        private static readonly int WashParamsId = Shader.PropertyToID("_StainWashParams");

        private readonly GridWorld world;
        private readonly WorldGrid grid;
        private readonly GridWorldBehaviour host;
        private readonly Material material;
        private RenderTexture frontRt;
        private RenderTexture backRt;
        private readonly int texW;
        private readonly int texH;

        private readonly Vector4[] pendingPosRad = new Vector4[MaxStampsPerFrame];
        private readonly Vector4[] pendingColor = new Vector4[MaxStampsPerFrame];
        private int pendingCount;
        private long lastFacilityRevision = -1;
        private float nextWashTime;
        private bool disposed;

        // Global toggle for clean Before/After A/B capture verification without restarting playmode.
        internal static bool DebugBypass { get; set; }

        internal SurfaceStainBufferView(GridWorld world, GridWorldBehaviour host)
        {
            this.world = world;
            this.grid = world.Grid;
            this.host = host;

            var shader = Resources.Load<Shader>("SurfaceStainBuffer");
            if (!shader) throw new InvalidOperationException("Missing SurfaceStainBuffer shader.");
            material = new Material(shader) { name = "SurfaceStainBuffer GPU" };

            texW = Mathf.Clamp(grid.Width * TexelsPerCell, 64, 2048);
            texH = Mathf.Clamp(grid.Height * TexelsPerCell, 64, 1024);
            frontRt = CreateRt("StainBuffer_A", texW, texH);
            backRt = CreateRt("StainBuffer_B", texW, texH);
            Clear();

            RenderPipelineManager.beginCameraRendering += BeginCamera;
            RenderPipelineManager.endCameraRendering += EndCamera;
            world.GasExplosionObserved += OnGasExplosion;
        }

        private void OnGasExplosion(GasExplosionEvent ev)
        {
            if (disposed || ev == null) return;
            // Stamp permanent charred blast soot across ignited cells and shattered doorways!
            int step = Mathf.Max(1, ev.Cells.Count / 14);
            for (int i = 0; i < ev.Cells.Count && pendingCount < MaxStampsPerFrame - 4; i += step)
            {
                var c = ev.Cells[i];
                float intensity = c.IsSpillover ? 0.62f : Mathf.Clamp(0.55f + c.ConsumedConcentration * 0.012f, 0.55f, 0.94f);
                Stamp(new Vector2(c.Cell.X + 0.5f, c.Cell.Y + 0.5f), c.IsSpillover ? 1.15f : 1.45f,
                    new Color(0f, intensity, 0f, 0f), (c.Cell.X * 19.3f + c.Cell.Y * 31.7f) % 97f);
            }
            for (int i = 0; i < ev.DestroyedBoundaries.Count && pendingCount < MaxStampsPerFrame; i++)
            {
                var edge = ev.DestroyedBoundaries[i];
                Stamp(new Vector2(edge.X + (edge.Axis == BoundaryAxis.Horizontal ? 0.5f : 0f),
                                  edge.Y + (edge.Axis == BoundaryAxis.Vertical ? 0.5f : 0f)),
                    1.55f, new Color(0f, 0.95f, 0f, 0f), (edge.X * 11.1f + edge.Y * 43.9f) % 97f);
            }
        }

        private static RenderTexture CreateRt(string name, int w, int h)
        {
            var rt = new RenderTexture(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear)
            {
                name = name,
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp,
                useMipMap = false,
                autoGenerateMips = false,
            };
            rt.Create();
            return rt;
        }

        internal void Clear()
        {
            pendingCount = 0;
            var prev = RenderTexture.active;
            try
            {
                Graphics.Blit(null, frontRt, material, 2);
                Graphics.Blit(null, backRt, material, 2);
            }
            finally
            {
                RenderTexture.active = prev;
            }
        }

        internal void Stamp(Vector2 cellPos, float radiusCells, Color channels, float seed = 0f)
        {
            if (disposed || pendingCount >= MaxStampsPerFrame) return;
            if (seed == 0f) seed = (cellPos.x * 13.7f + cellPos.y * 29.3f + pendingCount * 7.1f) % 97f;
            pendingPosRad[pendingCount] = new Vector4(cellPos.x, cellPos.y, Mathf.Max(0.25f, radiusCells), seed);
            pendingColor[pendingCount] = new Vector4(
                Mathf.Clamp01(channels.r),
                Mathf.Clamp01(channels.g),
                Mathf.Clamp01(channels.b),
                Mathf.Clamp01(channels.a));
            pendingCount++;
        }

        internal void NotifyBloodSplatter(Vector2 cellPos, float strength = 0.85f)
        {
            Stamp(cellPos, 0.85f + strength * 0.45f, new Color(Mathf.Clamp01(strength), 0f, 0f, 0f));
        }

        internal void FlushStampsNow()
        {
            if (disposed || pendingCount <= 0) return;
            BindCommonUniforms();
            material.SetFloat(StampCountId, pendingCount);
            material.SetVectorArray(StampPosRadId, pendingPosRad);
            material.SetVectorArray(StampColorId, pendingColor);

            var prev = RenderTexture.active;
            try
            {
                Graphics.Blit(frontRt, backRt, material, 0);
                (frontRt, backRt) = (backRt, frontRt);
            }
            finally
            {
                RenderTexture.active = prev;
            }
            pendingCount = 0;
        }

        internal void StepGravityWash(float washDt, float rainStrength, float meltFrost, float dripStrength = 0.9f)
        {
            if (disposed) return;
            BindCommonUniforms();
            material.SetVector(WashParamsId, new Vector4(washDt, rainStrength, meltFrost, dripStrength));
            var prev = RenderTexture.active;
            try
            {
                Graphics.Blit(frontRt, backRt, material, 1);
                (frontRt, backRt) = (backRt, frontRt);
            }
            finally
            {
                RenderTexture.active = prev;
            }
        }

        private void SeedAmbientFacilityResidue()
        {
            if (world?.Facilities == null) return;
            lastFacilityRevision = world.Facilities.LayoutRevision;
            var snaps = world.Facilities.Snapshots;
            for (int i = 0; i < snaps.Count; i++)
            {
                var node = snaps[i];
                if (node.Ruined) continue;
                string id = node.Definition.Id;
                // Natural persistent soot above active kilns/stoves/cauldrons
                if (id == "smelting-kiln" || id == "staffed-smelting-kiln")
                {
                    Stamp(new Vector2(node.Cell.X + 1.1f, node.Cell.Y + 1.55f), 1.35f, new Color(0f, 0.72f, 0f, 0f), i * 3.7f + 1.1f);
                }
                else if (id == "water-boiling-stove" || id == "decor:gruel-cauldron")
                {
                    Stamp(new Vector2(node.Cell.X + 0.8f, node.Cell.Y + 1.25f), 0.95f, new Color(0f, 0.55f, 0f, 0f), i * 5.3f + 2.3f);
                }
                // Acid/slime drips beneath slime trap tanks & apothecary benches
                else if (id == "decor:trap-slime-tank")
                {
                    Stamp(new Vector2(node.Cell.X + 1.0f, node.Cell.Y - 1.1f), 1.15f, new Color(0f, 0f, 0.78f, 0f), i * 7.9f + 4.1f);
                }
                else if (id == "decor:apothecary-bench")
                {
                    Stamp(new Vector2(node.Cell.X + 0.6f, node.Cell.Y + 0.35f), 0.75f, new Color(0f, 0f, 0.45f, 0f), i * 6.1f + 0.9f);
                }
                // Subtle dried blood traces around interrogation / operating fixtures
                else if (id == "decor:operating-table" || id == "decor:inquisitor-desk")
                {
                    Stamp(new Vector2(node.Cell.X + 1.0f, node.Cell.Y + 0.35f), 0.95f, new Color(0.62f, 0f, 0f, 0f), i * 9.1f + 3.3f);
                }

                if (pendingCount >= MaxStampsPerFrame - 2) FlushStampsNow();
            }
        }

        private void BindCommonUniforms()
        {
            material.SetVector(GridSizeId, new Vector4(grid.Width, grid.Height, 1f / grid.Width, 1f / grid.Height));
            material.SetVector(TexSizeId, new Vector4(texW, texH, 1f / texW, 1f / texH));
        }

        private void BeginCamera(ScriptableRenderContext context, Camera camera)
        {
            if (disposed || camera != host.WorldCamera || !host.HomePresentationVisible || DebugBypass)
            {
                Shader.SetGlobalFloat(StainEnabledId, 0f);
                return;
            }

            if (world.Facilities != null && world.Facilities.LayoutRevision != lastFacilityRevision)
                SeedAmbientFacilityResidue();

            if (pendingCount > 0)
                FlushStampsNow();

            // Periodic GPU gravity drip & rain wash when wet/raining (zero-GC, 0.05ms)
            float now = Time.unscaledTime;
            if (now >= nextWashTime)
            {
                nextWashTime = now + 0.16f;
                bool raining = world.Weather.Kind == WeatherKind.Rain;
                float rainIntensity = raining ? world.Weather.PrecipitationIntensity : 0f;
                bool winter = world.Calendar.Enabled && string.Equals(world.Calendar.SeasonId, "winter", StringComparison.OrdinalIgnoreCase);
                if (rainIntensity > 0.05f || (world.Liquids != null && world.Liquids.OccupiedCells.Count > 0))
                {
                    StepGravityWash(0.06f, rainIntensity, winter ? 0.0f : 0.12f, 0.85f);
                }
            }

            Shader.SetGlobalTexture(StainFieldId, frontRt);
            Shader.SetGlobalVector(StainSizeId, new Vector4(grid.Width, grid.Height, 1f / grid.Width, 1f / grid.Height));
            Shader.SetGlobalVector(StainTexSizeId, new Vector4(texW, texH, 1f / texW, 1f / texH));
            Shader.SetGlobalFloat(StainEnabledId, 1f);
        }

        private void EndCamera(ScriptableRenderContext context, Camera camera)
        {
            if (camera == host.WorldCamera)
                Shader.SetGlobalFloat(StainEnabledId, 0f);
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            world.GasExplosionObserved -= OnGasExplosion;
            RenderPipelineManager.beginCameraRendering -= BeginCamera;
            RenderPipelineManager.endCameraRendering -= EndCamera;
            Shader.SetGlobalFloat(StainEnabledId, 0f);
            DestroyRt(frontRt);
            DestroyRt(backRt);
            if (material != null)
            {
                if (Application.isPlaying) UnityEngine.Object.Destroy(material);
                else UnityEngine.Object.DestroyImmediate(material);
            }
        }

        private static void DestroyRt(RenderTexture rt)
        {
            if (rt == null) return;
            rt.Release();
            if (Application.isPlaying) UnityEngine.Object.Destroy(rt);
            else UnityEngine.Object.DestroyImmediate(rt);
        }
    }
}
