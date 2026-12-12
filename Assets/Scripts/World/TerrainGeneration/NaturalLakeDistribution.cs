using System;
using System.Collections.Generic;
using DungeonStory.World.Spatial;
namespace DungeonStory.World.TerrainGeneration
{
    // Generation-only candidate sampling; liquid ownership stays with the existing runtime.
    internal static class NaturalLakeDistribution
    {
        internal static void Carve(CellData[] cells,int width,int height,int[] tops,LocalTerrainProfile p,
            TerrainStartFootprint start,List<GeneratedLakeCell> water,Func<int,int> next)
        {
            var settings=p.Distribution;
            int size=(int)settings.LakeSize;
            int minimum=Math.Max(3,p.LakeWidth-3+size*2), maximum=minimum+4;
            int maximumDepth=Math.Max(1,Math.Min(p.Surface-3,Math.Max(1,p.LakeHeight-1+size)));
            int shore=p.Relief+1,startRight=start.X+start.Width;
            bool initialWater=false;
            // The first eligible basin provides reachable starting water when lakes are enabled.
            for(int side=0;side<2;side++)
            {
            int begin=side==0?startRight+3:1, end=side==0?width-1:start.X-3;
            for(int left=begin;left+minimum+shore*2<end;)
            {
                int fit=Math.Min(maximum,end-1-left-shore*2);
                int w=minimum+next(fit-minimum+1),span=w+shore*2;
                if(left+span>=end)break;
                bool selected=next(100)<LocalGenerationSettings.Chance(settings.SurfaceLakeFrequency);
                if(settings.SurfaceLakeFrequency!=GenerationFrequency.None && (!initialWater||selected))
                {
                    int x0=left+shore,level=tops[x0-1],depth=1+next(maximumDepth);
                    for(int x=x0;x<=x0+w;x++)level=Math.Min(level,tops[x]);
                    for(int x=left;x<left+span;x++)
                    {
                        bool wet=x>=x0&&x<x0+w;
                        int d=wet?Math.Min(depth,Math.Min(x-x0+1,x0+w-x)):0;
                        int distance=x<x0?x0-1-x:x-x0-w;
                        int bottom=wet?level-d:Math.Min(tops[x],level+distance);
                        tops[x]=bottom;
                        for(int y=bottom;y<height;y++)
                        {
                            cells[y*width+x]=new CellData(TerrainKind.Ground,CellArea.Exterior);
                            if(wet&&y<level)water.Add(new GeneratedLakeCell(new CellCoord(x,y),p.CapacityPerCell));
                        }
                    }
                    initialWater=true;
                }
                left+=span+2+next(5);
            }
            }
            if(settings.SurfaceLakeFrequency!=GenerationFrequency.None&&!initialWater)
                throw new ArgumentException("No room for the initial lake and its walkable shores.");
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
