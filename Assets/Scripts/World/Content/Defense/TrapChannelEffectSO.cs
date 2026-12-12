using System;
using DungeonStory.World.Industry;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Defense/Trap Effects/Environment Channel")]
    public sealed class TrapChannelEffectSO : TrapEffectSO
    {
        [SerializeField] private EnvironmentChannelSO channel;
        [SerializeField, Min(0)] private double amountPerUnit = 1;
        [Tooltip("Dimensionless mechanical output budget consumed by one input unit.")]
        [SerializeField, Min(0)] private double outputCostPerUnit = 1;
        public override TrapEffectDefinition Compile() => channel != null
            ? TrapEffectDefinition.Channel(channel.Id, amountPerUnit, outputCostPerUnit) : throw new ArgumentException("Missing trap environment channel: " + name);
    }
}
