using System;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.TerrainGeneration
{
    internal static class StartingCave
    {
        // The surface and any lakes are already present. Keep a layer of rock
        // below the lake bed and publish the new floor to later underground passes.
        internal static CellCoord Carve(CellData[] cells, int width, int height, int[] tops,
            LocalTerrainProfile profile, TerrainStartFootprint land, StartingLandmarkLayout layout, Func<int, int> next)
        {
            int clearance = profile.Caves?.PassageHeight ?? 3;
            int floor = profile.Surface - layout.EntranceDepth;
            int direction = layout.CaveStep;
            int X(int distance) => layout.ApproachX + direction * distance;
            int roof = (layout.EntranceX - layout.ApproachX) * direction;
            int landing = roof - StartingLandmarkLayout.ShelfWidth;

            void Open(int x, int top)
            {
                tops[x] = top;
                for (int y = top; y < height; y++)
                    cells[y * width + x] = new CellData(TerrainKind.Ground, CellArea.Exterior);
            }
            int edge = direction < 0 ? land.X - 1 : land.X + land.Width;
            int first = Math.Max(-profile.Relief, direction * (edge - layout.ApproachX));
            for (int i = first; i < 0; i++)
                if (tops[X(i)] > profile.Surface - i) Open(X(i), profile.Surface - i);

            int remaining = layout.EntranceDepth;
            for (int i = 0; i < roof; i++)
            {
                if (i > 0 && remaining > 0 && next(landing - i + 1) < remaining) remaining--;
                Open(X(i), floor + remaining);
            }

            int bottom = floor;
            int length = layout.PassageLength;
            int crown = 1 + next(clearance);
            for (int i = 0; i < length; i++)
            {
                int x = X(roof + i);
                int cover = tops[x] - 1;
                int toEnd = length - i - 1;
                if (i > 0)
                {
                    int lower = layout.HasExit ? Math.Max(2, floor - toEnd) : 2;
                    bottom = Math.Max(lower, Math.Min(floor, bottom + next(3) - 1));
                }
                bottom = Math.Min(bottom, cover - clearance);
                if (bottom < 2) throw new ArgumentException("Insufficient rock between the surface basin and the starting cave.");
                int arch = Math.Min(crown, Math.Min(i, toEnd));
                int ceiling = Math.Min(cover, bottom + clearance + arch);
                for (int y = bottom; y < ceiling; y++)
                    cells[y * width + x] = new CellData(TerrainKind.Ground, CellArea.Interior, isNaturalTerrain: true);
                tops[x] = bottom;
            }
            if (layout.HasExit)
            {
                int last = (layout.CaveEndX - layout.ApproachX) * direction;
                for (int i = roof + length; i <= last; i++)
                    Open(X(i), Math.Min(tops[X(i)], floor + i - roof - length));
            }
            // The extractor extends toward +X on both sides.
            return new CellCoord(Math.Min(X(landing), X(roof - 1)), floor - 1);
        }
    }
}
