using System;

namespace DungeonStory.World.Tactics
{
    // One attack cadence/seed sequence for both garrison posts and travelling combatants.
    public sealed class StrikeCadence
    {
        public double Elapsed { get; private set; }
        public int Count { get; private set; }
        public void Advance(double seconds)
        {
            if (!double.IsFinite(seconds) || seconds < 0 || !double.IsFinite(Elapsed + seconds)) throw new ArgumentOutOfRangeException(nameof(seconds));
            Elapsed += seconds;
        }
        public bool TryTake(double interval, out uint seed)
        {
            if (!double.IsFinite(interval) || interval <= 0) throw new ArgumentOutOfRangeException(nameof(interval));
            seed = 0;
            if (Elapsed < interval) return false;
            Count = checked(Count + 1); Elapsed -= interval;
            seed = unchecked((uint)Count * 2654435761u); return true;
        }
        public void EndContact(double interval)
        {
            if (!double.IsFinite(interval) || interval <= 0) throw new ArgumentOutOfRangeException(nameof(interval));
            Elapsed %= interval;
        }
        public void Restore(double elapsed, int count, double interval)
        {
            if (!double.IsFinite(elapsed) || elapsed < 0 || elapsed >= interval || count < 0 || !double.IsFinite(interval) || interval <= 0)
                throw new ArgumentException("Invalid battlefield attack progress.");
            Elapsed = elapsed; Count = count;
        }
    }
}
