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
        [SerializeField] private bool radialFromOrigin;
        public override CombatEffectDefinition Compile(Func<CombatStatusSO,string> resolveStatus, Func<WorldTagSO,string> resolveTag, Func<EnvironmentChannelSO,string> resolveChannel)
        {
            var mode = radialFromOrigin
                ? CombatDisplacementMode.RadialFromOrigin
                : (eventDirection ? CombatDisplacementMode.EventDirection : CombatDisplacementMode.Fixed);
            return CombatEffectDefinition.Displace(amount.Compile(),x,y,mode);
        }
    }
}
