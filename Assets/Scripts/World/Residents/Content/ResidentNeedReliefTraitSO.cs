using DungeonStory.World.Residents;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Residents/Trait Effects/Need Relief")]
    public sealed class ResidentNeedReliefTraitSO : ResidentNeedScaleSO
    {
        internal override string RateLabel => "회복량";
        internal override ResidentTraitEffect CreateEffect(int slot, double multiplier) => new ReliefScale(slot, multiplier);

        internal sealed class ReliefScale : ResidentTraitEffect
        {
            private readonly int slot;
            private readonly double multiplier;
            internal ReliefScale(int slot, double multiplier) { this.slot = slot; this.multiplier = multiplier; }
            internal override void Apply(ResidentTraitModifiers modifiers) => modifiers.ScaleRelief(slot, multiplier);
            internal override void ApplyLive(ResidentTraitLiveDelta delta) => delta.ScaleRelief(slot, multiplier);
        }
    }
}
