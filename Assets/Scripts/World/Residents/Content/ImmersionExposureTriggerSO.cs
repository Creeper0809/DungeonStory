using System;
using DungeonStory.World.Residents;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Health/Illness Triggers/Immersion Exposure")]
    public sealed class ImmersionExposureTriggerSO : IllnessTriggerSO
    {
        [SerializeField, Min(.01f)] private float breathingHeight = .85f;
        [SerializeField, Min(.01f)] private float breathHoldSeconds = 30;
        [SerializeField, Min(.01f)] private float clearancePerSecond = 1;
        internal override WoundIllnessRule Bind(string id, string label, string capacity, double factor,
            string recoveryFormula, Predicate<EnvironmentChannelSO> registeredGas) =>
            WoundIllnessRule.FromImmersion(id, label, capacity, breathingHeight, breathHoldSeconds,
                clearancePerSecond, factor, recoveryFormula);
    }
}
