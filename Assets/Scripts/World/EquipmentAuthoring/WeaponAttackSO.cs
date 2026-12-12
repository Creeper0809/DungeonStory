using DungeonStory.World.Combat;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Equipment/Weapon attack")]
    public sealed class WeaponAttackSO : ScriptableObject
    {
        [SerializeField] private WeaponAttackKind kind;
        [SerializeField] private WeaponDamageKind damageKind;
        [SerializeField, Min(0)] private double damage;
        [SerializeField, Min(0)] private double penetration;
        [SerializeField, Min(.01f)] private double seconds = 1;
        [SerializeField, Range(0, 1)] private double tracking;
        [SerializeField, Min(0)] private double projectileSpeed;
        [SerializeField] private bool physicalProjectile=true;
        public WeaponVerb Compile() => new(kind, damageKind, damage, penetration, seconds, tracking, projectileSpeed, physicalProjectile);
    }
}
