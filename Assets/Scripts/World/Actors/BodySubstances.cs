using System;
using System.Collections.Generic;

namespace DungeonStory.World.Residents
{
    public readonly struct BodySubstanceSnapshot
    {
        public string Id { get; }
        public string Label { get; }
        public double Amount { get; }
        public double Tolerance { get; }
        public double Dependence { get; }
        public double Withdrawal { get; }
        public bool Toxic { get; }
        internal BodySubstanceSnapshot(BodySubstanceRule rule, double amount, double tolerance, double dependence, double withdrawal)
        { Id = rule.Id; Label = rule.Label; Amount = amount; Tolerance = tolerance; Dependence = dependence; Withdrawal = withdrawal; Toxic = amount >= rule.ToxicDose; }
    }

    [Serializable] public sealed class SavedBodySubstance
    {
        public string id;
        public double amount, tolerance, dependence;
    }

    // Owns pharmacokinetics and adaptation together: clearing the drug never resets dependence.
    internal sealed class BodySubstances
    {
        private sealed class Exposure
        {
            internal readonly BodySubstanceRule Rule;
            internal double Amount, Tolerance, Dependence;
            internal Exposure(BodySubstanceRule rule) { Rule = rule; }
            internal double Presence => Math.Min(1, Amount / Rule.EffectiveDose);
            internal double Withdrawal => Dependence * (1 - Presence);
        }
        private readonly BodyPlan plan;
        private readonly List<Exposure> exposures = new();
        private readonly double[] factors;
        internal bool Active => exposures.Count != 0;
        internal double ImmuneResponse { get; private set; } = 1;
        internal double ToxicBurden { get; private set; }
        internal BodySubstances(BodyPlan plan)
        { this.plan = plan; factors = new double[plan.CapacityCount]; Array.Fill(factors, 1d); }
        internal double Factor(int column) => factors[column];
        private Exposure Find(string id)
        { foreach (var state in exposures) if (state.Rule.Id == id) return state; return null; }
        internal double Amount(string id) => Find(id)?.Amount ?? 0;
        internal double Withdrawal(string id) => Find(id)?.Withdrawal ?? 0;
        internal bool CanTreat(string id, double amountReduction, double dependenceReduction) =>
            double.IsFinite(amountReduction) && amountReduction >= 0 && double.IsFinite(dependenceReduction) && dependenceReduction >= 0 &&
            Find(id) is Exposure state && (amountReduction > 0 && state.Amount > 0 || dependenceReduction > 0 && state.Dependence > 0);
        internal bool Treat(string id, double amountReduction, double dependenceReduction, out string label)
        {
            label = null;
            if (!CanTreat(id, amountReduction, dependenceReduction)) return false;
            var state = Find(id);
            state.Amount = Math.Max(0, state.Amount - amountReduction);
            state.Dependence = Math.Max(0, state.Dependence - dependenceReduction);
            Recompute();
            label = state.Rule.Label;
            return true;
        }
        internal bool CanAdminister(BodyMedicationRule rule)
        {
            foreach (var dose in rule.Doses)
            {
                var substance = plan.Health.Substance(dose.Substance);
                if ((Find(dose.Substance)?.Amount ?? 0) + dose.Amount >= substance.ToxicDose) return false;
            }
            return true;
        }
        internal void Administer(BodyMedicationRule rule, int units, string actor, Action<string,string> record)
        {
            foreach (var dose in rule.Doses)
                if (!double.IsFinite((Find(dose.Substance)?.Amount ?? 0) + dose.Amount * units))
                    throw new ArgumentOutOfRangeException(nameof(units), "Medication amount exceeds the supported range.");
            foreach (var dose in rule.Doses)
            {
                var state = Find(dose.Substance);
                if (state == null) exposures.Add(state = new Exposure(plan.Health.Substance(dose.Substance)));
                bool toxic = state.Amount >= state.Rule.ToxicDose;
                bool withdrawing = state.Withdrawal >= state.Rule.WithdrawalThreshold;
                state.Amount += dose.Amount * units;
                if (!toxic && state.Amount >= state.Rule.ToxicDose) record?.Invoke(actor, state.Rule.Label + " 과다 노출");
                if (withdrawing && state.Withdrawal < state.Rule.WithdrawalThreshold) record?.Invoke(actor, state.Rule.Label + " 금단 완화");
            }
            Recompute();
        }
        internal void Advance(double seconds, string actor, Action<string,string> record)
        {
            for (int i = exposures.Count - 1; i >= 0; i--)
            {
                var state = exposures[i]; var rule = state.Rule;
                bool withdrawing = state.Withdrawal >= rule.WithdrawalThreshold;
                double before = state.Amount;
                state.Amount = before * Math.Exp(-rule.Clearance * seconds);
                // Integrate the bounded presence curve, including a possible crossing of the effective dose.
                double full = before > rule.EffectiveDose ? Math.Min(seconds, Math.Log(before / rule.EffectiveDose) / rule.Clearance) : 0;
                double remainder = seconds - full;
                double start = before * Math.Exp(-rule.Clearance * full);
                double presentTime = full + start / rule.EffectiveDose * (1 - Math.Exp(-rule.Clearance * remainder)) / rule.Clearance;
                double absentTime = Math.Max(0, seconds - presentTime);
                state.Tolerance = Adapt(state.Tolerance, rule.ToleranceGain * presentTime, rule.ToleranceRecovery * absentTime);
                state.Dependence = Adapt(state.Dependence, rule.DependenceGain * presentTime, rule.DependenceRecovery * absentTime);
                if (state.Amount < 1e-8) state.Amount = 0;
                if (state.Tolerance < 1e-8) state.Tolerance = 0;
                if (state.Dependence < 1e-8) state.Dependence = 0;
                bool nextWithdrawal = state.Withdrawal >= rule.WithdrawalThreshold;
                if (nextWithdrawal != withdrawing) record?.Invoke(actor, rule.Label + (nextWithdrawal ? " 금단 시작" : " 금단 완화"));
                if (state.Amount == 0 && state.Tolerance == 0 && state.Dependence == 0) exposures.RemoveAt(i);
            }
            Recompute();
        }
        private static double Adapt(double current, double gain, double recovery)
        {
            double total = gain + recovery;
            return total == 0 ? current : gain / total + (current - gain / total) * Math.Exp(-total);
        }
        private void Recompute()
        {
            Array.Fill(factors, 1d); ImmuneResponse = 1; ToxicBurden = 0;
            foreach (var state in exposures)
            {
                double active = state.Presence / (1 + state.Tolerance);
                double toxic = Math.Clamp(state.Amount / state.Rule.ToxicDose - 1, 0, 1);
                Apply(state.Rule.Active, active); Apply(state.Rule.Withdrawal, state.Withdrawal); Apply(state.Rule.Toxicity, toxic);
                ImmuneResponse *= 1 + (state.Rule.ImmuneResponse - 1) * active;
                ToxicBurden = Math.Max(ToxicBurden, toxic);
            }
        }
        private void Apply(BodyCapacityEffect[] effects, double strength)
        {
            if (strength <= 0) return;
            foreach (var effect in effects) factors[plan.FindCapacity(effect.Capacity)] *= 1 + (effect.Factor - 1) * strength;
        }
        internal void Collect(List<BodySubstanceSnapshot> destination)
        {
            foreach (var state in exposures)
                destination.Add(new BodySubstanceSnapshot(state.Rule, state.Amount, state.Tolerance, state.Dependence, state.Withdrawal));
        }
        internal SavedBodySubstance[] Capture()
        {
            if (!Active) return null;
            var rows = new SavedBodySubstance[exposures.Count];
            for (int i = 0; i < rows.Length; i++)
            {
                var state = exposures[i]; rows[i] = new SavedBodySubstance { id = state.Rule.Id, amount = state.Amount, tolerance = state.Tolerance, dependence = state.Dependence };
            }
            return rows;
        }
        internal void Restore(SavedBodySubstance[] rows)
        {
            if (rows == null) return;
            foreach (var row in rows)
            {
                var rule = plan.Health?.Substance(row?.id);
                if (rule == null || Find(row.id) != null || !double.IsFinite(row.amount) || row.amount < 0 ||
                    !(row.tolerance >= 0 && row.tolerance <= 1) || !(row.dependence >= 0 && row.dependence <= 1))
                    throw new ArgumentException("Invalid saved substance: " + row?.id);
                exposures.Add(new Exposure(rule) { Amount = row.amount, Tolerance = row.tolerance, Dependence = row.dependence });
            }
            Recompute();
        }
    }
}
