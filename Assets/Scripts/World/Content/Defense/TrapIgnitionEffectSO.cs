using DungeonStory.World.Industry;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Defense/Trap Effects/Ignition")]
    public sealed class TrapIgnitionEffectSO : TrapEffectSO
    {
        [Tooltip("Exposure applied to registered combustible targets in the impact cell. Fire owns ignition thresholds, fuel and emissions.")]
        [SerializeField, Min(0)] private double dosePerUnit = 1;
        [Tooltip("Dimensionless mechanical output budget consumed by one input unit.")]
        [SerializeField, Min(0)] private double outputCostPerUnit = 1;
        public override TrapEffectDefinition Compile() => TrapEffectDefinition.Ignition(dosePerUnit, outputCostPerUnit);
    }
}
