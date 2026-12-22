using System;
using System.Collections.Generic;

namespace DungeonStory.World.Residents
{
    public readonly struct BodyInfectiousSource
    {
        public string Pathogen { get; }
        public double Emission { get; }
        public double Radius { get; }
        internal BodyInfectiousSource(BodyPathogenRule rule) { Pathogen = rule.Illness; Emission = rule.Emission; Radius = rule.Radius; }
    }

    internal sealed partial class ResidentBody
    {
        private BodySubstances substances;
        private BodyImmunity immunity;
        internal bool CanTreatSubstance(string substance, double amountReduction, double dependenceReduction) =>
            substances?.CanTreat(substance, amountReduction, dependenceReduction) == true;
        internal bool TryTreatSubstance(string substance, double amountReduction, double dependenceReduction, Action<string, string> record)
        {
            if (substances == null || !substances.Treat(substance, amountReduction, dependenceReduction, out var label)) return false;
            CapacityRevision++; UpdateVitals(); record?.Invoke(Id, label + " 약물 치료"); return true;
        }
        internal double SubstanceAmount(string id) => substances?.Amount(id) ?? 0;
        internal bool HasActiveIllness(string id)
        {
            if (illnesses != null) foreach (var illness in illnesses) if (illness.Rule.Id == id && illness.Active) return true;
            return false;
        }
        internal void MaintainClinicalIllness(string id, Action<string,string> record)
        {
            var rule = Plan.Illness(id);
            if (rule?.Condition != true || rule.Local) throw new InvalidOperationException("Missing clinical condition: " + id);
            var state = Match(rule, -1);
            if (state == null)
            {
                state = new Illness { Rule = rule, Slot = -1 };
                (illnesses ??= new()).Add(state); Activate(state, record);
            }
            state.Maintained = true;
        }
        internal void ApplyPregnancyBleeding(double amount)
        {
            if (amount <= 0) return;
            bloodLoss = Math.Min(1, bloodLoss + amount); UpdateVitals();
        }
        internal bool HasHealthState => substances?.Active == true || immunity?.Active == true || HasMedicationHistory;
        internal bool HasHealthRecovery => substances?.Active == true || immunity?.HasWork == true;
        internal double ImmuneResponse
        {
            get
            {
                double response = substances?.ImmuneResponse ?? 1;
                if (Plan.Health?.ImmuneCapacity != null) response *= Capacity(Plan.FindCapacity(Plan.Health.ImmuneCapacity));
                return Math.Max(0, response);
            }
        }
        internal bool CanAdminister(string medication)
        {
            var rule = Plan.Health?.Medication(medication);
            if (rule == null || rule.Oral && !Vitals.IsConscious) return false;
            if (substances != null) return substances.CanAdminister(rule);
            foreach (var dose in rule.Doses)
                if (dose.Amount >= Plan.Health.Substance(dose.Substance).ToxicDose) return false;
            return true;
        }
        internal bool TryAdminister(string medication, Action<string,string> record)
        {
            if (!CanAdminister(medication)) return false;
            ApplyMedication(Plan.Health.Medication(medication), 1, record);
            return true;
        }
        private void AbsorbMedication(string item, int units, Action<string,string> record)
        {
            if (Plan.Health == null) return;
            foreach (var rule in Plan.Health.Medications)
            {
                if (!rule.Oral || rule.Item != item) continue;
                ApplyMedication(rule, units, record);
                return;
            }
        }
        private void ApplyMedication(BodyMedicationRule rule, int units, Action<string,string> record)
        {
            (substances ??= new BodySubstances(Plan)).Administer(rule, units, Id, record);
            RecordMedicationAdministration(rule.Id);
            CapacityRevision++; UpdateVitals();
            record?.Invoke(Id, rule.Label + " 투여");
        }
        internal bool CanVaccinate(string vaccine)
        {
            var rule = Plan.Health?.Vaccine(vaccine);
            return rule != null && (immunity == null || immunity.CanVaccinate(rule));
        }
        internal bool TryVaccinate(string vaccine, Action<string,string> record)
        {
            if (!CanVaccinate(vaccine)) return false;
            var rule = Plan.Health.Vaccine(vaccine);
            (immunity ??= new BodyImmunity(Plan.Health)).Vaccinate(rule);
            record?.Invoke(Id, rule.Label + " 접종"); return true;
        }
        internal bool TryExposeToPathogen(string pathogen, double dose, Action<string,string> record)
        {
            if (Plan.Health?.Pathogen(pathogen) == null) return false;
            var rule = Plan.Illness(pathogen);
            if (Match(rule, -1) != null) return true;
            if (!(immunity ??= new BodyImmunity(Plan.Health)).Expose(pathogen, dose, ImmuneResponse)) return true;
            var state = new Illness { Rule = rule, Slot = -1 };
            (illnesses ??= new()).Add(state);
            if (rule.Incubation == 0) Activate(state, record);
            return true;
        }
        internal void CollectInfectiousSources(List<BodyInfectiousSource> destination)
        {
            if (illnesses == null || Plan.Health == null) return;
            foreach (var state in illnesses)
            {
                if (!state.Rule.Contact) continue;
                var pathogen = Plan.Health.Pathogen(state.Rule.Id);
                if (pathogen.Emission > 0 && (state.Active || pathogen.InfectiousDuringIncubation)) destination.Add(new BodyInfectiousSource(pathogen));
            }
        }
        internal void CollectSubstances(List<BodySubstanceSnapshot> destination) => substances?.Collect(destination);
        internal void CollectImmunity(List<BodyImmunitySnapshot> destination) => immunity?.Collect(Plan, destination);
        internal void AdvanceHealth(double seconds, Action<string,string> record)
        {
            if (substances?.Active == true)
            {
                substances.Advance(seconds, Id, record); CapacityRevision++; UpdateVitals();
            }
            if (immunity?.HasWork == true) immunity.Advance(seconds, ImmuneResponse, Id, record);
        }
        private void RestoreHealth(SavedBody saved)
        {
            RestoreMedicationHistory(saved.medicationHistory);
            if (saved.substances?.Length > 0)
            {
                substances = new BodySubstances(Plan); substances.Restore(saved.substances); CapacityRevision++;
            }
            if (saved.immunity?.Length > 0)
            {
                immunity = new BodyImmunity(Plan.Health); immunity.Restore(saved.immunity);
            }
        }
    }

    public sealed partial class ActorPopulation
    {
        public bool CanTreatSubstance(string actor, string substance, double amountReduction, double dependenceReduction) =>
            TryFindParticipant(actor, out var target) && target.Body?.CanTreatSubstance(substance, amountReduction, dependenceReduction) == true;
        public bool TryTreatSubstance(string actor, string substance, double amountReduction, double dependenceReduction)
        {
            if (!TryFindParticipant(actor, out var target) || target.Body?.TryTreatSubstance(substance, amountReduction, dependenceReduction, Bodies.RecordHealthEvent) != true) return false;
            Bodies.TrackRecovery(target.Body); return true;
        }
        public bool CanAdministerMedication(string actor, string medication) =>
            TryFindParticipant(actor, out var target) && target.Body?.CanAdminister(medication) == true;
        public bool TryAdministerMedication(string actor, string medication)
        {
            if (!TryFindParticipant(actor, out var target) || target.Body?.TryAdminister(medication, Bodies.RecordHealthEvent) != true) return false;
            Bodies.TrackRecovery(target.Body); return true;
        }
        public bool CanVaccinate(string actor, string vaccine) => TryFindParticipant(actor, out var target) && target.Body?.CanVaccinate(vaccine) == true;
        public bool TryVaccinate(string actor, string vaccine)
        {
            if (!TryFindParticipant(actor, out var target) || target.Body?.TryVaccinate(vaccine, Bodies.RecordHealthEvent) != true) return false;
            Bodies.TrackRecovery(target.Body); return true;
        }
        public bool TryExposeToPathogen(string actor, string pathogen, double dose)
        {
            if (!double.IsFinite(dose) || dose <= 0 || !TryFindParticipant(actor, out var target) ||
                target.Body?.TryExposeToPathogen(pathogen, dose, Bodies.RecordHealthEvent) != true) return false;
            Bodies.TrackRecovery(target.Body); return true;
        }
        public void CollectInfectiousSources(string actor, List<BodyInfectiousSource> destination)
        {
            if (destination == null) throw new ArgumentNullException(nameof(destination));
            if (TryFindParticipant(actor, out var target)) target.Body?.CollectInfectiousSources(destination);
        }
    }
    public sealed partial class ResidentBodySystem
    {
        public void CollectSubstances(string actor, List<BodySubstanceSnapshot> destination)
        {
            if (destination == null) throw new ArgumentNullException(nameof(destination));
            AttachmentBody(actor)?.CollectSubstances(destination);
        }
        public void CollectImmunity(string actor, List<BodyImmunitySnapshot> destination)
        {
            if (destination == null) throw new ArgumentNullException(nameof(destination));
            AttachmentBody(actor)?.CollectImmunity(destination);
        }
    }
}
