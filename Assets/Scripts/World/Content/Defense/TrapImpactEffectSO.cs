using DungeonStory.World.Combat;
using DungeonStory.World.Industry;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Defense/Trap Effects/Impact")]
    public sealed class TrapImpactEffectSO : TrapEffectSO
    {
        [SerializeField] private WeaponDamageKind damageKind = WeaponDamageKind.Blunt;
        [SerializeField, Min(0)] private double damage = 10, penetration = 1;
        [Tooltip("Dimensionless mechanical output budget consumed by one input unit.")]
        [SerializeField, Min(0)] private double outputCostPerUnit = 1;
        public override TrapEffectDefinition Compile() => TrapEffectDefinition.Impact(
            new WeaponVerb(WeaponAttackKind.Melee, damageKind, damage, penetration, 1, 0), outputCostPerUnit);
    }
}
