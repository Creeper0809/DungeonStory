using System;
using DungeonStory.World.Combat;
using UnityEngine;
namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName="DungeonStory/World/Combat/Effects/Blood loss")]
    public sealed class CombatBloodLossEffectSO : CombatEffectSO
    {
        [SerializeField, Min(0)] private double constant, perEvent, perConsumed;
        public override CombatEffectDefinition Compile(Func<CombatStatusSO,string> resolveStatus, Func<WorldTagSO,string> resolveTag, Func<EnvironmentChannelSO,string> resolveChannel) => CombatEffectDefinition.Bleed(new(constant, perEvent, perConsumed));
    }
}
