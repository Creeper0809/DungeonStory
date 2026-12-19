using System;
using System.Collections.Generic;
using DungeonStory.World.Calendar;
using DungeonStory.World.Content;
using DungeonStory.World.Spatial;
using UnityEngine;
using WorldGrid = DungeonStory.World.Spatial.Grid;

namespace DungeonStory.World.Presentation
{
    // First sky obstruction in an orthonormal light-space basis. Shared by visible shadows and atmosphere shafts.
    // This projection owns no simulation light, clock, or saved state.
    internal sealed class CelestialLightProjection : IDisposable
    {
        private static readonly Unity.Profiling.ProfilerMarker RefreshMarker = new("CelestialLight.Refresh");
        private static readonly Unity.Profiling.ProfilerMarker SegmentsMarker = new("CelestialLight.Segments");
        private static readonly Unity.Profiling.ProfilerMarker ProjectMarker = new("CelestialLight.Project");
        private readonly WorldGrid grid;
        private readonly AtmosphereAppearance style;
        private readonly List<Vector4> segments = new();
        private readonly List<Vector4> terrainSegments = new();
        private readonly Dictionary<BoundaryCoord, Vector4> masonry = new();
        private readonly HashSet<BoundaryCoord> doors = new();
        private readonly float[] heights;
        private float[] fixedHeights;
        private float[] workingHeights;
        // A completed field and its direction are published together. Moving sunlight can
        // finish over several renders without exposing a partially projected shadow map.
        private const int SegmentsPerFrame = 2048;
        private int pendingSegment;
        private bool projecting;
        private float pendingAngle;
        private Vector2 pendingDirection;
        internal bool IsProjecting => projecting;
        private const int CoverageBlockSize = 64;
        private readonly float[] blockMinimum;
        private readonly bool[] blockDirty;
        private readonly float minimumAnchor, samplesPerCell;
        private readonly Texture2D texture;
        private bool topologyDirty = true;
        private bool segmentsDirty;
        private int dirtyFirst = int.MaxValue, dirtyLast = -1;
        private bool doorsDirty = true;
        private bool boundariesIndexed;
        private bool terrainDirty = true;
        private float angle = float.NaN;
        internal Vector2 Direction { get; private set; }
        internal Vector2 Across => new(Direction.y, -Direction.x);
        private float day;
        private float opacity;
        internal int Revision { get; private set; }

        internal CelestialLightProjection(WorldGrid grid, WorldSiteArtSO art)
        {
            this.grid = grid; style = art.Atmosphere;
            samplesPerCell = art.NativePixelsPerCell > 0 ? art.NativePixelsPerCell : art.Hallway.sprite.pixelsPerUnit;
            minimumAnchor = -grid.Height - 1;
            int count = checked(Mathf.CeilToInt((grid.Width - 2 * minimumAnchor) * samplesPerCell) + 1);
            int width = Math.Min(count, Math.Min(4096, SystemInfo.maxTextureSize));
            int rows = (count + width - 1) / width;
            if (rows > SystemInfo.maxTextureSize) throw new InvalidOperationException("Sky projection exceeds texture capacity.");
            heights = new float[checked(width * rows)];
            fixedHeights = new float[heights.Length];
            workingHeights = new float[heights.Length];
            blockMinimum = new float[(heights.Length + CoverageBlockSize - 1) / CoverageBlockSize];
            blockDirty = new bool[blockMinimum.Length];
            texture = new Texture2D(width, rows, TextureFormat.RFloat, false, true)
                { name = "Sky obstruction heights", filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
        }

        internal void Invalidate(GridChange change)
        {
            if (change.Kind == GridChangeKind.Boundary)
                for (int i = 0; i < change.Boundaries.Count; i++)
                {
                    var edge = change.Boundaries[i];
                    bool beforeDoor = IsDoor(edge.Before.Kind), afterDoor = IsDoor(edge.After.Kind);
                    if (beforeDoor && afterDoor)
                        doorsDirty |= edge.Before.IsSolid != edge.After.IsSolid;
                    else
                    {
                        if (beforeDoor != afterDoor) topologyDirty = true;
                        else if (edge.Before.IsSolid != edge.After.IsSolid)
                        {
                            // Keep every segment for future sun angles. At the published
                            // angle a strictly covered segment cannot change any sample.
                            // Use the field without doors: opening a door must never reveal
                            // a removed segment retained in the masonry projection.
                            if (boundariesIndexed && !float.IsNaN(angle))
                            {
                                segmentsDirty = true;
                                var segment = Segment(edge.Edge);
                                if (!StrictlyCovered(segment) && ProjectionRange(segment, Direction,
                                    out int first, out int last, out _, out _))
                                { dirtyFirst = Math.Min(dirtyFirst, first); dirtyLast = Math.Max(dirtyLast, last); }
                            }
                            else topologyDirty = true;
                        }
                        if (boundariesIndexed) IndexBoundary(edge.Edge, edge.After);
                    }
                }
            if (change.Kind == GridChangeKind.Cells)
                for (int i = 0; i < change.Cells.Count; i++)
                    if ((change.Cells[i].Before.Area == CellArea.Blocked) != (change.Cells[i].After.Area == CellArea.Blocked))
                    { topologyDirty = true; terrainDirty = true; }
        }

        internal void Refresh(CalendarReading clock, float weather, bool spreadSunlight = false)
        {
            using var timing = RefreshMarker.Auto();
            float next = Mathf.Atan2(1, -style.Slope);
            day = 1;
            float elevation = 1;
            if (clock.Enabled)
            {
                float hour = clock.Hour + clock.MinuteOfHour / 60f;
                float sunrise = 12 - clock.DaylightHours * .5f, sunset = 12 + clock.DaylightHours * .5f;
                bool sun = hour >= sunrise && hour < sunset;
                float phase = sun ? (hour - sunrise) / clock.DaylightHours
                    : Mathf.Repeat(hour - sunset, 24) / (24 - clock.DaylightHours);
                elevation = Mathf.Max(0, Mathf.Sin(phase * Mathf.PI));
                next = phase * Mathf.PI;
                day = sun ? 1 : 0;
            }
            // Fades at the horizon, so the sun/moon handoff cannot flip a strong shadow.
            opacity = Mathf.Lerp(style.MoonShadowOpacity, style.SunShadowOpacity, day)
                * Mathf.SmoothStep(0, 1, Mathf.Clamp01(elevation * 4)) * Mathf.Clamp01(weather);
            // Quantize angle, never tangent: tangent diverges at the horizon and used to pin the rays.
            next = Mathf.Round(next * 2048) / 2048;
            if (next == angle && !topologyDirty && !segmentsDirty && !doorsDirty && !projecting) return;
            bool geometryChanged = topologyDirty || dirtyLast >= dirtyFirst;
            int repairFirst = dirtyFirst, repairLast = dirtyLast;
            bool repairPublishedRange = !topologyDirty && !projecting && next == angle && repairLast >= repairFirst;
            if (topologyDirty || segmentsDirty)
            { RebuildSegments(); topologyDirty = segmentsDirty = false; projecting = false; }
            dirtyFirst = int.MaxValue; dirtyLast = -1;
            using (ProjectMarker.Auto())
            {
                bool publish = doorsDirty;
                if (geometryChanged || float.IsNaN(angle) || !spreadSunlight)
                {
                    // Initial visibility and changed walls are immediate. Only time-driven
                    // sunlight is deferred; door passability and game light are untouched.
                    projecting = false;
                    if (repairPublishedRange && spreadSunlight)
                    {
                        // Removing an edge can expose any remaining segment, but only
                        // inside that edge's projected interval. Rebuild that interval
                        // from every live segment and retain all other exact samples.
                        Array.Fill(fixedHeights, -10000, repairFirst, repairLast - repairFirst + 1);
                        Array.Fill(blockDirty, true);
                        for (int i = 0; i < segments.Count; i++)
                            Project(segments[i], fixedHeights, true, Direction, repairFirst, repairLast);
                    }
                    else
                    {
                        angle = next;
                        Direction = LightDirection(angle);
                        Array.Fill(fixedHeights, -10000);
                        Array.Fill(blockMinimum, -10000); Array.Clear(blockDirty, 0, blockDirty.Length);
                        for (int i = 0; i < segments.Count; i++) Project(segments[i], fixedHeights, true, Direction);
                    }
                    publish = true;
                }
                else
                {
                    if (!projecting && next != angle)
                    {
                        projecting = true; pendingSegment = 0; pendingAngle = next;
                        pendingDirection = LightDirection(next);
                        Array.Fill(workingHeights, -10000);
                        Array.Fill(blockMinimum, -10000); Array.Clear(blockDirty, 0, blockDirty.Length);
                    }
                    if (projecting)
                    {
                        int end = Math.Min(segments.Count, pendingSegment + SegmentsPerFrame);
                        for (; pendingSegment < end; pendingSegment++)
                            Project(segments[pendingSegment], workingHeights, true, pendingDirection);
                        if (pendingSegment == segments.Count)
                        {
                            (fixedHeights, workingHeights) = (workingHeights, fixedHeights);
                            angle = pendingAngle; Direction = pendingDirection;
                            projecting = false; publish = true;
                        }
                    }
                }
                if (!publish) return;
                Array.Copy(fixedHeights, heights, heights.Length);
                foreach (var door in doors)
                {
                    var b = grid.GetBoundary(door);
                    if (b.IsSolid) Project(DoorSegment(door, b.OpeningHeight), heights, false, Direction);
                }
                texture.SetPixelData(heights, 0); texture.Apply(false, false);
            }
            doorsDirty = false;
            Revision++;
        }

        private static Vector2 LightDirection(float value) =>
            new Vector2(Mathf.Cos(value), Mathf.Max(0, Mathf.Sin(value))).normalized;

        internal void Bind()
        {
            Shader.SetGlobalTexture("_DungeonSkyHeights", texture);
            Shader.SetGlobalVector("_DungeonSkyProjection", new Vector4(minimumAnchor, samplesPerCell, texture.width, heights.Length));
            Shader.SetGlobalVector("_DungeonSkyDirection", new Vector4(Direction.x, Direction.y, angle, opacity));
        }

        internal float ObstructionAt(float anchor)
        {
            int index = Mathf.FloorToInt((anchor - minimumAnchor) * samplesPerCell);
            return (uint)index < (uint)heights.Length ? heights[index] : -10000;
        }

        private void RebuildSegments()
        {
            using var timing = SegmentsMarker.Auto();
            if (!boundariesIndexed)
            {
                // Start with upper faces so covered samples can be rejected early.
                for (int y = grid.Height; y >= 0; y--) for (int x = 0; x < grid.Width; x++)
                { var edge = new BoundaryCoord(x, y, BoundaryAxis.Horizontal); IndexBoundary(edge, grid.GetBoundary(edge)); }
                for (int x = 0; x <= grid.Width; x++) for (int y = grid.Height - 1; y >= 0; y--)
                { var edge = new BoundaryCoord(x, y, BoundaryAxis.Vertical); IndexBoundary(edge, grid.GetBoundary(edge)); }
                boundariesIndexed = true;
            }
            // Only exposed terrain faces matter to a ray from the sky; buried cells cannot be first hits.
            if (terrainDirty)
            {
                terrainSegments.Clear();
                for (int y = grid.Height - 1; y >= 0; y--) for (int x = 0; x < grid.Width; x++)
                {
                    if (!Blocked(x, y)) continue;
                    if (!Blocked(x, y + 1)) terrainSegments.Add(new Vector4(x, y + 1, x + 1, y + 1));
                    if (!Blocked(x - 1, y)) terrainSegments.Add(new Vector4(x, y, x, y + 1));
                    if (!Blocked(x + 1, y)) terrainSegments.Add(new Vector4(x + 1, y, x + 1, y + 1));
                }
                terrainDirty = false;
            }
            segments.Clear();
            foreach (var edge in masonry) segments.Add(edge.Value);
            segments.AddRange(terrainSegments);
        }

        private bool Blocked(int x, int y) => grid.TryGetCell(new CellCoord(x, y), out var c) && c.Area == CellArea.Blocked;
        private static bool IsDoor(BoundaryKind kind) => kind == BoundaryKind.OpenDoor || kind == BoundaryKind.ClosedDoor;
        private static Vector4 Segment(BoundaryCoord edge) => edge.Axis == BoundaryAxis.Horizontal
            ? new Vector4(edge.X, edge.Y, edge.X + 1, edge.Y)
            : new Vector4(edge.X, edge.Y, edge.X, edge.Y + 1);
        private static Vector4 DoorSegment(BoundaryCoord edge, int openingHeight) => edge.Axis == BoundaryAxis.Horizontal
            ? new Vector4(edge.X, edge.Y, edge.X + 1, edge.Y)
            : new Vector4(edge.X, edge.Y, edge.X, edge.Y + Math.Max(1, openingHeight));
        private bool IsUpperDoorSpan(BoundaryCoord edge, CellBoundary boundary)
        {
            if (edge.Axis != BoundaryAxis.Vertical || boundary.Kind != BoundaryKind.Wall) return false;
            int upper = grid.OpeningHeightUpperBound;
            for (int offset = 1; offset < upper && edge.Y >= offset; offset++)
            {
                var below = grid.GetBoundary(new BoundaryCoord(edge.X, edge.Y - offset, BoundaryAxis.Vertical));
                if (IsDoor(below.Kind)) return offset < below.OpeningHeight;
                if (below.Kind != BoundaryKind.Wall) break;
            }
            return false;
        }
        private void IndexBoundary(BoundaryCoord edge, CellBoundary boundary)
        {
            if (IsDoor(boundary.Kind))
            {
                doors.Add(edge);
                masonry.Remove(edge);
                for (int dy = 1; dy < boundary.OpeningHeight && edge.Y + dy < grid.Height; dy++)
                    masonry.Remove(new BoundaryCoord(edge.X, edge.Y + dy, BoundaryAxis.Vertical));
            }
            else
            {
                doors.Remove(edge);
                if (boundary.IsSolid && !IsUpperDoorSpan(edge, boundary)) masonry[edge] = Segment(edge);
                else masonry.Remove(edge);
            }
        }
        private float MinimumInBlock(int block, float[] target)
        {
            if (!blockDirty[block]) return blockMinimum[block];
            int first = block * CoverageBlockSize, end = Math.Min(first + CoverageBlockSize, target.Length);
            float value = target[first];
            for (int i = first + 1; i < end; i++) value = Math.Min(value, target[i]);
            blockMinimum[block] = value; blockDirty[block] = false;
            return value;
        }
        private bool StrictlyCovered(Vector4 segment)
        {
            if (!ProjectionRange(segment, Direction, out int first, out int last, out float depth, out float step)) return true;
            for (int i = first; i <= last; i++)
                if (fixedHeights[i] <= depth + (i - first) * step) return false;
            return true;
        }
        private bool ProjectionRange(Vector4 segment, Vector2 direction, out int first, out int last, out float firstDepth, out float step)
        {
            first = last = 0; firstDepth = step = 0;
            var start = new Vector2(segment.x, segment.y); var end = new Vector2(segment.z, segment.w);
            var across = new Vector2(direction.y, -direction.x);
            float a = Vector2.Dot(across, start), b = Vector2.Dot(across, end);
            float startDepth = Vector2.Dot(direction, start), endDepth = Vector2.Dot(direction, end);
            float length = b - a;
            if (Mathf.Abs(length) < .000001f) return false;
            first = Math.Max(0, Mathf.CeilToInt((Mathf.Min(a, b) - minimumAnchor) * samplesPerCell - .5f));
            last = Math.Min(heights.Length - 1, Mathf.FloorToInt((Mathf.Max(a, b) - minimumAnchor) * samplesPerCell - .5f));
            step = (endDepth - startDepth) / length / samplesPerCell;
            float firstAnchor = minimumAnchor + (first + .5f) / samplesPerCell;
            firstDepth = startDepth + (endDepth - startDepth) * ((firstAnchor - a) / length);
            return first <= last;
        }
        private void Project(Vector4 segment, float[] target, bool skipCovered, Vector2 direction,
            int clipFirst = 0, int clipLast = int.MaxValue)
        {
            if (!ProjectionRange(segment, direction, out int first, out int last, out float firstDepth, out float step)) return;
            int origin = first;
            first = Math.Max(first, clipFirst); last = Math.Min(last, clipLast);
            for (int i = first; i <= last;)
            {
                int block = i / CoverageBlockSize;
                int blockEnd = Math.Min(last, (block + 1) * CoverageBlockSize - 1);
                // Conservative occlusion: every stored sample in this block already lies in front
                // of even the deepest point of the candidate span. No precision or coverage is lost.
                float maximum = Math.Max(firstDepth + (i - origin) * step, firstDepth + (blockEnd - origin) * step);
                if (skipCovered && MinimumInBlock(block, target) >= maximum) { i = blockEnd + 1; continue; }
                bool changed = false;
                for (; i <= blockEnd; i++)
                {
                    float depth = firstDepth + (i - origin) * step;
                    if (depth > target[i]) { target[i] = depth; changed = true; }
                }
                if (skipCovered && changed) blockDirty[block] = true;
            }
        }

        public void Dispose()
        {
            if (Application.isPlaying) UnityEngine.Object.Destroy(texture); else UnityEngine.Object.DestroyImmediate(texture);
        }
    }
}
