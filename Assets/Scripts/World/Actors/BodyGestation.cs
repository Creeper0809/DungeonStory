using System;
using System.Collections.Generic;

namespace DungeonStory.World.Residents
{
    [Serializable] public sealed class SavedGestation
    {
        public string id, partner;
        public double progress, fetalHealth;
        public SavedPregnancyComplication[] complications;
    }
    [Serializable] public sealed class SavedPregnancyComplication
    {
        public string id;
        public double severity;
    }
    public readonly struct PregnancyComplicationSnapshot
    {
        public string Id { get; }
        public string Label { get; }
        public double Severity { get; }
        public bool Active { get; }
        internal PregnancyComplicationSnapshot(BodyPregnancyComplicationRule rule, double severity)
        { Id = rule.Id; Label = rule.Label; Severity = severity; Active = severity >= rule.Onset; }
    }

    // A pregnancy's identity, progression and fetal state end together, including miscarriage and delivery.
    internal sealed class BodyGestation
    {
        internal string Id { get; }
        internal string Partner { get; }
        internal double Progress { get; private set; }
        internal double FetalHealth { get; private set; } = 1;
        internal double DurationSeconds => pregnancy.Seconds;
        internal int Phase => (int)(Progress * 3);
        internal bool AtTerm => Progress >= 1;
        internal bool HasClinicalWork => rules.Length > 0;
        private readonly BodyPregnancyRule pregnancy;
        private readonly BodyPregnancyComplicationRule[] rules;
        private readonly double[] severities;
        private readonly double[] sampledStresses;
        internal BodyGestation(BodyPlan plan, string partner, string id = null)
        {
            pregnancy = plan.Pregnancy; Partner = partner; Id = id ?? Guid.NewGuid().ToString("N");
            rules = plan.Health?.Complications ?? Array.Empty<BodyPregnancyComplicationRule>();
            severities = new double[rules.Length];
            sampledStresses = new double[rules.Length];
        }
        internal bool NeedsDelivery
        {
            get
            {
                if (AtTerm) return true;
                for (int i = 0; i < rules.Length; i++)
                    if (Progress >= rules[i].ViableProgress && severities[i] >= rules[i].Emergency) return true;
                return false;
            }
        }
        internal bool CanStabilize
        {
            get { foreach (double value in severities) if (value > 0) return true; return false; }
        }
        internal void Stabilize(double relief)
        { for (int i = 0; i < severities.Length; i++) severities[i] = Math.Max(0, severities[i] - relief); }
        internal bool Advance(ResidentBody body, double seconds, Action<string,string> record)
        {
            int previousPhase = Phase;
            double beforeProgress = Progress;
            // Every rule observes the same pre-step body, before another rule changes illness or bleeding.
            for (int i = 0; i < rules.Length; i++) sampledStresses[i] = rules[i].ReadStress(body);
            Progress = Math.Min(1, Progress + seconds / pregnancy.Seconds);
            double damage = 1 - body.GestationHealth;
            FetalHealth = Math.Max(0, FetalHealth - damage * pregnancy.FetalLossPerTerm * (seconds / pregnancy.Seconds));
            for (int i = 0; i < rules.Length; i++)
            {
                var rule = rules[i];
                if (Progress < rule.FromProgress) continue;
                double activeSeconds = Math.Max(0, seconds - Math.Max(0, rule.FromProgress - beforeProgress) * pregnancy.Seconds);
                double stress = sampledStresses[i];
                double beforeSeverity = severities[i];
                double rate = rule.Accumulation * stress - rule.Recovery * (1 - stress);
                severities[i] = Math.Clamp(beforeSeverity + activeSeconds * rate, 0, 1);
                if (severities[i] >= rule.Onset) body.MaintainClinicalIllness(rule.Illness, record);
                double burdenSeconds = AccumulatingBurden.Integrate(beforeSeverity, rate, activeSeconds, rule.Onset);
                FetalHealth = Math.Max(0, FetalHealth - rule.FetalLoss * burdenSeconds);
                body.ApplyPregnancyBleeding(rule.BloodLoss * burdenSeconds);
            }
            return Phase != previousPhase;
        }

        internal void Collect(List<PregnancyComplicationSnapshot> destination)
        {
            for (int i = 0; i < rules.Length; i++)
                if (severities[i] > 0) destination.Add(new PregnancyComplicationSnapshot(rules[i], severities[i]));
        }
        internal SavedGestation Capture()
        {
            var rows = new List<SavedPregnancyComplication>();
            for (int i = 0; i < rules.Length; i++)
                if (severities[i] > 0) rows.Add(new SavedPregnancyComplication { id = rules[i].Id, severity = severities[i] });
            return new SavedGestation { id = Id, partner = Partner, progress = Progress, fetalHealth = FetalHealth, complications = rows.ToArray() };
        }
        internal void Restore(SavedGestation saved)
        {
            if (string.IsNullOrWhiteSpace(saved.id) || saved.id != Id || saved.partner != Partner ||
                !(saved.progress >= 0 && saved.progress <= 1) || !(saved.fetalHealth > 0 && saved.fetalHealth <= 1))
                throw new ArgumentException("Invalid pregnancy state.");
            if (saved.complications != null)
                foreach (var row in saved.complications)
                {
                    int index = Array.FindIndex(rules, rule => rule.Id == row?.id);
                    if (index < 0 || severities[index] != 0 || !(row.severity > 0 && row.severity <= 1) || saved.progress < rules[index].FromProgress)
                        throw new ArgumentException("Invalid pregnancy complication: " + row?.id);
                    severities[index] = row.severity;
                }
            Progress = saved.progress; FetalHealth = saved.fetalHealth;
        }
    }
}
