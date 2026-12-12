using DungeonStory.World.Combat;
using DungeonStory.World.Industry;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Defense/Trap Effects/Status")]
    public sealed class TrapStatusEffectSO : TrapEffectSO
    {
        [SerializeField] private AmmunitionEffects status = AmmunitionEffects.Tranquilized;
        [SerializeField, Min(0)] private double potencyPerUnit = 1, durationSeconds = 1;
        [Tooltip("Dimensionless mechanical output budget consumed by one input unit.")]
        [SerializeField, Min(0)] private double outputCostPerUnit = 1;
        public override TrapEffectDefinition Compile() => TrapEffectDefinition.Status(status, potencyPerUnit, durationSeconds, outputCostPerUnit);
    }
}
