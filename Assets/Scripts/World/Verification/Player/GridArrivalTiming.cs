#if DUNGEONSTORY_GRID_RENDERED_QA
using System;
using System.Collections.Generic;

namespace DungeonStory.World.Presentation
{
    // Admission follows game time. A long rendered frame may legitimately make several arrivals due together.
    internal sealed class ArrivalCadence
    {
        private readonly double rate;
        private double credit;

        internal ArrivalCadence(double entrantsPerGameSecond)
        {
            if (!double.IsFinite(entrantsPerGameSecond) || entrantsPerGameSecond <= 0)
                throw new ArgumentOutOfRangeException(nameof(entrantsPerGameSecond));
            rate = entrantsPerGameSecond;
        }

        internal int TakeDue(double elapsedGameSeconds, int remaining)
        {
            if (elapsedGameSeconds < 0 || !double.IsFinite(elapsedGameSeconds) || remaining < 0)
                throw new ArgumentOutOfRangeException();
            credit += elapsedGameSeconds * rate;
            int due = (int)Math.Min(remaining, Math.Floor(credit + 1e-8));
            credit = Math.Max(0, credit - due);
            return due;
        }
    }

    [Serializable]
    internal sealed class AdmissionTiming
    {
        // Command time and rendered interval refer to exactly the same admissions.
        [Serializable]
        internal sealed class Samples
        {
            public int count, over1Ms, over1_5Ms, over6_94Ms;
            public double firstMs, p99Ms, maxMs;
            private readonly List<double> values = new List<double>(256);

            internal void Add(double ms)
            {
                if (count++ == 0) firstMs = ms;
                values.Add(ms);
                if (ms > 1) over1Ms++;
                if (ms > 1.5) over1_5Ms++;
                if (ms > 1000.0 / 144) over6_94Ms++;
            }

            internal void Finish()
            {
                if (count == 0) return;
                values.Sort();
                p99Ms = values[(int)Math.Ceiling(count * .99) - 1];
                maxMs = values[count - 1];
            }
        }

        public Samples command = new Samples(), frame = new Samples(), worldTick = new Samples();
        public int admitted, maxAdmissionsPerFrame;
        private int pending;
        private double commandMs;

        internal void RecordCommand(double ms, int entered)
        {
            pending += entered;
            admitted += entered;
            commandMs += ms;
        }

        internal void RecordFollowingFrame(double frameMs, double worldTickMs)
        {
            if (pending == 0) return;
            maxAdmissionsPerFrame = Math.Max(maxAdmissionsPerFrame, pending);
            command.Add(commandMs);
            frame.Add(frameMs);
            worldTick.Add(worldTickMs);
            pending = 0;
            commandMs = 0;
        }

        internal void Finish()
        {
            if (pending != 0) throw new InvalidOperationException("Last admission has no rendered frame.");
            command.Finish();
            frame.Finish();
            worldTick.Finish();
        }
    }
}
#endif
