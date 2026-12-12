using System;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Health/Effects/Surgical Preparation")]
    public sealed class SurgicalPreparationEffectSO : SurgeryEffectSO
    {
        [SerializeField] private WorldItemSO dressing;
        internal override Medicine.MedicalEffect Compile(Func<WorldItemSO, string> requireItem, Predicate<BodyImplantSO> supports, out string material, Func<WorldItemSO, string> requireIndividual = null)
        {
            material = requireItem(dressing);
            return new Medicine.SurgicalPreparationEffect();
        }
    }
}
