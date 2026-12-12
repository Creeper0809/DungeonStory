using DungeonStory.World.Equipment;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Equipment/Features/Thermal")]
    public sealed class EquipmentThermalFeatureSO : EquipmentFeatureSO
    {
        [SerializeField, Min(0)] private float warmth;
        public override EquipmentFeature Compile() => EquipmentFeatures.Thermal(warmth);
    }
}
