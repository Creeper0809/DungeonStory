using System;
using DungeonStory.World.Residents;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Health/Medication Conditions/Active Illness")]
    public sealed class MedicationIllnessConditionSO : MedicationConditionSO
    {
        [SerializeField] private WoundIllnessSO illness;
        internal override BodyMedicationCondition Compile() => illness ? new MedicationIllnessCondition(illness.Id) :
            throw new ArgumentException("Missing medication illness condition on " + name);
    }
}
