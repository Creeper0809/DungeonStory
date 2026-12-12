using System;
using DungeonStory.World.Combat;
using UnityEngine;
namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName="DungeonStory/World/Combat/Effects/Freeze wet surface")]
    public sealed class CombatSurfaceFreezeEffectSO:CombatEffectSO
    {
        [Tooltip("Maximum existing surface water units changed into ice. Dry surfaces produce no ice.")]
        [SerializeField] private Amount amount;
        public override CombatEffectDefinition Compile(Func<CombatStatusSO,string> resolveStatus,Func<WorldTagSO,string> resolveTag,Func<EnvironmentChannelSO,string> resolveChannel)
            =>CombatEffectDefinition.FreezeSurface(amount.Compile());
    }
}
