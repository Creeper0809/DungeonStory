using System;
using DungeonStory.World.Combat;
using UnityEngine;
namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName="DungeonStory/World/Combat/Emission effect")]
    public sealed class CombatEmissionEffectSO : CombatEffectSO
    {
        [SerializeField] private Amount amount;
        [SerializeField] private EnvironmentChannelSO channel;
        public override CombatEffectDefinition Compile(Func<CombatStatusSO,string> resolveStatus, Func<WorldTagSO,string> resolveTag, Func<EnvironmentChannelSO,string> resolveChannel)
        {
            if(resolveChannel==null)throw new ArgumentNullException(nameof(resolveChannel));
            if(channel==null)throw new ArgumentException("Missing emission channel on "+name);
            return CombatEffectDefinition.Emit(resolveChannel(channel),amount.Compile());
        }
    }
}
