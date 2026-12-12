using System;
using System.Collections.Generic;

namespace DungeonStory.World.Residents
{
    public readonly struct BodyCapacityEffect
    {
        internal readonly string Capacity;
        internal readonly double Factor;
        public BodyCapacityEffect(string capacity, double factor)
        {
            if (string.IsNullOrWhiteSpace(capacity) || !double.IsFinite(factor) || factor < 0)
                throw new ArgumentException("Invalid health capacity effect.");
            Capacity = capacity; Factor = factor;
        }
    }

    // Content values only. Each body's exposure, adaptation and memory live in its private owners.
    public sealed class BodySubstanceRule
    {
        internal readonly string Id, Label;
        internal readonly double Clearance, EffectiveDose, ToxicDose, ToleranceGain, ToleranceRecovery,
            DependenceGain, DependenceRecovery, ImmuneResponse, WithdrawalThreshold;
        internal readonly BodyCapacityEffect[] Active, Withdrawal, Toxicity;
        public BodySubstanceRule(string id, string label, double clearancePerSecond, double effectiveDose,
            double toxicDose, double toleranceGainPerSecond, double toleranceRecoveryPerSecond,
            double dependenceGainPerSecond, double dependenceRecoveryPerSecond,
            BodyCapacityEffect[] active, BodyCapacityEffect[] withdrawal, BodyCapacityEffect[] toxicity,
            double immuneResponseFactor = 1, double withdrawalThreshold = .2)
        {
            HealthDefinitionValidation.Key(id, label);
            HealthDefinitionValidation.Positive(clearancePerSecond, effectiveDose, toxicDose);
            HealthDefinitionValidation.Nonnegative(toleranceGainPerSecond, toleranceRecoveryPerSecond,
                dependenceGainPerSecond, dependenceRecoveryPerSecond, immuneResponseFactor);
            if (toxicDose <= effectiveDose || !(withdrawalThreshold > 0 && withdrawalThreshold <= 1))
                throw new ArgumentException("Invalid substance thresholds: " + id);
            Id = id; Label = label; Clearance = clearancePerSecond; EffectiveDose = effectiveDose; ToxicDose = toxicDose;
            ToleranceGain = toleranceGainPerSecond; ToleranceRecovery = toleranceRecoveryPerSecond;
            DependenceGain = dependenceGainPerSecond; DependenceRecovery = dependenceRecoveryPerSecond;
            ImmuneResponse = immuneResponseFactor; WithdrawalThreshold = withdrawalThreshold;
            Active = HealthDefinitionValidation.Copy(active); Withdrawal = HealthDefinitionValidation.Copy(withdrawal);
            Toxicity = HealthDefinitionValidation.Copy(toxicity);
        }
    }

    public readonly struct BodySubstanceDose
    {
        internal readonly string Substance;
        internal readonly double Amount;
        public BodySubstanceDose(string substance, double amount)
        {
            HealthDefinitionValidation.Key(substance, substance); HealthDefinitionValidation.Positive(amount);
            Substance = substance; Amount = amount;
        }
    }

    public sealed class BodyMedicationRule
    {
        internal readonly string Id, Label, Item;
        internal readonly bool Oral;
        internal readonly BodySubstanceDose[] Doses;
        public BodyMedicationRule(string id, string label, string item, bool oral, BodySubstanceDose[] doses)
        {
            HealthDefinitionValidation.Key(id, label); HealthDefinitionValidation.Key(item, item);
            if (doses == null || doses.Length == 0) throw new ArgumentException("Missing medication ingredients: " + id);
            Id = id; Label = label; Item = item; Oral = oral; Doses = (BodySubstanceDose[])doses.Clone();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var dose in Doses)
                if (string.IsNullOrWhiteSpace(dose.Substance) || !seen.Add(dose.Substance) || !(dose.Amount > 0) || !double.IsFinite(dose.Amount))
                    throw new ArgumentException("Invalid or repeated medication ingredient: " + id);
        }
    }

    public sealed class BodyPathogenRule
    {
        internal readonly string Illness;
        internal readonly double InfectiousDose, DoseClearance, Emission, Radius, MemoryGain, MemoryDecay;
        internal readonly bool InfectiousDuringIncubation;
        public BodyPathogenRule(string illness, double infectiousDose, double doseClearancePerSecond,
            double emissionPerSecond, double radiusCells, double recoveredImmunity, double memoryDecayPerSecond,
            bool infectiousDuringIncubation = false)
        {
            HealthDefinitionValidation.Key(illness, illness);
            HealthDefinitionValidation.Positive(infectiousDose, radiusCells);
            HealthDefinitionValidation.Nonnegative(doseClearancePerSecond, emissionPerSecond, memoryDecayPerSecond);
            if (!(recoveredImmunity >= 0 && recoveredImmunity <= 1)) throw new ArgumentException("Invalid immunity: " + illness);
            Illness = illness; InfectiousDose = infectiousDose; DoseClearance = doseClearancePerSecond;
            Emission = emissionPerSecond; Radius = radiusCells; MemoryGain = recoveredImmunity;
            MemoryDecay = memoryDecayPerSecond; InfectiousDuringIncubation = infectiousDuringIncubation;
        }
    }

    public sealed class BodyVaccineRule
    {
        internal readonly string Id, Label, Pathogen;
        internal readonly double FormationSeconds, Protection;
        public BodyVaccineRule(string id, string label, string pathogen, double formationSeconds, double protection)
        {
            HealthDefinitionValidation.Key(id, label); HealthDefinitionValidation.Key(pathogen, pathogen);
            HealthDefinitionValidation.Positive(formationSeconds);
            if (!(protection > 0 && protection <= 1)) throw new ArgumentException("Invalid vaccine protection: " + id);
            Id = id; Label = label; Pathogen = pathogen; FormationSeconds = formationSeconds; Protection = protection;
        }
    }

    public sealed class BodyHealthProfile
    {
        internal readonly BodySubstanceRule[] Substances;
        internal readonly BodyMedicationRule[] Medications;
        internal readonly BodyPathogenRule[] Pathogens;
        internal readonly BodyVaccineRule[] Vaccines;
        internal readonly BodyPregnancyComplicationRule[] Complications;
        internal readonly string ImmuneCapacity;
        internal bool IsPregnancyCondition(string illness)
        {
            foreach (var rule in Complications) if (rule.Illness == illness) return true;
            return false;
        }
        private readonly Dictionary<string, BodySubstanceRule> substanceIndex = new(StringComparer.Ordinal);
        private readonly Dictionary<string, BodyMedicationRule> medicationIndex = new(StringComparer.Ordinal);
        private readonly Dictionary<string, BodyPathogenRule> pathogenIndex = new(StringComparer.Ordinal);
        private readonly Dictionary<string, BodyVaccineRule> vaccineIndex = new(StringComparer.Ordinal);
        public BodyHealthProfile(BodySubstanceRule[] substances = null, BodyMedicationRule[] medications = null,
            BodyPathogenRule[] pathogens = null, BodyVaccineRule[] vaccines = null, string immuneCapacity = null,
            BodyPregnancyComplicationRule[] complications = null)
        {
            Substances = HealthDefinitionValidation.Copy(substances); Medications = HealthDefinitionValidation.Copy(medications);
            Pathogens = HealthDefinitionValidation.Copy(pathogens); Vaccines = HealthDefinitionValidation.Copy(vaccines);
            ImmuneCapacity = immuneCapacity;
            Complications = HealthDefinitionValidation.Copy(complications);
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var rule in Substances)
                if (rule == null || !ids.Add(rule.Id)) throw new ArgumentException("Repeated substance.");
            var medicationIds = new HashSet<string>(StringComparer.Ordinal);
            var oralItems = new HashSet<string>(StringComparer.Ordinal);
            foreach (var rule in Medications)
            {
                if (rule == null || !medicationIds.Add(rule.Id) || rule.Oral && !oralItems.Add(rule.Item))
                    throw new ArgumentException("Repeated medication or oral item.");
                foreach (var dose in rule.Doses)
                    if (!ids.Contains(dose.Substance)) throw new ArgumentException("Unregistered substance in " + rule.Id);
            }
            ids.Clear();
            foreach (var rule in Pathogens)
                if (rule == null || !ids.Add(rule.Illness)) throw new ArgumentException("Repeated pathogen.");
            var vaccineIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var rule in Vaccines)
                if (rule == null || !vaccineIds.Add(rule.Id) || !ids.Contains(rule.Pathogen)) throw new ArgumentException("Invalid vaccine pathogen.");
            foreach (var rule in Substances) substanceIndex.Add(rule.Id, rule);
            foreach (var rule in Medications) medicationIndex.Add(rule.Id, rule);
            foreach (var rule in Pathogens) pathogenIndex.Add(rule.Illness, rule);
            foreach (var rule in Vaccines) vaccineIndex.Add(rule.Id, rule);
            ids.Clear();
            foreach (var rule in Complications)
                if (rule == null || !ids.Add(rule.Id)) throw new ArgumentException("Missing or repeated pregnancy complication.");
        }
        internal void Validate(BodyPlan plan)
        {
            if (ImmuneCapacity != null && plan.FindCapacity(ImmuneCapacity) < 0) throw new ArgumentException("Missing immune capacity on " + plan.Id);
            foreach (var rule in Substances)
            {
                ValidateEffects(plan, rule.Active); ValidateEffects(plan, rule.Withdrawal); ValidateEffects(plan, rule.Toxicity);
            }
            foreach (var rule in Pathogens)
                if (!Array.Exists(plan.Illnesses, illness => illness.Id == rule.Illness && illness.Contact))
                    throw new ArgumentException("Missing contact illness on " + plan.Id + ": " + rule.Illness);
            foreach (var rule in Complications) rule.Validate(plan);
        }
        private static void ValidateEffects(BodyPlan plan, BodyCapacityEffect[] effects)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var effect in effects)
                if (plan.FindCapacity(effect.Capacity) < 0 || !seen.Add(effect.Capacity)) throw new ArgumentException("Invalid health effect on " + plan.Id);
        }
        internal BodySubstanceRule Substance(string id) => id != null && substanceIndex.TryGetValue(id, out var value) ? value : null;
        internal BodyMedicationRule Medication(string id) => id != null && medicationIndex.TryGetValue(id, out var value) ? value : null;
        internal BodyPathogenRule Pathogen(string id) => id != null && pathogenIndex.TryGetValue(id, out var value) ? value : null;
        internal BodyVaccineRule Vaccine(string id) => id != null && vaccineIndex.TryGetValue(id, out var value) ? value : null;
    }

    internal static class HealthDefinitionValidation
    {
        internal static void Key(string id, string label)
        { if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(label)) throw new ArgumentException("Missing health definition identity."); }
        internal static void Positive(params double[] values)
        { foreach (double value in values) if (!double.IsFinite(value) || value <= 0) throw new ArgumentOutOfRangeException(nameof(values)); }
        internal static void Nonnegative(params double[] values)
        { foreach (double value in values) if (!double.IsFinite(value) || value < 0) throw new ArgumentOutOfRangeException(nameof(values)); }
        internal static T[] Copy<T>(T[] values) => values == null ? Array.Empty<T>() : (T[])values.Clone();
    }
}
