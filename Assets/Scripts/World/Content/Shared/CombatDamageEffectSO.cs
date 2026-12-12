using System;
using DungeonStory.World.Combat;
using UnityEngine;
namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName="DungeonStory/World/Combat/Damage effect")]
    public sealed class CombatDamageEffectSO : CombatEffectSO
    {
        [SerializeField] private Amount amount;
        [SerializeField] private double penetration;
        [SerializeField] private WeaponDamageKind kind;
        [SerializeField] private bool nonlethal;
        public override CombatEffectDefinition Compile(Func<CombatStatusSO,string> resolveStatus, Func<WorldTagSO,string> resolveTag, Func<EnvironmentChannelSO,string> resolveChannel)
        {
            return CombatEffectDefinition.Damage(amount.Compile(),penetration,kind,nonlethal);
        }
    }
}
