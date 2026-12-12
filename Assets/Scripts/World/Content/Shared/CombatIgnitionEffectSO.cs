using System;
using DungeonStory.World.Combat;
using UnityEngine;
namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName="DungeonStory/World/Combat/Effects/Ignite flammables")]
    public sealed class CombatIgnitionEffectSO : CombatEffectSO
    {
        [SerializeField] private Amount amount;
        public override CombatEffectDefinition Compile(Func<CombatStatusSO,string> resolveStatus,Func<WorldTagSO,string> resolveTag,Func<EnvironmentChannelSO,string> resolveChannel)
            =>CombatEffectDefinition.Ignite(amount.Compile());
    }
}
