using System;
using DungeonStory.World.Medicine;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Health/Effects/Delivery")]
    public sealed class DeliveryEffectSO : SurgeryEffectSO
    {
        internal override MedicalEffect Compile(Func<WorldItemSO, string> requireItem, Predicate<BodyImplantSO> supports, out string material, Func<WorldItemSO, string> requireIndividual = null)
        {
            material = null;
            return new DeliveryEffect();
        }
    }
}
