using DungeonStory.World.Equipment;
using UnityEngine;
namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Equipment/Features/Wear and encumbrance")]
    public sealed class EquipmentLifecycleFeatureSO : EquipmentFeatureSO
    {
        [Tooltip("Zero: no passive wear. Combat wear still uses the actual weapon/armor hit rules.")]
        [SerializeField, Min(0)] private double lifetimeDays = 20;
        [SerializeField, Min(1)] private double daySeconds = 600;
        [SerializeField, Range(0, .9f)] private double encumbrance;
        [Tooltip("Fractional checkout/service speed reduction while this usable item is worn.")]
        [SerializeField, Range(0, .9f)] private double receptionPenalty;
        [SerializeField] private PerformanceReferenceSO sleepRecovery;
        [SerializeField, Range(0, .9f)] private double sleepPenalty;
        [SerializeField] private double heatAbove = 28;
        [SerializeField, Min(0)] private double heatPenaltyPerDegree;
        [SerializeField, Range(0, .9f)] private double maximumHeatPenalty;
        public override EquipmentFeature Compile() => EquipmentFeatures.Lifecycle(lifetimeDays * daySeconds, encumbrance,
            receptionPenalty, sleepRecovery ? sleepRecovery.Id : null, sleepPenalty, heatAbove, heatPenaltyPerDegree, maximumHeatPenalty);
    }
}
