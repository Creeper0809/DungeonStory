using DungeonStory.World.Combat;
using DungeonStory.World.Equipment;
using UnityEngine;
namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName="DungeonStory/World/Equipment/Projectile shield")]
    public sealed class EquipmentShieldSO : EquipmentFeatureSO
    {
        [SerializeField,Range(.01f,180)] private double arcDegrees=120;
        [SerializeField,Min(0)] private double minimumDistance;
        [SerializeField,Min(.01f)] private double maximumDistance=32, maximumImpact=40;
        [SerializeField,Min(0)] private double wearPerImpact=.002;
        public override EquipmentFeature Compile()=>EquipmentFeatures.Shield(new ProjectileShieldDefinition(arcDegrees,minimumDistance,maximumDistance,maximumImpact,wearPerImpact));
    }
}
