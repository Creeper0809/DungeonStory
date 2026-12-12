using System;
using DungeonStory.World.Combat;
using UnityEngine;
namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName="DungeonStory/World/Combat/Environment condition")]
    public sealed class CombatEnvironmentConditionSO : CombatConditionSO
    {
        [SerializeField] private EnvironmentChannelSO channel;
        [SerializeField] private double minimum, maximum = 1;
        public override CombatCondition Compile(Func<CombatStatusSO,string> resolveStatus, Func<WorldTagSO,string> resolveTag, Func<EnvironmentChannelSO,string> resolveChannel) => channel
            ? CombatCondition.Environment(resolveChannel(channel), minimum, maximum)
            : throw new ArgumentException("Missing environment condition channel on " + name);
    }
}
