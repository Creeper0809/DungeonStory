using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using DungeonStory.World.Combat;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using UnityEngine;
using UnityEngine.Rendering;

namespace DungeonStory.World.Presentation
{
    internal enum RuneVfxKind : byte
    {
        Explosion = 0,     // Row 0: 8-frame fiery explosion + billowing smoke ring
        ShockBurst = 1,    // Row 1: 8-frame chain lightning impact burst
        FrostShatter = 2,  // Row 2: 8-frame faceted ice crystal shatter
        AcidSplash = 3,    // Row 3: 8-frame viscous acid / oil / toxic splash
        Shockwave = 4,     // Row 4, cols 0..3: 4-frame directional kinetic crescent
        Firebolt = 5,      // Row 4, col 4: flaming projectile sprite (facing +X)
        ShockOrb = 6,      // Row 4, col 5: crackling lightning orb sprite
        IceLance = 7,      // Row 4, col 6: faceted ice lance sprite
        HealSigil = 8,     // Row 4, col 7: emerald healing / buff pulse
    }

    // Single-draw-call, zero-GC pixel-art flipbook & arc VFX renderer for rune circuits, traps, and weapons.
    // Couples directly with Radiance Cascades GI, Navier-Stokes Fluid, and Surface Stain Buffer.
    internal sealed class RuneSkillVfxView : IDisposable
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct Vertex
        {
            internal Vector3 Position;
            internal Color32 Color;
            internal Vector2 Uv;
        }

        private struct BurstInstance
        {
            internal bool Active;
            internal RuneVfxKind Kind;
            internal Vector2 CellPos;
            internal float SizeCells;
            internal float AngleRad;
            internal float Age;
            internal float Duration;
            internal Color32 Tint;
            internal bool EmitGi;
        }

        private struct ArcInstance
        {
            internal bool Active;
            internal Vector2 FromCell;
            internal Vector2 ToCell;
            internal float Age;
            internal float Duration;
            internal Color32 OuterColor;
            internal Color32 CoreColor;
            internal int Seed;
        }

        private struct SparkInstance
        {
            internal bool Active;
            internal Vector2 CellPos;
            internal Vector2 VelCells;
            internal float Gravity;
            internal float Age;
            internal float Duration;
            internal float PixelSize;
            internal Color32 Color;
        }

        private struct ImmediateQuad
        {
            internal RuneVfxKind Kind;
            internal int FrameCol;
            internal Vector2 CellPos;
            internal float SizeCells;
            internal float AngleRad;
            internal Color32 Tint;
        }

        private const int AtlasCols = 8;
        private const int AtlasRows = 5;
        private const float WorldPixelsPerCell = 24f;
        private const float DepthZ = -0.42f;
        private const int MaxBursts = 256;
        private const int MaxArcs = 128;
        private const int MaxSparks = 512;
        private const int MaxImmediate = 256;

        private static readonly VertexAttributeDescriptor[] Layout =
        {
            new(VertexAttribute.Position, VertexAttributeFormat.Float32, 3),
            new(VertexAttribute.Color, VertexAttributeFormat.UNorm8, 4),
            new(VertexAttribute.TexCoord0, VertexAttributeFormat.Float32, 2),
        };

        private readonly GridCoordinates coordinates;
        private readonly FluidSmoke2DView fluid;
        private readonly RadianceCascades2DView gi;
        private readonly SurfaceStainBufferView stains;
        private readonly GameObject root;
        private readonly Mesh mesh;
        private readonly MeshRenderer renderer;
        private readonly Material material;
        private readonly Texture2D atlas;

        private readonly BurstInstance[] bursts = new BurstInstance[MaxBursts];
        private readonly ArcInstance[] arcs = new ArcInstance[MaxArcs];
        private readonly SparkInstance[] sparks = new SparkInstance[MaxSparks];
        private readonly ImmediateQuad[] immediates = new ImmediateQuad[MaxImmediate];
        private int burstCursor, arcCursor, sparkCursor, immediateCount;

        private readonly List<Vertex> vertices = new(4096);
        private readonly List<int> indices = new(6144);
        private readonly List<ArcInstance> immediateArcs = new(64);
        private uint rng = 0x5EED1234u;
        private double lastSimTime = -1;
        private float poolFireVfxAccum;

        internal static float OverrideStepDt;

        internal RuneSkillVfxView(
            Transform parent,
            GridCoordinates coordinates,
            FluidSmoke2DView fluid,
            RadianceCascades2DView gi,
            SurfaceStainBufferView stains)
        {
            this.coordinates = coordinates;
            this.fluid = fluid;
            this.gi = gi;
            this.stains = stains;

            var shader = Resources.Load<Shader>("RuneSkillVfx");
            atlas = Resources.Load<Texture2D>("RuneSkillVfxAtlas");
            if (shader == null || atlas == null)
            {
                Debug.LogWarning($"RuneSkillVfxView disabled: shader={shader != null}, atlas={atlas != null}");
                return;
            }

            atlas.filterMode = FilterMode.Point;
            atlas.wrapMode = TextureWrapMode.Clamp;

            root = new GameObject("Rune skill pixel VFX", typeof(MeshFilter), typeof(MeshRenderer))
            {
                layer = parent.gameObject.layer
            };
            root.transform.SetParent(parent, false);

            mesh = new Mesh { name = "Rune skill pixel VFX batch", indexFormat = IndexFormat.UInt32 };
            mesh.MarkDynamic();
            root.GetComponent<MeshFilter>().sharedMesh = mesh;

            material = new Material(shader) { name = "Rune skill pixel VFX", mainTexture = atlas };
            renderer = root.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.sortingOrder = 40;
            renderer.enabled = false;
        }

        internal bool IsReady => renderer != null && atlas != null;

        internal void HandleCombatReaction(GridWorld world, in CombatReactionNotice notice)
        {
            if (!IsReady || world == null || notice.VisualCue == CombatReactionVisualCue.None) return;
            if (!TryResolveActorCenter(world, notice.OriginTarget, out var originPos)) return;
            float scale = Mathf.Clamp(1.0f + 0.18f * Mathf.Clamp((float)notice.ConsumedAmount, 0f, 5f), 1.0f, 1.9f);

            switch (notice.VisualCue)
            {
                case CombatReactionVisualCue.Explosion:
                    SpawnBurst(RuneVfxKind.Explosion, originPos, sizeCells: 1.9f * scale, durationSec: 0.44f);
                    SpawnBurst(RuneVfxKind.Shockwave, originPos, sizeCells: 1.85f * scale, durationSec: 0.24f, emitCoupledWorldFx: false);
                    break;

                case CombatReactionVisualCue.ShockChain:
                    SpawnBurst(RuneVfxKind.ShockBurst, originPos, sizeCells: 1.45f * scale, durationSec: 0.34f);
                    Vector2 prevPos = originPos;
                    var targets = notice.AffectedTargets;
                    if (targets != null)
                    {
                        var outer = new Color32(82, 212, 255, 255);
                        var core = new Color32(246, 254, 255, 255);
                        for (int i = 0; i < targets.Count; i++)
                        {
                            string id = targets[i];
                            if (string.IsNullOrEmpty(id) || StringComparer.Ordinal.Equals(id, notice.OriginTarget)) continue;
                            if (!TryResolveActorCenter(world, id, out var targetPos)) continue;
                            SpawnLightningArc(prevPos, targetPos, 0.26f, outer, core);
                            SpawnBurst(RuneVfxKind.ShockBurst, targetPos, sizeCells: 1.35f, durationSec: 0.30f);
                            prevPos = targetPos;
                        }
                    }
                    break;

                case CombatReactionVisualCue.FrostShatter:
                    SpawnBurst(RuneVfxKind.FrostShatter, originPos, sizeCells: 1.65f * scale, durationSec: 0.38f);
                    break;

                case CombatReactionVisualCue.SteamQuench:
                    SpawnBurst(RuneVfxKind.AcidSplash, originPos, sizeCells: 1.45f, durationSec: 0.32f,
                        tint: new Color32(224, 242, 255, 225), emitCoupledWorldFx: false);
                    fluid?.PushSplat(originPos, 0.72f, new Vector2(0f, 2.2f),
                        new Color(0.55f, 0f, 0f, 0.45f), swirl: 1.6f, radialBlast: 1.4f, fuelDust: 0f);
                    SpawnSparks(originPos, 7, new Color32(240, 250, 255, 245), new Color32(168, 214, 242, 210),
                        0.9f, 2.6f, -3.2f, 0.36f, 1.3f);
                    break;

                case CombatReactionVisualCue.AcidSplash:
                    SpawnBurst(RuneVfxKind.AcidSplash, originPos, sizeCells: 1.55f * scale, durationSec: 0.36f);
                    break;

                case CombatReactionVisualCue.Shockwave:
                    SpawnBurst(RuneVfxKind.Shockwave, originPos, sizeCells: 1.75f * scale, durationSec: 0.26f);
                    break;
            }
        }

        internal void HandleLiquidConduction(GridWorld world, LiquidConductionEvent ev)
        {
            if (!IsReady || world == null || ev == null || ev.ElectrifiedCells.Count == 0) return;
            var outer = new Color32(82, 212, 255, 255);
            var core = new Color32(246, 254, 255, 255);
            var originPos = new Vector2(ev.Origin.X + 0.5f, ev.Origin.Y + 0.28f);
            SpawnBurst(RuneVfxKind.ShockBurst, originPos, sizeCells: 1.45f, durationSec: 0.34f);

            Vector2 prev = originPos;
            int step = Math.Max(1, ev.ElectrifiedCells.Count / 6);
            for (int i = 1; i < ev.ElectrifiedCells.Count; i += step)
            {
                var c = ev.ElectrifiedCells[i];
                var pos = new Vector2(c.X + 0.5f, c.Y + 0.25f);
                SpawnLightningArc(prev, pos, 0.24f, outer, core);
                SpawnSparks(pos, 4, core, outer, 1.4f, 3.8f, 3.0f, 0.24f, 1.15f);
                prev = pos;
            }
            for (int i = 0; i < ev.AffectedActors.Count; i++)
            {
                if (!TryResolveActorCenter(world, ev.AffectedActors[i], out var actorPos)) continue;
                SpawnLightningArc(new Vector2(actorPos.x, actorPos.y - 0.72f), actorPos, 0.26f, outer, core);
                SpawnBurst(RuneVfxKind.ShockBurst, actorPos, sizeCells: 1.35f, durationSec: 0.30f);
            }
        }

        internal void HandleLiquidPoolIgnited(CellCoord cell)
        {
            if (!IsReady) return;
            var pos = new Vector2(cell.X + 0.5f, cell.Y + 0.35f);
            SpawnBurst(RuneVfxKind.Explosion, pos, sizeCells: 1.35f, durationSec: 0.36f);
        }

        internal void HandleLiquidBoil(in LiquidBoilNotice notice)
        {
            if (!IsReady) return;
            var pos = new Vector2(notice.Cell.X + 0.5f, notice.Cell.Y + 0.32f);
            fluid?.PushSplat(pos, 0.52f, new Vector2(0f, 1.8f),
                new Color(0.45f, 0f, 0f, 0.38f), swirl: 1.1f, radialBlast: 0.7f, fuelDust: 0f);
            SpawnSparks(pos, 3, new Color32(238, 248, 255, 225), new Color32(174, 214, 240, 185),
                0.5f, 1.6f, -2.8f, 0.32f, 1.15f);
        }

        private static bool TryResolveActorCenter(GridWorld world, string actorId, out Vector2 center)
        {
            if (!string.IsNullOrEmpty(actorId))
            {
                if (CharacterSpriteBatch.TryReadVisualCell(actorId, out var vis))
                {
                    center = new Vector2(vis.x, vis.y + 0.92f);
                    return true;
                }
                if (world.TryReadActorCell(actorId, out var cell))
                {
                    center = new Vector2(cell.X + 0.5f, cell.Y + 0.92f);
                    return true;
                }
            }
            center = default;
            return false;
        }

        internal void ClearAll()
        {
            Array.Clear(bursts, 0, bursts.Length);
            Array.Clear(arcs, 0, arcs.Length);
            Array.Clear(sparks, 0, sparks.Length);
            immediateCount = 0;
            immediateArcs.Clear();
            lastSimTime = -1;
            if (renderer != null) renderer.enabled = false;
        }

        internal void ClearImmediates()
        {
            immediateCount = 0;
            immediateArcs.Clear();
        }

        internal void SpawnBurst(
            RuneVfxKind kind,
            Vector2 cellPos,
            float sizeCells = 2.0f,
            float durationSec = 0.42f,
            float angleRad = 0f,
            Color32? tint = null,
            bool emitCoupledWorldFx = true)
        {
            if (!IsReady) return;
            Color32 resolvedTint = tint ?? (kind == RuneVfxKind.AcidSplash
                ? new Color32(138, 255, 92, 255)
                : new Color32(255, 255, 255, 255));
            bursts[burstCursor] = new BurstInstance
            {
                Active = true,
                Kind = kind,
                CellPos = cellPos,
                SizeCells = Mathf.Max(0.4f, sizeCells),
                AngleRad = angleRad,
                Age = 0f,
                Duration = Mathf.Max(0.08f, durationSec),
                Tint = resolvedTint,
                EmitGi = emitCoupledWorldFx,
            };
            burstCursor = (burstCursor + 1) % MaxBursts;

            if (!emitCoupledWorldFx) return;

            // Couple immediately with Navier-Stokes fluid, Surface Stain Buffer, and pixel sparks!
            switch (kind)
            {
                case RuneVfxKind.Explosion:
                    fluid?.PushSplat(cellPos, Mathf.Clamp(sizeCells * 0.36f, 0.45f, 1.05f), new Vector2(0f, 1.3f),
                        new Color(0.32f, 0f, 0.24f, 0f), swirl: 2.4f, radialBlast: 5.5f, fuelDust: 0f);
                    stains?.Stamp(cellPos, Mathf.Clamp(sizeCells * 0.55f, 0.8f, 1.8f), new Color(0f, 0.72f, 0f, 0f), NextFloat() * 100f);
                    stains?.FlushStampsNow();
                    SpawnSparks(cellPos, 10, new Color32(255, 242, 168, 255), new Color32(240, 112, 42, 235), 2.4f, 6.2f, 8.5f, 0.36f, 1.5f);
                    break;

                case RuneVfxKind.ShockBurst:
                    fluid?.PushSplat(cellPos, 0.65f, new Vector2(0.8f, 0.9f),
                        new Color(0.06f, 0.55f, 0f, 0f), swirl: 1.5f, radialBlast: 2.4f, fuelDust: 0f);
                    stains?.Stamp(cellPos, 0.95f, new Color(0f, 0.22f, 0f, 0.65f), NextFloat() * 100f);
                    stains?.FlushStampsNow();
                    SpawnSparks(cellPos, 8, new Color32(236, 252, 255, 255), new Color32(72, 198, 255, 240), 2.6f, 5.8f, 2.5f, 0.26f, 1.25f);
                    break;

                case RuneVfxKind.FrostShatter:
                    fluid?.PushSplat(cellPos, 0.75f, new Vector2(0f, 0.5f),
                        new Color(0f, 0.25f, 0f, 0.75f), swirl: 0.9f, radialBlast: 2.2f, fuelDust: 0f);
                    stains?.Stamp(cellPos, 1.15f, new Color(0f, 0f, 0f, 0.85f), NextFloat() * 100f);
                    stains?.FlushStampsNow();
                    SpawnSparks(cellPos, 9, new Color32(240, 252, 255, 255), new Color32(96, 206, 255, 235), 1.8f, 4.6f, 5.5f, 0.34f, 1.4f);
                    break;

                case RuneVfxKind.AcidSplash:
                    fluid?.PushSplat(cellPos, 0.72f, new Vector2(0f, 0.8f),
                        new Color(0.05f, 0.65f, 0f, 0f), swirl: 1.1f, radialBlast: 1.8f, fuelDust: 0f);
                    stains?.Stamp(cellPos, 1.05f, new Color(0f, 0f, 0.75f, 0f), NextFloat() * 100f);
                    stains?.FlushStampsNow();
                    SpawnSparks(cellPos, 8, new Color32(196, 255, 96, 255), new Color32(72, 196, 86, 235), 1.6f, 4.2f, 9.5f, 0.35f, 1.4f);
                    break;

                case RuneVfxKind.Shockwave:
                    SpawnSparks(cellPos, 6, new Color32(255, 244, 204, 245), new Color32(188, 152, 102, 220), 2.0f, 4.5f, 4.0f, 0.24f, 1.25f);
                    break;

                case RuneVfxKind.HealSigil:
                    SpawnSparks(cellPos, 7, new Color32(226, 255, 224, 255), new Color32(82, 236, 146, 235), 0.7f, 2.2f, -3.4f, 0.42f, 1.35f);
                    break;
            }
        }

        internal void SpawnLightningArc(
            Vector2 fromCell,
            Vector2 toCell,
            float durationSec,
            Color32 outerColor,
            Color32 coreColor,
            int seed = 0)
        {
            if (!IsReady) return;
            arcs[arcCursor] = new ArcInstance
            {
                Active = true,
                FromCell = fromCell,
                ToCell = toCell,
                Age = 0f,
                Duration = Mathf.Max(0.04f, durationSec),
                OuterColor = outerColor,
                CoreColor = coreColor,
                Seed = seed != 0 ? seed : (int)(NextUInt() & 0x7FFFFFFF),
            };
            arcCursor = (arcCursor + 1) % MaxArcs;
        }

        internal void SpawnSparks(
            Vector2 cellPos,
            int count,
            Color32 bright,
            Color32 dim,
            float speedMin,
            float speedMax,
            float gravity,
            float durationSec,
            float pixelSize = 1.25f)
        {
            if (!IsReady) return;
            for (int i = 0; i < count; i++)
            {
                float angle = NextFloat() * Mathf.PI * 2f;
                float speed = Mathf.Lerp(speedMin, speedMax, NextFloat());
                sparks[sparkCursor] = new SparkInstance
                {
                    Active = true,
                    CellPos = cellPos + new Vector2((NextFloat() - 0.5f) * 0.25f, (NextFloat() - 0.5f) * 0.25f),
                    VelCells = new Vector2(Mathf.Cos(angle) * speed, Mathf.Sin(angle) * speed + (gravity > 0 ? 1.1f : 0f)),
                    Gravity = gravity,
                    Age = 0f,
                    Duration = durationSec * Mathf.Lerp(0.75f, 1.25f, NextFloat()),
                    PixelSize = pixelSize,
                    Color = (i & 1) == 0 ? bright : dim,
                };
                sparkCursor = (sparkCursor + 1) % MaxSparks;
            }
        }

        // Immediate per-frame helpers for moving projectiles and deterministic showcases.
        internal void DrawImmediateSprite(
            RuneVfxKind kind,
            int frameCol,
            Vector2 cellPos,
            float sizeCells,
            float angleRad = 0f,
            Color32? tint = null)
        {
            if (!IsReady || immediateCount >= MaxImmediate) return;
            immediates[immediateCount++] = new ImmediateQuad
            {
                Kind = kind,
                FrameCol = frameCol,
                CellPos = cellPos,
                SizeCells = Mathf.Max(0.25f, sizeCells),
                AngleRad = angleRad,
                Tint = tint ?? new Color32(255, 255, 255, 255),
            };
        }

        internal void DrawImmediateProjectile(
            RuneVfxKind projectileKind,
            Vector2 cellPos,
            Vector2 velocityOrDir,
            float sizeCells = 1.15f,
            Color32? tint = null)
        {
            float angle = velocityOrDir.sqrMagnitude > 1e-6f
                ? Mathf.Atan2(velocityOrDir.y, velocityOrDir.x)
                : 0f;
            int col = projectileKind switch
            {
                RuneVfxKind.Firebolt => 4,
                RuneVfxKind.ShockOrb => 5,
                RuneVfxKind.IceLance => 6,
                RuneVfxKind.HealSigil => 7,
                _ => 4,
            };
            DrawImmediateSprite(projectileKind, col, cellPos, sizeCells, angle, tint);
        }

        internal void DrawImmediateArc(Vector2 fromCell, Vector2 toCell, Color32 outerColor, Color32 coreColor, int seed)
        {
            if (!IsReady) return;
            immediateArcs.Add(new ArcInstance
            {
                Active = true,
                FromCell = fromCell,
                ToCell = toCell,
                Age = 0f,
                Duration = 1f,
                OuterColor = outerColor,
                CoreColor = coreColor,
                Seed = seed,
            });
        }

        internal void Tick(GridWorld world, bool visible)
        {
            if (!IsReady) return;
            if (!visible)
            {
                renderer.enabled = false;
                ClearImmediates();
                return;
            }

            float dt;
            if (OverrideStepDt > 0f)
            {
                dt = OverrideStepDt;
            }
            else if (world != null)
            {
                double sim = world.Facilities.SimulatedSeconds;
                dt = lastSimTime < 0 ? 0f : Mathf.Clamp((float)(sim - lastSimTime), 0f, 0.1f);
                lastSimTime = sim;
            }
            else
            {
                dt = Mathf.Clamp(Time.unscaledDeltaTime, 0f, 0.1f);
            }

            if (world != null && world.BurningLiquidCellCount > 0 && dt > 0f)
            {
                poolFireVfxAccum += dt;
                if (poolFireVfxAccum >= 0.18f)
                {
                    poolFireVfxAccum = 0f;
                    int count = world.BurningLiquidCellCount;
                    for (int i = 0; i < count; i++)
                    {
                        var c = world.ReadBurningLiquidCell(i);
                        var pos = new Vector2(c.X + 0.5f, c.Y + 0.25f);
                        fluid?.PushSplat(pos, 0.42f, new Vector2(0f, 1.4f),
                            new Color(0.28f, 0f, 0.22f, 0f), swirl: 1.2f, radialBlast: 0.4f, fuelDust: 0f);
                        SpawnSparks(pos, 2, new Color32(255, 232, 128, 245), new Color32(238, 98, 34, 225),
                            0.6f, 2.2f, -3.5f, 0.32f, 1.25f);
                    }
                }
            }

            vertices.Clear();
            indices.Clear();

            // 1. Timed flipbook bursts
            for (int i = 0; i < bursts.Length; i++)
            {
                ref var b = ref bursts[i];
                if (!b.Active) continue;
                float t = Mathf.Clamp01(b.Age / b.Duration);
                ResolveAtlasCell(b.Kind, t, out int row, out int col);
                Color32 tint = b.Tint;
                if (b.Kind == RuneVfxKind.HealSigil)
                {
                    float pulse = 0.72f + Mathf.Sin(t * Mathf.PI) * 0.42f;
                    tint.a = (byte)(tint.a * Mathf.Clamp01(1f - Mathf.Pow(t, 2.2f)));
                    EmitAtlasQuad(b.CellPos, b.SizeCells * pulse, b.AngleRad, row, col, tint);
                }
                else
                {
                    EmitAtlasQuad(b.CellPos, b.SizeCells, b.AngleRad, row, col, tint);
                }

                if (b.EmitGi && t < 0.65f)
                {
                    float flash = Mathf.Pow(1f - t / 0.65f, 1.35f);
                    PushGiFlash(b.Kind, b.CellPos, b.SizeCells, flash);
                }

                b.Age += dt;
                if (b.Age >= b.Duration) b.Active = false;
            }

            // 2. Timed jagged pixel lightning arcs
            for (int i = 0; i < arcs.Length; i++)
            {
                ref var a = ref arcs[i];
                if (!a.Active) continue;
                float fade = 1f - Mathf.Clamp01(a.Age / a.Duration);
                int flickerSeed = a.Seed + (int)(a.Age * 45f) * 31;
                EmitJaggedPixelArc(a.FromCell, a.ToCell, flickerSeed, ScaleAlpha(a.OuterColor, fade), ScaleAlpha(a.CoreColor, fade));
                a.Age += dt;
                if (a.Age >= a.Duration) a.Active = false;
            }

            // 3. Immediate arcs (showcases / live beams)
            for (int i = 0; i < immediateArcs.Count; i++)
            {
                var a = immediateArcs[i];
                EmitJaggedPixelArc(a.FromCell, a.ToCell, a.Seed, a.OuterColor, a.CoreColor);
            }

            // 4. Immediate sprites (flying projectiles / showcase synced frames)
            for (int i = 0; i < immediateCount; i++)
            {
                var q = immediates[i];
                int row = RowForKind(q.Kind);
                EmitAtlasQuad(q.CellPos, q.SizeCells, q.AngleRad, row, Mathf.Clamp(q.FrameCol, 0, AtlasCols - 1), q.Tint);
            }

            // 5. Pixel-snapped sparks / embers
            for (int i = 0; i < sparks.Length; i++)
            {
                ref var s = ref sparks[i];
                if (!s.Active) continue;
                float fade = 1f - Mathf.Clamp01(s.Age / s.Duration);
                EmitSolidPixel(s.CellPos, s.PixelSize, ScaleAlpha(s.Color, fade));
                s.VelCells.y -= s.Gravity * dt;
                s.VelCells *= Mathf.Clamp01(1f - 2.4f * dt);
                s.CellPos += s.VelCells * dt;
                s.Age += dt;
                if (s.Age >= s.Duration) s.Active = false;
            }

            ClearImmediates();
            UploadMesh();
        }

        private static int RowForKind(RuneVfxKind kind) => kind switch
        {
            RuneVfxKind.Explosion => 0,
            RuneVfxKind.ShockBurst => 1,
            RuneVfxKind.FrostShatter => 2,
            RuneVfxKind.AcidSplash => 3,
            _ => 4,
        };

        private static void ResolveAtlasCell(RuneVfxKind kind, float normalizedTime, out int row, out int col)
        {
            row = RowForKind(kind);
            switch (kind)
            {
                case RuneVfxKind.Shockwave:
                    col = Mathf.Clamp(Mathf.FloorToInt(normalizedTime * 4f), 0, 3);
                    break;
                case RuneVfxKind.Firebolt:
                    col = 4;
                    break;
                case RuneVfxKind.ShockOrb:
                    col = 5;
                    break;
                case RuneVfxKind.IceLance:
                    col = 6;
                    break;
                case RuneVfxKind.HealSigil:
                    col = 7;
                    break;
                default:
                    col = Mathf.Clamp(Mathf.FloorToInt(normalizedTime * AtlasCols), 0, AtlasCols - 1);
                    break;
            }
        }

        private void PushGiFlash(RuneVfxKind kind, Vector2 cellPos, float sizeCells, float flash)
        {
            if (gi == null) return;
            float r = Mathf.Clamp(sizeCells * 0.24f, 0.26f, 0.55f);
            Color hdr = kind switch
            {
                RuneVfxKind.Explosion => new Color(28f * flash, 12.5f * flash, 2.8f * flash, 1f),
                RuneVfxKind.ShockBurst => new Color(4.5f * flash, 16.5f * flash, 26f * flash, 1f),
                RuneVfxKind.FrostShatter => new Color(5.5f * flash, 15.5f * flash, 23f * flash, 1f),
                RuneVfxKind.AcidSplash => new Color(7.5f * flash, 17.5f * flash, 3.2f * flash, 1f),
                RuneVfxKind.Shockwave => new Color(16f * flash, 12.5f * flash, 6.2f * flash, 1f),
                RuneVfxKind.HealSigil => new Color(3.6f * flash, 15.5f * flash, 8.2f * flash, 1f),
                _ => new Color(18f * flash, 9f * flash, 2.5f * flash, 1f),
            };
            gi.PushDynamicEmitter(cellPos, r, hdr);
        }

        private void EmitAtlasQuad(Vector2 cellPos, float sizeCells, float angleRad, int row, int col, Color32 tint)
        {
            // Snap center to the 24px/cell world pixel grid for crisp pixel-art stability.
            float sx = Mathf.Round(cellPos.x * WorldPixelsPerCell) / WorldPixelsPerCell;
            float sy = Mathf.Round(cellPos.y * WorldPixelsPerCell) / WorldPixelsPerCell;
            float half = sizeCells * 0.5f;
            float c = Mathf.Cos(angleRad);
            float s = Mathf.Sin(angleRad);

            Vector2 right = new Vector2(c * half, s * half);
            Vector2 up = new Vector2(-s * half, c * half);

            Vector3 p0 = CellToLocal(sx - right.x - up.x, sy - right.y - up.y);
            Vector3 p1 = CellToLocal(sx + right.x - up.x, sy + right.y - up.y);
            Vector3 p2 = CellToLocal(sx + right.x + up.x, sy + right.y + up.y);
            Vector3 p3 = CellToLocal(sx - right.x + up.x, sy - right.y + up.y);

            const float pad = 0.008f;
            float u0 = (col + pad) / AtlasCols;
            float u1 = (col + 1f - pad) / AtlasCols;
            float vTop = 1f - (row + pad) / AtlasRows;
            float vBot = 1f - (row + 1f - pad) / AtlasRows;

            int vStart = vertices.Count;
            vertices.Add(new Vertex { Position = p0, Uv = new Vector2(u0, vBot), Color = tint });
            vertices.Add(new Vertex { Position = p1, Uv = new Vector2(u1, vBot), Color = tint });
            vertices.Add(new Vertex { Position = p2, Uv = new Vector2(u1, vTop), Color = tint });
            vertices.Add(new Vertex { Position = p3, Uv = new Vector2(u0, vTop), Color = tint });
            AddQuadIndices(vStart);
        }

        private void EmitSolidPixel(Vector2 cellPos, float pixelSize, Color32 color)
        {
            float step = 1f / WorldPixelsPerCell;
            float sx = Mathf.Round(cellPos.x * WorldPixelsPerCell) * step;
            float sy = Mathf.Round(cellPos.y * WorldPixelsPerCell) * step;
            float half = 0.5f * pixelSize * step;

            Vector3 p0 = CellToLocal(sx - half, sy - half);
            Vector3 p1 = CellToLocal(sx + half, sy - half);
            Vector3 p2 = CellToLocal(sx + half, sy + half);
            Vector3 p3 = CellToLocal(sx - half, sy + half);

            int vStart = vertices.Count;
            var negUv = new Vector2(-1f, -1f);
            vertices.Add(new Vertex { Position = p0, Uv = negUv, Color = color });
            vertices.Add(new Vertex { Position = p1, Uv = negUv, Color = color });
            vertices.Add(new Vertex { Position = p2, Uv = negUv, Color = color });
            vertices.Add(new Vertex { Position = p3, Uv = negUv, Color = color });
            AddQuadIndices(vStart);
        }

        private void EmitJaggedPixelArc(Vector2 a, Vector2 b, int seed, Color32 outerColor, Color32 coreColor)
        {
            Vector2 delta = b - a;
            float dist = delta.magnitude;
            if (dist < 0.05f) return;
            Vector2 perp = new Vector2(-delta.y, delta.x) / dist;
            int segments = Mathf.Clamp(Mathf.CeilToInt(dist * 3.5f), 5, 16);

            Vector2 prev = a;
            for (int s = 1; s <= segments; s++)
            {
                float t = s / (float)segments;
                float envelope = Mathf.Sin(t * Mathf.PI);
                float jitter = s == segments ? 0f : HashSigned(seed + s * 97) * 0.36f * envelope;
                Vector2 next = Vector2.Lerp(a, b, t) + perp * jitter;
                EmitPixelLine(prev, next, outerColor, 2.2f);
                EmitPixelLine(prev, next, coreColor, 1.15f);
                // Occasional crisp secondary fork off mid-segments for real lightning silhouette!
                if (s > 1 && s < segments - 1 && (HashSigned(seed + s * 193) > 0.42f))
                {
                    float forkSign = HashSigned(seed + s * 311) >= 0f ? 1f : -1f;
                    Vector2 branchEnd = next + (delta / dist * 0.35f + perp * forkSign * 0.55f) * Mathf.Min(dist * 0.28f, 0.85f);
                    EmitPixelLine(next, branchEnd, ScaleAlpha(outerColor, 0.72f), 1.3f);
                }
                prev = next;
            }
        }

        private void EmitPixelLine(Vector2 a, Vector2 b, Color32 color, float pixelWidth)
        {
            float dist = Vector2.Distance(a, b);
            int steps = Mathf.Max(2, Mathf.CeilToInt(dist * WorldPixelsPerCell * 0.85f));
            for (int i = 0; i <= steps; i++)
            {
                Vector2 p = Vector2.Lerp(a, b, i / (float)steps);
                EmitSolidPixel(p, pixelWidth, color);
            }
        }

        private Vector3 CellToLocal(float cx, float cy) =>
            coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(cx, cy, DepthZ));

        private void AddQuadIndices(int vStart)
        {
            indices.Add(vStart);
            indices.Add(vStart + 1);
            indices.Add(vStart + 2);
            indices.Add(vStart);
            indices.Add(vStart + 2);
            indices.Add(vStart + 3);
        }

        private void UploadMesh()
        {
            if (vertices.Count == 0)
            {
                renderer.enabled = false;
                return;
            }

            mesh.SetVertexBufferParams(vertices.Count, Layout);
            mesh.SetVertexBufferData(vertices, 0, 0, vertices.Count, 0, MeshUpdateFlags.DontRecalculateBounds);
            mesh.SetIndexBufferParams(indices.Count, IndexFormat.UInt32);
            mesh.SetIndexBufferData(indices, 0, 0, indices.Count, MeshUpdateFlags.DontRecalculateBounds);
            mesh.subMeshCount = 1;
            mesh.SetSubMesh(0, new SubMeshDescriptor(0, indices.Count, MeshTopology.Triangles), MeshUpdateFlags.DontRecalculateBounds);
            mesh.RecalculateBounds();
            renderer.enabled = true;
        }

        private static Color32 ScaleAlpha(Color32 c, float factor)
        {
            c.a = (byte)Mathf.Clamp(Mathf.RoundToInt(c.a * factor), 0, 255);
            return c;
        }

        private static float HashSigned(int x)
        {
            unchecked
            {
                uint u = (uint)x * 0x27d4eb2du;
                u = (u ^ (u >> 15)) * 0x85ebca6bu;
                u ^= u >> 13;
                return ((u & 0xFFFFu) / 32767.5f) - 1f;
            }
        }

        private uint NextUInt()
        {
            rng ^= rng << 13;
            rng ^= rng >> 17;
            rng ^= rng << 5;
            return rng;
        }

        private float NextFloat() => (NextUInt() & 0xFFFFu) / 65535f;

        public void Dispose()
        {
            if (root != null)
            {
                root.SetActive(false);
                UnityEngine.Object.Destroy(root);
            }
            if (mesh != null) UnityEngine.Object.Destroy(mesh);
            if (material != null) UnityEngine.Object.Destroy(material);
        }
    }
}
