using System;
using System.Collections.Generic;
using DungeonStory.World.Industry;
using DungeonStory.World.Spatial;
using UnityEngine;
using WorldGrid = DungeonStory.World.Spatial.Grid;

namespace DungeonStory.World.Presentation
{
    // Standalone, zero-per-frame-GC GPU-animated ambient particle & micro-motion batch.
    // Rebuilds ONE static mesh only when facilities or terrain change; every ember, smoke puff,
    // steam curl, slime bubble, electric spark, mana mote, water glint, and falling leaf
    // animates 100% on the GPU via _DungeonAmbientTime (world.Facilities.SimulatedSeconds).
    internal sealed class FacilityAmbientMotionView : IDisposable
    {
        private readonly GameObject root;
        private readonly Mesh mesh;
        private readonly Material material;
        private long lastLayoutRevision = -1;
        private long lastTerrainRevision = -1;
        private string hiddenFacility;
        internal void HideFacility(string id)
        {
            if (hiddenFacility == id) return;
            hiddenFacility = id; lastLayoutRevision = -1;
        }

        private readonly List<Vector3> verts = new();
        private readonly List<Vector4> uv0 = new();
        private readonly List<Vector4> uv1 = new();
        private readonly List<Vector4> uv2 = new();
        private readonly List<Color32> colors = new();
        private readonly List<int> indices = new();

        internal FacilityAmbientMotionView(Transform parent)
        {
            var shader = Resources.Load<Shader>("AmbientMotion");
            if (!shader) throw new InvalidOperationException("Missing AmbientMotion shader.");
            material = new Material(shader) { name = "Facility living ambient motion" };
            material.SetFloat("_PixelSnap", 64f);

            mesh = new Mesh { name = "FacilityAmbientMotion" };
            root = new GameObject("Facility ambient motion", typeof(MeshFilter), typeof(MeshRenderer));
            root.transform.SetParent(parent, false);
            root.layer = parent.gameObject.layer;
            root.GetComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = root.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.sortingOrder = 14;
        }

        internal void Sync(FacilitySystem facilities, WorldGrid grid, GridCoordinates coordinates)
        {
            if (facilities == null || grid == null) return;
            if (facilities.LayoutRevision == lastLayoutRevision && grid.TerrainRevision == lastTerrainRevision) return;
            lastLayoutRevision = facilities.LayoutRevision;
            lastTerrainRevision = grid.TerrainRevision;

            // Align local transform with cell-to-world so vertex shader works cleanly in exact cell space!
            var basis = coordinates.CellToWorld;
            root.transform.position = basis.MultiplyPoint3x4(Vector3.zero);
            root.transform.rotation = basis.rotation;
            root.transform.localScale = new Vector3(
                basis.MultiplyVector(Vector3.right).magnitude,
                basis.MultiplyVector(Vector3.up).magnitude,
                basis.MultiplyVector(Vector3.forward).magnitude);

            verts.Clear(); uv0.Clear(); uv1.Clear(); uv2.Clear(); colors.Clear(); indices.Clear();

            foreach (var node in facilities.Snapshots)
            {
                if (node.Ruined || node.Id == hiddenFacility) continue;
                EmitForFacility(node);
            }

            mesh.Clear();
            mesh.SetVertices(verts);
            mesh.SetUVs(0, uv0);
            mesh.SetUVs(1, uv1);
            mesh.SetUVs(2, uv2);
            mesh.SetColors(colors);
            mesh.SetTriangles(indices, 0, true);
            // Generous bounds so GPU-displaced wisps/leaves never frustum-cull when anchor is near screen edge
            mesh.bounds = new Bounds(
                new Vector3(grid.Width * 0.5f, grid.Height * 0.5f, 0.15f),
                new Vector3(grid.Width + 12f, grid.Height + 12f, 4f));
        }

        private void EmitForFacility(in FacilitySnapshot node)
        {
            float bx = node.Cell.X;
            float by = node.Cell.Y;
            uint seed = Hash(node.Id);
            const float px = 1f / 64f;

            switch (node.Definition.Id)
            {
                case "decor:roof-chimney":
                    // Cozy pixel smoke puffs drifting up from the stone chimney into the twilight sky
                    for (int i = 0; i < 7; i++)
                    {
                        float phase = (i / 7f) + Rand01(ref seed) * 0.10f;
                        AddParticle(
                            bx + 0.48f + (Rand01(ref seed) - 0.5f) * 0.14f,
                            by + 0.88f,
                            halfW: 7.5f * px, halfH: 6.0f * px,
                            phase: phase, period: 5.0f + Rand01(ref seed) * 1.4f,
                            rise: 2.45f + Rand01(ref seed) * 0.6f,
                            sway: 0.24f, mode: 1f, swayFreq: 1.0f,
                            driftX: 1.25f + Rand01(ref seed) * 0.35f, growth: 1.25f,
                            color: new Color32(178, 192, 204, 112));
                    }
                    break;

                case "decor:apothecary-bench":
                    // Gentle rising emerald tonic bubbles inside the distillation flask
                    for (int i = 0; i < 4; i++)
                    {
                        AddParticle(
                            bx + 0.40f + Rand01(ref seed) * 0.24f,
                            by + 1.02f,
                            halfW: 1.25f * px, halfH: 1.25f * px,
                            phase: i * 0.25f + Rand01(ref seed) * 0.12f,
                            period: 2.4f + Rand01(ref seed) * 0.8f,
                            rise: 0.36f, sway: 0.03f, mode: 0f, swayFreq: 1.8f,
                            driftX: 0f, growth: 0f,
                            color: new Color32(138, 246, 152, 185));
                    }
                    break;

                case "decor:corruption-chair":
                    // Swirling arcane amethyst corruption motes rising around the ritual prism
                    for (int i = 0; i < 8; i++)
                    {
                        bool bright = (i & 1) == 0;
                        AddParticle(
                            bx + 0.45f + Rand01(ref seed) * 1.10f,
                            by + 0.90f + Rand01(ref seed) * 0.85f,
                            halfW: 1.5f * px, halfH: 1.5f * px,
                            phase: i / 8f + Rand01(ref seed) * 0.12f,
                            period: 3.4f + Rand01(ref seed) * 1.2f,
                            rise: 1.25f, sway: 0.22f, mode: 0f, swayFreq: 2.0f,
                            driftX: 0f, growth: 0f,
                            color: bright ? new Color32(218, 122, 255, 205) : new Color32(156, 68, 232, 180));
                    }
                    break;

                case "decor:incense-brazier":
                    // Hypnotic curling pale-violet incense smoke wisps drifting upward
                    for (int i = 0; i < 5; i++)
                    {
                        AddParticle(
                            bx + 0.42f + Rand01(ref seed) * 0.16f,
                            by + 1.05f,
                            halfW: 4.5f * px, halfH: 3.5f * px,
                            phase: i / 5f + Rand01(ref seed) * 0.15f,
                            period: 4.2f + Rand01(ref seed) * 1.1f,
                            rise: 1.75f, sway: 0.18f, mode: 1f, swayFreq: 1.3f,
                            driftX: 0.08f, growth: 0.85f,
                            color: new Color32(198, 128, 242, 95));
                    }
                    break;

                case "decor:gruel-cauldron":
                    // Warm institutional gruel steam rising from the iron pot
                    for (int i = 0; i < 4; i++)
                    {
                        AddParticle(
                            bx + 0.45f + Rand01(ref seed) * 0.40f,
                            by + 1.15f,
                            halfW: 4.0f * px, halfH: 3.0f * px,
                            phase: i / 4f + Rand01(ref seed) * 0.15f,
                            period: 3.6f + Rand01(ref seed) * 0.9f,
                            rise: 1.15f, sway: 0.12f, mode: 1f, swayFreq: 1.4f,
                            driftX: 0.05f, growth: 0.65f,
                            color: new Color32(216, 206, 188, 92));
                    }
                    break;

                case "decor:inquisitor-desk":
                    // Sinister glowing blood-red embers drifting up from the branding iron coals
                    for (int i = 0; i < 6; i++)
                    {
                        bool hot = (i & 1) == 0;
                        AddParticle(
                            bx + 1.42f + Rand01(ref seed) * 0.38f,
                            by + 0.98f,
                            halfW: 1.25f * px, halfH: 1.25f * px,
                            phase: i / 6f + Rand01(ref seed) * 0.14f,
                            period: 2.2f + Rand01(ref seed) * 0.9f,
                            rise: 1.15f, sway: 0.09f, mode: 0f, swayFreq: 2.4f,
                            driftX: 0.03f, growth: 0f,
                            color: hot ? new Color32(255, 116, 44, 215) : new Color32(214, 34, 32, 195));
                    }
                    break;

                case "decor:oak-tree":
                    // Gently fluttering seasonal petals/leaves/frost drifting from the grand oak canopy across the yard
                    for (int i = 0; i < 14; i++)
                    {
                        bool bright = (i & 1) == 0;
                        AddParticle(
                            bx - 1.2f + Rand01(ref seed) * 3.8f,
                            by + 2.8f + Rand01(ref seed) * 2.4f,
                            halfW: 2.2f * px, halfH: 1.6f * px,
                            phase: i / 14f + Rand01(ref seed) * 0.08f,
                            period: 5.4f + Rand01(ref seed) * 2.8f,
                            rise: -(2.8f + Rand01(ref seed) * 1.8f),
                            sway: 0.55f + Rand01(ref seed) * 0.35f,
                            mode: 5f, swayFreq: 2.0f,
                            driftX: 1.2f + Rand01(ref seed) * 1.6f, growth: 0f,
                            color: bright ? new Color32(118, 174, 68, 235) : new Color32(78, 138, 56, 230));
                    }
                    // Subtle warm twilight firefly motes around the oak yard
                    for (int i = 0; i < 3; i++)
                    {
                        AddParticle(
                            bx - 0.9f + Rand01(ref seed) * 2.8f,
                            by + 0.8f + Rand01(ref seed) * 2.2f,
                            halfW: 1.25f * px, halfH: 1.25f * px,
                            phase: Rand01(ref seed), period: 5.5f + Rand01(ref seed) * 2.0f,
                            rise: 0.75f, sway: 0.35f, mode: 0f, swayFreq: 1.5f,
                            driftX: 0.12f, growth: 0f,
                            color: new Color32(238, 232, 142, 155));
                    }
                    break;

                case "smelting-kiln":
                case "staffed-smelting-kiln":
                    // Dancing firebox flames inside the forge smelter
                    for (int i = 0; i < 3; i++)
                    {
                        AddParticle(
                            bx + 0.88f + i * 0.16f,
                            by + 0.30f,
                            halfW: 3.5f * px, halfH: 5.5f * px,
                            phase: i * 0.33f + Rand01(ref seed) * 0.1f,
                            period: 1.0f, rise: 0.08f, sway: 0.03f,
                            mode: 2f, swayFreq: 1f, driftX: 0f, growth: 0f,
                            color: i == 1 ? new Color32(255, 194, 64, 210) : new Color32(255, 112, 24, 195));
                    }
                    // Rising glowing forge embers
                    for (int i = 0; i < 6; i++)
                    {
                        AddParticle(
                            bx + 0.72f + Rand01(ref seed) * 0.65f,
                            by + 0.42f,
                            halfW: 1.25f * px, halfH: 1.25f * px,
                            phase: i / 6f + Rand01(ref seed) * 0.1f,
                            period: 2.2f + Rand01(ref seed) * 1.1f,
                            rise: 1.35f + Rand01(ref seed) * 0.55f,
                            sway: 0.14f, mode: 0f, swayFreq: 1.5f,
                            driftX: (Rand01(ref seed) - 0.5f) * 0.25f, growth: -0.25f,
                            color: (i & 1) == 0 ? new Color32(255, 186, 62, 230) : new Color32(255, 116, 32, 215));
                    }
                    break;

                case "water-boiling-stove":
                    // Cozy hearth flames in the tavern kitchen stove
                    for (int i = 0; i < 2; i++)
                    {
                        AddParticle(
                            bx + 0.76f + i * 0.16f,
                            by + 0.27f,
                            halfW: 3.0f * px, halfH: 4.5f * px,
                            phase: i * 0.45f + Rand01(ref seed) * 0.1f,
                            period: 1.0f, rise: 0.06f, sway: 0.025f,
                            mode: 2f, swayFreq: 1f, driftX: 0f, growth: 0f,
                            color: i == 0 ? new Color32(255, 178, 52, 200) : new Color32(255, 122, 30, 185));
                    }
                    // Warm simmering pot steam wisps above the cauldron
                    for (int i = 0; i < 4; i++)
                    {
                        AddParticle(
                            bx + 0.75f + (Rand01(ref seed) - 0.5f) * 0.28f,
                            by + 1.18f,
                            halfW: 3.5f * px, halfH: 3.0f * px,
                            phase: i / 4f + Rand01(ref seed) * 0.1f,
                            period: 2.8f + Rand01(ref seed) * 0.8f,
                            rise: 0.95f, sway: 0.10f, mode: 1f, swayFreq: 1.2f,
                            driftX: 0.08f, growth: 0.55f,
                            color: new Color32(242, 236, 224, 88));
                    }
                    break;

                case "decor:trap-slime-tank":
                    // Rising toxic lime bubbles strictly inside the green glass vat (2-cell wide, center at bx + 1.0)
                    for (int i = 0; i < 5; i++)
                    {
                        AddParticle(
                            bx + 0.72f + Rand01(ref seed) * 0.56f,
                            by - 0.78f,
                            halfW: 1.5f * px, halfH: 1.5f * px,
                            phase: i / 5f + Rand01(ref seed) * 0.12f,
                            period: 1.8f + Rand01(ref seed) * 0.9f,
                            rise: 0.58f, sway: 0.03f, mode: 0f, swayFreq: 1.5f,
                            driftX: 0f, growth: 0.15f,
                            color: new Color32(194, 255, 134, 225));
                    }
                    // Dripping emerald slime drops falling dead-center from the nozzle (bx + 1.0) down to the floor
                    for (int i = 0; i < 2; i++)
                    {
                        AddParticle(
                            bx + 1.00f,
                            by - 1.16f,
                            halfW: 1.5f * px, halfH: 2.5f * px,
                            phase: i * 0.5f + Rand01(ref seed) * 0.1f,
                            period: 2.3f, rise: -1.70f, sway: 0f,
                            mode: 0f, swayFreq: 0f, driftX: 0f, growth: 0f,
                            color: new Color32(138, 246, 74, 235));
                    }
                    break;

                case "decor:trap-magnet":
                    // Crackling electric arc sparks centered directly between the two horseshoe poles (bx + 1.0)
                    for (int i = 0; i < 3; i++)
                    {
                        AddParticle(
                            bx + 1.00f,
                            by - 1.16f + (i - 1) * 0.04f,
                            halfW: 13f * px, halfH: 3.5f * px,
                            phase: i * 0.33f + Rand01(ref seed) * 0.15f,
                            period: 1.8f + i * 0.42f, rise: 0.035f, sway: 0.06f,
                            mode: 3f, swayFreq: 1f, driftX: 0f, growth: 0f,
                            color: i == 1 ? new Color32(232, 250, 255, 240) : new Color32(118, 218, 255, 225));
                    }
                    break;

                case "burst-turret":
                    // Subtle glowing ember sparks drifting from the gargoyle's jaw
                    for (int i = 0; i < 2; i++)
                    {
                        AddParticle(
                            bx + 0.55f + (Rand01(ref seed) - 0.5f) * 0.18f,
                            by + 0.88f,
                            halfW: 1.25f * px, halfH: 1.25f * px,
                            phase: i * 0.5f + Rand01(ref seed) * 0.1f,
                            period: 2.2f, rise: 0.65f, sway: 0.08f,
                            mode: 0f, swayFreq: 1.5f, driftX: -0.15f, growth: 0f,
                            color: new Color32(255, 148, 48, 200));
                    }
                    break;

                case "dungeon-stone":
                case "dungeon-core":
                    // Serene violet mana motes spiraling upward around the Dungeon Stone
                    for (int i = 0; i < 8; i++)
                    {
                        bool bright = (i & 1) == 0;
                        AddParticle(
                            bx + 0.35f + Rand01(ref seed) * 1.30f,
                            by + 0.65f + Rand01(ref seed) * 0.45f,
                            halfW: 1.5f * px, halfH: 1.5f * px,
                            phase: i / 8f + Rand01(ref seed) * 0.08f,
                            period: 3.4f + Rand01(ref seed) * 1.4f,
                            rise: 1.55f + Rand01(ref seed) * 0.55f,
                            sway: 0.24f, mode: 0f, swayFreq: 1.2f,
                            driftX: 0f, growth: -0.2f,
                            color: bright ? new Color32(222, 152, 255, 215) : new Color32(168, 94, 255, 185));
                    }
                    break;

                case "decor:cave-crystals":
                case "decor:onsen-rock-garden":
                    // Bioluminescent cyan crystal sparkles floating lazily upward
                    for (int i = 0; i < 4; i++)
                    {
                        AddParticle(
                            bx + 0.15f + Rand01(ref seed) * 0.72f,
                            by + 0.35f + Rand01(ref seed) * 0.35f,
                            halfW: 1.25f * px, halfH: 1.25f * px,
                            phase: i * 0.25f + Rand01(ref seed) * 0.12f,
                            period: 3.6f + Rand01(ref seed) * 1.2f,
                            rise: 1.05f, sway: 0.14f, mode: 0f, swayFreq: 1.4f,
                            driftX: 0f, growth: 0f,
                            color: (i & 1) == 0 ? new Color32(236, 246, 255, 225) : new Color32(96, 157, 204, 200));
                    }
                    break;

                case "decor:cave-waterfall":
                    // Cascading hot-spring waterfall mist & gentle steam plumes rising from the splash base
                    for (int i = 0; i < 6; i++)
                    {
                        AddParticle(
                            bx + 0.85f + Rand01(ref seed) * 1.30f,
                            by + 0.25f + Rand01(ref seed) * 0.35f,
                            halfW: 3.5f * px, halfH: 2.5f * px,
                            phase: i / 6f + Rand01(ref seed) * 0.12f,
                            period: 2.8f + Rand01(ref seed) * 1.1f,
                            rise: 1.35f + Rand01(ref seed) * 0.55f,
                            sway: 0.16f, mode: 1f, swayFreq: 1.3f,
                            driftX: (Rand01(ref seed) - 0.5f) * 0.18f, growth: 0.45f,
                            color: new Color32(226, 238, 244, 118));
                    }
                    break;

                case "decor:onsen-relax-set":
                    // Cozy rising warm steam curls from the cedar soaking barrel on the left side
                    for (int i = 0; i < 4; i++)
                    {
                        AddParticle(
                            bx + 0.30f + Rand01(ref seed) * 0.75f,
                            by + 0.72f,
                            halfW: 2.5f * px, halfH: 2.0f * px,
                            phase: i * 0.25f + Rand01(ref seed) * 0.15f,
                            period: 3.1f + Rand01(ref seed) * 0.9f,
                            rise: 0.95f, sway: 0.10f, mode: 1f, swayFreq: 1.5f,
                            driftX: 0.04f, growth: 0.35f,
                            color: new Color32(240, 236, 228, 108));
                    }
                    break;

                case "decor:hot-spring-steam":
                    // 1. Lush hazy low-lying hot-spring mist blanket hovering softly right over the brimming water!
                    for (int i = 0; i < 6; i++)
                    {
                        AddParticle(
                            bx - 1.15f + (i / 5f) * 3.10f + (Rand01(ref seed) - 0.5f) * 0.35f,
                            by - 0.08f + (Rand01(ref seed) - 0.5f) * 0.24f,
                            halfW: (48f + Rand01(ref seed) * 28f) * px,
                            halfH: (22f + Rand01(ref seed) * 14f) * px,
                            phase: (i / 6f) + Rand01(ref seed) * 0.12f,
                            period: 6.5f + Rand01(ref seed) * 2.2f,
                            rise: 0.55f + Rand01(ref seed) * 0.45f,
                            sway: 0.28f, mode: 6f, swayFreq: 0.7f,
                            driftX: (Rand01(ref seed) - 0.5f) * 0.40f, growth: 0.42f,
                            color: new Color32(232, 240, 242, 64));
                    }
                    // 2. Taller billowing dreamy steam clouds drifting lazily upward into the cavern lantern light
                    for (int i = 0; i < 5; i++)
                    {
                        AddParticle(
                            bx - 0.95f + (i / 4f) * 2.75f + (Rand01(ref seed) - 0.5f) * 0.30f,
                            by + 0.18f + Rand01(ref seed) * 0.30f,
                            halfW: (34f + Rand01(ref seed) * 22f) * px,
                            halfH: (26f + Rand01(ref seed) * 16f) * px,
                            phase: (i / 5f) + Rand01(ref seed) * 0.15f,
                            period: 7.4f + Rand01(ref seed) * 2.5f,
                            rise: 1.85f + Rand01(ref seed) * 0.85f,
                            sway: 0.24f, mode: 6f, swayFreq: 0.85f,
                            driftX: 0.18f + (Rand01(ref seed) - 0.5f) * 0.25f, growth: 0.65f,
                            color: new Color32(238, 242, 240, 44));
                    }
                    // 3. Delicate curling vertical steam wisps for fine foreground texture
                    for (int i = 0; i < 4; i++)
                    {
                        AddParticle(
                            bx - 0.80f + (i / 3f) * 2.40f + (Rand01(ref seed) - 0.5f) * 0.20f,
                            by - 0.04f,
                            halfW: 6.5f * px, halfH: 15.0f * px,
                            phase: (i / 4f) + Rand01(ref seed) * 0.12f,
                            period: 4.8f + Rand01(ref seed) * 1.4f,
                            rise: 1.40f + Rand01(ref seed) * 0.45f,
                            sway: 0.15f, mode: 1f, swayFreq: 1.1f,
                            driftX: 0.08f, growth: 0.55f,
                            color: new Color32(232, 242, 246, 54));
                    }
                    break;

                case "decor:spring-spout":
                    // Continuous clear aqua trickle from the bamboo hot-spring spout into the pool
                    for (int i = 0; i < 3; i++)
                    {
                        AddParticle(
                            bx + 0.12f,
                            by + 0.28f,
                            halfW: 1.5f * px, halfH: 2.2f * px,
                            phase: i / 3f, period: 0.85f,
                            rise: -0.72f, sway: 0.02f, mode: 0f, swayFreq: 0f,
                            driftX: -0.22f, growth: 0f,
                            color: new Color32(166, 232, 252, 215));
                    }
                    break;

                case "decor:chandelier":
                    // Whisper-subtle floating dust motes drifting inside the tavern chandelier light
                    for (int i = 0; i < 3; i++)
                    {
                        AddParticle(
                            bx + 0.2f + Rand01(ref seed) * 1.6f,
                            by - 0.4f - Rand01(ref seed) * 0.8f,
                            halfW: 1.0f * px, halfH: 1.0f * px,
                            phase: Rand01(ref seed), period: 6.0f + Rand01(ref seed) * 2.0f,
                            rise: 0.55f, sway: 0.18f, mode: 0f, swayFreq: 1.0f,
                            driftX: 0.08f, growth: 0f,
                            color: new Color32(255, 228, 164, 92));
                    }
                    break;
            }
        }

        private void AddParticle(
            float anchorX, float anchorY, float halfW, float halfH,
            float phase, float period, float rise, float sway,
            float mode, float swayFreq, float driftX, float growth, Color32 color)
        {
            const float depth = 0.15f;
            var anchor = new Vector3(anchorX, anchorY, depth);
            var p1 = new Vector4(phase, period, rise, sway);
            var p2 = new Vector4(mode, swayFreq, driftX, growth);

            int baseIdx = verts.Count;
            verts.Add(anchor); verts.Add(anchor); verts.Add(anchor); verts.Add(anchor);
            uv0.Add(new Vector4(-1f, -1f, halfW, halfH));
            uv0.Add(new Vector4( 1f, -1f, halfW, halfH));
            uv0.Add(new Vector4( 1f,  1f, halfW, halfH));
            uv0.Add(new Vector4(-1f,  1f, halfW, halfH));
            uv1.Add(p1); uv1.Add(p1); uv1.Add(p1); uv1.Add(p1);
            uv2.Add(p2); uv2.Add(p2); uv2.Add(p2); uv2.Add(p2);
            colors.Add(color); colors.Add(color); colors.Add(color); colors.Add(color);
            indices.Add(baseIdx); indices.Add(baseIdx + 2); indices.Add(baseIdx + 1);
            indices.Add(baseIdx); indices.Add(baseIdx + 3); indices.Add(baseIdx + 2);
        }

        private static uint Hash(string id)
        {
            uint h = 2166136261u;
            if (!string.IsNullOrEmpty(id))
            {
                for (int i = 0; i < id.Length; i++)
                    h = (h ^ id[i]) * 16777619u;
            }
            return h == 0u ? 1u : h;
        }

        private static float Rand01(ref uint state)
        {
            state ^= state << 13;
            state ^= state >> 17;
            state ^= state << 5;
            return (state & 0x00FFFFFFu) / 16777216f;
        }

        public void Dispose()
        {
            Release(root);
            Release(mesh);
            Release(material);
        }

        private static void Release(UnityEngine.Object target)
        {
            if (!target) return;
            if (Application.isPlaying) UnityEngine.Object.Destroy(target);
            else UnityEngine.Object.DestroyImmediate(target);
        }
    }
}
