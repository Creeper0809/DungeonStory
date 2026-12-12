using System;
using DungeonStory.World.Environment;
using DungeonStory.World.Residents;
using UnityEngine;
using UnityEngine.Serialization;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Residents/Conditions/High Environmental Exposure")]
    public class ResidentHighExposureSO : ResidentHazardSO
    {
        [SerializeField] private EnvironmentChannelSO channel;
        [FormerlySerializedAs("enterConcentration"), SerializeField] private float dangerAt = 10;
        [FormerlySerializedAs("clearConcentration"), SerializeField] private float safeAt = 3;

        internal override ResidentHazard Compile(Func<EnvironmentChannelSO, EnvironmentChannelDefinition> findChannel)
        {
            var definition = findChannel(channel);
            if (definition == null || definition.Scope == EnvironmentChannelScope.Input)
                throw new ArgumentException($"Missing or unreadable exposure channel on {name}.");
            if (!(definition.Minimum <= safeAt && safeAt < dangerAt && dangerAt <= definition.Maximum))
                throw new ArgumentException($"Invalid exposure thresholds for {definition.Name} on {name}.");
            return new HighEnvironmentalExposure(channel.Id, dangerAt, safeAt);
        }
    }
}
