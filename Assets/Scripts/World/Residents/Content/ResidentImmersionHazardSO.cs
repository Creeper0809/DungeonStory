using System;
using DungeonStory.World.Environment;
using DungeonStory.World.Residents;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Residents/Conditions/Immersion")]
    public sealed class ResidentImmersionHazardSO : ResidentHazardSO
    {
        [SerializeField] private EnvironmentChannelSO channel;
        [SerializeField, Range(0, 1)] private float dangerAt = .65f, safeAt = .1f;
        internal override ResidentHazard Compile(Func<EnvironmentChannelSO, EnvironmentChannelDefinition> findChannel)
        {
            if (!channel || !(safeAt >= 0 && safeAt < dangerAt && dangerAt <= 1))
                throw new ArgumentException("Missing immersion channel or invalid depth thresholds on " + name);
            var definition = findChannel(channel);
            if (definition != null && (definition.Scope == EnvironmentChannelScope.Input ||
                definition.Minimum > safeAt || definition.Maximum < dangerAt))
                throw new ArgumentException("Unreadable immersion depth channel on " + name);
            // Shared legacy catalogs may have no dynamic-liquid module. No depth channel means no immersion incident.
            return new SwimmingAwareImmersion(channel.Id, dangerAt, safeAt);
        }
    }
}
