using System;
using DungeonStory.World.Combat;
using UnityEngine;
namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName="DungeonStory/World/Combat/Status effect")]
    public sealed class CombatStatusEffectSO : CombatEffectSO
    {
        [SerializeField] private Amount amount;
        [SerializeField] private CombatStatusSO status;
        public override CombatEffectDefinition Compile(Func<CombatStatusSO,string> resolveStatus, Func<WorldTagSO,string> resolveTag, Func<EnvironmentChannelSO,string> resolveChannel)
        {
            if(resolveStatus==null)throw new ArgumentNullException(nameof(resolveStatus));
            if(status==null)throw new ArgumentException("Missing effect status on "+name);
            return CombatEffectDefinition.AddStatus(resolveStatus(status),amount.Compile());
        }
    }
}
