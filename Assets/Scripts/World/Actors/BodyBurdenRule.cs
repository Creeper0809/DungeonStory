using System;

namespace DungeonStory.World.Residents
{
    // Rates are HP per game second. Ordinary treatment and natural recovery have separate permissions.
    public sealed class BodyBurdenRule
    {
        internal readonly string Id, NeedId;
        internal readonly int Slot;
        internal readonly float DeficitAbove;
        internal readonly double AcuteRate, AcuteLimit, RecoveryRate, Delay, LastingRate, LastingLimit;
        internal readonly bool TreatAcute, TreatLasting;

        public BodyBurdenRule(string id, string needId, int slot, double satisfactionBelow,
            double acutePerSecond, double acuteLimit, double recoveryPerSecond, double permanentAfterSeconds,
            double permanentPerSecond, double permanentLimit, bool treatAcute, bool treatLasting)
        {
            if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(needId) || slot < 0 ||
                !(satisfactionBelow > 0 && satisfactionBelow <= 1) ||
                !Valid(acutePerSecond) || !Valid(acuteLimit) || !Valid(recoveryPerSecond) ||
                !Valid(permanentAfterSeconds) || !Valid(permanentPerSecond) || !Valid(permanentLimit) ||
                (acutePerSecond > 0) != (acuteLimit > 0) || (permanentPerSecond > 0) != (permanentLimit > 0) ||
                (acutePerSecond == 0 && permanentPerSecond == 0))
                throw new ArgumentException("Invalid need damage rule: " + id);
            Id = id;
            NeedId = needId;
            Slot = slot;
            DeficitAbove = (float)(1 - satisfactionBelow);
            AcuteRate = acutePerSecond;
            AcuteLimit = acuteLimit;
            RecoveryRate = recoveryPerSecond;
            Delay = permanentAfterSeconds;
            LastingRate = permanentPerSecond;
            LastingLimit = permanentLimit;
            TreatAcute = treatAcute;
            TreatLasting = treatLasting;
        }

        private static bool Valid(double value) => value >= 0 && double.IsFinite(value);
    }

    internal struct TissueExposure
    {
        internal double Elapsed, Acute, Lasting;
        internal bool HasState => Elapsed > 0 || Acute > 0 || Lasting > 0;

        internal bool Advance(BodyBurdenRule rule, bool deprived, double seconds)
        {
            double before = Acute + Lasting;
            if (deprived)
            {
                Acute = Math.Min(rule.AcuteLimit, Acute + seconds * rule.AcuteRate);
                if (rule.LastingRate > 0)
                {
                    double waiting = Math.Min(seconds, Math.Max(0, rule.Delay - Elapsed));
                    Elapsed += waiting;
                    Lasting = Math.Min(rule.LastingLimit, Lasting + (seconds - waiting) * rule.LastingRate);
                }
            }
            else
            {
                Elapsed = 0;
                Acute = Math.Max(0, Acute - seconds * rule.RecoveryRate);
            }
            return Acute + Lasting != before;
        }

        internal double Treat(BodyBurdenRule rule, double budget)
        {
            double acuteRepair = rule.TreatAcute ? Math.Min(Acute, budget) : 0;
            double lastingRepair = rule.TreatLasting ? Math.Min(Lasting, budget - acuteRepair) : 0;
            Acute -= acuteRepair;
            Lasting -= lastingRepair;
            return acuteRepair + lastingRepair;
        }
    }
}
