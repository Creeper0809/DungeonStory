using System;
using UnityEngine;

namespace DungeonStory.World.Presentation
{
    // Immutable source-pixel metadata. The atlas entry owns its lifetime alongside the sprite.
    internal sealed class CharacterSilhouette
    {
        private readonly Vector2[] edges;
        internal float Floor { get; }
        internal float BodyHeight { get; }
        internal int EdgeCount => edges.Length;
        internal Vector2 EdgeAt(int index) => edges[index];
        private CharacterSilhouette(float floor, float bodyHeight, Vector2[] edges)
        { Floor = floor; BodyHeight = bodyHeight; this.edges = edges; }

        internal static CharacterSilhouette Compile(ReadOnlySpan<Color32> pixels, int width, int height, Vector2 pivot, float pixelsPerUnit)
        {
            if (width <= 0 || height <= 0 || pixels.Length != checked(width * height) ||
                !float.IsFinite(pixelsPerUnit) || pixelsPerUnit <= 0 || !float.IsFinite(pivot.x) || !float.IsFinite(pivot.y))
                throw new ArgumentException("Invalid character silhouette pixels.");
            int bottom = height, top = 0;
            for (int i=0;i<pixels.Length;i++) if (pixels[i].a >= 128)
            { bottom = Math.Min(bottom,i/width); top = Math.Max(top,i/width); }
            int count = 0;
            for (int y=bottom+(top-bottom)/4;y<top;y++) for (int x=1;x<width-1;x++)
                if (y>0 && pixels[y*width+x].a>=128 && pixels[(y-1)*width+x].a<128) count++;
            var edges = count == 0 ? Array.Empty<Vector2>() : new Vector2[Math.Min(12,count)];
            int candidate=0, selected=0;
            for (int y=bottom+(top-bottom)/4;y<top && selected<edges.Length;y++) for (int x=1;x<width-1 && selected<edges.Length;x++)
                if (y>0 && pixels[y*width+x].a>=128 && pixels[(y-1)*width+x].a<128)
                {
                    if (candidate == selected*count/edges.Length)
                        edges[selected++] = (new Vector2(x+.5f,y+.5f)-pivot)/pixelsPerUnit;
                    candidate++;
                }
            return new CharacterSilhouette((bottom-pivot.y)/pixelsPerUnit,Math.Max(0,top-bottom+1)/pixelsPerUnit,edges);
        }
    }
}
