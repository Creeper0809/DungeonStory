using System;
using System.Collections.Generic;
using DungeonStory.World.Content;
using DungeonStory.World.Navigation;
using DungeonStory.World.Spatial;
using UnityEngine;

namespace DungeonStory.World.Presentation
{
    // Ordinary stair links retain their architectural timber shape. Installed links use
    // their actual direction to distinguish a descending rope from a climbing ladder.
    internal sealed class DungeonOpenStairView : IDisposable
    {
        private readonly GameObject root;
        private readonly Mesh mesh;
        private readonly Material material;
        private readonly WorldSiteArtSO art;
        private readonly float cellW, cellH;

        private readonly List<Vector3> verts = new();
        private readonly List<Vector2> uvs = new();
        private readonly List<Color32> colors = new();
        private readonly List<int> indices = new();

        // Rich aged dark walnut/oak palette matched to doors, bookshelves, and floor timber beams
        private static readonly Color32 Outline     = new(22, 13, 8, 255);
        private static readonly Color32 DeepWood    = new(42, 25, 15, 255);
        private static readonly Color32 StringerMid = new(66, 40, 23, 255);
        private static readonly Color32 StringerHi  = new(88, 55, 32, 255);
        private static readonly Color32 TreadTop    = new(118, 76, 44, 255);
        private static readonly Color32 TreadFront  = new(78, 48, 27, 255);
        private static readonly Color32 TreadShadow = new(40, 23, 13, 255);
        private static readonly Color32 RailMid     = new(70, 42, 24, 255);
        private static readonly Color32 RailTop     = new(98, 62, 36, 255);
        private static readonly Color32 PostMid     = new(56, 33, 19, 255);
        private static readonly Color32 IronRivet   = new(52, 56, 64, 255);
        private static readonly Color32 RopeShade   = new(91, 62, 30, 255);
        private static readonly Color32 RopeMid     = new(184, 140, 75, 255);
        private static readonly Color32 RopeLight   = new(232, 200, 136, 255);

        internal DungeonOpenStairView(Transform parent, WorldSiteArtSO art, float cellWidth, float cellHeight)
        {
            this.art = art;
            cellW = cellWidth;
            cellH = cellHeight;

            var shader = Resources.Load<Shader>("LitTerrain");
            if (!shader) throw new InvalidOperationException("Missing LitTerrain shader for open stairs.");
            material = new Material(shader) { name = "Open wooden staircases" };
            material.mainTexture = Texture2D.whiteTexture;
            // Mid-depth shade between recessed backwall (0.68) and foreground characters/furniture (1.0)
            material.SetFloat("_SurfaceShade", 0.78f);
            material.SetFloat("_WallSurface", 0f);
            material.SetFloat("_HorizontalSurface", 0f);
            material.SetFloat("_EarthSurface", 0f);

            mesh = new Mesh { name = "DungeonOpenStairs" };
            root = new GameObject("Open wooden stairs", typeof(MeshFilter), typeof(MeshRenderer));
            root.transform.SetParent(parent, false);
            // Keep open staircases in front of room-finish WallFixture panels (-0.075f)
            // and behind structural walls (-0.09f), furniture (-0.10f), and characters.
            root.transform.localPosition = new Vector3(0f, 0f, -0.085f);
            root.layer = parent.gameObject.layer;
            root.GetComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = root.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.sortingOrder = 2;
        }

        internal void Rebuild(IEnumerable<TraversalLink> links)
        {
            verts.Clear(); uvs.Clear(); colors.Clear(); indices.Clear();

            float px = cellW / 64f;
            float walkOffsetY = art.FloorWalkOffset * cellW;

            foreach (var link in links)
            {
                if (link == null || link.Kind != TraversalKind.Stairs) continue;

                bool fromIsLower = link.From.Y < link.To.Y || (link.From.Y == link.To.Y && link.From.X < link.To.X);
                var lower = fromIsLower ? link.From : link.To;
                var upper = fromIsLower ? link.To : link.From;

                var a = new Vector2((lower.X + 0.5f) * cellW, lower.Y * cellH + walkOffsetY);
                var b = new Vector2((upper.X + 0.5f) * cellW, upper.Y * cellH + walkOffsetY);
                float dyCells = Mathf.Abs(upper.Y - lower.Y);
                if (dyCells < 0.25f) continue;

                float dxCells = upper.X - lower.X;
                if (link.InstalledItem != null)
                {
                    if (link.To.Y < link.From.Y) EmitInstalledRope(a, b, px);
                    else EmitInstalledLadder(a, b, dyCells, px);
                }
                else if (Mathf.Abs(dxCells) < 0.05f)
                    EmitVerticalStair(a, b, dyCells, px);
                else if (dyCells <= 1.05f && Mathf.Abs(dxCells) <= 1.05f)
                    EmitSplitLevelStep(lower, upper, walkOffsetY, px);
                else
                    EmitDiagonalStair(a, b, dyCells, dxCells, px);
            }

            mesh.Clear();
            mesh.SetVertices(verts);
            mesh.SetUVs(0, uvs);
            mesh.SetColors(colors);
            mesh.SetTriangles(indices, 0, true);
            mesh.RecalculateBounds();
        }

        private void EmitInstalledRope(Vector2 lower, Vector2 upper, float px)
        {
            // A small deterministic bow and alternating fibre cuts keep the single rope
            // legible at the same pixel scale as the surrounding timber. No animation state.
            int strands = Mathf.Max(1, Mathf.CeilToInt((upper.y - lower.y) / (3f * px)));
            Vector2 previous = upper;
            for (int i = 1; i <= strands; i++)
            {
                float t = i / (float)strands;
                var point = Vector2.Lerp(upper, lower, t);
                point.x = Mathf.Round((point.x + Mathf.Sin(t * Mathf.PI) * 2f * px) / px) * px;
                float x0 = Mathf.Min(previous.x, point.x), x1 = Mathf.Max(previous.x, point.x);
                AddRect(x0 - 3f * px, point.y, x1 + 3f * px, previous.y, RopeShade);
                AddRect(x0 - 2f * px, point.y, x1 + 2f * px, previous.y, RopeMid);
                float fibreX = point.x + (i % 3 - 1) * px;
                AddRect(fibreX - px, point.y, fibreX, previous.y, RopeLight);
                previous = point;
            }

            int knots = Mathf.Max(1, Mathf.FloorToInt((upper.y - lower.y) / (cellH * .30f)));
            for (int i = 0; i <= knots; i++)
            {
                float t = i / (float)(knots + 1);
                var knot = Vector2.Lerp(upper, lower, t);
                knot.x = Mathf.Round((knot.x + Mathf.Sin(t * Mathf.PI) * 2f * px) / px) * px;
                knot.y = Mathf.Round(knot.y / px) * px;
                AddRect(knot.x - 4f * px, knot.y - 3f * px, knot.x + 4f * px, knot.y + 2f * px, RopeShade);
                AddRect(knot.x - 3f * px, knot.y - 2f * px, knot.x + 3f * px, knot.y + px, RopeMid);
                AddRect(knot.x - 3f * px, knot.y, knot.x + 2f * px, knot.y + px, RopeLight);
                AddRect(knot.x, knot.y - 2f * px, knot.x + 3f * px, knot.y - px, RopeShade);
            }

            // Short bound tail at the upper landing, visibly separate from a ladder rail.
            AddRect(upper.x + 2f * px, upper.y - 9f * px, upper.x + 4f * px, upper.y - 2f * px, RopeShade);
            AddRect(upper.x + 2f * px, upper.y - 8f * px, upper.x + 3f * px, upper.y - 2f * px, RopeLight);
        }

        private void EmitInstalledLadder(Vector2 lower, Vector2 upper, float dyCells, float px)
        {
            float halfW = .25f * cellW;
            var top = upper + Vector2.up * (4f * px);
            if (Mathf.Abs(top.x - lower.x) < px)
            {
                AddWoodPost(lower.x - halfW, lower.y, top.y, 4f * px, px);
                AddWoodPost(lower.x + halfW, lower.y, top.y, 4f * px, px);
            }
            else
            {
                AddAngledBeam(lower - Vector2.right * halfW, top - Vector2.right * halfW, 4f * px, px, PostMid, RailTop, DeepWood);
                AddAngledBeam(lower + Vector2.right * halfW, top + Vector2.right * halfW, 4f * px, px, PostMid, RailTop, DeepWood);
            }
            int rungs = Mathf.Max(3, Mathf.RoundToInt(dyCells * 4f));
            for (int i = 0; i < rungs; i++)
            {
                var rung = Vector2.Lerp(lower, upper, (i + .5f) / rungs);
                float y = Mathf.Round(rung.y / px) * px;
                float x = Mathf.Round(rung.x / px) * px;
                AddRect(x - halfW, y - 2f * px, x + halfW, y + 2f * px, Outline);
                AddRect(x - halfW, y - px, x + halfW, y + px, TreadFront);
                AddRect(x - halfW, y, x + halfW, y + px, TreadTop);
                AddRect(x - halfW, y - px, x - halfW + 2f * px, y + px, IronRivet);
                AddRect(x + halfW - 2f * px, y - px, x + halfW, y + px, IronRivet);
            }
        }

        private void EmitDiagonalStair(Vector2 a, Vector2 b, float dyCells, float dxCells, float px)
        {
            float dir = Mathf.Sign(dxCells);
            float railOffsetY = 0.70f * cellH;
            float treadW = 0.74f * cellW;
            float halfTread = treadW * 0.5f;

            // 1. Rear baluster posts & diagonal handrail terminating flush under the upper floor beam
            var railA = new Vector2(a.x - dir * 0.22f * cellW, a.y + railOffsetY);
            float topRailMaxY = b.y - 0.08f * cellH;
            float rawTopY = b.y + railOffsetY;
            float stopT = rawTopY > railA.y + 1e-4f
                ? Mathf.Clamp01((topRailMaxY - railA.y) / (rawTopY - railA.y))
                : 1f;
            var railB = new Vector2(
                Mathf.Lerp(a.x, b.x, stopT) - dir * 0.22f * cellW,
                Mathf.Lerp(railA.y, rawTopY, stopT));

            AddWoodPost(railA.x, a.y, railA.y + 2f * px, 3.5f * px, px);

            int postCount = Mathf.Max(2, Mathf.RoundToInt(dyCells * stopT * 1.15f));
            for (int i = 1; i <= postCount; i++)
            {
                float u = i / (float)postCount;
                float t = u * stopT;
                float x = Mathf.Lerp(railA.x, railB.x, u);
                float yBot = Mathf.Lerp(a.y, b.y, t) - 2f * px;
                float yTop = Mathf.Lerp(railA.y, railB.y, u);
                AddWoodPost(x, yBot, yTop, 2.0f * px, px);
            }

            AddAngledBeam(railA, railB, 4.0f * px, px, RailMid, RailTop, DeepWood);

            // 2. Twin structural diagonal oak stringers running cleanly from lower floor to upper landing
            var backA = new Vector2(a.x - dir * 0.22f * cellW, a.y - 1f * px);
            var backB = new Vector2(b.x - dir * 0.22f * cellW, b.y - 2f * px);
            var frontA = new Vector2(a.x + dir * 0.20f * cellW, a.y - 1f * px);
            var frontB = new Vector2(b.x + dir * 0.20f * cellW, b.y - 2f * px);
            AddAngledBeam(backA, backB, 5.0f * px, px, DeepWood, StringerMid, Outline);
            AddAngledBeam(frontA, frontB, 5.5f * px, px, StringerMid, StringerHi, DeepWood);

            // 3. Aged oak horizontal treads (4 steps per cell of rise, subtle per-plank tone & grain wear)
            int stepCount = Mathf.Max(3, Mathf.RoundToInt(dyCells * 4f));
            for (int k = 0; k < stepCount; k++)
            {
                float t = (k + 0.5f) / stepCount;
                var p = Vector2.Lerp(a, b, t);
                float ty = Mathf.Round(p.y / px) * px;
                float tx = Mathf.Round(p.x / px) * px;
                // Subtle natural plank variation so treads look hand-pixelled rather than copy-pasted flat bars
                int tone = ((k * 7 + (int)(a.x * 13)) % 3) - 1; // -1, 0, +1
                AddTread(tx - halfTread, tx + halfTread, ty, px, tone, k);
            }
        }

        private void EmitSplitLevelStep(CellCoord lower, CellCoord upper, float walkOffsetY, float px)
        {
            // Solid architectural stepped timber landing tucked 100% INSIDE the lower cell,
            // stopping flush against the outer face of the structural wall and upper floor cap (halfWall).
            bool goingRight = upper.X > lower.X;
            float halfWall = (art && art.Wall && art.Wall.sprite
                ? Mathf.Round(art.Wall.sprite.rect.width * 0.5f)
                : 8f) * px;
            float wallX = goingRight ? (lower.X + 1f) * cellW - halfWall : lower.X * cellW + halfWall;
            float outerX = (goingRight ? lower.X + 0.08f : lower.X + 0.92f) * cellW;
            float botY = lower.Y * cellH - 2f * px;
            float topY = upper.Y * cellH - 2f * px;

            const int steps = 4;
            for (int k = 0; k < steps; k++)
            {
                float t0 = k / (float)steps;
                float t1 = (k + 1) / (float)steps;
                float y0 = Mathf.Round(Mathf.Lerp(botY, topY, t0) / px) * px;
                float y1 = Mathf.Round(Mathf.Lerp(botY, topY, t1) / px) * px;
                float frontX = Mathf.Round(Mathf.Lerp(outerX, wallX, t0 * 0.78f) / px) * px;
                float xMin = Mathf.Min(frontX, wallX);
                float xMax = Mathf.Max(frontX, wallX);
                float outMin = goingRight ? xMin - px : xMin;
                float outMax = goingRight ? xMax : xMax + px;

                int tone = (k % 2 == 0) ? 0 : -1;
                AddRect(outMin, y0 - px, outMax, y1 + px, Outline);
                AddRect(xMin, y0, xMax, y1 - 2f * px, DeepWood);
                float riserFront = goingRight ? xMin : xMax - 2.5f * px;
                AddRect(riserFront, y0, riserFront + 2.5f * px, y1 - 2f * px, Shift(StringerMid, tone * 5));
                float midY = Mathf.Round(((y0 + y1) * 0.5f) / px) * px;
                AddRect(xMin, midY, xMax, midY + px, Outline);
                float treadMin = goingRight ? xMin - px : xMin;
                float treadMax = goingRight ? xMax : xMax + px;
                float treadOutMin = goingRight ? treadMin - px : treadMin;
                float treadOutMax = goingRight ? treadMax : treadMax + px;
                AddRect(treadOutMin, y1 - 3f * px, treadOutMax, y1 + px, Outline);
                AddRect(treadMin, y1 - 2.5f * px, treadMax, y1 - 1f * px, Shift(TreadFront, tone * 5));
                AddRect(treadMin, y1 - 1f * px, treadMax, y1, Shift(TreadTop, tone * 6));
            }
        }

        private void EmitVerticalStair(Vector2 a, Vector2 b, float dyCells, float px)
        {
            float halfW = 0.30f * cellW;
            AddWoodPost(a.x - halfW, a.y, b.y, 4.0f * px, px);
            AddWoodPost(a.x + halfW, a.y, b.y, 4.0f * px, px);

            int stepCount = Mathf.Max(3, Mathf.RoundToInt(dyCells * 4f));
            for (int k = 0; k < stepCount; k++)
            {
                float t = (k + 0.5f) / stepCount;
                float ty = Mathf.Round(Mathf.Lerp(a.y, b.y, t) / px) * px;
                int tone = (k % 3) - 1;
                AddTread(a.x - halfW - 1.5f * px, a.x + halfW + 1.5f * px, ty, px, tone, k);
            }
        }

        private void AddTread(float x0, float x1, float topY, float px, int tone, int stepIndex)
        {
            // Slim 5.5px plank thickness matching floor beam density, with top walking surface right at topY
            float botY = topY - 5.5f * px;
            var topCol = Shift(TreadTop, tone * 6);
            var frontCol = Shift(TreadFront, tone * 5);

            AddRect(x0 - px, botY - px, x1 + px, topY + px, Outline);
            AddRect(x0, botY, x1, botY + 1.5f * px, TreadShadow);
            AddRect(x0, botY + 1.5f * px, x1, topY - 1.5f * px, frontCol);
            AddRect(x0, topY - 1.5f * px, x1, topY, topCol);

            // Subtle aged wood grain notch + tiny dark iron nail studs on left & right stringer joints
            float w = x1 - x0;
            float grainX = x0 + w * (0.28f + ((stepIndex * 37) % 45) * 0.01f);
            AddRect(grainX, topY - 3.5f * px, grainX + 4f * px, topY - 2.5f * px, DeepWood);
            AddRect(x0 + 3f * px, botY + 2f * px, x0 + 4.5f * px, botY + 3.5f * px, IronRivet);
            AddRect(x1 - 4.5f * px, botY + 2f * px, x1 - 3f * px, botY + 3.5f * px, IronRivet);
        }

        private static Color32 Shift(Color32 c, int delta) => new(
            (byte)Mathf.Clamp(c.r + delta, 0, 255),
            (byte)Mathf.Clamp(c.g + (delta * 3) / 4, 0, 255),
            (byte)Mathf.Clamp(c.b + delta / 2, 0, 255),
            c.a);

        private void AddWoodPost(float cx, float y0, float y1, float width, float px)
        {
            float hw = width * 0.5f;
            AddRect(cx - hw - px, y0 - px, cx + hw + px, y1 + px, Outline);
            AddRect(cx - hw, y0, cx + hw, y1, PostMid);
            AddRect(cx - hw, y0, cx - hw + px, y1, RailTop);
            AddRect(cx - hw - px, y1 - px, cx + hw + px, y1 + px, IronRivet);
        }

        private void AddAngledBeam(Vector2 p0, Vector2 p1, float thickness, float px, Color32 core, Color32 topHi, Color32 botShade)
        {
            var d = p1 - p0;
            float len = d.magnitude;
            if (len < 1e-4f) return;
            var n = new Vector2(-d.y / len, d.x / len);
            if (n.y < 0f) n = -n;

            float half = thickness * 0.5f;
            AddBeamQuad(p0, p1, n, -(half + px), half + px, Outline);
            AddBeamQuad(p0, p1, n, -half, -half + 1.5f * px, botShade);
            AddBeamQuad(p0, p1, n, -half + 1.5f * px, half - 1.2f * px, core);
            AddBeamQuad(p0, p1, n, half - 1.2f * px, half, topHi);
        }

        private void AddBeamQuad(Vector2 p0, Vector2 p1, Vector2 n, float o0, float o1, Color32 col)
        {
            AddQuad(p0 + n * o0, p1 + n * o0, p1 + n * o1, p0 + n * o1, col);
        }

        private void AddRect(float x0, float y0, float x1, float y1, Color32 col)
        {
            AddQuad(new Vector2(x0, y0), new Vector2(x1, y0), new Vector2(x1, y1), new Vector2(x0, y1), col);
        }

        private void AddQuad(Vector2 a, Vector2 b, Vector2 c, Vector2 d, Color32 col)
        {
            const float z = 0f;
            int idx = verts.Count;
            verts.Add(new Vector3(a.x, a.y, z));
            verts.Add(new Vector3(b.x, b.y, z));
            verts.Add(new Vector3(c.x, c.y, z));
            verts.Add(new Vector3(d.x, d.y, z));
            uvs.Add(new Vector2(0, 0));
            uvs.Add(new Vector2(1, 0));
            uvs.Add(new Vector2(1, 1));
            uvs.Add(new Vector2(0, 1));
            colors.Add(col); colors.Add(col); colors.Add(col); colors.Add(col);
            indices.Add(idx); indices.Add(idx + 2); indices.Add(idx + 1);
            indices.Add(idx); indices.Add(idx + 3); indices.Add(idx + 2);
        }

        public void Dispose()
        {
            Release(root);
            Release(mesh);
            Release(material);
        }

        private static void Release(UnityEngine.Object target)
        {
            if (!target) return;
            if (Application.isPlaying) UnityEngine.Object.Destroy(target);
            else UnityEngine.Object.DestroyImmediate(target);
        }
    }
}
