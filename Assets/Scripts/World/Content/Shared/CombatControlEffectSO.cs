using System;
using DungeonStory.World.Combat;
using UnityEngine;
namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName="DungeonStory/World/Combat/Control effect")]
    public sealed class CombatControlEffectSO : CombatEffectSO
    {
        [SerializeField] private Amount amount;
        [SerializeField] private CombatControl control;
        public override CombatEffectDefinition Compile(Func<CombatStatusSO,string> resolveStatus, Func<WorldTagSO,string> resolveTag, Func<EnvironmentChannelSO,string> resolveChannel)
        {
            return CombatEffectDefinition.Control(control,amount.Compile());
        }
    }
}
