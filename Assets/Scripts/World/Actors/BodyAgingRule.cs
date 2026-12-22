using System;

namespace DungeonStory.World.Residents
{
    [Flags]
    public enum ResidentAutonomy
    {
        None = 0, Move = 1, Eat = 2, Sleep = 4, Play = 8, Work = 16,
        All = Move | Eat | Sleep | Play | Work
    }

    // Stages and capacity columns are compiled together with their body plan.
    public sealed class BodyAgingRule
    {
        internal readonly double StartingYears, SecondsPerYear;
        private readonly double[] starts;
        private readonly string[] labels;
        private readonly double[][] factors;
        private readonly ResidentAutonomy[] autonomy;
        internal int CapacityCount => factors[0].Length;

        public BodyAgingRule(double startingYears, double secondsPerYear, double[] starts, string[] labels,
            double[][] factors, ResidentAutonomy[] autonomy = null)
        {
            if (!double.IsFinite(startingYears) || startingYears < 0 || !double.IsFinite(secondsPerYear) ||
                secondsPerYear <= 0 || starts == null || starts.Length == 0 || starts[0] != 0 ||
                labels?.Length != starts.Length || factors?.Length != starts.Length || factors[0] == null ||
                (autonomy != null && autonomy.Length != starts.Length))
                throw new ArgumentException("Invalid body aging rule.");
            StartingYears = startingYears;
            SecondsPerYear = secondsPerYear;
            this.starts = (double[])starts.Clone();
            this.labels = (string[])labels.Clone();
            this.factors = new double[starts.Length][];
            this.autonomy = autonomy == null ? null : (ResidentAutonomy[])autonomy.Clone();
            for (int i = 0; i < starts.Length; i++)
            {
                if (!double.IsFinite(starts[i]) || (i > 0 && starts[i] <= starts[i - 1]) ||
                    string.IsNullOrWhiteSpace(labels[i]) || factors[i]?.Length != factors[0].Length ||
                    (autonomy != null && (autonomy[i] & ~ResidentAutonomy.All) != 0))
                    throw new ArgumentException("Invalid age stage at " + i);
                foreach (double value in factors[i])
                    if (!double.IsFinite(value) || value < 0 || value > 1)
                        throw new ArgumentException("Invalid age capacity factor at " + i);
                this.factors[i] = (double[])factors[i].Clone();
            }
        }

        // Adult learning changes continuously even between body capacity stages.
        public static double LearningMultiplier(double years)
        {
            if (!double.IsFinite(years) || years < 0) throw new ArgumentOutOfRangeException(nameof(years));
            if (years < 18) return 1;
            if (years < 25) return 1.30 - .15 * (years - 18) / 7;
            if (years < 35) return 1.15 - .15 * (years - 25) / 10;
            return years < 65 ? 1 - .01 * (years - 35) : .70;
        }

        internal int StageAt(double years)
        {
            int index = Array.BinarySearch(starts, years);
            return index < 0 ? ~index - 1 : index;
        }

        internal double NextYears(int stage) => stage + 1 < starts.Length ? starts[stage + 1] : double.PositiveInfinity;
        internal string Label(int stage) => labels[stage];
        internal ResidentAutonomy AutonomyAt(int stage) => autonomy?[stage] ?? ResidentAutonomy.All;
        internal double Factor(int stage, int capacity) => factors[stage][capacity];
    }

    public readonly struct BodyAgeSnapshot
    {
        public double Years { get; }
        public string Stage { get; }
        public ResidentAutonomy Autonomy { get; }
        internal BodyAgeSnapshot(double years, string stage, ResidentAutonomy autonomy)
        {
            Years = years;
            Stage = stage;
            Autonomy = autonomy;
        }
    }
}
