using System;

namespace DungeonStory.World.Medicine
{
    internal sealed class SubstanceCareEffect : MedicalEffect
    {
        private readonly string substance;
        private readonly double amountReduction, dependenceReduction;
        internal SubstanceCareEffect(string substance, double amountReduction, double dependenceReduction)
        {
            if (string.IsNullOrWhiteSpace(substance) || !double.IsFinite(amountReduction) || amountReduction < 0 ||
                !double.IsFinite(dependenceReduction) || dependenceReduction < 0 || amountReduction == 0 && dependenceReduction == 0)
                throw new ArgumentException("Substance care requires a defined substance and a positive finite reduction.");
            this.substance = substance; this.amountReduction = amountReduction; this.dependenceReduction = dependenceReduction;
        }
        internal override bool Applicable(MedicalTarget target) => target.CanTreatSubstance(substance, amountReduction, dependenceReduction);
        internal override bool Apply(MedicalTarget target) => target.TryTreatSubstance(substance, amountReduction, dependenceReduction);
    }
}
