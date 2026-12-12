using System;
using System.Collections.Generic;
using DungeonStory.World.Residents;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Health/Illness Triggers/Clinical Condition")]
    public sealed class ClinicalConditionTriggerSO : IllnessTriggerSO
    {
        [SerializeField, Min(.01f)] private double recoveryWork = 600;
        internal override WoundIllnessRule Bind(string id, string label, string capacity, double factor,
            string recoveryFormula, Predicate<EnvironmentChannelSO> registeredGas) =>
            WoundIllnessRule.FromCondition(id, label, capacity, recoveryWork, factor, recoveryFormula);
    }
}
