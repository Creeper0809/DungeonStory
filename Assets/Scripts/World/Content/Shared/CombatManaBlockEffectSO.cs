using System;
using DungeonStory.World.Combat;
using UnityEngine;
namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName="DungeonStory/World/Combat/Effects/Block mana")]
    public sealed class CombatManaBlockEffectSO : CombatEffectSO
    {
        [SerializeField] private Amount amount;
        public override CombatEffectDefinition Compile(Func<CombatStatusSO,string> resolveStatus,Func<WorldTagSO,string> resolveTag,Func<EnvironmentChannelSO,string> resolveChannel)
            =>CombatEffectDefinition.BlockMana(amount.Compile());
    }
}
