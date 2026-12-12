using System;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using UnityEngine;

namespace DungeonStory.World.Presentation
{
    // Display-only water contact interpolated between adjacent cell centres.
    internal struct CharacterSwimmingMotion
    {
        private static readonly Unity.Profiling.ProfilerMarker ObserveMarker = new("Character.Swimming");
        internal float Amount, Surface, BodyDepth, Direction, BankY;
        internal bool HasBank;
        internal CellCoord Cell;
        private Vector2 previous;
        private bool observed;
        private double movedAt;
        private long pulse;
        private bool pulseReady;

        internal void Observe(GridWorld world, DungeonWaterView water, string actor, Vector2 point, bool eligible)
        {
            using var timing = ObserveMarker.Auto();
            double now=world.Facilities.SimulatedSeconds;
            if(observed && Mathf.Abs(point.x-previous.x)>.00001f)
            {Direction=Mathf.Sign(point.x-previous.x);movedAt=now;}
            else if(!observed){Direction=1;movedAt=double.NegativeInfinity;}
            previous=point;observed=true;Amount=Surface=BodyDepth=0;HasBank=false;
            if(!eligible || water==null)return;
            int left=Mathf.FloorToInt(point.x-.5f),row=Mathf.FloorToInt(point.y);
            float fraction=point.x-.5f-left,largest=0;
            for(int side=0;side<2;side++)
            {
                float weight=side==0?1-fraction:fraction;
                if(weight<=0)continue;
                int x=left+side;
                float nearest=float.PositiveInfinity,foundSurface=0,foundDepth=0;CellCoord found=default;bool valid=false;
                for(int y=row-1;y<=row+1;y++)
                {
                    var cell=new CellCoord(x,y);
                    if(!world.Grid.Contains(cell) || world.Liquids.DepthAt(cell)<=0 ||
                       !world.TryReadSwimming(actor,cell,out _,out float depth))continue;
                    float surface=water.SwimmingSurface(cell),distance=Mathf.Abs(surface-point.y);
                    if(distance>=nearest)continue;
                    nearest=distance;found=cell;foundSurface=surface;foundDepth=depth;valid=true;
                }
                if(!valid)
                {
                    // Read the visible supporting ledge; this never admits a gameplay route.
                    for(int y=row-1;y<=row+1;y++)
                    {
                        var bank=new CellCoord(x,y);
                        if(!world.Grid.TryGetCell(bank,out var data) || data.Area==CellArea.Blocked || world.Liquids.DepthAt(bank)>0)continue;
                        bool supported=world.Grid.GetBoundary(new BoundaryCoord(x,y,BoundaryAxis.Horizontal)).SupportsAttachment ||
                            y>0 && world.Grid.TryGetCell(new CellCoord(x,y-1),out var below) && below.Area==CellArea.Blocked;
                        if(!supported)continue;
                        float anchor=water.BankSurface(bank);
                        if(!HasBank || Mathf.Abs(anchor-point.y)<Mathf.Abs(BankY-point.y)){BankY=anchor;HasBank=true;}
                    }
                    continue;
                }
                Amount+=weight;Surface+=foundSurface*weight;BodyDepth+=foundDepth*weight;
                if(weight>largest){largest=weight;Cell=found;}
            }
            if(Amount<=0){HasBank=false;pulseReady=false;return;}
            Surface/=Amount;BodyDepth/=Amount;
            // The dry half of the edge retains its support height. Lower/raise the body
            // in the wet half, so feet never descend through the bank's solid face.
            Amount=Mathf.SmoothStep(0,1,HasBank?Mathf.Clamp01((Amount-.5f)*2):Amount);
        }
        internal void Animate(double now,float period,int leanPixels,int dipPixels,int seed,
            out float bob,out float lean,out bool splash,out bool strong)
        {
            bool moving=now-movedAt<.3;
            double cycle=now/(moving?period:period*1.55)+(seed&255)/256d;
            float phase=(float)(cycle-Math.Floor(cycle));
            float wave=Mathf.Sin(phase*Mathf.PI*2);
            bob=Mathf.Round(wave*dipPixels*Amount);
            lean=Mathf.Round(Amount*Direction*(moving?leanPixels*(.8f+.2f*wave):leanPixels*.22f*wave));
            long next=(long)Math.Floor(cycle*2);
            splash=Amount>.15f && pulseReady && next!=pulse;
            strong=moving; pulse=next;pulseReady=Amount>0;
        }
    }
}
