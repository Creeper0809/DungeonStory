using System;
using DungeonStory.World.Residents;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Health/Illness Triggers/Gas Exposure")]
    public sealed class GasExposureTriggerSO : IllnessTriggerSO
    {
        [SerializeField] private EnvironmentChannelSO gasChannel;
        [SerializeField, Min(.01f)] private float doseThreshold = 40, clearancePerSecond = 1;

        internal override WoundIllnessRule Bind(string id, string label, string capacity, double factor,
            string recoveryFormula, Predicate<EnvironmentChannelSO> registeredGas)
        {
            if (!gasChannel || registeredGas == null || !registeredGas(gasChannel))
                throw new ArgumentException($"Illness '{id}' uses gas trigger '{name}' with a missing or unregistered gas channel.");
            return WoundIllnessRule.FromGas(id, label, capacity, gasChannel.Id, doseThreshold,
                clearancePerSecond, factor, recoveryFormula);
        }
    }
}
