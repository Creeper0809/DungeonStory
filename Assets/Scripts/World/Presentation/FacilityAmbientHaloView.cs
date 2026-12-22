using System;
using System.Collections.Generic;
using DungeonStory.World.Industry;
using DungeonStory.World.Spatial;
using UnityEngine;
using WorldGrid = DungeonStory.World.Spatial.Grid;

namespace DungeonStory.World.Presentation
{
    // Standalone, zero-per-frame-GC room-clipped additive halo renderer for light-emitting facilities.
    // Rebuilds a single static mesh only when facility layout or terrain boundaries change;
    // gentle candle/hearth/crystal/electric breathing animates purely on the GPU via _DungeonAmbientTime.
    internal sealed class FacilityAmbientHaloView : IDisposable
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
        private readonly List<Vector2> uvs = new();
        private readonly List<Vector2> anims = new();
        private readonly List<Color32> colors = new();
        private readonly List<int> indices = new();

        internal FacilityAmbientHaloView(Transform parent)
        {
            var shader = Resources.Load<Shader>("AmbientLightHalo");
            if (!shader) throw new InvalidOperationException("Missing AmbientLightHalo shader.");
            material = new Material(shader) { name = "Facility ambient light halos" };
            material.SetColor("_Color", Color.white);
            material.SetFloat("_PixelSteps", 48f);

            mesh = new Mesh { name = "FacilityAmbientHalos" };
            root = new GameObject("Facility ambient halos", typeof(MeshFilter), typeof(MeshRenderer));
            root.transform.SetParent(parent, false);
            root.layer = parent.gameObject.layer;
            root.GetComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = root.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.sortingOrder = 12;
        }

        internal void Sync(FacilitySystem facilities, WorldGrid grid, GridCoordinates coordinates)
        {
            if (facilities == null || grid == null) return;
            if (facilities.LayoutRevision == lastLayoutRevision && grid.TerrainRevision == lastTerrainRevision) return;
            lastLayoutRevision = facilities.LayoutRevision;
            lastTerrainRevision = grid.TerrainRevision;

            verts.Clear(); uvs.Clear(); anims.Clear(); colors.Clear(); indices.Clear();
            var basis = root.transform.worldToLocalMatrix * coordinates.CellToWorld;

            foreach (var node in facilities.Snapshots)
            {
                if (node.Ruined || node.Id == hiddenFacility) continue;
                if (!TryGetHaloStyle(node.Definition.Id, out var offset, out var radius, out var color, out float animStyle)) continue;

                float cx = node.Cell.X + offset.x;
                float cy = node.Cell.Y + offset.y;
                float rawMinX = cx - radius.x, rawMaxX = cx + radius.x;
                float rawMinY = cy - radius.y, rawMaxY = cy + radius.y;

                ComputeRoomClipBounds(grid, cx, cy, radius, out float roomMinX, out float roomMaxX, out float roomMinY, out float roomMaxY);
                float x0 = Mathf.Max(rawMinX, roomMinX);
                float x1 = Mathf.Min(rawMaxX, roomMaxX);
                float y0 = Mathf.Max(rawMinY, roomMinY);
                float y1 = Mathf.Min(rawMaxY, roomMaxY);
                if (x1 <= x0 || y1 <= y0) continue;

                float invW = 1f / (2f * radius.x);
                float invH = 1f / (2f * radius.y);
                float u0 = (x0 - rawMinX) * invW;
                float u1 = (x1 - rawMinX) * invW;
                float v0 = (y0 - rawMinY) * invH;
                float v1 = (y1 - rawMinY) * invH;

                float phase = StablePhase(node.Id);
                var anim = new Vector2(phase, animStyle);

                // Sit in front of wallpaper (0), walls (-0.09), open doors (-0.10) and lamp fixtures (-0.10..-0.12),
                // but strictly behind characters (-0.13..-0.30) and closed doors (-0.34) so clipped edges never cut across actors.
                const float depth = -0.125f;
                int baseIdx = verts.Count;
                verts.Add(basis.MultiplyPoint3x4(new Vector3(x0, y0, depth)));
                verts.Add(basis.MultiplyPoint3x4(new Vector3(x1, y0, depth)));
                verts.Add(basis.MultiplyPoint3x4(new Vector3(x1, y1, depth)));
                verts.Add(basis.MultiplyPoint3x4(new Vector3(x0, y1, depth)));
                uvs.Add(new Vector2(u0, v0));
                uvs.Add(new Vector2(u1, v0));
                uvs.Add(new Vector2(u1, v1));
                uvs.Add(new Vector2(u0, v1));
                anims.Add(anim); anims.Add(anim); anims.Add(anim); anims.Add(anim);
                colors.Add(color); colors.Add(color); colors.Add(color); colors.Add(color);
                indices.Add(baseIdx); indices.Add(baseIdx + 2); indices.Add(baseIdx + 1);
                indices.Add(baseIdx); indices.Add(baseIdx + 3); indices.Add(baseIdx + 2);
            }

            mesh.Clear();
            mesh.SetVertices(verts);
            mesh.SetUVs(0, uvs);
            mesh.SetUVs(1, anims);
            mesh.SetColors(colors);
            mesh.SetTriangles(indices, 0, true);
        }

        private static float StablePhase(string id)
        {
            uint h = 2166136261u;
            if (!string.IsNullOrEmpty(id))
            {
                for (int i = 0; i < id.Length; i++)
                    h = (h ^ id[i]) * 16777619u;
            }
            return (h % 6283u) * 0.001f;
        }

        private static void ComputeRoomClipBounds(
            WorldGrid grid, float cx, float cy, Vector2 radius,
            out float minX, out float maxX, out float minY, out float maxY)
        {
            int sx = Mathf.Clamp(Mathf.FloorToInt(cx), 0, grid.Width - 1);
            int sy = Mathf.Clamp(Mathf.FloorToInt(cy), 0, grid.Height - 1);
            int spanX = Mathf.CeilToInt(radius.x) + 1;
            int spanY = Mathf.CeilToInt(radius.y) + 1;

            int lx = sx;
            bool hitLeft = false;
            for (int step = 0; step < spanX; step++)
            {
                if (IsSolidBoundary(grid, lx, sy, BoundaryAxis.Vertical) || !IsOpenCell(grid, lx - 1, sy))
                {
                    hitLeft = true;
                    break;
                }
                lx--;
            }
            minX = hitLeft ? lx : cx - radius.x;

            int rx = sx;
            bool hitRight = false;
            for (int step = 0; step < spanX; step++)
            {
                if (IsSolidBoundary(grid, rx + 1, sy, BoundaryAxis.Vertical) || !IsOpenCell(grid, rx + 1, sy))
                {
                    hitRight = true;
                    break;
                }
                rx++;
            }
            maxX = hitRight ? rx + 1f : cx + radius.x;

            int dy = sy;
            bool hitDown = false;
            for (int step = 0; step < spanY; step++)
            {
                if (IsSolidBoundary(grid, sx, dy, BoundaryAxis.Horizontal) || !IsOpenCell(grid, sx, dy - 1))
                {
                    hitDown = true;
                    break;
                }
                dy--;
            }
            minY = hitDown ? dy : cy - radius.y;

            int uy = sy;
            bool hitUp = false;
            for (int step = 0; step < spanY; step++)
            {
                if (IsSolidBoundary(grid, sx, uy + 1, BoundaryAxis.Horizontal) || !IsOpenCell(grid, sx, uy + 1))
                {
                    hitUp = true;
                    break;
                }
                uy++;
            }
            maxY = hitUp ? uy + 1f : cy + radius.y;
        }

        private static bool IsSolidBoundary(WorldGrid grid, int x, int y, BoundaryAxis axis)
        {
            var edge = new BoundaryCoord(x, y, axis);
            return grid.ContainsBoundary(edge) && grid.GetBoundary(edge).IsSolid;
        }

        private static bool IsOpenCell(WorldGrid grid, int x, int y)
        {
            return grid.TryGetCell(new CellCoord(x, y), out var data) && data.Area != CellArea.Blocked;
        }

        internal static bool TryGetEmitterStyle(string id, out Vector2 cellOffset, out Vector2 radius, out Color32 color, out float animStyle)
            => TryGetHaloStyle(id, out cellOffset, out radius, out color, out animStyle);

        private static bool TryGetHaloStyle(string id, out Vector2 cellOffset, out Vector2 radius, out Color32 color, out float animStyle)
        {
            switch (id)
            {
                case "decor:ceiling-lantern":
                    cellOffset = new Vector2(0.5f, 0.30f);
                    radius = new Vector2(1.75f, 1.45f);
                    color = new Color32(255, 162, 58, 22);
                    animStyle = 0f;
                    return true;
                case "decor:chandelier":
                    cellOffset = new Vector2(1.0f, 0.42f);
                    radius = new Vector2(2.45f, 1.65f);
                    color = new Color32(255, 174, 68, 24);
                    animStyle = 0f;
                    return true;
                case "water-boiling-stove":
                    cellOffset = new Vector2(0.9f, 0.55f);
                    radius = new Vector2(2.00f, 1.60f);
                    color = new Color32(255, 126, 38, 30);
                    animStyle = 1f;
                    return true;
                case "smelting-kiln":
                case "staffed-smelting-kiln":
                    cellOffset = new Vector2(1.2f, 0.65f);
                    radius = new Vector2(2.40f, 1.90f);
                    color = new Color32(255, 98, 24, 38);
                    animStyle = 1f;
                    return true;
                case "dungeon-stone":
                case "dungeon-core":
                    cellOffset = new Vector2(1.0f, 1.35f);
                    radius = new Vector2(2.90f, 2.30f);
                    color = new Color32(172, 74, 255, 38);
                    animStyle = 2f;
                    return true;
                case "decor:cave-crystals":
                    cellOffset = new Vector2(0.5f, 0.55f);
                    radius = new Vector2(1.80f, 1.55f);
                    color = new Color32(64, 194, 255, 32);
                    animStyle = 2f;
                    return true;
                case "decor:stone-lantern":
                    cellOffset = new Vector2(0.5f, 0.50f);
                    radius = new Vector2(1.90f, 1.55f);
                    color = new Color32(255, 172, 66, 26);
                    animStyle = 0f;
                    return true;
                case "decor:hot-spring-steam":
                    cellOffset = new Vector2(0.5f, 0.35f);
                    radius = new Vector2(3.45f, 2.05f);
                    color = new Color32(198, 224, 234, 34);
                    animStyle = 5f;
                    return true;
                case "decor:cave-waterfall":
                    cellOffset = new Vector2(1.5f, 1.65f);
                    radius = new Vector2(2.40f, 2.55f);
                    color = new Color32(78, 194, 234, 24);
                    animStyle = 5f;
                    return true;
                case "decor:onsen-pavilion":
                    cellOffset = new Vector2(2.0f, 1.55f);
                    radius = new Vector2(2.90f, 2.15f);
                    color = new Color32(255, 174, 68, 28);
                    animStyle = 0f;
                    return true;
                case "decor:cave-stalactites":
                case "decor:cave-stalactites-b":
                    cellOffset = new Vector2(2.0f, -1.05f);
                    radius = new Vector2(2.65f, 1.75f);
                    color = new Color32(255, 176, 76, 22);
                    animStyle = 0f;
                    return true;
                case "decor:onsen-rock-garden":
                    cellOffset = new Vector2(0.85f, 0.85f);
                    radius = new Vector2(2.10f, 1.75f);
                    color = new Color32(84, 198, 242, 24);
                    animStyle = 2f;
                    return true;
                case "decor:trap-slime-tank":
                    cellOffset = new Vector2(1.0f, -0.45f);
                    radius = new Vector2(1.60f, 1.40f);
                    color = new Color32(96, 234, 64, 24);
                    animStyle = 3f;
                    return true;
                case "decor:trap-magnet":
                    cellOffset = new Vector2(1.0f, -0.65f);
                    radius = new Vector2(1.40f, 1.25f);
                    color = new Color32(78, 184, 255, 22);
                    animStyle = 4f;
                    return true;
                case "decor:operating-table":
                    cellOffset = new Vector2(1.45f, 1.20f);
                    radius = new Vector2(1.65f, 1.35f);
                    color = new Color32(255, 224, 154, 24);
                    animStyle = 0f;
                    return true;
                case "decor:exam-chair":
                    cellOffset = new Vector2(0.75f, 1.28f);
                    radius = new Vector2(1.45f, 1.35f);
                    color = new Color32(255, 234, 178, 22);
                    animStyle = 0f;
                    return true;
                case "decor:apothecary-bench":
                    cellOffset = new Vector2(0.55f, 1.15f);
                    radius = new Vector2(1.05f, 0.90f);
                    color = new Color32(82, 228, 128, 18);
                    animStyle = 3f;
                    return true;
                case "decor:terrace-lamp":
                    cellOffset = new Vector2(0.5f, 2.32f);
                    radius = new Vector2(2.45f, 2.15f);
                    color = new Color32(255, 186, 86, 28);
                    animStyle = 0f;
                    return true;
                case "decor:prison-spotlight":
                    cellOffset = new Vector2(0.5f, -0.75f);
                    radius = new Vector2(1.90f, 2.35f);
                    color = new Color32(255, 214, 128, 30);
                    animStyle = 0f;
                    return true;
                case "decor:corruption-chair":
                    cellOffset = new Vector2(1.0f, 1.70f);
                    radius = new Vector2(2.35f, 2.05f);
                    color = new Color32(182, 74, 255, 34);
                    animStyle = 2f;
                    return true;
                case "decor:whisper-mirror":
                    cellOffset = new Vector2(1.0f, 1.20f);
                    radius = new Vector2(1.45f, 1.75f);
                    color = new Color32(138, 86, 232, 22);
                    animStyle = 2f;
                    return true;
                case "decor:incense-brazier":
                    cellOffset = new Vector2(0.5f, 1.00f);
                    radius = new Vector2(1.25f, 1.15f);
                    color = new Color32(188, 88, 242, 22);
                    animStyle = 1f;
                    return true;
                case "decor:gruel-cauldron":
                    cellOffset = new Vector2(0.65f, 0.35f);
                    radius = new Vector2(1.35f, 1.00f);
                    color = new Color32(255, 118, 34, 24);
                    animStyle = 1f;
                    return true;
                case "decor:interrogation-spot":
                    // Stark cold downward interrogation glare isolating the bound captive in shame & exposure
                    cellOffset = new Vector2(0.5f, -1.55f);
                    radius = new Vector2(1.85f, 3.35f);
                    color = new Color32(204, 226, 255, 40);
                    animStyle = 0f;
                    return true;
                case "decor:inquisitor-desk":
                    // Deep blood-crimson branding coal ember glow
                    cellOffset = new Vector2(1.58f, 0.90f);
                    radius = new Vector2(1.65f, 1.45f);
                    color = new Color32(232, 34, 26, 38);
                    animStyle = 1f;
                    return true;
                case "decor:abyss-eye-emblem":
                    // Ominous pulsing crimson-violet eldritch surveillance aura
                    cellOffset = new Vector2(1.0f, 1.0f);
                    radius = new Vector2(2.05f, 1.85f);
                    color = new Color32(192, 24, 54, 30);
                    animStyle = 2f;
                    return true;
                default:
                    cellOffset = default; radius = default; color = default; animStyle = 0f;
                    return false;
            }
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
