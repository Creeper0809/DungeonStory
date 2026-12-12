using System;

namespace DungeonStory.World.Medicine
{
    public sealed class MedicalStage
    {
        public string Label { get; }
        public string RequiredItemId { get; }
        public int RequiredItemCount { get; }
        public double Seconds { get; }
        public string IndividualInput => Effect.IndividualInput;
        public string IndividualOutput => Effect.IndividualOutput;
        internal string TissueImplant => Effect.TissueImplant;
        internal double BaseSuccess { get; }
        internal MedicalEffect Effect { get; }

        internal MedicalStage(string label, string material, int materialCount, double seconds, double baseSuccess, MedicalEffect effect)
        {
            if (string.IsNullOrWhiteSpace(label) || !double.IsFinite(seconds) || seconds <= 0 ||
                !double.IsFinite(baseSuccess) || baseSuccess <= 0 || baseSuccess > 1 || effect == null || materialCount <= 0 ||
                material != null && string.IsNullOrWhiteSpace(material))
                throw new ArgumentException("Invalid medical stage: " + label);
            if (material != null && (effect.IndividualInput != null || effect.IndividualOutput != null))
                throw new ArgumentException("Prepare counted surgical supplies in a separate stage before exchanging tissue.");
            Label = label; RequiredItemId = material; RequiredItemCount = material == null ? 0 : materialCount;
            Seconds = seconds; BaseSuccess = baseSuccess; Effect = effect;
        }
    }
}
