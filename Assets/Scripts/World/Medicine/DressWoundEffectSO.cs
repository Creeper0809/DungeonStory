using System;
using DungeonStory.World.Medicine;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Health/Effects/Dress Wound")]
    public sealed class DressWoundEffectSO : SurgeryEffectSO
    {
        [SerializeField] private WorldItemSO dressing;
        [SerializeField, Range(.001f,1)] private double bloodLossRelief = .08;

        internal override MedicalEffect Compile(Func<WorldItemSO, string> requireItem, Predicate<BodyImplantSO> supports, out string material, Func<WorldItemSO, string> requireIndividual = null)
        {
            if (!dressing) throw new ArgumentException("Missing dressing material on " + name);
            material = requireItem(dressing);
            return new DressWoundEffect(bloodLossRelief);
        }
    }

}
