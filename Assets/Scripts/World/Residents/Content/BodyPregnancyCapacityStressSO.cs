using System;
using System.Collections.Generic;
using DungeonStory.World.Residents;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Health/Pregnancy Stress/Capacity")]
    public sealed class BodyPregnancyCapacityStressSO : BodyPregnancyStressSO
    {
        [SerializeField] private BodyCapacitySO capacity;
        [SerializeField, Min(.000001f)] private double below = .5;
        internal override BodyPregnancyStress Compile(Dictionary<BodyCapacitySO, int> columns,
            HashSet<WoundIllnessSO> illnesses, HashSet<BodySubstanceSO> substances)
        {
            if (!capacity || !columns.ContainsKey(capacity)) throw new ArgumentException("Unsupported pregnancy stress capacity on " + name);
            return new PregnancyCapacityStress(capacity.Id, below);
        }
    }
}
