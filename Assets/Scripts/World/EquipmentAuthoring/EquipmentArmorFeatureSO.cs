using DungeonStory.World.Equipment;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Equipment/Features/Armor")]
    public sealed class EquipmentArmorFeatureSO : EquipmentFeatureSO
    {
        [SerializeField, Range(0, 1)] private float resistance;
        [SerializeField, Min(0)] private float impactWear;
        public override EquipmentFeature Compile() => EquipmentFeatures.Armor(resistance, impactWear);
    }
}
