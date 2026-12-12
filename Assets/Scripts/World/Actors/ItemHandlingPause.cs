using System;

namespace DungeonStory.World.Residents
{
    // Transient presentation timing; physical stock and reservations remain with their owners.
    public struct ItemHandlingPause
    {
        public const double DefaultSeconds = .1;
        private double now, stepStart, until;
        public bool IsHolding => now < until;

        public void BeginStep(double seconds)
        {
            if (!double.IsFinite(seconds) || seconds < 0) throw new ArgumentOutOfRangeException(nameof(seconds));
            stepStart = now;
            now += seconds;
        }

        public void Hold(double seconds = DefaultSeconds)
        {
            if (!double.IsFinite(seconds) || seconds < 0) throw new ArgumentOutOfRangeException(nameof(seconds));
            until = Math.Max(until, now + seconds);
        }

        public double MovementSeconds(double budget)
        {
            if (!double.IsFinite(budget) || budget < 0) throw new ArgumentOutOfRangeException(nameof(budget));
            if (until <= 0) return budget;
            return Math.Min(budget, Math.Max(0, now - Math.Max(stepStart, until)));
        }
    }
}
