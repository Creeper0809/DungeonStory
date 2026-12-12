using System;

namespace DungeonStory.World.Residents
{
    public abstract class BodyPregnancyStress
    {
        internal abstract void Validate(BodyPlan plan);
        internal abstract double Read(ResidentBody body);
    }
    public sealed class PregnancyCapacityStress : BodyPregnancyStress
    {
        private readonly string capacity;
        private readonly double below;
        public PregnancyCapacityStress(string capacity, double below)
        { HealthDefinitionValidation.Key(capacity, capacity); HealthDefinitionValidation.Positive(below); this.capacity = capacity; this.below = below; }
        internal override void Validate(BodyPlan plan)
        { if (plan.FindCapacity(capacity) < 0) throw new ArgumentException("Unknown pregnancy risk capacity: " + capacity); }
        internal override double Read(ResidentBody body) => Math.Clamp(1 - body.PregnancyRiskCapacity(body.Plan.FindCapacity(capacity)) / below, 0, 1);
    }
    public sealed class PregnancyIllnessStress : BodyPregnancyStress
    {
        private readonly string illness;
        private readonly double severity;
        public PregnancyIllnessStress(string illness, double severity)
        {
            HealthDefinitionValidation.Key(illness, illness);
            if (!(severity > 0 && severity <= 1)) throw new ArgumentOutOfRangeException(nameof(severity));
            this.illness = illness; this.severity = severity;
        }
        internal override void Validate(BodyPlan plan)
        { if (!Array.Exists(plan.Illnesses, rule => rule.Id == illness)) throw new ArgumentException("Unknown pregnancy risk illness: " + illness); }
        internal override double Read(ResidentBody body) => body.HasActiveIllness(illness) ? severity : 0;
    }
    public sealed class PregnancySubstanceStress : BodyPregnancyStress
    {
        private readonly string substance;
        private readonly double threshold;
        public PregnancySubstanceStress(string substance, double threshold)
        { HealthDefinitionValidation.Key(substance, substance); HealthDefinitionValidation.Positive(threshold); this.substance = substance; this.threshold = threshold; }
        internal override void Validate(BodyPlan plan)
        { if (plan.Health?.Substance(substance) == null) throw new ArgumentException("Unknown pregnancy risk substance: " + substance); }
        internal override double Read(ResidentBody body) => Math.Clamp(body.SubstanceAmount(substance) / threshold, 0, 1);
    }
    public sealed class PregnancyBloodLossStress : BodyPregnancyStress
    {
        private readonly double threshold;
        public PregnancyBloodLossStress(double threshold)
        {
            if (!(threshold > 0 && threshold <= 1)) throw new ArgumentOutOfRangeException(nameof(threshold));
            this.threshold = threshold;
        }
        internal override void Validate(BodyPlan plan)
        { if (plan.Physiology == null) throw new ArgumentException("Pregnancy bleeding risk requires physiology: " + plan.Id); }
        internal override double Read(ResidentBody body) => Math.Clamp(body.Vitals.BloodLoss / threshold, 0, 1);
    }

    public sealed class BodyPregnancyComplicationRule
    {
        internal readonly string Id, Label, Illness;
        internal readonly double FromProgress, Accumulation, Recovery, Onset, FetalLoss, BloodLoss, Emergency, ViableProgress;
        private readonly BodyPregnancyStress[] stresses;
        public BodyPregnancyComplicationRule(string id, string label, string illness, BodyPregnancyStress[] stresses,
            double fromProgress, double accumulationPerSecond, double recoveryPerSecond, double onset,
            double fetalLossPerSecond, double bloodLossPerSecond, double emergencyThreshold, double viableProgress)
        {
            HealthDefinitionValidation.Key(id, label); HealthDefinitionValidation.Key(illness, illness);
            HealthDefinitionValidation.Positive(accumulationPerSecond);
            HealthDefinitionValidation.Nonnegative(recoveryPerSecond, fetalLossPerSecond, bloodLossPerSecond);
            if (stresses == null || stresses.Length == 0 || !(fromProgress >= 0 && fromProgress <= 1) ||
                !(onset > 0 && onset < 1) || !(emergencyThreshold >= onset && emergencyThreshold <= 1) || !(viableProgress > 0 && viableProgress <= 1))
                throw new ArgumentException("Invalid pregnancy complication: " + id);
            this.stresses = (BodyPregnancyStress[])stresses.Clone();
            foreach (var stress in this.stresses) if (stress == null) throw new ArgumentException("Missing pregnancy stress: " + id);
            Id = id; Label = label; Illness = illness; FromProgress = fromProgress; Accumulation = accumulationPerSecond;
            Recovery = recoveryPerSecond; Onset = onset; FetalLoss = fetalLossPerSecond; BloodLoss = bloodLossPerSecond;
            Emergency = emergencyThreshold; ViableProgress = viableProgress;
        }
        internal void Validate(BodyPlan plan)
        {
            if (plan.Pregnancy == null || !Array.Exists(plan.Illnesses, rule => rule.Id == Illness && rule.Condition))
                throw new ArgumentException("Pregnancy complication requires pregnancy and a condition illness: " + Id);
            if (BloodLoss > 0 && plan.Physiology == null) throw new ArgumentException("Pregnancy bleeding requires physiology: " + Id);
            foreach (var stress in stresses) stress.Validate(plan);
        }
        internal double ReadStress(ResidentBody body)
        {
            double total = 0;
            foreach (var stress in stresses) total += stress.Read(body);
            return Math.Min(1, total);
        }
    }
}
