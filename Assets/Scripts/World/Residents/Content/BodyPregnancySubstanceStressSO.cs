using System;
using System.Collections.Generic;
using DungeonStory.World.Residents;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Health/Pregnancy Stress/Substance")]
    public sealed class BodyPregnancySubstanceStressSO : BodyPregnancyStressSO
    {
        [SerializeField] private BodySubstanceSO substance;
        [SerializeField, Min(.000001f)] private double threshold = 1;
        internal override BodyPregnancyStress Compile(Dictionary<BodyCapacitySO, int> columns,
            HashSet<WoundIllnessSO> illnesses, HashSet<BodySubstanceSO> substances)
        {
            if (!substance || !substances.Contains(substance)) throw new ArgumentException("Pregnancy stress substance must be registered in the health profile: " + name);
            return new PregnancySubstanceStress(substance.Id, threshold);
        }
    }
}
