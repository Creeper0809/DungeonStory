using System;

namespace DungeonStory.World.Residents
{
    internal static class AccumulatingBurden
    {
        internal static double Integrate(double severity, double rate, double seconds, double onset)
        {
            double scale = 1 - onset;
            if (rate == 0) return seconds * Math.Clamp((severity - onset) / scale, 0, 1);
            if (rate < 0)
            {
                if (severity <= onset) return 0;
                double duration = Math.Min(seconds, (onset - severity) / rate);
                double start = (severity - onset) / scale;
                double end = Math.Clamp((severity + rate * duration - onset) / scale, 0, 1);
                return duration * (start + end) * .5;
            }
            double rampStart = Math.Max(0, (onset - severity) / rate);
            if (rampStart >= seconds) return 0;
            double rampEnd = Math.Min(seconds, (1 - severity) / rate);
            double initial = Math.Clamp((severity + rate * rampStart - onset) / scale, 0, 1);
            double final = Math.Clamp((severity + rate * rampEnd - onset) / scale, 0, 1);
            return (rampEnd - rampStart) * (initial + final) * .5 + (seconds - rampEnd);
        }
    }
}
