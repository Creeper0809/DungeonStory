using System;
using DungeonStory.World.Environment;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using UnityEngine;
using UnityEngine.Rendering;
using WorldGrid = DungeonStory.World.Spatial.Grid;

namespace DungeonStory.World.Presentation
{
    // Real-time GPU 2D Radiance Cascades Global Illumination (JFA SDF + 4-cascade raymarched GI).
    // Pure presentation projection: never mutates domain light authority (Environment.Light).
    internal sealed class RadianceCascades2DView : IDisposable
    {
        private const int AtlasW = 512;
        private const int AtlasH = 256;
        private const int MaxEmitters = 64;
        private const int CascadeCount = 4;

        private static readonly int GiFieldId = Shader.PropertyToID("_DungeonGiField");
        private static readonly int GiBoundsId = Shader.PropertyToID("_DungeonGiBounds");
        private static readonly int GiTexSizeId = Shader.PropertyToID("_DungeonGiTexSize");
        private static readonly int GiEnabledId = Shader.PropertyToID("_DungeonGiEnabled");
        private static readonly int RcSceneTexId = Shader.PropertyToID("_RcSceneTex");
        private static readonly int RcSdfTexId = Shader.PropertyToID("_RcSdfTex");
        private static readonly int RcUpperCascadeId = Shader.PropertyToID("_RcUpperCascade");
        private static readonly int RcBoundsId = Shader.PropertyToID("_RcBounds");
        private static readonly int RcTexSizeId = Shader.PropertyToID("_RcTexSize");
        private static readonly int RcSkyColorId = Shader.PropertyToID("_RcSkyColor");
        private static readonly int RcEmitterCountId = Shader.PropertyToID("_RcEmitterCount");
        private static readonly int RcEmitterPosRadId = Shader.PropertyToID("_RcEmitterPosRad");
        private static readonly int RcEmitterColorId = Shader.PropertyToID("_RcEmitterColor");
        private static readonly int JfaStepId = Shader.PropertyToID("_JfaStep");
        private static readonly int RcCascadeParamsId = Shader.PropertyToID("_RcCascadeParams");
        private static readonly int RcUpperParamsId = Shader.PropertyToID("_RcUpperParams");

        // Tighter geometric cascade intervals tuned for crisp 1-cell pillar & doorway shadows with the Bilinear Fix
        private static readonly float[] IntervalStarts = { 0.0f, 3.0f, 14.0f, 58.0f };
        private static readonly float[] IntervalEnds = { 3.0f, 14.0f, 58.0f, 260.0f };

        private readonly GridWorld world;
        private readonly WorldGrid grid;
        private readonly GridWorldBehaviour host;
        private readonly GridCoordinates coordinates;
        private readonly Material material;
        private readonly RenderTexture sceneAtlas;
        private readonly RenderTexture jfaA;
        private readonly RenderTexture jfaB;
        private readonly RenderTexture sdfTex;
        private readonly RenderTexture cascadeA;
        private readonly RenderTexture cascadeB;
        private readonly RenderTexture giResolved;
        private readonly Vector4[] emitterPosRad = new Vector4[MaxEmitters];
        private readonly Vector4[] emitterColor = new Vector4[MaxEmitters];
        private readonly Vector4[] dynamicPosRad = new Vector4[32];
        private readonly Vector4[] dynamicColor = new Vector4[32];
        private int dynamicCount;
        private bool disposed;

        // Global toggle for clean Before/After A/B capture verification without restarting playmode.
        internal static bool DebugBypass { get; set; }

        // Zero-GC per-frame transient light emitter hook for moving rune projectiles, spells, and explosions.
        internal void ClearDynamicEmitters() => dynamicCount = 0;

        internal void PushDynamicEmitter(Vector2 cellPos, float radiusCells, Color linearHdrColor)
        {
            if (disposed || dynamicCount >= dynamicPosRad.Length) return;
            dynamicPosRad[dynamicCount] = new Vector4(cellPos.x, cellPos.y, Mathf.Max(0.22f, radiusCells), 0f);
            dynamicColor[dynamicCount] = new Vector4(linearHdrColor.r, linearHdrColor.g, linearHdrColor.b, 1f);
            dynamicCount++;
        }

        internal RadianceCascades2DView(GridWorld world, GridWorldBehaviour host, GridCoordinates coordinates)
        {
            this.world = world;
            this.grid = world.Grid;
            this.host = host;
            this.coordinates = coordinates;

            var shader = Resources.Load<Shader>("RadianceCascades2D");
            if (!shader) throw new InvalidOperationException("Missing RadianceCascades2D shader.");
            material = new Material(shader) { name = "RadianceCascades2D GI" };

            sceneAtlas = CreateRt("RC_SceneAtlas", AtlasW, AtlasH, RenderTextureFormat.ARGBHalf, FilterMode.Point);
            jfaA = CreateRt("RC_JfaA", AtlasW, AtlasH, RenderTextureFormat.RGHalf, FilterMode.Point);
            jfaB = CreateRt("RC_JfaB", AtlasW, AtlasH, RenderTextureFormat.RGHalf, FilterMode.Point);
            sdfTex = CreateRt("RC_Sdf", AtlasW, AtlasH, RenderTextureFormat.RHalf, FilterMode.Bilinear);
            cascadeA = CreateRt("RC_CascadeA", AtlasW, AtlasH, RenderTextureFormat.ARGBHalf, FilterMode.Point);
            cascadeB = CreateRt("RC_CascadeB", AtlasW, AtlasH, RenderTextureFormat.ARGBHalf, FilterMode.Point);
            giResolved = CreateRt("RC_GiResolved", AtlasW / 2, AtlasH / 2, RenderTextureFormat.ARGBHalf, FilterMode.Bilinear);

            RenderPipelineManager.beginCameraRendering += BeginCamera;
            RenderPipelineManager.endCameraRendering += EndCamera;
        }

        private static RenderTexture CreateRt(string name, int w, int h, RenderTextureFormat fmt, FilterMode filter)
        {
            var rt = new RenderTexture(w, h, 0, fmt, RenderTextureReadWrite.Linear)
            {
                name = name,
                filterMode = filter,
                wrapMode = TextureWrapMode.Clamp,
                useMipMap = false,
                autoGenerateMips = false,
            };
            rt.Create();
            return rt;
        }

        private void BeginCamera(ScriptableRenderContext context, Camera camera)
        {
            if (disposed || camera != host.WorldCamera || !host.HomePresentationVisible || DebugBypass)
            {
                Shader.SetGlobalFloat(GiEnabledId, 0f);
                return;
            }

            // Compute world-cell window centered on the active camera with generous off-screen margin
            // so lights right outside the viewport still cast accurate shafts & shadows into view
            // even when zoomed far out for wide 16:9 panoramas.
            var camState = WorldAudioController.ReadCameraState(camera, grid, coordinates);
            float neededY = Mathf.Max(camState.OrthoSizeCells * 2.35f, camState.HalfWidthCells * 1.20f);
            float spanY = Mathf.Clamp(neededY, 14f, 72f);
            float spanX = spanY * 2.0f; // Matches 512x256 2:1 atlas aspect for isotropic texels!
            // Snap origin to whole texels to eliminate sub-texel swimming while panning camera.
            float texelWorldX = spanX / AtlasW;
            float texelWorldY = spanY / AtlasH;
            float minX = Mathf.Floor((camState.CenterCell.x - spanX * 0.5f) / texelWorldX) * texelWorldX;
            float minY = Mathf.Floor((camState.CenterCell.y - spanY * 0.5f) / texelWorldY) * texelWorldY;

            int emitterCount = CollectEmitters(minX, minY, spanX, spanY, (float)world.Facilities.SimulatedSeconds);
            var time = world.Calendar;
            float daylight = time.Enabled ? time.Daylight : 1f;
            float rainDim = 1f - 0.35f * (world.Weather.Kind == WeatherKind.Rain ? world.Weather.PrecipitationIntensity : 0f);
            // Crisp sky color: bright cool-golden sky by day, rich twilight cobalt-violet by dusk/night
            Color skyLinear = Color.Lerp(
                new Color(0.22f, 0.32f, 0.58f, 1f),
                new Color(0.72f, 0.84f, 1.00f, 1f),
                Mathf.Clamp01(daylight)) * rainDim;

            material.SetVector(RcBoundsId, new Vector4(minX, minY, spanX, spanY));
            material.SetVector(RcTexSizeId, new Vector4(AtlasW, AtlasH, 1f / AtlasW, 1f / AtlasH));
            material.SetVector(RcSkyColorId, new Vector4(skyLinear.r, skyLinear.g, skyLinear.b, daylight));
            material.SetFloat(RcEmitterCountId, emitterCount);
            material.SetVectorArray(RcEmitterPosRadId, emitterPosRad);
            material.SetVectorArray(RcEmitterColorId, emitterColor);

            var prevActive = RenderTexture.active;
            try
            {
                // Pass 0: Scene Occluder + Emissive Atlas
                Graphics.Blit(null, sceneAtlas, material, 0);

                // Pass 1: JFA Seed
                Graphics.Blit(sceneAtlas, jfaA, material, 1);

                // Pass 2: 9-pass Jump Flood Algorithm (step 256 -> 1)
                RenderTexture jSrc = jfaA, jDst = jfaB;
                for (int step = AtlasW / 2; step >= 1; step >>= 1)
                {
                    material.SetFloat(JfaStepId, step);
                    Graphics.Blit(jSrc, jDst, material, 2);
                    (jSrc, jDst) = (jDst, jSrc);
                }

                // Pass 3: Euclidean SDF in texels
                Graphics.Blit(jSrc, sdfTex, material, 3);

                // Pass 4: Top-down Radiance Cascades merge (c = 3 -> 2 -> 1 -> 0)
                material.SetTexture(RcSceneTexId, sceneAtlas);
                material.SetTexture(RcSdfTexId, sdfTex);
                RenderTexture upper = null;
                RenderTexture cWrite = cascadeA;
                RenderTexture cAlt = cascadeB;

                for (int c = CascadeCount - 1; c >= 0; c--)
                {
                    int side = 1 << (c + 1); // 16, 8, 4, 2
                    material.SetVector(RcCascadeParamsId, new Vector4(c, side, IntervalStarts[c], IntervalEnds[c]));
                    if (upper != null)
                    {
                        int upSide = 1 << (c + 2);
                        material.SetTexture(RcUpperCascadeId, upper);
                        // Pass upper cascade's interval start in .w for the Bilinear Fix!
                        material.SetVector(RcUpperParamsId, new Vector4(upSide, AtlasW / (float)upSide, AtlasH / (float)upSide, IntervalStarts[c + 1]));
                    }
                    else
                    {
                        material.SetVector(RcUpperParamsId, new Vector4(0f, 0f, 0f, -1f));
                    }
                    Graphics.Blit(null, cWrite, material, 4);
                    upper = cWrite;
                    (cWrite, cAlt) = (cAlt, cWrite);
                }

                // Pass 5: Resolve Cascade 0 -> _DungeonGiField
                Graphics.Blit(upper, giResolved, material, 5);
            }
            finally
            {
                RenderTexture.active = prevActive;
            }

            Shader.SetGlobalTexture(GiFieldId, giResolved);
            Shader.SetGlobalVector(GiBoundsId, new Vector4(minX, minY, 1f / spanX, 1f / spanY));
            Shader.SetGlobalVector(GiTexSizeId, new Vector4(giResolved.width, giResolved.height, 1f / giResolved.width, 1f / giResolved.height));
            Shader.SetGlobalFloat(GiEnabledId, 1f);
        }

        private int CollectEmitters(float minX, float minY, float spanX, float spanY, float simTime)
        {
            int count = 0;
            float pad = 4f;
            float maxX = minX + spanX + pad, maxY = minY + spanY + pad;
            float loX = minX - pad, loY = minY - pad;

            var facilities = world.Facilities.Snapshots;
            for (int i = 0; i < facilities.Count && count < MaxEmitters; i++)
            {
                var node = facilities[i];
                if (node.Ruined) continue;
                Vector2 offset, radius;
                Color32 color;
                float animStyle;
                if (!FacilityAmbientHaloView.TryGetEmitterStyle(node.Definition.Id, out offset, out radius, out color, out animStyle))
                {
                    if (node.Definition.Id == "cave-torch")
                    {
                        offset = new Vector2(0.5f, 0.72f);
                        radius = new Vector2(2.3f, 2.0f);
                        color = new Color32(255, 148, 48, 36);
                        animStyle = 1f;
                    }
                    else
                    {
                        continue;
                    }
                }
                // Skip non-luminous steam/waterfall visual halos
                if (animStyle >= 4.5f) continue;

                float ex = node.Cell.X + offset.x;
                float ey = node.Cell.Y + offset.y;
                if (ex < loX || ex > maxX || ey < loY || ey > maxY) continue;

                float intensity = node.Definition.Id == "dungeon-core" || node.Definition.Id == "dungeon-stone" ? 3.55f
                    : node.Definition.Id == "decor:cave-crystals" ? 2.85f
                    : node.Definition.Id == "decor:trap-slime-tank" ? 2.35f
                    : (animStyle >= 0.5f && animStyle < 1.5f) ? 3.35f // forge/stove/flame/torch
                    : animStyle >= 2.5f ? 2.40f // glowing acid/crystal/electric
                    : 2.75f;
                // Subtle live pulse for torches/core
                float pulse = animStyle >= 1.5f
                    ? 0.94f + 0.08f * Mathf.Sin(simTime * 2.2f + ex * 0.7f)
                    : 0.95f + 0.05f * Mathf.Sin(simTime * 5.8f + ex * 1.9f + ey * 1.3f);

                // Calm dark-fantasy tone: convert to linear HDR and gently desaturate 26% toward luminance
                // so purple/green/crimson emitters feel moody and atmospheric without harsh neon eye strain.
                Color rawLin = ((Color)color).linear;
                float lum = rawLin.r * 0.299f + rawLin.g * 0.587f + rawLin.b * 0.114f;
                Color mutedLin = new Color(
                    Mathf.Lerp(rawLin.r, lum, 0.26f),
                    Mathf.Lerp(rawLin.g, lum, 0.26f),
                    Mathf.Lerp(rawLin.b, lum, 0.26f),
                    1f) * (intensity * pulse);
                float rad = Mathf.Clamp(Mathf.Max(radius.x, radius.y) * 0.30f, 0.40f, 0.92f);
                emitterPosRad[count] = new Vector4(ex, ey, rad, 0f);
                emitterColor[count] = new Vector4(mutedLin.r, mutedLin.g, mutedLin.b, pulse);
                count++;
            }

            for (int d = 0; d < dynamicCount && count < MaxEmitters; d++)
            {
                var pr = dynamicPosRad[d];
                if (pr.x < loX || pr.x > maxX || pr.y < loY || pr.y > maxY) continue;
                emitterPosRad[count] = pr;
                emitterColor[count] = dynamicColor[d];
                count++;
            }

            return count;
        }

        private void EndCamera(ScriptableRenderContext context, Camera camera)
        {
            if (camera == host.WorldCamera)
                Shader.SetGlobalFloat(GiEnabledId, 0f);
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            RenderPipelineManager.beginCameraRendering -= BeginCamera;
            RenderPipelineManager.endCameraRendering -= EndCamera;
            Shader.SetGlobalFloat(GiEnabledId, 0f);
            DestroyRt(sceneAtlas);
            DestroyRt(jfaA);
            DestroyRt(jfaB);
            DestroyRt(sdfTex);
            DestroyRt(cascadeA);
            DestroyRt(cascadeB);
            DestroyRt(giResolved);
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
