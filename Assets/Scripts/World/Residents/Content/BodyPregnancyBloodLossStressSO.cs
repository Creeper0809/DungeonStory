using System;
using System.Collections.Generic;
using DungeonStory.World.Residents;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Health/Pregnancy Stress/BloodLoss")]
    public sealed class BodyPregnancyBloodLossStressSO : BodyPregnancyStressSO
    {
        [SerializeField, Range(.001f, 1)] private double threshold = .2;
        internal override BodyPregnancyStress Compile(Dictionary<BodyCapacitySO, int> columns,
            HashSet<WoundIllnessSO> illnesses, HashSet<BodySubstanceSO> substances)
        {
            return new PregnancyBloodLossStress(threshold);
        }
    }
}
