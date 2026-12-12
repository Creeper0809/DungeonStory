using System;
using DungeonStory.World.Combat;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Equipment/Weapon material")]
    public sealed class WeaponMaterialSO : ScriptableObject
    {
        [SerializeField, WorldContentIdentity] private string id;
        [SerializeField] private WorldItemSO item;
        [SerializeField] private double damage = 1, penetration = 1, durability = 1, weight = 1, value = 1;
        public string Id => WorldContentKey.Require(id, name);
        public WeaponMaterialSpec Compile()
        {
            if (item == null) throw new ArgumentException("Missing material item on " + name);
            return new WeaponMaterialSpec(Id, damage, penetration, durability, weight, value, item.DisplayName);
        }
    }
}
