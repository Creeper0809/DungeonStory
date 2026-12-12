using System;
using DungeonStory.World.Medicine;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Health/Effects/Remove Implant")]
    public sealed class RemoveImplantEffectSO : SurgeryEffectSO
    {
        [SerializeField] private BodyImplantSO implant;
        [SerializeField] private WorldItemSO medicalSupply;
        internal override MedicalEffect Compile(Func<WorldItemSO, string> requireItem, Predicate<BodyImplantSO> supports,
            out string material, Func<WorldItemSO, string> requireIndividual = null)
        {
            if (!implant || !supports(implant)) throw new ArgumentException("Missing registered implant on " + name);
            material = medicalSupply ? requireItem(medicalSupply) : null;
            return new RemoveImplantEffect(implant.Id);
        }
    }
}
