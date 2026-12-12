using System;
using DungeonStory.World.Residents;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Health/Medication Conditions/Withdrawal")]
    public sealed class MedicationWithdrawalConditionSO : MedicationConditionSO
    {
        [SerializeField] private BodySubstanceSO substance;
        [SerializeField, Range(.001f, 1)] private double atLeast = .2;
        internal override BodyMedicationCondition Compile() => substance ? new MedicationWithdrawalCondition(substance.Id, atLeast) :
            throw new ArgumentException("Missing medication withdrawal substance on " + name);
    }
}
