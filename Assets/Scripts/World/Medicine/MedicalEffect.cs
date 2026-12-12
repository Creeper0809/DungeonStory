using System;
using DungeonStory.World.Residents;

namespace DungeonStory.World.Medicine
{
    // At a procedure's outcome the effect can change only the selected patient's selected slot.
    internal readonly struct MedicalTarget
    {
        private readonly ActorPopulation actors;
        private readonly string patient, slot;
        private readonly MedicalTissueExchange tissue;

        internal MedicalTarget(ActorPopulation actors, string patient, string slot, MedicalTissueExchange exchange = null)
        { this.actors = actors; this.patient = patient; this.slot = slot; tissue = exchange; }

        internal bool HasSite => actors.Bodies.TryReadPart(patient, slot, out _);
        internal bool CanExtract(string implant) => tissue != null ? tissue.Matches(actors, patient, slot, implant, true) && tissue.CanApply :
            actors.TryReadTissue(patient, slot, out var material) && material.Implant == implant;
        internal bool CanImplant(string implant) => tissue != null && tissue.Matches(actors, patient, slot, implant, false) && tissue.CanApply;
        internal bool TryExchangeTissue() => tissue?.TryApply() == true;

        private bool IsWholeBodySite => actors.Bodies.TryReadPart(patient, slot, out var part) && part.ParentId == null && !part.Missing;
        internal bool CanContracept => IsWholeBodySite && actors.CanContracept(patient);
        internal bool TryContracept() => IsWholeBodySite && actors.TryContracept(patient);
        internal bool CanDeliver => IsWholeBodySite && actors.CanDeliver(patient);
        internal bool TryDeliver() => IsWholeBodySite && actors.TryDeliver(patient);

        internal bool CanAdministerMedication(string medication) => IsWholeBodySite && actors.CanAdministerMedication(patient, medication);
        internal bool TryAdministerMedication(string medication) => IsWholeBodySite && actors.TryAdministerMedication(patient, medication);
        internal bool CanTreatSubstance(string substance, double amountReduction, double dependenceReduction) =>
            IsWholeBodySite && actors.CanTreatSubstance(patient, substance, amountReduction, dependenceReduction);
        internal bool TryTreatSubstance(string substance, double amountReduction, double dependenceReduction) =>
            IsWholeBodySite && actors.TryTreatSubstance(patient, substance, amountReduction, dependenceReduction);
        internal bool CanVaccinate(string vaccine) => IsWholeBodySite && actors.CanVaccinate(patient, vaccine);
        internal bool TryVaccinate(string vaccine) => IsWholeBodySite && actors.TryVaccinate(patient, vaccine);

        internal bool CanStabilizePregnancy => IsWholeBodySite && actors.CanStabilizePregnancy(patient);
        internal bool TryStabilizePregnancy(double relief) => IsWholeBodySite && actors.TryStabilizePregnancy(patient, relief);

        internal bool CanCloseWound => actors.CanCloseWound(patient, slot);
        internal bool TryCloseWound(double healingBudget) => actors.TryCloseWound(patient, slot, healingBudget);
        internal bool CanDressWound => actors.CanDressWound(patient, slot);
        internal bool TryDressWound(double relief) => actors.TryDressWound(patient, slot, relief);
        internal bool CanSplint => actors.CanSplint(patient, slot);
        internal bool TrySplint() => actors.TrySplint(patient, slot);
        internal bool CanRemoveSplint => actors.CanRemoveSplint(patient, slot);
        internal bool TryRemoveSplint() => actors.TryRemoveSplint(patient, slot);
        internal bool CanRelieveExposure(string profile, double minimum, double amount) =>
            IsWholeBodySite && actors.CanRelieveImplantExposure(patient, profile, minimum, amount);
        internal bool TryRelieveExposure(string profile, double minimum, double amount) =>
            IsWholeBodySite && actors.TryRelieveImplantExposure(patient, profile, minimum, amount);
        internal bool CanRemove(string implant) => actors.CanRemoveImplant(patient, slot, implant);
        internal bool TryRemove(string implant) => actors.TryRemoveImplant(patient, slot, implant);
        internal bool CanFit(string implant) => actors.CanInstallImplant(patient, slot, implant);
        internal bool TryFit(string implant) => actors.TryInstallImplant(patient, slot, implant);
    }

    internal abstract class MedicalEffect
    {
        internal virtual string IndividualInput => null;
        internal virtual string IndividualOutput => null;
        internal virtual string TissueImplant => null;
        internal abstract bool Applicable(MedicalTarget target);
        internal abstract bool Apply(MedicalTarget target);
    }

    internal sealed class SplintEffect : MedicalEffect
    {
        private readonly bool remove;
        internal SplintEffect(bool remove) => this.remove = remove;
        internal override bool Applicable(MedicalTarget target) => remove ? target.CanRemoveSplint : target.CanSplint;
        internal override bool Apply(MedicalTarget target) => remove ? target.TryRemoveSplint() : target.TrySplint();
    }

    internal sealed class TissueSurgeryEffect : MedicalEffect
    {
        private readonly string item, implant;
        private readonly bool extraction;
        internal TissueSurgeryEffect(string item, string implant, bool extraction)
        { this.item = item; this.implant = implant; this.extraction = extraction; }
        internal override string IndividualInput => extraction ? null : item;
        internal override string IndividualOutput => extraction ? item : null;
        internal override string TissueImplant => implant;
        internal override bool Applicable(MedicalTarget target) => extraction ? target.CanExtract(implant) : target.CanImplant(implant);
        internal override bool Apply(MedicalTarget target) => target.TryExchangeTissue();
    }

    internal sealed class SurgicalPreparationEffect : MedicalEffect
    {
        internal override bool Applicable(MedicalTarget target) => target.HasSite;
        internal override bool Apply(MedicalTarget target) => target.HasSite;
    }

    internal sealed class MedicationEffect : MedicalEffect
    {
        private readonly string medication;
        internal MedicationEffect(string medication)
        {
            if (string.IsNullOrWhiteSpace(medication)) throw new ArgumentException("Missing medication identity.");
            this.medication = medication;
        }
        internal override bool Applicable(MedicalTarget target) => target.CanAdministerMedication(medication);
        internal override bool Apply(MedicalTarget target) => target.TryAdministerMedication(medication);
    }

    internal sealed class VaccinationEffect : MedicalEffect
    {
        private readonly string vaccine;
        internal VaccinationEffect(string vaccine)
        {
            if (string.IsNullOrWhiteSpace(vaccine)) throw new ArgumentException("Missing vaccine identity.");
            this.vaccine = vaccine;
        }
        internal override bool Applicable(MedicalTarget target) => target.CanVaccinate(vaccine);
        internal override bool Apply(MedicalTarget target) => target.TryVaccinate(vaccine);
    }

    internal sealed class PregnancyStabilizationEffect : MedicalEffect
    {
        private readonly double relief;
        internal PregnancyStabilizationEffect(double relief)
        {
            if (!double.IsFinite(relief) || relief <= 0 || relief > 1) throw new ArgumentOutOfRangeException(nameof(relief));
            this.relief = relief;
        }
        internal override bool Applicable(MedicalTarget target) => target.CanStabilizePregnancy;
        internal override bool Apply(MedicalTarget target) => target.TryStabilizePregnancy(relief);
    }

    internal sealed class ContraceptionEffect : MedicalEffect
    {
        internal override bool Applicable(MedicalTarget target) => target.CanContracept;
        internal override bool Apply(MedicalTarget target) => target.TryContracept();
    }

    internal sealed class DeliveryEffect : MedicalEffect
    {
        internal override bool Applicable(MedicalTarget target) => target.CanDeliver;
        internal override bool Apply(MedicalTarget target) => target.TryDeliver();
    }

    internal sealed class WoundRepairEffect : MedicalEffect
    {
        private readonly double repair;
        internal WoundRepairEffect(double repair)
        {
            if (!double.IsFinite(repair) || repair <= 0) throw new ArgumentException("Invalid wound repair amount.");
            this.repair = repair;
        }
        internal override bool Applicable(MedicalTarget target) => target.CanCloseWound;
        internal override bool Apply(MedicalTarget target) => target.TryCloseWound(repair);
    }

    internal sealed class FitImplantEffect : MedicalEffect
    {
        private readonly string implant;
        internal FitImplantEffect(string implant) => this.implant = implant;
        internal override bool Applicable(MedicalTarget target) => target.CanFit(implant);
        internal override bool Apply(MedicalTarget target) => target.TryFit(implant);
    }

    internal sealed class RelieveImplantExposureEffect : MedicalEffect
    {
        private readonly string profile;
        private readonly double minimum, amount;
        internal RelieveImplantExposureEffect(string profile, double minimum, double amount)
        {
            if (string.IsNullOrWhiteSpace(profile) || !double.IsFinite(minimum) || minimum <= 0 || !double.IsFinite(amount) || amount <= 0)
                throw new ArgumentException("Invalid implant exposure relief.");
            this.profile = profile; this.minimum = minimum; this.amount = amount;
        }
        internal override bool Applicable(MedicalTarget target) => target.CanRelieveExposure(profile, minimum, amount);
        internal override bool Apply(MedicalTarget target) => target.TryRelieveExposure(profile, minimum, amount);
    }

    internal sealed class RemoveImplantEffect : MedicalEffect
    {
        private readonly string implant;
        internal RemoveImplantEffect(string implant)
        {
            if (string.IsNullOrWhiteSpace(implant)) throw new ArgumentException("Missing implant identity.");
            this.implant = implant;
        }
        internal override bool Applicable(MedicalTarget target) => target.CanRemove(implant);
        internal override bool Apply(MedicalTarget target) => target.TryRemove(implant);
    }

    internal sealed class DressWoundEffect : MedicalEffect
    {
        private readonly double relief;
        internal DressWoundEffect(double relief)
        {
            if (!double.IsFinite(relief) || relief <= 0 || relief > 1) throw new ArgumentException("Invalid dressing relief.");
            this.relief = relief;
        }
        internal override bool Applicable(MedicalTarget target) => target.CanDressWound;
        internal override bool Apply(MedicalTarget target) => target.TryDressWound(relief);
    }
}
