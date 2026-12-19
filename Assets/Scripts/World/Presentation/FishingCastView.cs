using System;
using System.Collections.Generic;
using DungeonStory.World.Industry;
using DungeonStory.World.Spatial;
using UnityEngine;

namespace DungeonStory.World.Presentation
{
    // A cast belongs to a staffed production cycle. It never catches or reserves wildlife.
    internal sealed class FishingCastView : IDisposable
    {
        private const float Flight = .76f;
        private const float FirstRing = 2.34f, SecondRing = 1.87f, Bite = 1.42f, Retrieve = 1.02f;
        private enum Contact { Air, Landed, FirstWake, SecondWake, Strike, Breach }
        private sealed class Cast
        {
            internal string Station;
            internal FacilityArtCatalogSO.Entry Art;
            internal Sprite Float => Art.FishingFloat;
            internal CellCoord Target;
            internal Vector2 Tip;
            internal double Start, Progress, SampleTime;
            internal float Pixel, Remaining, Rate, Scale;
            internal Contact Stage;
        }

        private readonly List<Cast> casts = new();
        private readonly ItemSpriteBatch lines, floats, catches;
        private int count, previousCount;
        private FacilitySystem owner;
        private double drawnAt = -1;
        private bool dirty;

        internal FishingCastView(Transform parent)
        {
            // The water pass at order 12 covers the part of the catch that has not cleared the surface yet.
            catches = new ItemSpriteBatch(parent, "Fish on the line", "LocalWorldSprite", 11);
            lines = new ItemSpriteBatch(parent, "Fishing lines", "LocalWorldSprite", 14);
            floats = new ItemSpriteBatch(parent, "Fishing floats", "LocalWorldSprite", 15);
        }

        internal void Begin(FacilitySystem system)
        {
            previousCount = ReferenceEquals(owner, system) ? count : 0;
            dirty = count > 0;
            owner = system;
            count = 0;
        }

        internal void Add(in FacilitySnapshot node, FacilityArtCatalogSO.Entry picture, Vector2 foot,
            int direction, CellCoord target, double duration)
        {
            // Active stations can enter or leave the list in any order.
            int slot = count;
            while (slot < previousCount && casts[slot].Station != node.Id) slot++;
            if (casts.Count == slot) casts.Add(new Cast());
            if (slot != count) (casts[count], casts[slot]) = (casts[slot], casts[count]);
            var cast = casts[count];
            cast.Remaining = (float)((1 - node.Progress) * duration);
            cast.SampleTime = owner.SimulatedSeconds - owner.SecondsSinceLastStep;
            cast.Rate = node.OperatingFraction;
            if (slot >= previousCount || node.Progress < cast.Progress || !target.Equals(cast.Target))
            {
                cast.Start = owner.SimulatedSeconds;
                cast.Stage = Contact.Air;
                // A new operator can resume an almost finished batch. Fit a fresh cast into the time left.
                cast.Scale = Mathf.Clamp(cast.Remaining / (Flight + FirstRing + .28f), .001f, 1);
                if (slot == previousCount) previousCount++;
            }
            cast.Station = node.Id;
            cast.Art = picture;
            cast.Target = target;
            cast.Progress = node.Progress;
            cast.Tip = foot + Vector2.Scale(picture.RodTip, new Vector2(direction, 1));
            cast.Pixel = 1 / picture.PixelsPerCell;
            count++;
            dirty = true;
        }

        internal void Tick(double seconds, Matrix4x4 mapping, DungeonWaterView surface)
        {
            if (!dirty && (count == 0 || seconds == drawnAt)) return;
            dirty = false;
            drawnAt = seconds;
            lines.Begin();
            floats.Begin();
            catches.Begin();
            if (surface != null)
                for (int i = 0; i < count; i++)
                    Draw(casts[i], seconds, mapping, surface);
            lines.End();
            floats.End();
            catches.End();
        }

        private void Draw(Cast cast, double seconds, Matrix4x4 mapping, DungeonWaterView surface)
        {
            float pixel = cast.Pixel;
            float age = (float)(seconds - cast.Start);
            float flightTime = Flight * cast.Scale;
            float flight = Mathf.Clamp01(age / flightTime);
            float time = Mathf.Max(0, age - flightTime);
            // Interpolate between authoritative work ticks so reeling is smooth at the display frame rate.
            float remaining = Mathf.Max(0, cast.Remaining - (float)(seconds - cast.SampleTime) * cast.Rate) / cast.Scale;
            float lift = Mathf.Clamp01(1 - remaining / Retrieve);
            float reel = Mathf.SmoothStep(0, 1, lift);
            var water = new Vector2(cast.Target.X + .5f, surface.SwimmingSurface(cast.Target));
            float side = Mathf.Sign(water.x - cast.Tip.x);
            float drift = 4 * Mathf.Sin(time * 1.5f);
            if (flight >= 1)
                ContactWater(cast, surface, remaining, water.x + drift * pixel);

            // Two rings grow around the float before the strike pulls it below the surface.
            float dip = 5 * Mathf.Exp(-6 * time) * Mathf.Sin(15 * time);
            float bob = 1.6f * Mathf.Sin(time * 4.5f) + .75f * Mathf.Sin(time * 7.4f);
            float tug = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(Bite, Retrieve + .12f, remaining));
            var resting = water + new Vector2(drift + side * 3 * tug, 2 + bob - dip - 9 * tug) * pixel;
            var position = Vector2.Lerp(cast.Tip, resting, flight);
            position.y += 4 * flight * (1 - flight) * 1.14f;
            if (lift > 0)
            {
                // A taut leader lifts the mouth first. The tail breaks the surface a moment later.
                var landing = cast.Tip + new Vector2(side * 6, -4) * pixel;
                position.x = Mathf.Lerp(resting.x, landing.x, reel);
                position.y = Mathf.Lerp(resting.y, landing.y, lift) + 4 * lift * (1 - lift) * 1.06f;
                DrawCatch(cast, position, side, lift, mapping, water.y, surface);
                DrawSpray(water, pixel, lift, mapping);
            }
            var end = position + Vector2.up * (cast.Float.rect.height * .42f * pixel);
            var last = cast.Tip;
            float sag = Mathf.Min(.16f, Mathf.Abs(cast.Tip.x - end.x) * .06f) * (1 - reel);
            const int pieces = 12;
            for (int i = 1; i <= pieces; i++)
            {
                float t = i / (float)pieces;
                var next = Vector2.Lerp(cast.Tip, end, t) - Vector2.up * (4 * sag * t * (1 - t));
                var mid = (last + next) * .5f;
                var half = (next - last) * .5f;
                var normal = Vector2.Perpendicular(half).normalized * (.52f * pixel);
                lines.AddQuad(mid - Vector2.up * pixel, half, normal, .15f, new Color32(63,59,60,170), mapping);
                lines.AddQuad(mid, half, normal, .15f, new Color32(205,209,210,205), mapping);
                last = next;
            }
            if (cast.Stage == Contact.Air || lift > 0)
            {
                floats.Add(cast.Float, position, pixel, .151f, Color.white, mapping);
                return;
            }
            // Leave the submerged cap visible through the water.
            var size = cast.Float.rect.size;
            float cut = Mathf.Clamp(Mathf.Round(cast.Float.pivot.y + (water.y - position.y) / pixel), 0, size.y);
            floats.AddRegion(cast.Float, new Rect(0, 0, size.x, cut), position, pixel, .151f,
                new Color32(166,163,164,116), mapping);
            floats.AddRegion(cast.Float, new Rect(0, cut, size.x, size.y - cut), position, pixel, .151f, Color.white, mapping);
            float width = (6 + Mathf.Sin(time * 4.5f)) * pixel;
            floats.AddQuad(new Vector2(position.x, water.y), Vector2.right * width, Vector2.up * pixel,
                .152f, new Color32(205,209,210,210), mapping);
            if (time >= .34f) return;
            float splash = time / .34f;
            for (int sign = -1; sign <= 1; sign += 2)
            {
                var drop = water + new Vector2(sign * (4 + 11 * splash), 29 * splash * (1 - splash)) * pixel;
                floats.AddQuad(drop, Vector2.right * pixel, Vector2.up * pixel, .152f,
                    new Color32(253,243,237,230), mapping);
            }
        }

        private static void ContactWater(Cast cast, DungeonWaterView water, float remaining, float x)
        {
            // Only emit the latest contact if a fast frame crossed more than one threshold.
            var stage = remaining <= Retrieve ? Contact.Breach : remaining <= Bite ? Contact.Strike :
                remaining <= SecondRing ? Contact.SecondWake : remaining <= FirstRing ? Contact.FirstWake : Contact.Landed;
            if (stage <= cast.Stage) return;
            cast.Stage = stage;
            var (size, strength) = stage switch
            {
                Contact.FirstWake => (1.65f, 1.4f),
                Contact.SecondWake => (2.15f, 1.7f),
                Contact.Strike => (1.3f, 1.6f),
                Contact.Breach => (2.4f, 1.9f),
                _ => (1f, .85f)
            };
            water.FloatImpact(cast.Target, x, size, strength);
        }

        private void DrawCatch(Cast cast, Vector2 position, float side, float lift, Matrix4x4 mapping,
            float waterline, DungeonWaterView surface)
        {
            var sprite = cast.Art.HookedFish;
            float pixel = cast.Pixel;
            float flick = Mathf.Sin(lift * Mathf.PI * 7);
            float swing = Mathf.Sin(lift * Mathf.PI);
            float pitch = 72 - 51 * swing + 13 * flick;
            var hook = position + new Vector2(side * (3 + 8 * swing), -13 + 3 * swing) * pixel;
            var frame = Matrix4x4.TRS(hook, Quaternion.Euler(0, 0, -side * pitch), new Vector3(-side, 1, 1));
            var mouth = cast.Art.MouthPixel;
            float firstColumn = 0;
            if (hook.y < waterline + sprite.rect.size.magnitude * pixel)
            {
                // Reveal whole pixel columns from the mouth down. Keep the submerged part in the
                // surface band, bounded by the actual bed in shallow water. Allow for the tail stroke.
                float bottom = Mathf.Max(surface.WaterFloorSurface(cast.Target), waterline - .22f);
                float clearance = (hook.y - bottom) / pixel - (mouth.y + 2) * frame.m11;
                if (clearance <= 0) return;
                firstColumn = Mathf.Max(0, Mathf.Ceil(mouth.x - clearance / frame.m10));
            }
            var half = (hook - position) * .5f;
            lines.AddQuad(position + half, half, Vector2.Perpendicular(half).normalized * (.58f * pixel),
                .15f, new Color32(205,209,210,245), mapping);
            var fromMouth = (sprite.rect.size * .5f - mouth) * pixel;
            FishSprite.Draw(catches, sprite, pixel, .149f, mapping * frame * Matrix4x4.Translate(fromMouth), flick, firstColumn);
        }

        private void DrawSpray(Vector2 surface, float pixel, float lift, Matrix4x4 mapping)
        {
            // Small drops peel off the tail in two unequal fans.
            for (int i = 0; i < 6; i++)
            {
                float t = (lift - .055f - .018f * i) / (.33f + .025f * i);
                if (t <= 0 || t >= 1) continue;
                float x = (i % 2 == 0 ? -1 : 1) * (3 + (11 + 3 * i) * t);
                float y = 4 * t * (1 - t) * (10 + 6 * (i % 3));
                var center = surface + new Vector2(Mathf.Round(x), Mathf.Round(y)) * pixel;
                var tint = i % 3 == 0 ? new Color32(253,243,237,245) : new Color32(205,209,210,230);
                floats.AddQuad(center, Vector2.right * pixel, Vector2.up * (t < .35f ? 2 * pixel : pixel),
                    .152f, tint, mapping);
            }
        }

        public void Dispose()
        {
            catches.Dispose();
            lines.Dispose();
            floats.Dispose();
        }
    }
}
