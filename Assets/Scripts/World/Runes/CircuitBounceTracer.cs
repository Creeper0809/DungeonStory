using System;
using System.Collections.Generic;

namespace DungeonStory.World.Runes
{
    public readonly struct BounceTraceStep
    {
        public int CellX { get; }
        public int CellY { get; }
        public int BounceIndex { get; }
        public bool Reflected { get; }

        public BounceTraceStep(int cellX, int cellY, int bounceIndex, bool reflected)
        {
            CellX = cellX;
            CellY = cellY;
            BounceIndex = bounceIndex;
            Reflected = reflected;
        }
    }

    // Deterministic pure-C# 2D grid DDA ray tracer with specular reflection off solid vertical/horizontal boundaries.
    public static class CircuitBounceTracer
    {
        public static void Trace(
            int startX, int startY,
            double dirX, double dirY,
            int maxBounces,
            int maxSteps,
            Func<int, int, bool> isInside,
            Func<int, int, bool> isVerticalBoundarySolid,
            Func<int, int, bool> isHorizontalBoundarySolid,
            List<BounceTraceStep> output)
        {
            if (output == null || isInside == null || isVerticalBoundarySolid == null || isHorizontalBoundarySolid == null)
                throw new ArgumentNullException();
            output.Clear();
            if (maxBounces < 0 || maxSteps <= 0 || !isInside(startX, startY)) return;

            double len = Math.Sqrt(dirX * dirX + dirY * dirY);
            if (!RuneRules.Finite(len) || len < 1e-6) { dirX = 1.0; dirY = 0.0; }
            else { dirX /= len; dirY /= len; }

            double px = startX + 0.5;
            double py = startY + 0.5;
            int cx = startX;
            int cy = startY;
            int bounces = 0;

            output.Add(new BounceTraceStep(cx, cy, 0, reflected: false));

            for (int step = 0; step < maxSteps; step++)
            {
                double tX = double.PositiveInfinity;
                double tY = double.PositiveInfinity;
                int stepX = 0, stepY = 0;

                if (Math.Abs(dirX) > 1e-9)
                {
                    stepX = dirX > 0 ? 1 : -1;
                    double nextEdgeX = dirX > 0 ? cx + 1.0 : cx;
                    tX = (nextEdgeX - px) / dirX;
                }
                if (Math.Abs(dirY) > 1e-9)
                {
                    stepY = dirY > 0 ? 1 : -1;
                    double nextEdgeY = dirY > 0 ? cy + 1.0 : cy;
                    tY = (nextEdgeY - py) / dirY;
                }

                if (!RuneRules.Finite(tX) && !RuneRules.Finite(tY)) break;

                bool hitX = tX <= tY;
                double dt = hitX ? tX : tY;
                if (dt < 0) dt = 0;
                px += dirX * dt;
                py += dirY * dt;

                if (hitX)
                {
                    int edgeX = stepX > 0 ? cx + 1 : cx;
                    int nextX = cx + stepX;
                    bool blocked = !isInside(nextX, cy) || isVerticalBoundarySolid(edgeX, cy);
                    if (blocked)
                    {
                        if (bounces >= maxBounces) break;
                        bounces++;
                        dirX = -dirX;
                        px = edgeX + (dirX > 0 ? 1e-4 : -1e-4);
                        output.Add(new BounceTraceStep(cx, cy, bounces, reflected: true));
                    }
                    else
                    {
                        cx = nextX;
                        px = edgeX + (dirX > 0 ? 1e-4 : -1e-4);
                        output.Add(new BounceTraceStep(cx, cy, bounces, reflected: false));
                    }
                }
                else
                {
                    int edgeY = stepY > 0 ? cy + 1 : cy;
                    int nextY = cy + stepY;
                    bool blocked = !isInside(cx, nextY) || isHorizontalBoundarySolid(cx, edgeY);
                    if (blocked)
                    {
                        if (bounces >= maxBounces) break;
                        bounces++;
                        dirY = -dirY;
                        py = edgeY + (dirY > 0 ? 1e-4 : -1e-4);
                        output.Add(new BounceTraceStep(cx, cy, bounces, reflected: true));
                    }
                    else
                    {
                        cy = nextY;
                        py = edgeY + (dirY > 0 ? 1e-4 : -1e-4);
                        output.Add(new BounceTraceStep(cx, cy, bounces, reflected: false));
                    }
                }
            }
        }
    }
}
