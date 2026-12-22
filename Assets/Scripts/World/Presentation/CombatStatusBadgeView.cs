using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using UnityEngine;
using UnityEngine.Rendering;

namespace DungeonStory.World.Presentation
{
    // Pure read-only overhead combat/elemental status badge renderer driven directly by world.Bodies statuses.
    // Single draw call, zero per-frame GC, supports all 12 combat & surface icons (Wet, Oil, Flame, Freeze,
    // Shock, Corrosion, Bleeding, Stun, Fear, Darkness, Knockback, Protected).
    internal sealed class CombatStatusBadgeView : IDisposable
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct Vertex
        {
            internal Vector3 Position;
            internal Color32 Color;
            internal Vector2 Uv;
        }

        private const int AtlasCols = 4;
        private const int AtlasRows = 3;
        private const int MaxBadgesPerActor = 4;
        private const float DepthZ = -0.44f;
        private const float HeadYCells = 2.22f;
        private const float BadgeSizeCells = 0.33f;
        private const float BadgeGapCells = 0.05f;
        private const float WorldPixelsPerCell = 24f;

        private static readonly VertexAttributeDescriptor[] Layout =
        {
            new(VertexAttribute.Position, VertexAttributeFormat.Float32, 3),
            new(VertexAttribute.Color, VertexAttributeFormat.UNorm8, 4),
            new(VertexAttribute.TexCoord0, VertexAttributeFormat.Float32, 2),
        };

        private static readonly Color32 PillBorderColor = new(118, 102, 76, 200);
        private static readonly Color32 PillFillColor = new(14, 13, 18, 205);
        private static readonly Color32 BarTrackColor = new(10, 9, 14, 225);

        private readonly GridWorld world;
        private readonly GridCoordinates coordinates;
        private readonly GameObject root;
        private readonly Mesh mesh;
        private readonly MeshRenderer renderer;
        private readonly Material material;
        private readonly Texture2D atlas;

        private readonly List<CombatStatusSnapshot> scratchStatuses = new(16);
        private readonly int[] activeIcons = new int[MaxBadgesPerActor];
        private readonly double[] activeAmounts = new double[MaxBadgesPerActor];
        private readonly double[] activeMaximums = new double[MaxBadgesPerActor];
        private readonly double[] activeRemaining = new double[MaxBadgesPerActor];
        private readonly double[] activeDurations = new double[MaxBadgesPerActor];
        private readonly List<Vertex> vertices = new(1024);
        private readonly List<int> indices = new(1536);

        // Pop-in timestamp keyed by actor + icon index (packed hash key avoids string allocation).
        private readonly Dictionary<long, double> firstSeenAt = new(128);
        private readonly HashSet<long> seenThisFrame = new(128);
        private readonly List<long> expiredKeys = new(64);

        internal CombatStatusBadgeView(GridWorld world, Transform parent, GridCoordinates coordinates)
        {
            this.world = world;
            this.coordinates = coordinates;

            var shader = Resources.Load<Shader>("CombatStatusBadges");
            atlas = Resources.Load<Texture2D>("CombatStatusIcons");
            if (shader == null || atlas == null)
            {
                Debug.LogWarning($"CombatStatusBadgeView disabled: shader={shader != null}, atlas={atlas != null}");
                return;
            }

            atlas.filterMode = FilterMode.Point;
            atlas.wrapMode = TextureWrapMode.Clamp;

            root = new GameObject("Combat status badges", typeof(MeshFilter), typeof(MeshRenderer))
            {
                layer = parent.gameObject.layer
            };
            root.transform.SetParent(parent, false);

            mesh = new Mesh { name = "Combat status badges batch", indexFormat = IndexFormat.UInt32 };
            mesh.MarkDynamic();
            root.GetComponent<MeshFilter>().sharedMesh = mesh;

            material = new Material(shader) { name = "Combat status badges", mainTexture = atlas };
            renderer = root.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.sortingOrder = 44;
            renderer.enabled = false;
        }

        internal bool IsReady => renderer != null && atlas != null && world != null;
        internal int LastVertexCount => vertices.Count;
        internal int LastBadgeCount { get; private set; }

        internal void ClearPopCache()
        {
            firstSeenAt.Clear();
            seenThisFrame.Clear();
        }

        internal void Tick(bool visible)
        {
            if (!IsReady) return;
            if (!visible)
            {
                renderer.enabled = false;
                return;
            }

            vertices.Clear();
            indices.Clear();
            seenThisFrame.Clear();
            LastBadgeCount = 0;
            double now = world.Facilities.SimulatedSeconds;

            // 1. Enrolled residents & workforce actors (including drafted/manual-control fighters!)
            var workers = world.Construction.Workforce.WorkerSnapshots;
            for (int i = 0; i < workers.Count; i++)
            {
                var w = workers[i];
                if (CharacterSpriteBatch.TryReadVisualCell(w.Id, out var vis))
                    EmitActorBadges(w.Id, vis.x, vis.y, now);
                else if (world.TryReadActorCell(w.Id, out var cell))
                    EmitActorBadges(w.Id, cell.X + 0.5f, cell.Y, now);
            }

            // 2. Active raiders / invaders
            int invaders = world.Defense.ActiveCount;
            for (int i = 0; i < invaders; i++)
            {
                var inv = world.Defense.ReadInvader(i);
                if (CharacterSpriteBatch.TryReadVisualCell(inv.CharacterId, out var vis))
                    EmitActorBadges(inv.CharacterId, vis.x, vis.y, now);
                else if (world.TryReadActorCell(inv.CharacterId, out var cell))
                    EmitActorBadges(inv.CharacterId, cell.X + 0.5f, cell.Y, now);
            }

            // Clean up expired pop-in keys so re-applied statuses always pop crisply!
            if (firstSeenAt.Count > seenThisFrame.Count)
            {
                expiredKeys.Clear();
                foreach (var k in firstSeenAt.Keys)
                    if (!seenThisFrame.Contains(k)) expiredKeys.Add(k);
                for (int i = 0; i < expiredKeys.Count; i++) firstSeenAt.Remove(expiredKeys[i]);
            }

            UploadMesh();
        }

        private void EmitActorBadges(string actorId, float centerX, float footY, double now)
        {
            if (string.IsNullOrEmpty(actorId)) return;
            world.Bodies.CollectCombatStatuses(actorId, scratchStatuses);
            if (scratchStatuses.Count == 0) return;

            int count = 0;
            for (int i = 0; i < scratchStatuses.Count && count < MaxBadgesPerActor; i++)
            {
                var s = scratchStatuses[i];
                if (s.Amount <= 0) continue;
                int iconIndex = MapStatusToIconIndex(s.Id);
                if (iconIndex < 0) continue;

                // Deduplicate icons (e.g. #combat-freeze and #combat-frozen share the snowflake icon).
                bool duplicate = false;
                for (int j = 0; j < count; j++)
                {
                    if (activeIcons[j] != iconIndex) continue;
                    activeAmounts[j] = Math.Max(activeAmounts[j], s.Amount);
                    activeMaximums[j] = Math.Max(activeMaximums[j], s.Maximum);
                    activeRemaining[j] = Math.Max(activeRemaining[j], s.Remaining);
                    activeDurations[j] = Math.Max(activeDurations[j], s.Duration);
                    duplicate = true;
                    break;
                }
                if (duplicate) continue;

                activeIcons[count] = iconIndex;
                activeAmounts[count] = s.Amount;
                activeMaximums[count] = Math.Max(1.0, s.Maximum);
                activeRemaining[count] = s.Remaining;
                activeDurations[count] = Math.Max(0.1, s.Duration);
                count++;
            }

            if (count == 0) return;

            float stride = BadgeSizeCells + BadgeGapCells;
            float totalW = count * BadgeSizeCells + (count - 1) * BadgeGapCells;
            float startX = centerX - totalW * 0.5f + BadgeSizeCells * 0.5f;
            float baseY = footY + HeadYCells;
            int actorHash = StringComparer.Ordinal.GetHashCode(actorId);

            for (int i = 0; i < count; i++)
            {
                int iconIndex = activeIcons[i];
                long key = ((long)actorHash << 8) ^ (uint)iconIndex;
                seenThisFrame.Add(key);
                if (!firstSeenAt.TryGetValue(key, out double born))
                {
                    born = now;
                    firstSeenAt[key] = born;
                }

                float age = (float)Math.Max(0.0, now - born);
                float scale = age < 0.12f
                    ? 1f + 0.14f * Mathf.Sin((1f - age / 0.12f) * Mathf.PI * 0.5f)
                    : 1f;
                float bob = Mathf.Sin((float)now * 4.5f + i * 1.1f) * 0.02f;

                byte alpha = 255;
                if (activeRemaining[i] > 0 && activeRemaining[i] < 1.25)
                {
                    float blink = 0.55f + 0.45f * Mathf.Sin((float)now * 18f);
                    alpha = (byte)Mathf.RoundToInt(255f * blink);
                }
                float alphaF = alpha / 255f;

                // Intensity ratio: how saturated/stacked the status is (e.g. 33% damp -> 100% soaked, 1/3 freeze -> 3/3 frozen).
                // For statuses with large cap (e.g. Maximum=10 where 3 stacks is already severe), treat 3 stacks as full visual saturation.
                double visualCap = Math.Min(activeMaximums[i], 3.0);
                float intensity = Mathf.Clamp01((float)(activeAmounts[i] / Math.Max(1.0, visualCap)));
                float durationRatio = Mathf.Clamp01((float)(activeRemaining[i] / activeDurations[i]));

                GetGaugeColors(iconIndex, out Color32 fillCol, out Color32 accentCol);

                float bx = startX + i * stride;
                float by = baseY + bob;
                float size = BadgeSizeCells * scale;
                float px = 1f / WorldPixelsPerCell;

                // 1. Outer border (brightens to element accent color when intensity reaches >= 85% saturation!)
                Color32 borderCol = intensity >= 0.85f ? accentCol : PillBorderColor;
                float innerSize = size + px * 0.6f;
                EmitSolidRect(bx, by, innerSize + px * 2f, innerSize + px * 2f, ScaleAlpha(borderCol, alphaF));
                // 2. Recessed dark slate backdrop
                EmitSolidRect(bx, by, innerSize, innerSize, ScaleAlpha(PillFillColor, alphaF));

                // 3. Vertical intensity fill gauge rising from bottom -> top proportional to stack/saturation!
                float fillH = innerSize * intensity;
                if (fillH > px * 0.5f)
                {
                    float fillCenterY = (by - innerSize * 0.5f) + fillH * 0.5f;
                    EmitSolidRect(bx, fillCenterY, innerSize, fillH, ScaleAlpha(fillCol, alphaF));
                    // Crisp 1px glowing meniscus line at top of the intensity gauge!
                    if (intensity < 0.98f)
                        EmitSolidRect(bx, (by - innerSize * 0.5f) + fillH, innerSize, px, ScaleAlpha(accentCol, alphaF));
                }

                // 4. Pixel-art status icon centered inside the gauge meter
                int row = iconIndex / AtlasCols;
                int col = iconIndex % AtlasCols;
                EmitAtlasQuad(bx, by, size * 0.88f, row, col, new Color32(255, 255, 255, alpha));

                // 5. Bottom 2px live duration bar shrinking right -> left as Remaining ticks down!
                float barH = px * 2.0f;
                float barW = innerSize + px * 2f;
                float barY = by - innerSize * 0.5f - px * 2.2f;
                EmitSolidRect(bx, barY, barW, barH + px * 0.6f, ScaleAlpha(BarTrackColor, alphaF));
                float remW = barW * durationRatio;
                if (remW > px * 0.4f)
                {
                    float remCenterX = (bx - barW * 0.5f) + remW * 0.5f;
                    EmitSolidRect(remCenterX, barY, remW, barH, ScaleAlpha(accentCol, alphaF));
                }

                // 6. Crisp stack pips along top edge (1..3 pixel dots showing discrete stack tier!)
                int pips = Mathf.Clamp(Mathf.CeilToInt((float)activeAmounts[i]), 1, 3);
                float pipSize = px * 1.6f;
                float pipStep = px * 2.4f;
                float pipStartX = bx - (pips - 1) * pipStep * 0.5f;
                float pipY = by + innerSize * 0.5f + px * 2.1f;
                for (int p = 0; p < pips; p++)
                {
                    EmitSolidRect(pipStartX + p * pipStep, pipY, pipSize + px * 0.7f, pipSize + px * 0.7f, ScaleAlpha(BarTrackColor, alphaF));
                    EmitSolidRect(pipStartX + p * pipStep, pipY, pipSize, pipSize, ScaleAlpha(accentCol, alphaF));
                }

                LastBadgeCount++;
            }
        }

        private static void GetGaugeColors(int iconIndex, out Color32 fill, out Color32 accent)
        {
            switch (iconIndex)
            {
                case 0:  fill = new Color32(26, 98, 178, 195);  accent = new Color32(106, 224, 255, 255); break; // Wet
                case 1:  fill = new Color32(82, 52, 24, 210);   accent = new Color32(228, 168, 66, 255);  break; // Oil
                case 2:  fill = new Color32(168, 48, 22, 205);  accent = new Color32(255, 186, 68, 255);  break; // Flame
                case 3:  fill = new Color32(36, 114, 188, 200); accent = new Color32(168, 240, 255, 255); break; // Freeze
                case 4:  fill = new Color32(38, 108, 204, 205); accent = new Color32(255, 244, 132, 255); break; // Shock
                case 5:  fill = new Color32(36, 122, 46, 205);  accent = new Color32(182, 255, 86, 255);  break; // Corrosion
                case 6:  fill = new Color32(146, 22, 34, 210);  accent = new Color32(255, 92, 92, 255);   break; // Bleeding
                case 7:  fill = new Color32(142, 96, 22, 205);  accent = new Color32(255, 232, 118, 255); break; // Stun
                case 8:  fill = new Color32(88, 36, 148, 205);  accent = new Color32(216, 152, 255, 255); break; // Fear
                case 9:  fill = new Color32(42, 32, 86, 210);   accent = new Color32(184, 156, 246, 255); break; // Darkness
                case 10: fill = new Color32(132, 84, 34, 205);  accent = new Color32(255, 226, 156, 255); break; // Knockback
                default: fill = new Color32(28, 128, 72, 200);  accent = new Color32(126, 255, 168, 255); break; // Protected/Heal
            }
        }

        private static int MapStatusToIconIndex(string statusId)
        {
            return statusId switch
            {
                "#wet" => 0,
                "#oil" or "#fuel" => 1,
                "#combat-flame" => 2,
                "#combat-freeze" or "#combat-frozen" => 3,
                "#combat-shock" => 4,
                "#combat-corrosion" => 5,
                "#combat-bleeding" => 6,
                "#combat-stun" => 7,
                "#combat-fear" => 8,
                "#combat-darkness" => 9,
                "#combat-knockback" => 10,
                "#combat-protected" or "#heal" => 11,
                _ => -1,
            };
        }

        private void EmitSolidRect(float cx, float cy, float w, float h, Color32 color)
        {
            float sx = Mathf.Round(cx * WorldPixelsPerCell) / WorldPixelsPerCell;
            float sy = Mathf.Round(cy * WorldPixelsPerCell) / WorldPixelsPerCell;
            float hw = w * 0.5f;
            float hh = h * 0.5f;

            Vector3 p0 = CellToLocal(sx - hw, sy - hh);
            Vector3 p1 = CellToLocal(sx + hw, sy - hh);
            Vector3 p2 = CellToLocal(sx + hw, sy + hh);
            Vector3 p3 = CellToLocal(sx - hw, sy + hh);

            int vStart = vertices.Count;
            var negUv = new Vector2(-1f, -1f);
            vertices.Add(new Vertex { Position = p0, Color = color, Uv = negUv });
            vertices.Add(new Vertex { Position = p1, Color = color, Uv = negUv });
            vertices.Add(new Vertex { Position = p2, Color = color, Uv = negUv });
            vertices.Add(new Vertex { Position = p3, Color = color, Uv = negUv });
            AddQuadIndices(vStart);
        }

        private void EmitAtlasQuad(float cx, float cy, float size, int row, int col, Color32 tint)
        {
            float sx = Mathf.Round(cx * WorldPixelsPerCell) / WorldPixelsPerCell;
            float sy = Mathf.Round(cy * WorldPixelsPerCell) / WorldPixelsPerCell;
            float half = size * 0.5f;

            Vector3 p0 = CellToLocal(sx - half, sy - half);
            Vector3 p1 = CellToLocal(sx + half, sy - half);
            Vector3 p2 = CellToLocal(sx + half, sy + half);
            Vector3 p3 = CellToLocal(sx - half, sy + half);

            const float pad = 0.01f;
            float u0 = (col + pad) / AtlasCols;
            float u1 = (col + 1f - pad) / AtlasCols;
            float vTop = 1f - (row + pad) / AtlasRows;
            float vBot = 1f - (row + 1f - pad) / AtlasRows;

            int vStart = vertices.Count;
            vertices.Add(new Vertex { Position = p0, Color = tint, Uv = new Vector2(u0, vBot) });
            vertices.Add(new Vertex { Position = p1, Color = tint, Uv = new Vector2(u1, vBot) });
            vertices.Add(new Vertex { Position = p2, Color = tint, Uv = new Vector2(u1, vTop) });
            vertices.Add(new Vertex { Position = p3, Color = tint, Uv = new Vector2(u0, vTop) });
            AddQuadIndices(vStart);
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
