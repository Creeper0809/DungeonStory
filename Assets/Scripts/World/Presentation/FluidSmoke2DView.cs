using System;
using DungeonStory.World.Content;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using UnityEngine;
using UnityEngine.Rendering;
using WorldGrid = DungeonStory.World.Spatial.Grid;

namespace DungeonStory.World.Presentation
{
    // GPU Real-Time 2D Navier-Stokes Fluid Smoke / Fire / Gas Solver (Zero-GC Ping-Pong RTs).
    // Couples directly into 2D Radiance Cascades GI as participating media (volumetric emission + scattering)
    // and renders crisp 16px/cell 32-color pixel-art smoke via FluidSmokeOverlay.shader.
    internal sealed class FluidSmoke2DView : IDisposable
    {
        private const int GridW = 256;
        private const int GridH = 128;
        private const int PressureIterations = 12;
        private const int MaxSplats = 24;

        private static readonly int GlobalFluidDyeId = Shader.PropertyToID("_DungeonFluidDye");
        private static readonly int GlobalFluidFuelId = Shader.PropertyToID("_DungeonFluidFuel");
        private static readonly int GlobalFluidVelId = Shader.PropertyToID("_DungeonFluidVel");
        private static readonly int GlobalFluidObsId = Shader.PropertyToID("_DungeonFluidObs");
        private static readonly int GlobalFluidBoundsId = Shader.PropertyToID("_DungeonFluidBounds");
        private static readonly int GlobalFluidTexSizeId = Shader.PropertyToID("_DungeonFluidTexSize");
        private static readonly int GlobalFluidTimeId = Shader.PropertyToID("_DungeonFluidTime");
        private static readonly int GlobalFluidEnabledId = Shader.PropertyToID("_DungeonFluidEnabled");

        private static readonly int FluidVelTexId = Shader.PropertyToID("_FluidVelTex");
        private static readonly int FluidDyeTexId = Shader.PropertyToID("_FluidDyeTex");
        private static readonly int FluidFuelTexId = Shader.PropertyToID("_FluidFuelTex");
        private static readonly int FluidObsTexId = Shader.PropertyToID("_FluidObsTex");
        private static readonly int FluidCurlTexId = Shader.PropertyToID("_FluidCurlTex");
        private static readonly int FluidDivTexId = Shader.PropertyToID("_FluidDivTex");
        private static readonly int FluidPresTexId = Shader.PropertyToID("_FluidPresTex");
        private static readonly int FluidBoundsId = Shader.PropertyToID("_FluidBounds");
        private static readonly int FluidTexSizeId = Shader.PropertyToID("_FluidTexSize");
        private static readonly int FluidParamsId = Shader.PropertyToID("_FluidParams");
        private static readonly int FluidShiftUvId = Shader.PropertyToID("_FluidShiftUv");
        private static readonly int FluidFloorInsetId = Shader.PropertyToID("_FluidFloorInset");
        private static readonly int FluidSplatCountId = Shader.PropertyToID("_FluidSplatCount");
        private static readonly int FluidSplatPosRadId = Shader.PropertyToID("_FluidSplatPosRad");
        private static readonly int FluidSplatForceId = Shader.PropertyToID("_FluidSplatForce");
        private static readonly int FluidSplatDyeId = Shader.PropertyToID("_FluidSplatDye");
        private static readonly int FluidSplatFuelId = Shader.PropertyToID("_FluidSplatFuel");

        private readonly GridWorld world;
        private readonly WorldGrid grid;
        private readonly GridWorldBehaviour host;
        private readonly GridCoordinates coordinates;
        private readonly float floorTopInsetCells;
        private readonly Material simMaterial;
        private readonly Material overlayMaterial;
        private readonly GameObject overlayRoot;
        private readonly Mesh overlayMesh;

        private RenderTexture obsTex;
        private RenderTexture velA, velB;
        private RenderTexture dyeA, dyeB;
        private RenderTexture fuelA, fuelB;
        private RenderTexture curlTex, divTex;
        private RenderTexture presA, presB;

        private readonly Vector4[] splatPosRad = new Vector4[MaxSplats];
        private readonly Vector4[] splatForce = new Vector4[MaxSplats];
        private readonly Vector4[] splatDye = new Vector4[MaxSplats];
        private readonly float[] splatFuel = new float[MaxSplats];
        private int dynamicSplatCount;
        private readonly Vector4[] dynPosRad = new Vector4[16];
        private readonly Vector4[] dynForce = new Vector4[16];
        private readonly Vector4[] dynDye = new Vector4[16];
        private readonly float[] dynFuel = new float[16];
        private int eventSplatCount;
        private readonly Vector4[] eventPosRad = new Vector4[12];
        private readonly Vector4[] eventForce = new Vector4[12];
        private readonly Vector4[] eventDye = new Vector4[12];
        private readonly float[] eventFuel = new float[12];
        private readonly string[] combustibleChannels;

        private bool hasWindow;
        private float lastMinX, lastMinY, lastSpanX, lastSpanY;
        private float simClock;
        private bool disposed;

        // Global toggle for clean A/B comparisons & deterministic frame stepping in capture runs.
        internal static bool DebugBypass { get; set; }
        internal static float OverrideStepDt { get; set; } // 0 = use real Time.deltaTime; >0 = fixed deterministic dt!

        internal FluidSmoke2DView(GridWorld world, GridWorldBehaviour host, Transform parent, GridCoordinates coordinates, WorldSiteArtSO art = null)
        {
            this.world = world;
            this.grid = world.Grid;
            this.host = host;
            this.coordinates = coordinates;
            float aspect = coordinates.CellHeight > 0f ? coordinates.CellWidth / coordinates.CellHeight : 1f;
            floorTopInsetCells = art != null ? Mathf.Clamp((art.FloorTopInset + 0.05f) * aspect, 0f, 0.45f) : 0f;

            var gasDefs = world.Environment.GasDefinitions;
            int combCount = 0;
            for (int i = 0; i < gasDefs.Count; i++) if (gasDefs[i].Combustion.IsCombustible) combCount++;
            combustibleChannels = combCount > 0 ? new string[combCount] : Array.Empty<string>();
            for (int i = 0, w = 0; i < gasDefs.Count; i++)
                if (gasDefs[i].Combustion.IsCombustible) combustibleChannels[w++] = gasDefs[i].Channel;

            var simShader = Resources.Load<Shader>("NavierStokesFluid2D");
            var overlayShader = Resources.Load<Shader>("FluidSmokeOverlay");
            if (!simShader) throw new InvalidOperationException("Missing NavierStokesFluid2D shader.");
            if (!overlayShader) throw new InvalidOperationException("Missing FluidSmokeOverlay shader.");

            simMaterial = new Material(simShader) { name = "NavierStokesFluid2D Sim" };
            overlayMaterial = new Material(overlayShader) { name = "FluidSmokeOverlay Render" };

            obsTex = CreateRt("Fluid_Obs", RenderTextureFormat.R8, FilterMode.Point);
            velA = CreateRt("Fluid_VelA", RenderTextureFormat.RGHalf, FilterMode.Bilinear);
            velB = CreateRt("Fluid_VelB", RenderTextureFormat.RGHalf, FilterMode.Bilinear);
            dyeA = CreateRt("Fluid_DyeA", RenderTextureFormat.ARGBHalf, FilterMode.Bilinear);
            dyeB = CreateRt("Fluid_DyeB", RenderTextureFormat.ARGBHalf, FilterMode.Bilinear);
            fuelA = CreateRt("Fluid_FuelA", RenderTextureFormat.RGHalf, FilterMode.Bilinear);
            fuelB = CreateRt("Fluid_FuelB", RenderTextureFormat.RGHalf, FilterMode.Bilinear);
            curlTex = CreateRt("Fluid_Curl", RenderTextureFormat.RHalf, FilterMode.Point);
            divTex = CreateRt("Fluid_Div", RenderTextureFormat.RHalf, FilterMode.Point);
            presA = CreateRt("Fluid_PresA", RenderTextureFormat.RHalf, FilterMode.Point);
            presB = CreateRt("Fluid_PresB", RenderTextureFormat.RHalf, FilterMode.Point);
            ClearAll();

            overlayMesh = new Mesh { name = "FluidSmokeQuad" };
            overlayMesh.MarkDynamic();
            overlayRoot = new GameObject("Volumetric Fluid Smoke", typeof(MeshFilter), typeof(MeshRenderer));
            overlayRoot.transform.SetParent(parent, false);
            overlayRoot.layer = parent.gameObject.layer;
            overlayRoot.GetComponent<MeshFilter>().sharedMesh = overlayMesh;
            var mr = overlayRoot.GetComponent<MeshRenderer>();
            mr.sharedMaterial = overlayMaterial;
            mr.sortingOrder = 18;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;

            RenderPipelineManager.beginCameraRendering += BeginCamera;
            RenderPipelineManager.endCameraRendering += EndCamera;
            world.GasExplosionObserved += OnGasExplosion;
        }

        private void OnGasExplosion(GasExplosionEvent ev)
        {
            if (disposed || ev == null) return;
            // Translate authoritative C# gas deflagration into live GPU Navier-Stokes fireball & doorway blast jets!
            void EnqueueEventSplat(Vector2 pos, float rad, Vector2 vel, Color dye, float swirl, float radialBlast, float fuel = 0f)
            {
                if (eventSplatCount >= eventPosRad.Length) return;
                eventPosRad[eventSplatCount] = new Vector4(pos.x, pos.y, Mathf.Max(0.25f, rad), swirl);
                eventForce[eventSplatCount] = new Vector4(vel.x, vel.y, 0f, radialBlast);
                eventDye[eventSplatCount] = new Vector4(dye.r, dye.g, dye.b, dye.a);
                eventFuel[eventSplatCount] = fuel;
                eventSplatCount++;
            }

            // Pinpoint ignition kernel + radial pressure wave at authoritative origin
            EnqueueEventSplat(new Vector2(ev.Origin.X + 0.5f, ev.Origin.Y + 0.5f), 0.75f, Vector2.zero,
                new Color(0.25f, 0f, 2.20f, 0f), swirl: 1.5f, radialBlast: 9.5f);

            // Sample representative ignited cells so the entire blasted volume visibly erupts in GPU fluid fire & smoke
            int stride = Mathf.Max(1, ev.Cells.Count / 6);
            for (int i = 0; i < ev.Cells.Count && eventSplatCount < eventPosRad.Length - 3; i += stride)
            {
                var c = ev.Cells[i];
                if (c.Cell == ev.Origin) continue;
                float norm = Mathf.Clamp01(c.ConsumedConcentration / 40f);
                Vector2 dir = new Vector2(c.Cell.X - ev.Origin.X, c.Cell.Y - ev.Origin.Y);
                if (dir.sqrMagnitude > 0.01f) dir.Normalize();
                EnqueueEventSplat(new Vector2(c.Cell.X + 0.5f, c.Cell.Y + 0.5f), 0.72f,
                    dir * (4.5f + 4.0f * norm),
                    new Color(0.28f * norm, 0f, (c.IsSpillover ? 1.35f : 1.95f) * norm, 0f),
                    swirl: (i % 2 == 0 ? 1.6f : -1.6f), radialBlast: c.IsSpillover ? 4.0f : 6.5f);
            }

            // Directional shockwave jet through every shattered boundary (e.g., blown-open door!)
            for (int i = 0; i < ev.DestroyedBoundaries.Count && eventSplatCount < eventPosRad.Length; i++)
            {
                var edge = ev.DestroyedBoundaries[i];
                Vector2 edgePos = new Vector2(edge.X + (edge.Axis == BoundaryAxis.Horizontal ? 0.5f : 0f),
                                              edge.Y + (edge.Axis == BoundaryAxis.Vertical ? 0.5f : 0f));
                Vector2 outDir = edgePos - new Vector2(ev.Origin.X + 0.5f, ev.Origin.Y + 0.5f);
                if (outDir.sqrMagnitude > 0.01f) outDir.Normalize();
                else outDir = Vector2.right;
                EnqueueEventSplat(edgePos, 0.95f, outDir * 12.5f,
                    new Color(0.42f, 0f, 1.85f, 0f), swirl: 2.2f, radialBlast: 8.0f);
            }
        }

        private static RenderTexture CreateRt(string name, RenderTextureFormat fmt, FilterMode filter)
        {
            var rt = new RenderTexture(GridW, GridH, 0, fmt, RenderTextureReadWrite.Linear)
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

        internal void ClearAll()
        {
            if (disposed) return;
            dynamicSplatCount = 0;
            var prev = RenderTexture.active;
            try
            {
                Graphics.Blit(null, velA, simMaterial, 10);
                Graphics.Blit(null, velB, simMaterial, 10);
                Graphics.Blit(null, dyeA, simMaterial, 10);
                Graphics.Blit(null, dyeB, simMaterial, 10);
                Graphics.Blit(null, fuelA, simMaterial, 10);
                Graphics.Blit(null, fuelB, simMaterial, 10);
                Graphics.Blit(null, presA, simMaterial, 10);
                Graphics.Blit(null, presB, simMaterial, 10);
            }
            finally
            {
                RenderTexture.active = prev;
            }
        }

        internal void ClearDynamicSplats() => dynamicSplatCount = 0;

        // Zero-GC per-frame fluid impulse / smoke / fire / frost / combustible-dust injection.
        internal void PushSplat(Vector2 cellPos, float radiusCells, Vector2 velocityImpulse, Color dyeChannels, float swirl = 0f, float radialBlast = 0f, float fuelDust = 0f)
        {
            if (disposed || dynamicSplatCount >= dynPosRad.Length) return;
            dynPosRad[dynamicSplatCount] = new Vector4(cellPos.x, cellPos.y, Mathf.Max(0.20f, radiusCells), swirl);
            dynForce[dynamicSplatCount] = new Vector4(velocityImpulse.x, velocityImpulse.y, 0f, radialBlast);
            dynDye[dynamicSplatCount] = new Vector4(dyeChannels.r, dyeChannels.g, dyeChannels.b, dyeChannels.a);
            dynFuel[dynamicSplatCount] = Mathf.Max(0f, fuelDust);
            dynamicSplatCount++;
        }

        private void BeginCamera(ScriptableRenderContext context, Camera camera)
        {
            if (disposed || camera != host.WorldCamera || !host.HomePresentationVisible || DebugBypass)
            {
                Shader.SetGlobalFloat(GlobalFluidEnabledId, 0f);
                if (overlayRoot != null) overlayRoot.SetActive(false);
                return;
            }

            if (overlayRoot != null && !overlayRoot.activeSelf) overlayRoot.SetActive(true);

            // Match exact world-cell window logic as RadianceCascades2DView so fluid & GI align 1-to-1!
            var camState = WorldAudioController.ReadCameraState(camera, grid, coordinates);
            float neededY = Mathf.Max(camState.OrthoSizeCells * 2.35f, camState.HalfWidthCells * 1.20f);
            float spanY = Mathf.Clamp(neededY, 12f, 52f);
            float spanX = spanY * 2.0f;
            float texelX = spanX / GridW;
            float texelY = spanY / GridH;
            float minX = Mathf.Floor((camState.CenterCell.x - spanX * 0.5f) / texelX) * texelX;
            float minY = Mathf.Floor((camState.CenterCell.y - spanY * 0.5f) / texelY) * texelY;

            // World-space shift so camera panning preserves fluid smoke seamlessly!
            Vector2 shiftUv = Vector2.zero;
            if (hasWindow && Mathf.Approximately(spanX, lastSpanX) && Mathf.Approximately(spanY, lastSpanY))
            {
                shiftUv = new Vector2((minX - lastMinX) / spanX, (minY - lastMinY) / spanY);
            }
            else if (hasWindow)
            {
                ClearAll();
            }
            lastMinX = minX; lastMinY = minY; lastSpanX = spanX; lastSpanY = spanY; hasWindow = true;

            float dt = OverrideStepDt > 0f ? OverrideStepDt : Mathf.Clamp(Time.deltaTime, 1f / 144f, 1f / 20f);
            simClock += dt;

            int splatCount = CollectSplats(minX, minY, spanX, spanY, simClock);
            UpdateOverlayQuad(minX, minY, spanX, spanY);

            simMaterial.SetVector(FluidBoundsId, new Vector4(minX, minY, spanX, spanY));
            simMaterial.SetVector(FluidTexSizeId, new Vector4(GridW, GridH, 1f / GridW, 1f / GridH));
            simMaterial.SetVector(FluidParamsId, new Vector4(dt, 2.85f, 3.85f, 0.25f));
            simMaterial.SetVector(FluidShiftUvId, new Vector4(shiftUv.x, shiftUv.y, 0f, 0f));
            simMaterial.SetFloat(FluidFloorInsetId, floorTopInsetCells);
            simMaterial.SetFloat(FluidSplatCountId, splatCount);
            simMaterial.SetVectorArray(FluidSplatPosRadId, splatPosRad);
            simMaterial.SetVectorArray(FluidSplatForceId, splatForce);
            simMaterial.SetVectorArray(FluidSplatDyeId, splatDye);
            simMaterial.SetFloatArray(FluidSplatFuelId, splatFuel);

            var prev = RenderTexture.active;
            try
            {
                // Pass 0: Build exact wall/closed-door/pillar obstacles from _DungeonLightField
                Graphics.Blit(null, obsTex, simMaterial, 0);
                simMaterial.SetTexture(FluidObsTexId, obsTex);

                // Pass 1: Splat forces & camera-shift velocity
                Graphics.Blit(velA, velB, simMaterial, 1);
                (velA, velB) = (velB, velA);

                // Pass 2: Splat smoke/toxic/heat/frost dye & camera-shift dye
                Graphics.Blit(dyeA, dyeB, simMaterial, 2);
                (dyeA, dyeB) = (dyeB, dyeA);

                // Pass 11: Splat combustible suspended dust & camera-shift fuel
                Graphics.Blit(fuelA, fuelB, simMaterial, 11);
                (fuelA, fuelB) = (fuelB, fuelA);

                // Pass 12: Reactive dust deflagration (checks unoccluded heat -> burns dust & outputs burnRate in .g)
                simMaterial.SetTexture(FluidDyeTexId, dyeA);
                Graphics.Blit(fuelA, fuelB, simMaterial, 12);
                (fuelA, fuelB) = (fuelB, fuelA);
                simMaterial.SetTexture(FluidFuelTexId, fuelA);

                // Pass 3: Curl (vorticity)
                simMaterial.SetTexture(FluidVelTexId, velA);
                Graphics.Blit(null, curlTex, simMaterial, 3);

                // Pass 4: Vorticity Confinement + Thermal Buoyancy
                simMaterial.SetTexture(FluidCurlTexId, curlTex);
                simMaterial.SetTexture(FluidDyeTexId, dyeA);
                Graphics.Blit(null, velB, simMaterial, 4);
                (velA, velB) = (velB, velA);

                // Pass 5: RK2 Advect Velocity
                Graphics.Blit(velA, velB, simMaterial, 5);
                (velA, velB) = (velB, velA);

                // Pass 6: Velocity Divergence + Deflagration Thermal Expansion (real blast overpressure!)
                simMaterial.SetTexture(FluidVelTexId, velA);
                Graphics.Blit(null, divTex, simMaterial, 6);

                // Pass 7: 14-iteration Jacobi Pressure Poisson Solver (exact Neumann walls/doors!)
                simMaterial.SetTexture(FluidDivTexId, divTex);
                for (int iter = 0; iter < PressureIterations + 2; iter++)
                {
                    Graphics.Blit(presA, presB, simMaterial, 7);
                    (presA, presB) = (presB, presA);
                }

                // Pass 8: Subtract Pressure Gradient -> Wall-reflected blast & divergence-free flow!
                simMaterial.SetTexture(FluidPresTexId, presA);
                simMaterial.SetTexture(FluidVelTexId, velA);
                Graphics.Blit(null, velB, simMaterial, 8);
                (velA, velB) = (velB, velA);

                // Pass 9: RK2 Advect Dye + inject combustion fireball heat & blast soot
                simMaterial.SetTexture(FluidVelTexId, velA);
                Graphics.Blit(dyeA, dyeB, simMaterial, 9);
                (dyeA, dyeB) = (dyeB, dyeA);

                // Pass 13: RK2 Advect remaining unburned combustible dust through the shockwave!
                Graphics.Blit(fuelA, fuelB, simMaterial, 13);
                (fuelA, fuelB) = (fuelB, fuelA);
            }
            finally
            {
                RenderTexture.active = prev;
            }

            Shader.SetGlobalTexture(GlobalFluidDyeId, dyeA);
            Shader.SetGlobalTexture(GlobalFluidFuelId, fuelA);
            Shader.SetGlobalTexture(GlobalFluidVelId, velA);
            Shader.SetGlobalTexture(GlobalFluidObsId, obsTex);
            Shader.SetGlobalVector(GlobalFluidBoundsId, new Vector4(minX, minY, 1f / spanX, 1f / spanY));
            Shader.SetGlobalVector(GlobalFluidTexSizeId, new Vector4(GridW, GridH, 1f / GridW, 1f / GridH));
            Shader.SetGlobalFloat(GlobalFluidTimeId, simClock);
            Shader.SetGlobalFloat(GlobalFluidEnabledId, 1f);
        }

        private int CollectSplats(float minX, float minY, float spanX, float spanY, float t)
        {
            int count = 0;
            float maxX = minX + spanX, maxY = minY + spanY;

            // Live world facilities automatically emit gentle authentic fluid plumes (furnaces, stoves, slime traps, hot springs!)
            var snaps = world.Facilities.Snapshots;
            for (int i = 0; i < snaps.Count && count < MaxSplats - dynamicSplatCount; i++)
            {
                var node = snaps[i];
                if (node.Ruined) continue;
                string id = node.Definition.Id;
                float ex = node.Cell.X + 0.5f, ey = node.Cell.Y + 0.8f;
                if (ex < minX || ex > maxX || ey < minY || ey > maxY) continue;

                float sway = Mathf.Sin(t * 2.8f + i * 1.9f) * 1.15f;
                if (id == "smelting-kiln" || id == "staffed-smelting-kiln")
                {
                    splatPosRad[count] = new Vector4(node.Cell.X + 1.15f, node.Cell.Y + 1.85f, 0.44f, sway * 0.55f);
                    splatForce[count] = new Vector4(sway * 0.35f, 2.4f, 0f, 0f);
                    splatDye[count] = new Vector4(0.55f, 0f, 0.42f, 0f);
                    splatFuel[count] = 0f;
                    count++;
                }
                else if (id == "water-boiling-stove" || id == "decor:gruel-cauldron")
                {
                    splatPosRad[count] = new Vector4(node.Cell.X + 0.85f, node.Cell.Y + 1.15f, 0.36f, sway * 0.40f);
                    splatForce[count] = new Vector4(sway * 0.25f, 1.7f, 0f, 0f);
                    splatDye[count] = new Vector4(0.38f, 0f, 0.22f, 0.14f);
                    splatFuel[count] = 0f;
                    count++;
                }
                else if (id == "decor:trap-slime-tank")
                {
                    splatPosRad[count] = new Vector4(node.Cell.X + 1.0f, node.Cell.Y - 0.35f, 0.38f, sway * 0.6f);
                    splatForce[count] = new Vector4(sway * 0.45f, -1.2f, 0f, 0f);
                    splatDye[count] = new Vector4(0f, 0.42f, 0f, 0f);
                    splatFuel[count] = 0f;
                    count++;
                }
                else if (id == "decor:hot-spring-steam")
                {
                    splatPosRad[count] = new Vector4(node.Cell.X + 0.5f, node.Cell.Y + 0.35f, 0.55f, sway * 0.5f);
                    splatForce[count] = new Vector4(sway * 0.4f, 1.8f, 0f, 0f);
                    splatDye[count] = new Vector4(0.10f, 0f, 0.08f, 0.36f);
                    splatFuel[count] = 0f;
                    count++;
                }
            }

            // Live burning cells from World.Fire emit delicate rising pixel smoke wisps + subtle heat
            int fireBudget = 6;
            for (int f = 0; f < world.Fire.BurningCount && fireBudget > 0 && count < MaxSplats - dynamicSplatCount; f++)
            {
                var burn = world.Fire.ReadBurningAt(f);
                float fx = burn.Cell.X + 0.5f, fy = burn.Cell.Y + 0.48f;
                if (fx < minX || fx > maxX || fy < minY || fy > maxY) continue;
                float sway = Mathf.Sin(t * 3.6f + f * 2.3f) * 0.65f;
                splatPosRad[count] = new Vector4(fx, fy, 0.24f, sway * 0.35f);
                splatForce[count] = new Vector4(sway * 0.45f, 1.85f, 0f, 0f);
                splatDye[count] = new Vector4(0.22f, 0f, 0.28f, 0f);
                splatFuel[count] = 0f;
                count++;
                fireBudget--;
            }

            // Append queued authoritative domain gas explosion impulses (consumed once per frame!)
            for (int e = 0; e < eventSplatCount && count < MaxSplats; e++)
            {
                splatPosRad[count] = eventPosRad[e];
                splatForce[count] = eventForce[e];
                splatDye[count] = eventDye[e];
                splatFuel[count] = eventFuel[e];
                count++;
            }
            eventSplatCount = 0;

            // Mirror live C# combustible gas cells from GasField into GPU suspended dust (zero-GC stride over visible window!)
            if (combustibleChannels.Length > 0 && count < MaxSplats - dynamicSplatCount)
            {
                int x0 = Mathf.Clamp(Mathf.FloorToInt(minX), 0, grid.Width - 1);
                int x1 = Mathf.Clamp(Mathf.CeilToInt(maxX), 0, grid.Width - 1);
                int y0 = Mathf.Clamp(Mathf.FloorToInt(minY), 0, grid.Height - 1);
                int y1 = Mathf.Clamp(Mathf.CeilToInt(maxY), 0, grid.Height - 1);
                int budget = Math.Min(8, MaxSplats - dynamicSplatCount - count);
                int stepX = Mathf.Max(1, (x1 - x0 + 1) / 6);
                int stepY = Mathf.Max(1, (y1 - y0 + 1) / 3);
                for (int cIdx = 0; cIdx < combustibleChannels.Length && budget > 0; cIdx++)
                {
                    string ch = combustibleChannels[cIdx];
                    for (int y = y0; y <= y1 && budget > 0; y += stepY)
                    {
                        for (int x = x0; x <= x1 && budget > 0; x += stepX)
                        {
                            if (!world.Environment.Query.TryGetValue(ch, new CellCoord(x, y), out float conc) || conc < 2f) continue;
                            float norm = Mathf.Clamp01(conc / 40f);
                            float drift = Mathf.Sin(t * 1.4f + x * 0.7f + y * 1.3f) * 0.45f;
                            splatPosRad[count] = new Vector4(x + 0.5f, y + 0.5f, 1.05f, drift);
                            splatForce[count] = new Vector4(drift * 0.6f, -0.15f, 0f, 0f);
                            splatDye[count] = Vector4.zero;
                            splatFuel[count] = norm * 0.42f;
                            count++;
                            budget--;
                        }
                    }
                }
            }

            // Append dynamic per-frame rune projectile wakes, dust clouds, explosions & pressure drafts
            for (int d = 0; d < dynamicSplatCount && count < MaxSplats; d++)
            {
                splatPosRad[count] = dynPosRad[d];
                splatForce[count] = dynForce[d];
                splatDye[count] = dynDye[d];
                splatFuel[count] = dynFuel[d];
                count++;
            }

            return count;
        }

        private readonly Vector3[] quadVerts = new Vector3[4];
        private static readonly Vector2[] QuadUvs = { Vector2.zero, Vector2.right, Vector2.one, Vector2.up };
        private static readonly int[] QuadTris = { 0, 2, 1, 0, 3, 2 };

        private void UpdateOverlayQuad(float minX, float minY, float spanX, float spanY)
        {
            var basis = overlayRoot.transform.worldToLocalMatrix * coordinates.CellToWorld;
            // Sit cleanly in front of walls & facilities (-0.12) and gently over actors (-0.36) so smoke truly wraps the room!
            const float z = -0.36f;
            quadVerts[0] = basis.MultiplyPoint3x4(new Vector3(minX, minY, z));
            quadVerts[1] = basis.MultiplyPoint3x4(new Vector3(minX + spanX, minY, z));
            quadVerts[2] = basis.MultiplyPoint3x4(new Vector3(minX + spanX, minY + spanY, z));
            quadVerts[3] = basis.MultiplyPoint3x4(new Vector3(minX, minY + spanY, z));
            overlayMesh.vertices = quadVerts;
            overlayMesh.uv = QuadUvs;
            overlayMesh.triangles = QuadTris;
            overlayMesh.RecalculateBounds();
        }

        private void EndCamera(ScriptableRenderContext context, Camera camera)
        {
            if (camera == host.WorldCamera)
                Shader.SetGlobalFloat(GlobalFluidEnabledId, 0f);
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            world.GasExplosionObserved -= OnGasExplosion;
            RenderPipelineManager.beginCameraRendering -= BeginCamera;
            RenderPipelineManager.endCameraRendering -= EndCamera;
            Shader.SetGlobalFloat(GlobalFluidEnabledId, 0f);
            DestroyRt(obsTex); DestroyRt(velA); DestroyRt(velB);
            DestroyRt(dyeA); DestroyRt(dyeB); DestroyRt(fuelA); DestroyRt(fuelB);
            DestroyRt(curlTex); DestroyRt(divTex); DestroyRt(presA); DestroyRt(presB);
            DestroyObj(overlayRoot);
            DestroyObj(overlayMesh);
            DestroyObj(simMaterial);
            DestroyObj(overlayMaterial);
        }

        private static void DestroyRt(RenderTexture rt)
        {
            if (rt == null) return;
            rt.Release();
            DestroyObj(rt);
        }

        private static void DestroyObj(UnityEngine.Object o)
        {
            if (!o) return;
            if (Application.isPlaying) UnityEngine.Object.Destroy(o);
            else UnityEngine.Object.DestroyImmediate(o);
        }
    }
}
