using UnityEngine;

namespace DungeonStory.World.Presentation
{
    // Pure presentation-layer procedural walk bounce, waddle tilt, squash-and-stretch,
    // and subtle idle breathing for single-pose layered characters. Zero GC, zero simulation impact.
    internal static class CharacterWalkBounce
    {
        private const float StepLengthCells = 0.56f;
        private const float HopHeightCells = 0.145f;
        private const float StairHopHeightCells = 0.105f;
        private const float WaddleTiltDegrees = 5.5f;
        private const float SquashStretchStrength = 0.065f;
        private const float IdleBreathAmplitude = 0.014f;
        private const float IdleBreathFrequency = 2.35f;

        internal struct State
        {
            internal float Phase;
            internal float Blend;
            internal Vector2 LastVisualPos;
            internal double LastTime;
            internal float IdleSeed;
            internal bool Initialized;

            internal void Reset(string actor)
            {
                Phase = 0f;
                Blend = 0f;
                Initialized = false;
                uint h = 2166136261u;
                if (!string.IsNullOrEmpty(actor))
                {
                    for (int i = 0; i < actor.Length; i++)
                        h = (h ^ actor[i]) * 16777619u;
                }
                IdleSeed = (h % 6283u) * 0.001f;
            }
        }

        internal static void Evaluate(
            ref State state,
            Vector2 visualCellPos,
            Vector2 motionDir,
            bool canWalkBounce,
            bool canIdleBreathe,
            double now,
            float stepLengthOverride,
            out float hopCells,
            out float tiltRadians,
            out float scaleX,
            out float scaleY,
            out float shadowFactor)
        {
            hopCells = 0f;
            tiltRadians = 0f;
            scaleX = 1f;
            scaleY = 1f;
            shadowFactor = 1f;

            float dt = state.Initialized ? Mathf.Clamp((float)(now - state.LastTime), 0f, 0.25f) : 0f;
            Vector2 delta = state.Initialized ? visualCellPos - state.LastVisualPos : Vector2.zero;
            float dist = delta.magnitude;
            if (!state.Initialized || dist > 1.75f)
            {
                state.LastVisualPos = visualCellPos;
                state.LastTime = now;
                state.Blend = 0f;
                state.Initialized = true;
                dist = 0f;
            }
            else
            {
                state.LastVisualPos = visualCellPos;
                state.LastTime = now;
            }

            bool moving = canWalkBounce && (motionDir.sqrMagnitude > 0.0001f || dist > 0.0015f);
            if (moving)
            {
                float stride = stepLengthOverride > 0.1f ? Mathf.Clamp(stepLengthOverride, 0.42f, 0.72f) : StepLengthCells;
                // Advance phase smoothly by rendered distance; add small floor if moving on a sub-pixel tick
                float stepDist = dist > 0.0002f ? dist : dt * 1.4f;
                state.Phase = Mathf.Repeat(state.Phase + stepDist / stride, 2f);
                state.Blend = Mathf.MoveTowards(state.Blend, 1f, dt > 0f ? dt * 11f : 1f);
            }
            else
            {
                state.Blend = Mathf.MoveTowards(state.Blend, 0f, dt > 0f ? dt * 8.5f : 1f);
                if (state.Blend <= 0.001f) state.Phase = 0f;
            }

            if (state.Blend > 0.001f && canWalkBounce)
            {
                float s = Mathf.Sin(Mathf.PI * state.Phase);
                float absS = Mathf.Abs(s);
                // Crisp takeoff, airy apex hang, grounded tap on footfall
                float hopCurve = Mathf.Pow(absS, 0.72f);
                bool onStairs = Mathf.Abs(motionDir.y) > 0.25f;
                float maxHop = onStairs ? StairHopHeightCells : HopHeightCells;

                hopCells = maxHop * hopCurve * state.Blend;
                float tiltScale = onStairs ? 0.62f : 1f;
                tiltRadians = s * (WaddleTiltDegrees * Mathf.Deg2Rad) * tiltScale * state.Blend;

                // Subtle squash on landing, stretch near hop apex
                float stretch = (hopCurve - 0.36f) * SquashStretchStrength * state.Blend;
                scaleY = 1f + stretch;
                scaleX = 1f - stretch * 0.62f;

                // Shrink & soften contact shadow as feet lift off the floor
                shadowFactor = 1f - 0.24f * hopCurve * state.Blend;
            }
            else if (canIdleBreathe)
            {
                // Whisper-subtle living breath for stationary upright characters
                float breath = Mathf.Sin((float)now * IdleBreathFrequency + state.IdleSeed) * IdleBreathAmplitude;
                scaleY = 1f + breath;
                scaleX = 1f - breath * 0.45f;
            }
        }

        internal static void ApplyFootPivot(
            Vector3 baseOrigin,
            Vector3 baseRight,
            Vector3 baseUp,
            float pivotHeight,
            float hopCells,
            float tiltRadians,
            float scaleX,
            float scaleY,
            out Vector3 outOrigin,
            out Vector3 outRight,
            out Vector3 outUp)
        {
            float cos = Mathf.Cos(tiltRadians);
            float sin = Mathf.Sin(tiltRadians);

            // Preserve facing flip (baseRight can be negative X when facing left) without flipping tilt direction!
            float rightLen = baseRight.magnitude;
            float upLen = baseUp.magnitude;
            if (rightLen < 1e-5f || upLen < 1e-5f)
            {
                outOrigin = baseOrigin; outRight = baseRight; outUp = baseUp;
                return;
            }

            Vector3 unitUp = baseUp / upLen;
            // Construct positive screen-right perpendicular to unitUp so waddle angle tilts consistently in screen space
            Vector3 screenRight = new Vector3(unitUp.y, -unitUp.x, 0f);
            float facing = Vector3.Dot(baseRight, screenRight) >= 0f ? 1f : -1f;

            Vector3 rotScreenRight = screenRight * cos + unitUp * sin;
            Vector3 rotUp = (-screenRight * sin + unitUp * cos) * (upLen * scaleY);
            outRight = rotScreenRight * (facing * rightLen * scaleX);
            outUp = rotUp;

            // Keep feet anchored on the floor (at baseOrigin - baseUp * pivotHeight), plus vertical hop!
            Vector3 feet = baseOrigin - baseUp * pivotHeight;
            outOrigin = feet + baseUp * hopCells + outUp * pivotHeight;
        }
    }
}
