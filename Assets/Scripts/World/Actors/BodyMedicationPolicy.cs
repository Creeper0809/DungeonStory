using System;
using System.Collections.Generic;

namespace DungeonStory.World.Residents
{
    public abstract class BodyMedicationCondition
    {
        internal abstract bool Matches(ResidentBody body);
    }

    public sealed class MedicationIllnessCondition : BodyMedicationCondition
    {
        private readonly string illness;
        public MedicationIllnessCondition(string illness)
        { HealthDefinitionValidation.Key(illness, illness); this.illness = illness; }
        internal override bool Matches(ResidentBody body) => body.HasActiveIllness(illness);
    }

    public sealed class MedicationWithdrawalCondition : BodyMedicationCondition
    {
        private readonly string substance;
        private readonly double atLeast;
        public MedicationWithdrawalCondition(string substance, double atLeast)
        {
            HealthDefinitionValidation.Key(substance, substance);
            if (!(atLeast > 0 && atLeast <= 1)) throw new ArgumentOutOfRangeException(nameof(atLeast));
            this.substance = substance; this.atLeast = atLeast;
        }
        internal override bool Matches(ResidentBody body) => body.SubstanceWithdrawal(substance) >= atLeast;
    }

    public sealed class BodyMedicationPolicy
    {
        public string Medication { get; }
        public string Item { get; }
        internal double Interval { get; }
        internal double MaximumBurden { get; }
        private readonly BodyMedicationCondition[] conditions;
        public BodyMedicationPolicy(string medication, string item, double minimumIntervalSeconds, double maximumBodyBurden,
            BodyMedicationCondition[] anyOf)
        {
            HealthDefinitionValidation.Key(medication, medication); HealthDefinitionValidation.Key(item, item);
            HealthDefinitionValidation.Nonnegative(minimumIntervalSeconds);
            if (!(maximumBodyBurden > 0 && maximumBodyBurden <= 1) || anyOf == null || anyOf.Length == 0)
                throw new ArgumentException("Automatic medication requires a burden ceiling and at least one need condition.");
            conditions = (BodyMedicationCondition[])anyOf.Clone();
            foreach (var condition in conditions) if (condition == null) throw new ArgumentException("Missing medication condition.");
            Medication = medication; Item = item; Interval = minimumIntervalSeconds; MaximumBurden = maximumBodyBurden;
        }
        internal bool Needed(ResidentBody body)
        { foreach (var condition in conditions) if (condition.Matches(body)) return true; return false; }
    }

    [Serializable] public sealed class SavedMedicationAdministration
    {
        public string medication;
        public double elapsedSeconds;
    }

    internal sealed partial class ResidentBody
    {
        private Dictionary<string, double> medicationTimes;
        internal bool HasMedicationHistory => medicationTimes?.Count > 0;
        internal double SubstanceWithdrawal(string id) => substances?.Withdrawal(id) ?? 0;
        private void RecordMedicationAdministration(string medication)
        { (medicationTimes ??= new Dictionary<string, double>(StringComparer.Ordinal))[medication] = ageClock.Seconds; }
        internal bool CanAutomaticallyTakeMedication(BodyMedicationPolicy policy)
        {
            var rule = Plan.Health?.Medication(policy?.Medication);
            if (rule == null || !rule.Oral || rule.Item != policy.Item || !CanAdminister(rule.Id) || !policy.Needed(this)) return false;
            if (medicationTimes != null && medicationTimes.TryGetValue(rule.Id, out double at) && ageClock.Seconds - at < policy.Interval) return false;
            foreach (var dose in rule.Doses)
                if ((substances?.Amount(dose.Substance) ?? 0) + dose.Amount > Plan.Health.Substance(dose.Substance).ToxicDose * policy.MaximumBurden) return false;
            return true;
        }
        private SavedMedicationAdministration[] CaptureMedicationHistory()
        {
            if (!HasMedicationHistory) return null;
            var rows = new SavedMedicationAdministration[medicationTimes.Count]; int i = 0;
            foreach (var row in medicationTimes)
                rows[i++] = new SavedMedicationAdministration { medication = row.Key, elapsedSeconds = Math.Max(0, ageClock.Seconds - row.Value) };
            return rows;
        }
        private void RestoreMedicationHistory(SavedMedicationAdministration[] rows)
        {
            if (rows == null || rows.Length == 0) return;
            medicationTimes = new Dictionary<string, double>(StringComparer.Ordinal);
            foreach (var row in rows)
            {
                if (row == null || Plan.Health?.Medication(row.medication) == null || !double.IsFinite(row.elapsedSeconds) || row.elapsedSeconds < 0 ||
                    !medicationTimes.TryAdd(row.medication, ageClock.Seconds - row.elapsedSeconds))
                    throw new ArgumentException("Invalid medication administration history: " + row?.medication);
            }
        }
    }

    public sealed partial class ActorPopulation
    {
        public bool CanAutomaticallyTakeMedication(string actor, BodyMedicationPolicy policy) =>
            policy != null && TryFindParticipant(actor, out var target) && target.Body?.CanAutomaticallyTakeMedication(policy) == true;
    }
}
