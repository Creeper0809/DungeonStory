using System;
using DungeonStory.World.Industry;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Defense/Trap Payload")]
    public sealed class TrapPayloadSO : ScriptableObject
    {
        [SerializeField, WorldContentIdentity] private string id;
        [SerializeField] private WorldItemSO item;
        [SerializeField] private bool fluid;
        [SerializeField] private WorldTagSO[] compatibleFeatures = Array.Empty<WorldTagSO>();
        [SerializeField] private TrapPayloadDisposition disposition;
        [SerializeField] private WeaponMaterialSO material;
        [SerializeField] private TrapEffectSO[] effects = Array.Empty<TrapEffectSO>();
        public string Id => WorldContentKey.Require(id, name);
        public TrapPayloadDefinition Compile(Predicate<WorldItemSO> registeredItem, Predicate<WorldTagSO> registeredTag)
        {
            if (item == null || registeredItem == null || !registeredItem(item) || registeredTag == null || compatibleFeatures == null || effects == null)
                throw new ArgumentException("Missing or unregistered trap payload relation: " + name);
            var definition = item.Compile(registeredTag);
            var features = Array.ConvertAll(compatibleFeatures, tag => tag != null && registeredTag(tag)
                ? tag.Key : throw new ArgumentException("Missing or unregistered payload feature: " + name));
            var compiledEffects = Array.ConvertAll(effects, effect => effect != null ? effect.Compile()
                : throw new ArgumentException("Missing payload effect: " + name));
            return new TrapPayloadDefinition(Id, item.Id, fluid, definition.unitMassGrams, features, disposition, compiledEffects, material != null ? material.Compile() : null, definition.requiresIdentity);
        }
    }
}
