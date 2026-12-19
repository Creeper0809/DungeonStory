using UnityEngine;

namespace DungeonStory.World.Presentation
{
    // Sampling the worker's completed fraction also handles pause, cancellation and loading.
    internal readonly struct FieldInstallationArt
    {
        private readonly GridFacilityView view;
        private readonly Vector2 start, end;
        private readonly int facing;
        private readonly float t;
        private readonly bool rope;
        private const float Px = 1f / 64f;
        private static readonly Color32 Edge = new(30, 18, 11, 255);
        private static readonly Color32 Timber = new(102, 62, 32, 255);
        private static readonly Color32 Grain = new(168, 112, 65, 255);
        private static readonly Color32 Cord = new(188, 144, 76, 255);
        private static readonly Color32 Fiber = new(240, 202, 131, 255);
        private static readonly Color32 Binding = new(67, 69, 71, 255);

        internal FieldInstallationArt(GridFacilityView view, Vector2 start, Vector2 end, int facing, float progress)
        {
            this.view = view; this.start = start; this.end = end; this.facing = facing;
            t = progress;
            rope = end.y < start.y;
        }

        private float Ease(float from, float to) => Mathf.SmoothStep(0, 1, Mathf.InverseLerp(from, to, t));
        private float Beat(float at, float width) => Mathf.SmoothStep(1, 0, Mathf.Abs(t - at) / width);

        internal Vector2 WorkerOffset()
        {
            // One weight shift, then hold the stance while the equipment moves.
            float shift = rope
                ? 4 * Ease(.14f, .44f) * (1 - Ease(.53f, .85f))
                : -5 * Ease(.02f, .28f) * (1 - Ease(.73f, .98f));
            return Vector2.right * (facing * Mathf.Round(shift) * Px);
        }

        internal void Draw(Vector2 hand)
        {
            if (rope) LowerRope(hand);
            else RaiseLadder(hand);
        }

        private void Line(Vector2 a, Vector2 b, float width, Color32 color, float z = .137f)
        {
            if ((a - b).sqrMagnitude < .000001f) return;
            Vector2 along = (b - a) * .5f;
            Vector2 across = new Vector2(-along.y, along.x).normalized * (width * Px * .5f);
            view.Box((a + b) * .5f, along, across, color, z);
        }

        private void Rail(Vector2 a, Vector2 b)
        {
            Line(a, b, 5, Edge);
            Line(a, b, 3, Timber, .138f);
            Vector2 rim = Vector2.left * Px;
            Line(a + rim, b + rim, 1, Grain, .139f);
        }

        private void RaiseLadder(Vector2 hand)
        {
            float plant = Ease(.08f, .30f);
            float raise = Ease(.04f, .30f);
            float extend = .36f * Ease(.24f, .41f) + .34f * Ease(.45f, .62f) + .30f * Ease(.66f, .84f);
            Vector2 along = Vector2.Lerp(new Vector2(.83f * facing, .56f), (end - start).normalized, raise).normalized;
            Vector2 half = Vector2.Lerp(new Vector2(along.y, -along.x), Vector2.right, raise) * .25f;
            Vector2 toe = Vector2.Lerp(hand + new Vector2(-.64f * facing, -.24f), start, plant);
            // Neither foot may pass below the floor as the rails swing upright.
            toe.y = Mathf.Max(toe.y, start.y + Mathf.Abs(half.y));
            float span = (end - start).magnitude;
            float height = Mathf.Lerp(Mathf.Min(span, .84f), span, extend);
            Vector2 tip = toe + along * height + Vector2.up * (4 * Px);
            Rail(toe - half, tip - half);
            Rail(toe + half, tip + half);
            int rungs = Mathf.Max(3, Mathf.RoundToInt((end.y - start.y) * 4));
            float pitch = span / rungs;
            for (int i = 0; i < rungs && (i + .5f) * pitch <= height; i++)
            {
                Vector2 mid = toe + along * ((i + .5f) * pitch);
                Line(mid - half, mid + half, 4, Edge, .139f);
                Line(mid - half, mid + half, 2, Timber, .140f);
                Line(mid - half + along * Px, mid + half + along * Px, 1, Grain, .141f);
            }
            if (t < .91f)
            {
                var collar = toe + along * Mathf.Min(height - .07f, .76f);
                foreach (int sign in Signs)
                    Line(collar + half * sign - along * .06f, collar + half * sign + along * .06f, 6, Binding, .142f);
            }
        }

        private static readonly int[] Signs = { -1, 1 };
        private void LowerRope(Vector2 hand)
        {
            float cast = Ease(.33f, .54f);
            float drop = Mathf.Clamp01((t - .39f) / .46f);
            float length = drop * drop;
            float settle = Ease(.80f, .98f);
            Vector2 anchor = start + Vector2.right * (facing * .31f * (1 - settle));
            Vector2 tip = Vector2.Lerp(hand, Vector2.Lerp(anchor, end, length), cast);
            tip.x += facing * (.65f * Beat(.54f, .21f) + .16f * Beat(.82f, .12f));
            tip.y += .43f * Beat(.48f, .13f);
            float swing = Mathf.Sin(11 * t) * .11f * (1 - settle);
            int knots = Mathf.Max(1, Mathf.FloorToInt((start.y - end.y) / .30f));
            int sections = Mathf.Max(2, Mathf.CeilToInt(Vector2.Distance(anchor, tip) * 8));
            Vector2 previous = anchor;
            for (int i = 1; i <= sections; i++)
            {
                float u = (float)i / sections;
                var point = Vector2.Lerp(anchor, tip, u) + Vector2.right * (Mathf.Sin(u * Mathf.PI) * (2 * Px + swing));
                Line(previous, point, 6, Edge);
                Line(previous, point, 4, Cord, .138f);
                Line(previous - Vector2.right * Px, point - Vector2.right * Px, 1, Fiber, .139f);
                previous = point;
            }
            for (int k = 0; k <= knots; k++)
            {
                float s = k / (float)(knots + 1);
                if (s > length) break;
                float u = length > 0 ? s / length : 0;
                Vector2 knot = Vector2.Lerp(anchor, tip, u) + Vector2.right * (Mathf.Sin(u * Mathf.PI) * (2 * Px + swing));
                Line(knot - Vector2.right * 4 * Px, knot + Vector2.right * 4 * Px, 6, Edge, .140f);
                Line(knot - Vector2.right * 3 * Px, knot + Vector2.right * 3 * Px, 3, Cord, .141f);
            }
            float coil = 1 - Ease(.59f, .86f);
            if (coil <= 0) return;
            for (int j = 0; j < 3; j++)
            {
                Vector2 center = tip + Vector2.down * ((j + 1) * .045f * coil);
                Vector2 radius = new Vector2(.20f, .105f) * coil;
                previous = center + Vector2.right * radius.x;
                for (int i = 1; i <= 12; i++)
                {
                    float angle = i * Mathf.PI / 6;
                    var point = center + Vector2.Scale(new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)), radius);
                    Line(previous, point, 4, Edge, .150f);
                    Line(previous, point, 2, j == 0 ? Fiber : Cord, .151f);
                    previous = point;
                }
            }
        }
    }
}
