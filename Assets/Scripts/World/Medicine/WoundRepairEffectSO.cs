using System;
using DungeonStory.World.Medicine;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Health/Effects/Repair Wound")]
    public sealed class WoundRepairEffectSO : SurgeryEffectSO
    {
        [SerializeField, Min(.01f)] private double repairedHealth = 8;
        [SerializeField] private WorldItemSO dressing;
        internal override MedicalEffect Compile(Func<WorldItemSO, string> requireItem, Predicate<BodyImplantSO> supports, out string material, Func<WorldItemSO, string> requireIndividual = null)
        {
            material = dressing ? requireItem(dressing) : null;
            return new WoundRepairEffect(repairedHealth);
        }
    }
}
