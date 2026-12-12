using System;
using DungeonStory.World.Residents;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Health/Illness Triggers/Wound")]
    public sealed class WoundTriggerSO : IllnessTriggerSO
    {
        [SerializeField, Range(.01f, 1)] private float woundFraction = .5f;
        [SerializeField, Min(0)] private float incubationSeconds = 60;
        [SerializeField, Min(.01f)] private float recoveryWork = 120;
        [SerializeField] private bool localWound;

        internal override WoundIllnessRule Bind(string id, string label, string capacity, double factor,
            string recoveryFormula, Predicate<EnvironmentChannelSO> registeredGas) =>
            new WoundIllnessRule(id, label, capacity, woundFraction, incubationSeconds, recoveryWork,
                factor, recoveryFormula, localWound);
    }
}
