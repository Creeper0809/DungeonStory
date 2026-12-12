using System;

namespace DungeonStory.World.Navigation
{
    public static class TraversalProgress
    {
        public static bool TryReadDuration(NavigationService navigation, TraversalStep step, TraversalPolicy policy,
            ref double duration, bool recheckCurrent = true, bool refreshDuration = false)
        {
            if (navigation == null) throw new ArgumentNullException(nameof(navigation));
            if (policy == null) throw new ArgumentNullException(nameof(policy));
            double current = duration;
            if (current == 0 || refreshDuration)
            {
                if (!navigation.TryGetStepDuration(step, policy, out current)) return false;
            }
            else if (recheckCurrent && !navigation.IsStepCurrent(step, policy)) return false;
            if (!double.IsFinite(current) || current <= 0) return false;
            duration = current;
            return true;
        }

        public static bool Advance(double duration, double rate, ref double elapsed, ref double remaining,
            double completionTolerance = 1e-8)
        {
            if (!double.IsFinite(duration) || duration <= 0) throw new ArgumentOutOfRangeException(nameof(duration));
            if (!double.IsFinite(rate) || rate < 0) throw new ArgumentOutOfRangeException(nameof(rate));
            if (!double.IsFinite(elapsed) || elapsed < 0) throw new ArgumentOutOfRangeException(nameof(elapsed));
            if (!double.IsFinite(remaining) || remaining < 0) throw new ArgumentOutOfRangeException(nameof(remaining));
            if (!double.IsFinite(completionTolerance) || completionTolerance < 0)
                throw new ArgumentOutOfRangeException(nameof(completionTolerance));
            if (rate == 0) return false;
            double needed = Math.Max(0, duration - elapsed) / rate;
            double used = Math.Min(remaining, needed);
            elapsed = Math.Min(duration, elapsed + used * rate);
            remaining -= used;
            return elapsed + completionTolerance >= duration;
        }
    }
}
