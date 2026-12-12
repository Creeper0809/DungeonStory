using System;
using System.Collections.Generic;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.TerrainGeneration
{
    // Immutable generation input; no dependency on Unity, navigation or liquid runtime.
    public sealed class LocalCaveProfile
    {
        public int Count { get; }
        public int ChamberWidth { get; }
        public int PassageHeight { get; }
        public int SurfaceCover { get; }
        public LocalCaveProfile(int count, int chamberWidth, int passageHeight, int surfaceCover)
        {
            if (count < 1 || chamberWidth < 6 || passageHeight < 3 || surfaceCover < 2)
                throw new ArgumentException("Caves require a positive count, width >= 6, height >= 3 and cover >= 2.");
            Count = count; ChamberWidth = chamberWidth; PassageHeight = passageHeight; SurfaceCover = surfaceCover;
        }
    }

    internal static class NaturalCaveCarver
    {
        internal static void Carve(CellData[] cells, int width, int height, int[] tops, LocalCaveProfile profile,
            TerrainStartFootprint start, int surface, IReadOnlyList<GeneratedLakeCell> water,
            Func<int, int> next, bool skipUnavailable = false)
        {
            int band = (width - 2) / profile.Count;
            int high = surface - profile.SurfaceCover - profile.PassageHeight - 3;
            if (band < profile.ChamberWidth + 2 || high < 2)
                throw new ArgumentException("Insufficient width/depth for requested cave chambers and protected surface cover.");
            // Protect real liquid volumes and their retaining rock, before carving any air.
            var protectedCells = new bool[cells.Length];
            void Protect(int x, int y)
            { if (x >= 0 && x < width && y >= 0 && y < height) protectedCells[y * width + x] = true; }
            foreach (var volume in water)
                for (int y = volume.Cell.Y - 2; y <= volume.Cell.Y + 1; y++)
                    for (int x = volume.Cell.X - 2; x <= volume.Cell.X + 2; x++) Protect(x, y);
            int OpenColumn(int x, int floor, int roof)
            {
                int opened = 0;
                for (int y = Math.Max(1, floor); y < Math.Min(roof, tops[x] - profile.SurfaceCover); y++)
                {
                    if (x >= start.X - 2 && x < start.X + start.Width + 2 && y >= surface - profile.SurfaceCover) continue;
                    int index = y * width + x;
                    if (protectedCells[index] || cells[index].Area != CellArea.Blocked) continue;
                    cells[index] = new CellData(TerrainKind.Ground, CellArea.Interior, isNaturalTerrain: true);
                    opened++;
                }
                return opened;
            }
            int previousX = -1, previousFloor = 0;
            for (int chamber = 0; chamber < profile.Count; chamber++)
            {
                int left = 1 + chamber * band + next(band - profile.ChamberWidth);
                int floor = 1 + next(high), centre = left + profile.ChamberWidth / 2;
                // Shallow stepped passages join chambers; retaining rock may require mining.
                if (previousX >= 0)
                    for (int x = previousX; x < left; x++)
                    {
                        double t = (x - previousX) / (double)Math.Max(1, left - previousX);
                        int passageFloor = (int)Math.Round(previousFloor + (floor - previousFloor) * t);
                        OpenColumn(x, passageFloor, passageFloor + profile.PassageHeight);
                    }
                int crownHeight = 2 + next(3);
                int chamberOpened = 0;
                for (int x = left; x < left + profile.ChamberWidth; x++)
                {
                    double t = (x - centre) / (profile.ChamberWidth * .5);
                    int arch = (int)Math.Round(Math.Sqrt(Math.Max(0, 1 - t * t)) * crownHeight);
                    chamberOpened += OpenColumn(x, floor, floor + profile.PassageHeight + arch);
                }
                if (chamberOpened == 0 && !skipUnavailable) throw new ArgumentException("Cave chamber is entirely obstructed by protected water or foundations.");
                previousX = left + profile.ChamberWidth - 1; previousFloor = floor;
            }
        }
    }
}
