using System;
using System.Collections.Generic;
using DungeonStory.World.Residents;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Residents/Body Physiology")]
    public sealed class BodyPhysiologySO : ScriptableObject
    {
        [SerializeField] private BodyCapacitySO[] vitalCapacities = Array.Empty<BodyCapacitySO>();
        [SerializeField, Range(0, 1)] private double bloodPerWound = .16;
        [SerializeField, Min(0)] private double bloodRecoveryPerSecond = .005;
        [SerializeField, Range(0, 1)] private double faint = .25, wake = .4;
        [SerializeField, Range(0, 1)] private double collapse = .45, rise = .60;
        [SerializeField, Range(0, 1)] private double walkCollapse = .1, walkRise = .3;
        [SerializeField] private BodyCapacitySO manaCapacity;
        [SerializeField, Min(0)] private double maximumMana = 100, manaRecoveryPerSecond = 1;

        internal BodyPhysiologyRule Compile(Dictionary<BodyCapacitySO, int> capacities, string plan)
        {
            if (vitalCapacities == null) throw new ArgumentException("Missing vital capacities on " + name);
            if (manaCapacity && !capacities.ContainsKey(manaCapacity)) throw new ArgumentException("Foreign mana capacity on " + name);
            var ids = new string[vitalCapacities.Length];
            for (int i = 0; i < ids.Length; i++)
                ids[i] = vitalCapacities[i] && capacities.ContainsKey(vitalCapacities[i]) ? vitalCapacities[i].Id :
                    throw new ArgumentException("Missing or foreign vital capacity " + i + " on " + name + " for " + plan);
            return new BodyPhysiologyRule(ids, bloodPerWound, bloodRecoveryPerSecond, faint, wake,
                collapse, rise, walkCollapse, walkRise, manaCapacity ? manaCapacity.Id : null, maximumMana, manaRecoveryPerSecond);
        }
    }
}
