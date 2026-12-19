using System;
using System.Collections.Generic;

namespace DungeonStory.World.TerrainGeneration
{
    // Distances start at one in the first column outside the occupied settlement.
    internal readonly struct StartingLandmarkLayout
    {
        private const int Range = 20;
        internal const int ShelfWidth = 3;
        internal int CaveStep { get; }
        internal int EntranceX { get; }
        internal int EntranceDepth { get; }
        internal int ApproachX { get; }
        internal int PassageLength { get; }
        internal bool HasExit { get; }
        internal int CaveEndX { get; }
        internal int LakeStep { get; }
        internal int FirstWaterX { get; }
        internal int LakeWidth { get; }

        private StartingLandmarkLayout(int caveStep, int entrance, int depth, int run,
            int length, int exitRun, int lakeStep, int water, int lakeWidth)
        {
            CaveStep = caveStep;
            EntranceX = entrance;
            EntranceDepth = depth;
            ApproachX = entrance - caveStep * (run + ShelfWidth);
            PassageLength = length;
            HasExit = exitRun > 0;
            CaveEndX = entrance + caveStep * (length + exitRun - 1);
            LakeStep = lakeStep;
            FirstWaterX = water;
            LakeWidth = lakeWidth;
        }

        internal static StartingLandmarkLayout Choose(int width, LocalTerrainProfile profile,
            TerrainStartFootprint start, TerrainStartFootprint protectedStart, Func<int, int> position)
        {
            int clearance = profile.Caves?.PassageHeight ?? 3;
            int minimumDepth = clearance + 1;
            int minimumWidth = NaturalLakeDistribution.MinimumWidth(profile);
            int Origin(int step) => step < 0 ? start.X : start.X + start.Width - 1;
            int Room(int step) => step < 0 ? start.X : width - start.X - start.Width;
            int Margin(int step) => step < 0 ? start.X - protectedStart.X :
                protectedStart.X + protectedStart.Width - start.X - start.Width;

            // Sample sides before positions so the larger number of disjoint
            // positions on opposite sides does not dominate the draw.
            var candidates = new List<(int cave, int lake, int widthLimit)>();
            var sides = new List<(int caveStep, int lakeStep, int first, int count)>(4);
            for (int c = -1; c <= 1; c += 2)
            for (int l = -1; l <= 1; l += 2)
            {
                int first = candidates.Count;
                int outermost = Math.Min(Range, Room(c) - clearance - 1);
                for (int cave = Margin(c) + 1 + minimumDepth + ShelfWidth; cave <= outermost; cave++)
                for (int lake = Margin(l) + 2; lake <= Range; lake++)
                {
                    // Only the mouth, ore shelf, banks and approach need separate
                    // surface columns. The passage itself can extend below a lake.
                    int widthLimit = Room(l) - lake - profile.Relief - 1;
                    if (c == l)
                    {
                        if (lake >= cave && lake - cave < 2) continue;
                        if (lake < cave) widthLimit = Math.Min(widthLimit, cave - ShelfWidth - minimumDepth - lake);
                    }
                    if (widthLimit >= minimumWidth) candidates.Add((cave, lake, widthLimit));
                }
                if (candidates.Count > first) sides.Add((c, l, first, candidates.Count - first));
            }
            if (sides.Count == 0 || profile.Surface - minimumDepth < 4)
                throw new ArgumentException($"No room for the starting cave and lake within {Range} columns of the settlement.");

            var side = sides[position(sides.Count)];
            var pair = candidates[side.first + position(side.count)];
            int lakeWidth = minimumWidth + position(Math.Min(NaturalLakeDistribution.WidthVariation,
                pair.widthLimit - minimumWidth) + 1);
            int approachStart = Margin(side.caveStep) + 1;
            bool sameSide = side.caveStep == side.lakeStep;
            if (sameSide && pair.lake < pair.cave) approachStart = pair.lake + lakeWidth;
            int room = pair.cave - ShelfWidth - approachStart;
            int maxDepth = Math.Min(Math.Min(room, profile.Surface - 4),
                minimumDepth + (profile.Caves?.SurfaceCover ?? clearance));
            int depth = minimumDepth + position(maxDepth - minimumDepth + 1);
            int run = depth + position(Math.Min(room - depth, clearance) + 1);
            int available = Room(side.caveStep) - pair.cave - 1;
            int longest = Math.Min(available, profile.Caves?.ChamberWidth ?? Range);
            int shortest = Math.Min(clearance, longest);
            int length = shortest + position(longest - shortest + 1);

            // A second opening is optional and must not drain the basin.
            int exit = pair.cave + length;
            int exitRun = depth + profile.Relief + 1;
            bool space = length + exitRun <= available &&
                (!sameSide || exit > pair.lake + lakeWidth || exit + exitRun < pair.lake);
            bool hasExit = position(2) == 0 && space;
            return new StartingLandmarkLayout(side.caveStep, Origin(side.caveStep) + side.caveStep * pair.cave,
                depth, run, length, hasExit ? exitRun : 0, side.lakeStep,
                Origin(side.lakeStep) + side.lakeStep * pair.lake, lakeWidth);
        }
    }
}
