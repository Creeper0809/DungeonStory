using System;
using System.Collections.Generic;

namespace DungeonStory.World.Residents
{
    internal sealed partial class ResidentBody
    {
        private BodyAgeClock ageClock;
        private double yearsAtAnchor, clockAtAnchor;
        private int ageStage;

        internal double CurrentYears => Plan.Aging == null ? 0 :
            yearsAtAnchor + (ageClock.Seconds - clockAtAnchor) / Plan.Aging.SecondsPerYear;

        internal double NextAgeChange => Plan.Aging == null ? double.PositiveInfinity :
            clockAtAnchor + (Plan.Aging.NextYears(ageStage) - yearsAtAnchor) * Plan.Aging.SecondsPerYear;

        internal void InitializeAge(BodyAgeClock clock)
        {
            ageClock = clock;
            if (Plan.Aging != null) SetAgeAtCurrentTime(Plan.Aging.StartingYears);
        }

        internal bool TrySetInitialAge(double years)
        {
            if (Plan.Aging == null || !double.IsFinite(years) || years < 0) return false;
            SetAgeAtCurrentTime(years);
            return true;
        }

        private void SetAgeAtCurrentTime(double years)
        {
            yearsAtAnchor = years;
            clockAtAnchor = ageClock.Seconds;
            ageStage = Plan.Aging.StageAt(years);
            CapacityRevision++;
            UpdateVitals();
        }

        internal void RestoreAge(bool hasAge, double years)
        {
            if (hasAge ? !TrySetInitialAge(years) : years != 0)
                throw new ArgumentException("Invalid saved biological age on " + Plan.Id);
        }

        internal double AgeMultiplier(int column) => Plan.Aging == null ? 1 : Plan.Aging.Factor(ageStage, column);
        internal ResidentAutonomy Autonomy => Plan.Aging?.AutonomyAt(ageStage) ?? ResidentAutonomy.All;
        internal BodyAgeSnapshot AgeSnapshot => new(CurrentYears, Plan.Aging.Label(ageStage), Autonomy);

        internal void ReachAgeStages(Action<string, string> record)
        {
            // Compare in clock seconds so matching deadlines survive round-off converting back to years.
            while (NextAgeChange <= ageClock.Seconds)
            {
                ageStage++;
                CapacityRevision++;
                UpdateVitals();
                record?.Invoke(Id, "생애 단계 · " + Plan.Aging.Label(ageStage));
            }
        }
    }

    internal sealed class BodyAgeClock
    {
        private readonly IEnumerable<WorldActor> present;
        private double nextAgeChange = double.PositiveInfinity;
        internal double Seconds { get; private set; }
        internal event Action<string> AutonomyChanged;

        internal BodyAgeClock(IEnumerable<WorldActor> present) => this.present = present;

        internal void Advance(double seconds, Action<string, string> record)
        {
            double now = Seconds + seconds;
            if (!double.IsFinite(now)) throw new ArgumentOutOfRangeException(nameof(seconds));
            Seconds = now;
            if (now < nextAgeChange) return;
            nextAgeChange = double.PositiveInfinity;
            foreach (var actor in present) Schedule(actor.Body, record);
        }

        internal void Schedule(ResidentBody body, Action<string, string> record)
        {
            if (body?.Plan.Aging == null) return;
            if (body.NextAgeChange <= Seconds)
            {
                var before = body.Autonomy;
                body.ReachAgeStages(record);
                if (before != body.Autonomy) AutonomyChanged?.Invoke(body.Id);
            }
            nextAgeChange = Math.Min(nextAgeChange, body.NextAgeChange);
        }
    }

    public sealed partial class ResidentBodySystem
    {
        public event Action<string> AutonomyChanged
        {
            add => ages.AutonomyChanged += value;
            remove => ages.AutonomyChanged -= value;
        }

        public ResidentAutonomy AutonomyOf(string id) =>
            population.TryFind(id, out var actor) ? actor.Autonomy : ResidentAutonomy.None;

        public bool TryReadAge(string id, out BodyAgeSnapshot snapshot)
        {
            var body = Find(id);
            snapshot = body?.Plan.Aging == null ? default : body.AgeSnapshot;
            return body?.Plan.Aging != null;
        }
    }
}
