using DungeonStory.World.Residents;
using DungeonStory.World.Equipment;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Equipment/Features/Personal Weapon")]
    public sealed class EquipmentPersonalWeaponFeatureSO : EquipmentFeatureSO
    {
        [SerializeField, Range(0, 1)] private float injuryFraction = .1f;
        [SerializeField, Min(.001f)] private float interval = 1;
        [SerializeField, Min(.001f)] private float range = 1;
        public override EquipmentFeature Compile() => EquipmentFeatures.PersonalWeapon(new CharacterAttack(injuryFraction, interval, range));
    }
}
