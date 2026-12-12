using DungeonStory.World.Equipment;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Equipment/Features/Armor ratings")]
    public sealed class EquipmentArmorRatingSO : EquipmentFeatureSO
    {
        [SerializeField, Min(0)] private double slash, pierce, blunt;
        [SerializeField, Min(.001f)] private double durability = 100;
        public override EquipmentFeature Compile() => EquipmentFeatures.RatedArmor(slash, pierce, blunt, durability);
    }
}
