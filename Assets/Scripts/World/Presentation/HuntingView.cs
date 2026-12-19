using System;
using System.Collections.Generic;
using DungeonStory.World.Construction;
using DungeonStory.World.Content;
using DungeonStory.World.Spatial;
using UnityEngine;

namespace DungeonStory.World.Presentation
{
    // Read-only attack staging. Hit, catch, item and injury decisions belong to GroundResourceField.
    internal sealed class HuntingView : IDisposable
    {
        private sealed class Hunt
        {
            internal WildlifeSnapshot State;
            internal WorldSymbolProfileSO Art;
            internal Vector2 Target, Hand, Foot, ShotFrom, ShotTo;
            internal double ShotAt = -1;
            internal CellCoord Cell;
            internal bool Fish, ShotPrepared;
            internal HuntPhase ContactPhase;
            internal double ContactAt;
        }
        private readonly List<Hunt> hunts = new();
        private readonly ItemSpriteBatch gear, fish;
        private int count;
        private const float Px = 1f / 96;
        private static readonly Color32 Edge = new(37, 28, 27, 255), Wood = new(188, 122, 64, 255),
            Grain = new(250, 204, 126, 255), Cord = new(220, 211, 178, 255), Iron = new(108, 132, 139, 255),
            Glint = new(226, 239, 229, 255), Water = new(186, 222, 228, 230);
        private Matrix4x4 mapping;
        private double drawnAt = -1;
        private bool dirty;

        internal HuntingView(Transform parent)
        {
            gear = new ItemSpriteBatch(parent, "Hunting bows, arrows and tethered harpoons", "LocalWorldSprite", 15);
            fish = new ItemSpriteBatch(parent, "Single hooked wildlife", "LocalWorldSprite", 11);
        }
        internal void Begin() { count = 0; dirty = true; }
        internal void Add(in GroundNodeSnapshot node, WorldSymbolProfileSO art, Vector2 target, Vector2 origin)
        {
            var state = node.Wildlife;
            if (state.Id == 0 || state.Phase == HuntPhase.None || state.Hunter == null) return;
            if (count == hunts.Count) hunts.Add(new Hunt());
            var hunt = hunts[count++];
            if (hunt.State.Id != state.Id) { hunt.ContactPhase = HuntPhase.None; hunt.ContactAt = -1; }
            if (state.Phase == HuntPhase.Flight && (hunt.State.Id != state.Id || hunt.ShotAt != state.PhaseStartedAt))
            { hunt.ShotPrepared = false; hunt.ShotAt = state.PhaseStartedAt; hunt.ShotFrom = origin + new Vector2(Math.Sign(target.x - origin.x) * .44f, .62f); hunt.ShotTo = target; }
            if (state.Phase == HuntPhase.Reel) hunt.ShotTo = target;
            hunt.State = state; hunt.Art = art; hunt.Target = target; hunt.Cell = node.Cell;
            hunt.Fish = node.Swims;
            hunt.Foot = origin;
            hunt.Hand = origin + new Vector2(Math.Sign(target.x - origin.x) * .22f, .35f);
        }
        internal bool IsHunter(string hunter)
        {
            for (int i = 0; i < count; i++) if (hunts[i].State.Hunter == hunter) return true;
            return false;
        }
        internal bool TryReadFacing(string hunter, out int facing)
        {
            for (int i = 0; i < count; i++)
            {
                var hunt = hunts[i];
                if (hunt.State.Hunter != hunter || hunt.State.Phase == HuntPhase.Approach) continue;
                facing = hunt.Target.x < hunt.Foot.x ? -1 : 1;
                return true;
            }
            facing = 1; return false;
        }
        internal void SetHand(string hunter, Vector2 foot, Vector2 hand)
        {
            for (int i = 0; i < count; i++)
                if (hunts[i].State.Hunter == hunter)
                { hunts[i].Foot = foot; hunts[i].Hand = hand; dirty = true; }
        }
        internal void Tick(double seconds, Matrix4x4 transform, DungeonWaterView water)
        {
            if (!dirty && seconds == drawnAt && transform == mapping) return;
            dirty = false; drawnAt = seconds; mapping = transform;
            gear.Begin(); fish.Begin();
            for (int i = 0; i < count; i++) Draw(hunts[i], seconds, water);
            gear.End(); fish.End();
        }
        private static float Progress(in WildlifeSnapshot state, double seconds) => state.PhaseDuration <= 0
            ? (float)state.Progress : Mathf.Clamp01((float)((seconds - state.PhaseStartedAt) / state.PhaseDuration));
        private void Draw(Hunt hunt, double seconds, DungeonWaterView water)
        {
            var s = hunt.State;
            if (s.Phase == HuntPhase.Approach) return;
            float t = Progress(s, seconds);
            int facing = hunt.Target.x < hunt.Foot.x ? -1 : 1;
            Vector2 hand = hunt.Hand + new Vector2(facing * .22f, .06f);
            Vector2 aim = hunt.Target;
            // Flight follows the committed aim point, including its underwater depth.
            if (s.Phase is HuntPhase.Flight or HuntPhase.Reel) aim = hunt.ShotTo;
            Vector2 direction = (aim - hand).normalized;
            if (direction.sqrMagnitude < .01f) direction = Vector2.right * facing;
            if (s.Phase == HuntPhase.Flight && !hunt.ShotPrepared)
            { hunt.ShotFrom = hand + direction * .17f; hunt.ShotPrepared = true; }
            if (s.Phase == HuntPhase.Dress)
            {
                // A small real work gesture, leaving the resident's original artwork intact.
                float beat = Mathf.Sin((float)(seconds % 20) * 9);
                Vector2 blade = hand + new Vector2(facing * (.10f + .03f * beat), -.14f + .04f * beat);
                Line(blade, blade + new Vector2(facing * .11f, -.07f), 4, Edge);
                Line(blade, blade + new Vector2(facing * .10f, -.06f), 2, Glint);
                return;
            }
            if (!hunt.Fish)
            {
                Bow(hand, direction, s.Phase == HuntPhase.Aim ? Mathf.SmoothStep(0, 1, t) : 0);
                if (s.Phase != HuntPhase.Flight) return;
                var point = Vector2.Lerp(hunt.ShotFrom, aim, t);
                point.y += .16f * Mathf.Sin(t * Mathf.PI);
                Arrow(point, direction, false);
                // A short, fading pair of pixels makes the shaft readable against leaves.
                if (t > .05f) Line(point - direction * .32f, point - direction * .23f, 1, new Color32(220,211,178,90));
                return;
            }
            if (s.Phase == HuntPhase.Aim)
            {
                Vector2 tip = hand + new Vector2(facing * (.48f - .12f * t), .32f * t);
                Arrow(tip, new Vector2(facing, -.24f).normalized, true);
                Rope(hand, tip - direction * .28f, .045f);
                return;
            }
            if (s.Phase is not (HuntPhase.Flight or HuntPhase.Reel)) return;
            bool reel = s.Phase == HuntPhase.Reel;
            float retrieve = reel ? Mathf.SmoothStep(0, 1, t) : 0;
            var hook = reel ? Vector2.Lerp(aim, hand + direction * .12f, retrieve) : Vector2.Lerp(hunt.ShotFrom, aim, t);
            hook.y += (reel ? .58f : .52f) * Mathf.Sin((reel ? retrieve : t) * Mathf.PI);
            Vector2 shaftDirection = reel ? (aim - hand).normalized : (aim - hand + Vector2.up * (.52f * Mathf.PI * Mathf.Cos(t * Mathf.PI))).normalized;
            if (shaftDirection.sqrMagnitude < .01f) shaftDirection = Vector2.down;
            Rope(hand, hook - shaftDirection * .31f, reel ? .015f * (1 - retrieve) : .14f * Mathf.Sin(t * Mathf.PI));
            Arrow(hook, shaftDirection, true);
            if (reel && s.Hit && s.Mood == WildlifeMood.Hooked && hunt.Art && hunt.Art.GroundSprite)
            {
                var sprite = hunt.Art.GroundSprite;
                float pixel = hunt.Art.GroundHeight / sprite.rect.height;
                // Surface-life fish art faces right. Keep its leading mouth pixel on the real harpoon tip.
                var mouth = new Vector2(sprite.rect.width - .5f, sprite.rect.height * .5f - .5f);
                var fromMouth = (sprite.rect.size * .5f - mouth) * pixel;
                var frame = mapping * Matrix4x4.TRS(hook,
                    Quaternion.Euler(0, 0, -facing * (70 - 38 * Mathf.Sin(t * Mathf.PI))), new Vector3(-facing, 1, 1)) * Matrix4x4.Translate(fromMouth);
                FishSprite.Draw(fish, sprite, pixel, .149f, frame, Mathf.Sin(t * Mathf.PI * 12));
            }
            if (reel)
            {
                if (hunt.ContactPhase != s.Phase || hunt.ContactAt != s.PhaseStartedAt)
                {
                    // Catch up only the current contact after a hidden view or restore.
                    if (t < .2f) water?.FloatImpact(s.Aim, aim.x, s.Hit ? 2.2f : 1.25f, s.Hit ? 1.8f : 1f);
                    hunt.ContactPhase = s.Phase; hunt.ContactAt = s.PhaseStartedAt;
                }
                Spray(new Vector2(aim.x, water != null ? water.SwimmingSurface(s.Aim) : aim.y), t, s.Hit ? 8 : 4);
            }
        }
        private void Bow(Vector2 hand, Vector2 direction, float draw)
        {
            Vector2 side = Vector2.Perpendicular(direction);
            Vector2 grip = hand + direction * .17f;
            Vector2 previous = default;
            for (int i = 0; i <= 12; i++)
            {
                float u = (i / 12f - .5f) * 2;
                Vector2 point = grip + side * (.60f * u) - direction * (.19f * u * u + .025f * draw * Mathf.Abs(u));
                if (i > 0) { Line(previous, point, 7, Edge); Line(previous, point, 5, Wood); Line(previous + Vector2.up * Px, point + Vector2.up * Px, 2, Grain); }
                previous = point;
            }
            Vector2 pull = grip - direction * (.19f + .25f * draw);
            Line(grip + side * .60f - direction * (.19f + .025f * draw), pull, 1, Cord);
            Line(pull, grip - side * .60f - direction * (.19f + .025f * draw), 1, Cord);
            Line(grip - side * .05f, grip + side * .05f, 5, Edge);
            if (draw > 0) Arrow(pull + direction * .68f, direction, false);
        }
        private void Arrow(Vector2 tip, Vector2 direction, bool harpoon)
        {
            Vector2 side = Vector2.Perpendicular(direction);
            float length = harpoon ? .88f : .68f;
            Vector2 tail = tip - direction * length;
            Line(tail, tip, harpoon ? 6 : 5, Edge);
            Line(tail, tip - direction * .045f, harpoon ? 3 : 2, Grain);
            Line(tip - direction * .07f, tip, harpoon ? 5 : 3, Iron);
            Line(tip - direction * .05f, tip, 1, Glint);
            for (int sign = -1; sign <= 1; sign += 2)
                if (harpoon)
                    Line(tip - direction * .02f, tip - direction * .08f + side * (.035f * sign), 2, Iron);
                else
                    Line(tail + direction * .065f, tail + side * (.025f * sign), 2, Cord);
        }
        private void Rope(Vector2 start, Vector2 end, float sag)
        {
            Vector2 previous = start;
            for (int i = 1; i <= 16; i++)
            {
                float u = i / 16f;
                Vector2 point = Vector2.Lerp(start, end, u) - Vector2.up * (4 * sag * u * (1 - u));
                Line(previous, point, 3, Edge); Line(previous, point, 1, Cord);
                previous = point;
            }
        }
        private void Spray(Vector2 origin, float t, int count)
        {
            for (int i = 0; i < count; i++)
            {
                float age = (t - i * .011f) / (.30f + i * .012f);
                if (age <= 0 || age >= 1) continue;
                Vector2 point = origin + new Vector2((i % 2 == 0 ? -1 : 1) * (3 + (12 + i * 3) * age),
                    4 * age * (1 - age) * (12 + i * 3)) * Px;
                gear.AddQuad(point, Vector2.right * Px, Vector2.up * (age < .35f ? 2 * Px : Px), .152f, i % 3 == 0 ? Glint : Water, mapping);
            }
        }
        private void Line(Vector2 a, Vector2 b, float width, Color32 tint)
        {
            // Merge adjacent source pixels into runs; long taut ropes stay a handful of quads.
            Vector2 first = new(Mathf.Round(a.x / Px), Mathf.Round(a.y / Px));
            Vector2 last = new(Mathf.Round(b.x / Px), Mathf.Round(b.y / Px));
            bool horizontal = Mathf.Abs(last.x - first.x) >= Mathf.Abs(last.y - first.y);
            int steps = Mathf.Max(1, Mathf.RoundToInt(horizontal ? Mathf.Abs(last.x - first.x) : Mathf.Abs(last.y - first.y)));
            Vector2 run = first, previous = first;
            for (int i = 1; i <= steps; i++)
            {
                Vector2 point = Vector2.Lerp(first, last, i / (float)steps);
                point = new Vector2(Mathf.Round(point.x), Mathf.Round(point.y));
                if (horizontal ? point.y != previous.y : point.x != previous.x)
                {
                    PixelRun(run, previous, width, tint);
                    run = point;
                }
                previous = point;
            }
            PixelRun(run, previous, width, tint);
        }
        private void PixelRun(Vector2 start, Vector2 end, float width, Color32 tint)
        {
            var size = new Vector2(Mathf.Abs(end.x - start.x) + width, Mathf.Abs(end.y - start.y) + width) * (Px * .5f);
            gear.AddQuad((start + end) * (.5f * Px), Vector2.right * size.x, Vector2.up * size.y, .151f, tint, mapping);
        }
        internal void SetVisible(bool visible) { gear.SetVisible(visible); fish.SetVisible(visible); }
        public void Dispose() { gear.Dispose(); fish.Dispose(); }
    }
}
