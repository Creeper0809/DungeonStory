using DungeonStory.World.Equipment;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Equipment/Features/Fire Protection")]
    public sealed class EquipmentFireProtectionSO : EquipmentFeatureSO
    {
        [SerializeField, Range(0, 1)] private float resistance;
        public override EquipmentFeature Compile() => EquipmentFeatures.FireProtection(resistance);
    }
}
