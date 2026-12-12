using DungeonStory.World.Industry;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Defense/Trap Effects/Heat")]
    public sealed class TrapHeatEffectSO : TrapEffectSO
    {
        [SerializeField, Min(0)] private double amountPerUnit = 1;
        [Tooltip("Dimensionless mechanical output budget consumed by one input unit.")]
        [SerializeField, Min(0)] private double outputCostPerUnit = 1;
        public override TrapEffectDefinition Compile() => TrapEffectDefinition.Heat(amountPerUnit, outputCostPerUnit);
    }
}
