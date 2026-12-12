using System;
using System.Collections.Generic;

namespace DungeonStory.World.Navigation
{
    // Immutable, compiled animation data. Paths share this object; no Unity curve in the simulation.
    public sealed class LedgeMotionDefinition
    {
        private readonly float[] heights;
        private readonly float[] slopes;
        public double DurationMultiplier { get; }
        public static LedgeMotionDefinition Default { get; }=CreateDefault();
        public LedgeMotionDefinition(double durationMultiplier,IReadOnlyList<float> heights)
        {
            if(!double.IsFinite(durationMultiplier) || durationMultiplier<.25 || durationMultiplier>4)
                throw new ArgumentOutOfRangeException(nameof(durationMultiplier));
            if(heights==null || heights.Count<3)throw new ArgumentException("Ledge curve needs at least three samples.");
            this.heights=new float[heights.Count];slopes=new float[heights.Count];DurationMultiplier=durationMultiplier;
            for(int i=0;i<heights.Count;i++)
            {
                float h=heights[i];double t=i/(double)(heights.Count-1);
                if(!float.IsFinite(h) || h<0)throw new ArgumentException("Ledge height must be finite and nonnegative.");
                if((i==0 || i==heights.Count-1) && h!=0)throw new ArgumentException("Ledge curve endpoints must be zero.");
                if(t>=.3 && t<=.7 && h<Math.Max(t,1-t))throw new ArgumentException("Ledge curve intersects the upper lip near progress "+t);
                this.heights[i]=h;
            }
            for(int i=0;i<heights.Count;i++)
                slopes[i]=i==0?this.heights[1]-this.heights[0]:i==heights.Count-1?this.heights[i]-this.heights[i-1]:(this.heights[i+1]-this.heights[i-1])*.5f;
            for(int i=0;i<=256;i++)
            {
                double t=i/256.0,h=Height(t);
                if(h<0 || t>=.3 && t<=.7 && h<Math.Max(t,1-t))throw new ArgumentException("Interpolated ledge curve crosses ground or upper lip.");
            }
        }
        public double Height(double progress)
        {
            double p=Math.Clamp(progress,0,1)*(heights.Length-1);
            int i=(int)p;if(i>=heights.Length-1)return heights[heights.Length-1];
            double t=p-i,t2=t*t,t3=t2*t;
            return (2*t3-3*t2+1)*heights[i]+(t3-2*t2+t)*slopes[i]+(-2*t3+3*t2)*heights[i+1]+(t3-t2)*slopes[i+1];
        }
        private static LedgeMotionDefinition CreateDefault()
        {
            var points=new float[65];
            for(int i=0;i<points.Length;i++){double t=i/64.0;points[i]=(float)(3.4*t*(1-t));}
            return new LedgeMotionDefinition(1,points);
        }
    }
}
