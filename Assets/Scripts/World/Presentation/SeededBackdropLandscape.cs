using System;
using DungeonStory.World.Content;
using UnityEngine;

namespace DungeonStory.World.Presentation
{
    // Exploration scenery uses a fixed horizon; fully known worlds retain their original surface joins.
    internal sealed class SeededBackdropLandscape : IDisposable
    {
        private readonly int seed;
        private readonly int mapColumns;
        private readonly int[] mapSurface;
        private readonly float horizon;
        private readonly WorldSiteArtSO art;
        private readonly float cellWidth, cellHeight;
        private Texture2D heights;
        private int first, count;
        internal Texture2D Heights => heights;
        internal bool IsPlayableColumn(float worldX) => worldX >= 0 && worldX < mapColumns * cellWidth;
        internal Vector4 Lookup => new(first * cellWidth, 1 / (count * cellWidth), cellWidth, cellHeight);

        internal SeededBackdropLandscape(int seed, int mapColumns, float horizon, WorldSiteArtSO art, float cellWidth, float cellHeight, int[] mapSurface=null)
        {
            this.seed = seed; this.mapColumns = mapColumns; this.horizon=horizon; this.mapSurface=mapSurface; this.art = art;
            this.cellWidth = cellWidth; this.cellHeight = cellHeight;
            EnsureRange(-512 * cellWidth, (mapColumns + 512) * cellWidth);
        }

        internal float Random(int key, int salt)
        {
            uint h = unchecked((uint)(key * 73856093 ^ seed ^ salt * 19349663));
            h ^= h >> 16; h *= 0x7feb352du; h ^= h >> 15; h *= 0x846ca68bu; h ^= h >> 16;
            return (h & 0xffffff) / 16777216f;
        }

        private float Noise(float x, int salt)
        {
            int a = Mathf.FloorToInt(x); float t = x - a; t = t * t * (3 - 2 * t);
            return Mathf.Lerp(Random(a, salt), Random(a + 1, salt), t);
        }

        internal float Surface(float worldX)
        {
            int x = Mathf.FloorToInt(worldX / cellWidth);
            if (x >= 0 && x < mapColumns) return mapSurface==null ? horizon : mapSurface[x]*cellHeight;
            int edge = x < 0 ? 0 : mapColumns - 1;
            float distance = Mathf.Abs(x - edge);
            float span = Mathf.Max(8, art.BackdropHillSpanCells);
            float broad = Noise(x / span, 11) - Noise(edge / span, 11);
            float fine = Noise(x / (span * .28f), 17) - Noise(edge / (span * .28f), 17);
            float blend = Mathf.SmoothStep(0, 1, distance / 8);
            float edgeSurface=mapSurface==null ? horizon : mapSurface[edge]*cellHeight;
            return edgeSurface + Mathf.Round((broad * 2 + fine * .35f) * art.BackdropReliefCells * blend) * cellHeight;
        }

        internal float RearSurface(float worldX) => Surface(worldX) +
            (1.5f + Noise((Mathf.Floor(worldX/cellWidth)+.5f) / 24, 31) * 4) * cellHeight;

        internal bool EnsureRange(float min, float max)
        {
            int left = Mathf.FloorToInt(min / cellWidth) - 16, right = Mathf.CeilToInt(max / cellWidth) + 16;
            if (heights && left >= first && right < first + count) return false;
            if (heights) { left = Math.Min(left, first); right = Math.Max(right, first + count - 1); }
            first = Mathf.FloorToInt(left / 128f) * 128;
            count = Mathf.CeilToInt((right - first + 1) / 128f) * 128;
            var samples = new Vector2[count];
            for (int i = 0; i < count; i++)
            {
                float x = (first + i + .5f) * cellWidth;
                samples[i] = new Vector2(Surface(x), RearSurface(x));
            }
            if (heights) UnityEngine.Object.Destroy(heights);
            heights = new Texture2D(count, 1, TextureFormat.RGFloat, false, true)
            { name = "Seeded surrounding heights", filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
            heights.SetPixelData(samples, 0); heights.Apply(false, true);
            return true;
        }

        public void Dispose() { if (heights) UnityEngine.Object.Destroy(heights); }
    }
}
