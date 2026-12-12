using System;
using DungeonStory.World.Combat;
using UnityEngine;
namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName="DungeonStory/World/Combat/Displacement effect")]
    public sealed class CombatDisplacementEffectSO : CombatEffectSO
    {
        [SerializeField] private Amount amount;
        [SerializeField] private double x=1, y;
        [SerializeField] private bool eventDirection=true;
        public override CombatEffectDefinition Compile(Func<CombatStatusSO,string> resolveStatus, Func<WorldTagSO,string> resolveTag, Func<EnvironmentChannelSO,string> resolveChannel)
        {
            return CombatEffectDefinition.Displace(amount.Compile(),x,y,eventDirection);
        }
    }
}
