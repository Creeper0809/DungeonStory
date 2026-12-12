using System;
using DungeonStory.World.Environment;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using Unity.Burst;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.Rendering;

namespace DungeonStory.World.Presentation
{
    [BurstCompile]
    public sealed class GridGasOverlay : MonoBehaviour
    {
        [SerializeField] private GridWorldBehaviour host;
        [SerializeField] private Material material;
        public string Channel { get; private set; }
        public int VisibleCells { get; private set; }
        public int RefreshCount { get; private set; }

        private static readonly ProfilerMarker OverlayMarker = new ProfilerMarker("World.Environment.Overlay");
        private const int TileSize = 2048;
        private Tile[] tiles;
        private int drawnWidth, drawnHeight;
        private GridCoordinates drawnMapping;
        private GridWorld drawnWorld;
        private Matrix4x4 drawnWorldToLocal;
        private long revision = -1;
        private bool started;

        public void ShowChannel(string channel)
        {
            if (host == null || host.World == null) throw new InvalidOperationException("Overlay needs a bound world.");
            if (!host.World.Environment.TryGetChannel(channel, out var definition) || !definition.OverlayColor.HasValue)
                throw new ArgumentException("Channel has no overlay: " + channel, nameof(channel));
            Channel = channel; revision = -1;
        }

        internal void BindChannel(GridWorld world)
        {
            if (!world.Environment.TryGetChannel(Channel, out var definition) || !definition.OverlayColor.HasValue)
            {
                Channel = null;
                foreach (var gas in world.Environment.GasDefinitions)
                    if (gas.Descriptor.OverlayColor.HasValue) { Channel = gas.Channel; break; }
            }
            revision = -1;
        }

        private void Start()
        {
            if (host == null || material == null) throw new InvalidOperationException("Gas overlay needs a world and material.");
            started = true;
        }

        private void LateUpdate()
        {
#if DUNGEONSTORY_GRID_RENDERED_QA
            using var cpu = new GridFrameTelemetry.CpuScope(GridFrameTelemetry.CpuPart.GasOverlay);
#endif
            if (!started || host.World == null || !host.HomePresentationVisible) return;
            var world = host.World;
            var environment = world.Environment;
            if (Channel == null) { ReleaseTiles(); VisibleCells = 0; return; }
            if (!environment.TryGetChannel(Channel, out var definition) || !definition.OverlayColor.HasValue)
                throw new InvalidOperationException("Selected channel has no overlay definition: " + Channel);
            long channelRevision = environment.GetChannelRevision(Channel);
            var mapping = host.Coordinates;
            Matrix4x4 worldToLocal = transform.worldToLocalMatrix;
            bool mappingChanged = !ReferenceEquals(mapping, drawnMapping) || worldToLocal != drawnWorldToLocal;
            if (revision == channelRevision && ReferenceEquals(world, drawnWorld) && !mappingChanged) return;

            using var sample = OverlayMarker.Auto();
            var grid = world.Grid;
            var query = environment.Query;
            bool hasField = query.TryGetCellValues(Channel, out var field);
            if (hasField && field.Length != grid.CellCount)
                throw new InvalidOperationException("Overlay field size differs from the grid: " + Channel);
            if (!hasField) field = default;
            if (tiles == null || drawnWidth != grid.Width || drawnHeight != grid.Height)
            {
                ReleaseTiles();
                int columns = (grid.Width - 1) / TileSize + 1, rows = (grid.Height - 1) / TileSize + 1;
                tiles = new Tile[columns * rows];
                for (int row = 0; row < rows; row++)
                for (int column = 0; column < columns; column++)
                {
                    int x = column * TileSize, y = row * TileSize;
                    tiles[row * columns + column] = new Tile(transform, material, x, y,
                        Math.Min(TileSize, grid.Width - x), Math.Min(TileSize, grid.Height - y));
                }
                drawnWidth = grid.Width;
                drawnHeight = grid.Height;
            }

            Vector3 origin = worldToLocal.MultiplyPoint3x4(mapping.Origin - mapping.Normal * .06f);
            Vector3 right = worldToLocal.MultiplyVector(mapping.GetCellOriginWorld(new CellCoord(1, 0)) - mapping.Origin);
            Vector3 up = worldToLocal.MultiplyVector(mapping.GetCellOriginWorld(new CellCoord(0, 1)) - mapping.Origin);
            int visible = 0;
            foreach (var tile in tiles)
                visible += tile.Refresh(query, Channel, grid.Width, field, definition, origin, right, up, mappingChanged);
            VisibleCells = visible;
            RefreshCount++;
            revision = channelRevision;
            drawnMapping = mapping;
            drawnWorldToLocal = worldToLocal;
            drawnWorld = world;
        }

        private void ReleaseTiles()
        {
            if (tiles == null) return;
            foreach (var tile in tiles) tile?.Release();
            tiles = null;
        }
        private void OnDisable()
        {
            ReleaseTiles();
            VisibleCells = 0; revision = -1;
        }

        private struct Coverage
        {
            public int Count, MinX, MinY, MaxX, MaxY, Dirty;
        }

        // Convert a contiguous field or a sampled row using identical visibility and rounding rules.
        [BurstCompile(CompileSynchronously = true, FloatMode = FloatMode.Strict)]
        private static unsafe void ConvertRows([NoAlias] float* source, int stride, [NoAlias] byte* pixels,
            int width, int rows, int firstRow, float minimum, float inverseRange, float threshold, ref Coverage result)
        {
            for (int row = 0; row < rows; row++, source += stride, pixels += width)
            {
                int first = width, last = -1;
                for (int column = 0; column < width; column++)
                {
                    float amount = source[column];
                    byte alpha = 0;
                    if (amount >= threshold)
                    {
                        first = Math.Min(first, column);
                        last = column;
                        result.Count++;
                        alpha = (byte)Mathf.RoundToInt(Mathf.Clamp01((amount - minimum) * inverseRange) * 204);
                    }
                    result.Dirty |= pixels[column] ^ alpha;
                    pixels[column] = alpha;
                }
                if (last < 0) continue;
                result.MinX = Math.Min(result.MinX, first); result.MaxX = Math.Max(result.MaxX, last);
                result.MinY = Math.Min(result.MinY, firstRow + row); result.MaxY = firstRow + row;
            }
        }

        // A point-filtered opacity texel represents one cell. Large worlds use multiple textures.
        private sealed class Tile
        {
            private static readonly int OpacityId = Shader.PropertyToID("_CellOpacity");
            private static readonly int TintId = Shader.PropertyToID("_GasTint");
            private static readonly int[] Triangles = { 0, 2, 1, 0, 3, 2 };
            private readonly GameObject drawing;
            private readonly MeshRenderer renderer;
            private readonly Mesh mesh;
            private readonly Texture2D opacity;
            private readonly MaterialPropertyBlock properties = new MaterialPropertyBlock();
            private readonly Vector3[] vertices = new Vector3[4];
            private readonly Vector2[] uvs = new Vector2[4];
            private readonly byte[] pixels;
            private float[] sampledRow;
            private readonly int x, y, width, height;
            private RectInt drawnArea;
            private int drawnRgb = -1;
            private bool uploaded;

            public Tile(Transform parent, Material material, int x, int y, int width, int height)
            {
                this.x = x; this.y = y; this.width = width; this.height = height;
                pixels = new byte[width * height];
                opacity = new Texture2D(width, height, TextureFormat.R8, false, true)
                { name = "World Grid Gas Opacity", filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
                properties.SetTexture(OpacityId, opacity);
                drawing = new GameObject("Gas Concentration", typeof(MeshFilter), typeof(MeshRenderer));
                drawing.transform.SetParent(parent, false);
                mesh = new Mesh { name = "World Grid Gas" };
                drawing.GetComponent<MeshFilter>().sharedMesh = mesh;
                renderer = drawing.GetComponent<MeshRenderer>();
                renderer.sharedMaterial = material;
                renderer.shadowCastingMode = ShadowCastingMode.Off;
                renderer.receiveShadows = false;
            }

            public unsafe int Refresh(EnvironmentQuery query, string channel, int stride, ReadOnlySpan<float> field,
                EnvironmentChannelDefinition definition, Vector3 origin, Vector3 right, Vector3 up, bool mappingChanged)
            {
                var tint = definition.OverlayColor.Value;
                float inverseRange = 1 / (definition.OverlayMaximum - definition.OverlayMinimum);
                var coverage = new Coverage { MinX = width, MinY = height, MaxX = -1, MaxY = -1 };
                fixed (byte* destination = pixels)
                {
                    if (!field.IsEmpty)
                    {
                        fixed (float* source = field)
                            ConvertRows(source + y * stride + x, stride, destination, width, height, 0,
                                definition.OverlayMinimum, inverseRange, definition.OverlayThreshold, ref coverage);
                    }
                    else
                    {
                        sampledRow ??= new float[width];
                        fixed (float* source = sampledRow)
                        for (int row = 0; row < height; row++)
                        {
                            for (int col = 0; col < width; col++)
                                sampledRow[col] = query.TryGetValue(channel, new CellCoord(x + col, y + row), out float value) ? value : 0;
                            ConvertRows(source, width, destination + row * width, width, 1, row,
                                definition.OverlayMinimum, inverseRange, definition.OverlayThreshold, ref coverage);
                        }
                    }
                }
                int count = coverage.Count, minX = coverage.MinX, minY = coverage.MinY, maxX = coverage.MaxX, maxY = coverage.MaxY;
                var area = count == 0 ? default : new RectInt(minX, minY, maxX - minX + 1, maxY - minY + 1);
                if (coverage.Dirty != 0 || (!uploaded && count > 0))
                {
                    opacity.SetPixelData(pixels, 0);
                    opacity.Apply(false, false);
                    uploaded = true;
                }
                int rgb = (tint.r << 16) | (tint.g << 8) | tint.b;
                if (rgb != drawnRgb)
                {
                    properties.SetVector(TintId, new Vector4(tint.r / 255f, tint.g / 255f, tint.b / 255f, 1));
                    renderer.SetPropertyBlock(properties);
                    drawnRgb = rgb;
                }
                if (mappingChanged || !area.Equals(drawnArea))
                {
                    mesh.Clear();
                    if (count > 0)
                    {
                        Vector3 corner = origin + right * (x + minX) + up * (y + minY);
                        vertices[0] = corner; vertices[1] = corner + right * area.width;
                        vertices[2] = vertices[1] + up * area.height; vertices[3] = corner + up * area.height;
                        float u0 = (float)minX / width, v0 = (float)minY / height;
                        float u1 = (float)(maxX + 1) / width, v1 = (float)(maxY + 1) / height;
                        uvs[0] = new Vector2(u0, v0); uvs[1] = new Vector2(u1, v0);
                        uvs[2] = new Vector2(u1, v1); uvs[3] = new Vector2(u0, v1);
                        mesh.vertices = vertices; mesh.uv = uvs; mesh.triangles = Triangles;
                    }
                    drawnArea = area;
                }
                return count;
            }

            public void Release()
            {
                renderer.enabled = false;
                Destroy(drawing); Destroy(mesh); Destroy(opacity);
            }
        }
    }
}
