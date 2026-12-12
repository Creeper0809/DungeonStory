using System;
using DungeonStory.World.Medicine;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Health/Effects/Pregnancy Stabilization")]
    public sealed class PregnancyStabilizationEffectSO : SurgeryEffectSO
    {
        [SerializeField] private WorldItemSO medicalSupply;
        [SerializeField, Range(.001f, 1)] private double relief = .25;
        internal override MedicalEffect Compile(Func<WorldItemSO, string> requireItem, Predicate<BodyImplantSO> supports, out string material, Func<WorldItemSO, string> requireIndividual = null)
        {
            if (!medicalSupply) throw new ArgumentException("Missing pregnancy stabilization supply on " + name);
            material = requireItem(medicalSupply);
            return new PregnancyStabilizationEffect(relief);
        }
    }
}
