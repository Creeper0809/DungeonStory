using System;
using System.Collections.Generic;
using DungeonStory.World.Residents;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Health/Pregnancy Stress/Illness")]
    public sealed class BodyPregnancyIllnessStressSO : BodyPregnancyStressSO
    {
        [SerializeField] private WoundIllnessSO illness;
        [SerializeField, Range(.001f, 1)] private double severity = .5;
        internal override BodyPregnancyStress Compile(Dictionary<BodyCapacitySO, int> columns,
            HashSet<WoundIllnessSO> illnesses, HashSet<BodySubstanceSO> substances)
        {
            if (!illness || !illnesses.Contains(illness)) throw new ArgumentException("Pregnancy stress illness must be registered in the body plan: " + name);
            return new PregnancyIllnessStress(illness.Id, severity);
        }
    }
}
