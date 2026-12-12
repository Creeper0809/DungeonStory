using DungeonStory.World.Residents;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Residents/Trait Effects/Need Progress")]
    public sealed class ResidentNeedProgressTraitSO : ResidentNeedScaleSO
    {
        internal override string RateLabel => "변화율";
        internal override ResidentTraitEffect CreateEffect(int slot, double multiplier) => new ProgressScale(slot, multiplier);

        internal sealed class ProgressScale : ResidentTraitEffect
        {
            private readonly int slot;
            private readonly double multiplier;
            internal ProgressScale(int slot, double multiplier) { this.slot = slot; this.multiplier = multiplier; }
            internal override void Apply(ResidentTraitModifiers modifiers) => modifiers.ScaleProgress(slot, multiplier);
            internal override void ApplyLive(ResidentTraitLiveDelta delta) => delta.ScaleProgress(slot, multiplier);
        }
    }
}
