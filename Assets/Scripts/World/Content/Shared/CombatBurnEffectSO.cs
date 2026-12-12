using System;
using DungeonStory.World.Combat;
using UnityEngine;
namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName="DungeonStory/World/Combat/Effects/Burn")]
    public sealed class CombatBurnEffectSO : CombatEffectSO
    {
        [SerializeField, Min(0)] private double constant, perEvent = 1, perConsumed;
        [SerializeField, Min(.01f)] private double seconds = 3;
        public override CombatEffectDefinition Compile(Func<CombatStatusSO,string> resolveStatus, Func<WorldTagSO,string> resolveTag, Func<EnvironmentChannelSO,string> resolveChannel) => CombatEffectDefinition.Burn(new(constant, perEvent, perConsumed), seconds);
    }
}
