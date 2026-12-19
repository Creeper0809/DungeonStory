using System;
using System.Collections.Generic;
using DungeonStory.World.Spatial;
namespace DungeonStory.World.TerrainGeneration
{
    // Generation-only candidate sampling; liquid ownership stays with the existing runtime.
    internal static class NaturalLakeDistribution
    {
        internal const int WidthVariation = 4;
        internal static int MinimumWidth(LocalTerrainProfile profile) =>
            Math.Max(3, profile.LakeWidth - 3 + (int)profile.Distribution.LakeSize * 2);

        private static int MaximumDepth(LocalTerrainProfile p) =>
            Math.Max(1, Math.Min(p.Surface - 3, p.LakeHeight - 1 + (int)p.Distribution.LakeSize));

        internal static void CarveSurface(CellData[] cells, int width, int height, int[] tops, LocalTerrainProfile p,
            TerrainStartFootprint start, StartingLandmarkLayout layout, List<GeneratedLakeCell> water, Func<int, int> next)
        {
            var settings = p.Distribution;
            int minimum = MinimumWidth(p), maximum = minimum + WidthVariation;
            int maximumDepth = MaximumDepth(p);
            int shore = p.Relief + 1;
            // Orient the candidate intervals toward the selected lake side. Cells
            // and resource anchors stay in world coordinates.
            bool mirrored = layout.LakeStep < 0;
            int Oriented(int x) => mirrored ? width - 1 - x : x;
            int near = mirrored ? width - start.X : start.X + start.Width;
            int far = mirrored ? width - start.X - start.Width : start.X;
            bool initialWater = false;
            if (p.GuaranteeStartingLandmarks)
            {
                int firstWet = Oriented(layout.FirstWaterX), w = layout.LakeWidth;
                int inner = Math.Max(near, firstWet - shore);
                int outer = firstWet + w + shore;
                int x0 = mirrored ? layout.FirstWaterX - w + 1 : layout.FirstWaterX;
                CarveBasin(x0, w, mirrored ? width - outer : inner, mirrored ? width - inner : outer, p.Surface);

                // Other basins stay outside both landmarks and cannot replace
                // the chosen lake as the closest one on the empty side.
                int caveEnd = Oriented(layout.CaveEndX);
                bool sameSide = layout.CaveStep == layout.LakeStep;
                far = sameSide ? far - (firstWet - near) : caveEnd;
                near = sameSide ? Math.Max(caveEnd + 1, outer) : outer;
                initialWater = true;
            }
            for (int side = 0; side < 2; side++)
            {
                int begin = side == 0 ? near + 3 : 1, end = side == 0 ? width - 1 : far - 3;
                for (int offset = begin; offset + minimum + shore * 2 < end;)
                {
                    int fit = Math.Min(maximum, end - 1 - offset - shore * 2);
                    int w = minimum + next(fit - minimum + 1), span = w + shore * 2;
                    int left = mirrored ? width - offset - span : offset;
                    bool selected = next(100) < LocalGenerationSettings.Chance(settings.SurfaceLakeFrequency);
                    if (selected || !initialWater && settings.SurfaceLakeFrequency != GenerationFrequency.None)
                    {
                        int x0 = left + shore, level = tops[x0 - 1];
                        for (int x = x0; x <= x0 + w; x++) level = Math.Min(level, tops[x]);
                        CarveBasin(x0, w, left, left + span, level);
                        initialWater = true;
                    }
                    offset += span + 2 + next(5);
                }
            }
            if(settings.SurfaceLakeFrequency!=GenerationFrequency.None&&!initialWater)
                throw new ArgumentException("No room for the initial lake and its walkable shores.");
            void CarveBasin(int x0, int w, int left, int end, int level)
            {
                // All starting-world surface basins draw from the same depth range.
                // Only the upper layer can be partially filled.
                int limit = Math.Min(maximumDepth, (w + 1) / 2);
                int halfSteps = p.GuaranteeStartingLandmarks && p.CapacityPerCell > 1
                    ? 1 + next(limit * 2) : 2 * (1 + next(maximumDepth));
                int depth = (halfSteps + 1) / 2;
                int surfaceUnits = (halfSteps & 1) == 0 ? p.CapacityPerCell : p.CapacityPerCell / 2;
                for (int x = left; x < end; x++)
                {
                    bool wet = x >= x0 && x < x0 + w;
                    int d = wet ? Math.Min(depth, Math.Min(x - x0 + 1, x0 + w - x)) : 0;
                    int distance = x < x0 ? x0 - 1 - x : x - x0 - w;
                    int bottom = wet ? level - d : Math.Min(tops[x], level + distance);
                    tops[x] = bottom;
                    for (int y = bottom; y < height; y++)
                    {
                        cells[y * width + x] = new CellData(TerrainKind.Ground, CellArea.Exterior);
                        if (wet && y < level)
                            water.Add(new GeneratedLakeCell(new CellCoord(x, y), y == level - 1 ? surfaceUnits : p.CapacityPerCell));
                    }
                }
            }
        }

        internal static void CarveUnderground(CellData[] cells, int width, int[] tops, LocalTerrainProfile p,
            List<GeneratedLakeCell> water, Func<int, int> next)
        {
            var settings = p.Distribution;
            int minimum = MinimumWidth(p), maximum = minimum + WidthVariation;
            int maximumDepth = MaximumDepth(p);
            // Independent underground bands scale with available width and depth.
            for(int y0=2;y0+maximumDepth+5<p.Surface-3;y0+=maximumDepth+7)
            for(int left=2;left+maximum+2<width-1;left+=maximum+5)
            {
                int w=minimum+next(maximum-minimum+1),depth=1+next(maximumDepth);
                int x0=left+next(3),floor=y0+next(2),roof=floor+depth+3;
                if(next(100)>=LocalGenerationSettings.Chance(settings.UndergroundLakeFrequency))continue;
                bool room=true;
                for(int x=x0-1;x<=x0+w&&room;x++)
                {
                    if(roof>=tops[x]-3){room=false;break;}
                    for(int y=floor-1;y<=roof;y++)if(cells[y*width+x].Area!=CellArea.Blocked){room=false;break;}
                }
                if(!room)continue;
                for(int x=x0;x<x0+w;x++)
                {
                    int edge=Math.Min(x-x0+1,x0+w-x);
                    int bottom=floor+depth-Math.Min(depth,edge),ceiling=roof-Math.Max(0,2-edge);
                    for(int y=bottom;y<ceiling;y++)
                    {
                        cells[y*width+x]=new CellData(TerrainKind.Ground,CellArea.Interior,isNaturalTerrain:true);
                        if(y<floor+depth)water.Add(new GeneratedLakeCell(new CellCoord(x,y),p.CapacityPerCell));
                    }
                }
            }
        }
    }
}
