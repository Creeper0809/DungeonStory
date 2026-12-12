using System;
using System.Collections.Generic;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Spatial;
using UnityEngine;
using UnityEngine.Rendering;
using WorldGrid = DungeonStory.World.Spatial.Grid;

namespace DungeonStory.World.Presentation
{
    // Read-only floor projection of the committed light field, bounded by actual doorway topology.
    internal sealed class DoorwayLightSpill : IDisposable
    {
        private readonly WorldGrid grid;
        private readonly EnvironmentSimulation environment;
        private readonly WorldSiteArtSO art;
        private readonly GridCoordinates coordinates;
        private readonly List<BoundaryCoord> doors = new();
        private readonly List<Vector3> vertices = new();
        private readonly List<Color32> colors = new();
        private readonly List<int> triangles = new();
        private readonly GameObject root;
        private readonly Mesh mesh;
        private readonly Material material;
        private readonly MeshRenderer renderer;
        private long revision = -1;
        private bool dirty = true;
        private readonly float pixel, pixelY, floorOffset;

        internal DoorwayLightSpill(Transform parent, WorldGrid grid, EnvironmentSimulation environment,
            GridCoordinates coordinates, WorldSiteArtSO art)
        {
            this.grid = grid; this.environment = environment; this.coordinates = coordinates; this.art = art;
            float pixelsPerCell = art.NativePixelsPerCell > 0 ? art.NativePixelsPerCell : art.WallpaperColumn(0).rect.width;
            pixel = 1f / Mathf.Max(1, pixelsPerCell);
            pixelY = pixel * coordinates.CellWidth / coordinates.CellHeight;
            floorOffset = art.FloorWalkOffset * coordinates.CellWidth / coordinates.CellHeight;
            var shader = Resources.Load<Shader>("DoorwayLightSpill");
            if (!shader) throw new InvalidOperationException("Missing DoorwayLightSpill shader.");
            material = new Material(shader) { name = "Doorway floor light" };
            root = new GameObject("Doorway floor light", typeof(MeshFilter), typeof(MeshRenderer)) { layer = parent.gameObject.layer };
            root.transform.SetParent(parent, false);
            mesh = new Mesh { name = "Doorway floor light", indexFormat = IndexFormat.UInt32 }; mesh.MarkDynamic();
            root.GetComponent<MeshFilter>().sharedMesh = mesh;
            renderer = root.GetComponent<MeshRenderer>(); renderer.sharedMaterial = material;
            renderer.sortingOrder = 3; renderer.shadowCastingMode = ShadowCastingMode.Off; renderer.receiveShadows = false;
            renderer.enabled = false;
            // Once at binding; later edits maintain the small doorway list directly.
            for (int y = 0; y < grid.Height; y++)
                for (int x = 1; x < grid.Width; x++)
                {
                    var edge = new BoundaryCoord(x, y, BoundaryAxis.Vertical);
                    if (IsDoor(grid.GetBoundary(edge).Kind)) doors.Add(edge);
                }
        }

        internal void Invalidate(GridChange change)
        {
            dirty = true;
            if (change.Kind != GridChangeKind.Boundary) return;
            for (int i = 0; i < change.Boundaries.Count; i++)
            {
                var edge = change.Boundaries[i].Edge;
                if (edge.Axis != BoundaryAxis.Vertical) continue;
                bool door = IsDoor(change.Boundaries[i].After.Kind);
                int index = doors.IndexOf(edge);
                if (door && index < 0) doors.Add(edge);
                else if (!door && index >= 0) doors.RemoveAt(index);
            }
        }

        internal void Refresh(float night, float outdoor)
        {
            material.SetFloat("_Night", night);
            long current = environment.GetChannelRevision(EnvironmentChannels.Light);
            if (!dirty && revision == current) return;
            vertices.Clear(); colors.Clear(); triangles.Clear();
            var transform = root.transform.worldToLocalMatrix * coordinates.CellToWorld;
            foreach (var edge in doors)
            {
                var left = new CellCoord(edge.X - 1, edge.Y); var right = new CellCoord(edge.X, edge.Y);
                if (!grid.TryGetCell(left, out var a) || !grid.TryGetCell(right, out var b)) continue;
                bool outwardRight = a.Area == CellArea.Interior && b.Area == CellArea.Exterior;
                bool outwardLeft = b.Area == CellArea.Interior && a.Area == CellArea.Exterior;
                if (!outwardRight && !outwardLeft) continue;
                var inside = outwardRight ? left : right; var outside = outwardRight ? right : left;
                if (!environment.Query.TryGetValue(EnvironmentChannels.Light, inside, out float light) ||
                    !environment.Query.TryGetValue(EnvironmentChannels.Light, outside, out float outsideLight)) continue;
                // Outdoor illumination alone must not manufacture a warm interior source.
                float strength = Mathf.Clamp01((light - Mathf.Max(outdoor, outsideLight) - 2) / 50);
                if (strength <= 0) continue;
                bool open = grid.GetBoundary(edge).Kind == BoundaryKind.OpenDoor;
                float length = open ? 2.5f : .8f;
                int direction = outwardRight ? 1 : -1;
                Color tint = art.InteriorLightTint;
                int strips = Mathf.CeilToInt(length / pixel);
                for (int s = 0; s < strips; s++)
                {
                    float distance = s * pixel;
                    int x = direction > 0 ? edge.X + Mathf.FloorToInt(distance) : edge.X - 1 - Mathf.FloorToInt(distance);
                    if (!FloorContinues(x, edge.Y)) break;
                    if (s > 0 && Mathf.FloorToInt(distance) != Mathf.FloorToInt((s - 1) * pixel))
                    {
                        int crossing = direction > 0 ? x : x + 1;
                        if (grid.GetBoundary(new BoundaryCoord(crossing, edge.Y, BoundaryAxis.Vertical)).Kind != BoundaryKind.Open) break;
                    }
                    float fade = 1 - distance / length;
                    float thickness = (open ? Mathf.Ceil(4 * fade) : 1) * pixelY;
                    float x0 = edge.X + direction * distance, x1 = edge.X + direction * Mathf.Min(length, distance + pixel);
                    float top = edge.Y + floorOffset;
                    tint.a = strength * fade * fade * (open ? .5f : .28f);
                    Quad(transform, Mathf.Min(x0, x1), Mathf.Max(x0, x1), top - thickness, top, tint);
                }
            }
            mesh.Clear();
            if (vertices.Count > 0)
            {
                mesh.SetVertices(vertices); mesh.SetColors(colors); mesh.SetTriangles(triangles, 0); mesh.RecalculateBounds();
            }
            renderer.enabled = vertices.Count > 0;
            revision = current; dirty = false;
        }

        private bool FloorContinues(int x, int y)
        {
            if (!grid.TryGetCell(new CellCoord(x, y), out var data) || data.Area != CellArea.Exterior) return false;
            var support = grid.GetBoundary(new BoundaryCoord(x, y, BoundaryAxis.Horizontal));
            if (support.Kind == BoundaryKind.Floor || support.Kind == BoundaryKind.Roof) return true;
            return y > 0 && grid.TryGetCell(new CellCoord(x, y - 1), out var below) &&
                below.Area == CellArea.Blocked && below.IsNaturalTerrain;
        }
        private void Quad(Matrix4x4 transform, float x0, float x1, float y0, float y1, Color32 color)
        {
            int start = vertices.Count;
            vertices.Add(transform.MultiplyPoint3x4(new Vector3(x0, y0, -.02f)));
            vertices.Add(transform.MultiplyPoint3x4(new Vector3(x1, y0, -.02f)));
            vertices.Add(transform.MultiplyPoint3x4(new Vector3(x1, y1, -.02f)));
            vertices.Add(transform.MultiplyPoint3x4(new Vector3(x0, y1, -.02f)));
            for (int i = 0; i < 4; i++) colors.Add(color);
            triangles.Add(start); triangles.Add(start + 1); triangles.Add(start + 2);
            triangles.Add(start); triangles.Add(start + 2); triangles.Add(start + 3);
        }
        private static bool IsDoor(BoundaryKind kind) => kind == BoundaryKind.OpenDoor || kind == BoundaryKind.ClosedDoor;
        public void Dispose() { Destroy(root); Destroy(mesh); Destroy(material); }
        private static void Destroy(UnityEngine.Object value)
        { if (Application.isPlaying) UnityEngine.Object.Destroy(value); else UnityEngine.Object.DestroyImmediate(value); }
    }
}
