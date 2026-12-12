using System;
using DungeonStory.World.Medicine;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Health/Effects/Substance Care")]
    public sealed class SubstanceCareEffectSO : SurgeryEffectSO
    {
        [SerializeField] private BodySubstanceSO substance;
        [SerializeField] private WorldItemSO medicalSupply;
        [SerializeField, Min(0)] private double amountReduction;
        [SerializeField, Min(0)] private double dependenceReduction;
        internal override MedicalEffect Compile(Func<WorldItemSO, string> requireItem, Predicate<BodyImplantSO> supports,
            out string material, Func<WorldItemSO, string> requireIndividual = null)
        {
            if (!substance || !medicalSupply) throw new ArgumentException("Missing substance or care supply on " + name);
            material = requireItem(medicalSupply);
            return new SubstanceCareEffect(substance.Id, amountReduction, dependenceReduction);
        }
    }
}
