using System;
using DungeonStory.World.Equipment;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Equipment/Definition")]
    public sealed class EquipmentDefinitionSO : ScriptableObject
    {
        [Serializable]
        private sealed class Mount
        {
            [SerializeField] private BodyAttachmentKindSO kind;
            [SerializeField, Min(1)] private int count = 1;
            [SerializeField, Range(0, 1)] private float minimumFunction;
            internal EquipmentMountRequirement Compile(string owner, int index)
            {
                if (kind == null) throw new ArgumentException($"Missing mount kind at {owner}[{index}].");
                return new EquipmentMountRequirement(kind.Id, count, minimumFunction);
            }
        }

        [SerializeField, WorldContentIdentity] private string id;
        [SerializeField] private string label;
        [SerializeField] private WorldItemSO item;
        [SerializeField] private EquipmentWearLayerSO layer;
        [SerializeField] private Mount[] mounts = Array.Empty<Mount>();
        [SerializeField] private BodyAttachmentKindSO[] protectionKinds = Array.Empty<BodyAttachmentKindSO>();
        [SerializeField] private EquipmentFeatureSO[] features = Array.Empty<EquipmentFeatureSO>();
        [SerializeField, Min(0)] private float wearSeconds = .6f;
        [Tooltip("Reserve these attachment points exclusively, for held objects such as shields or torches. Weapons also require exclusive use.")]
        [SerializeField] private bool occupiesMounts;
        [SerializeField, Tooltip("실제로 장착한 신체 부위에만 방호 효과를 적용합니다.")]
        private bool protectBoundSlotsOnly;
        public string Id => WorldContentKey.Require(id, name);
        public string Label => string.IsNullOrWhiteSpace(label) ? name : label;
        public WorldItemSO Item => item;
        internal EquipmentWearLayerSO Layer => layer;

        internal EquipmentDefinition Compile(Func<WorldItemSO, string> requireIndividual, Predicate<EnvironmentChannelSO> registeredGas = null)
        {
            if (item == null || layer == null || mounts == null || protectionKinds == null || features == null)
                throw new ArgumentException($"Missing equipment relationship on {name} ({Id}).");
            var itemId = WorldContentKey.Require(requireIndividual(item), $"{name} item");
            if (!StringComparer.Ordinal.Equals(itemId, item.Id))
                throw new ArgumentException($"Equipment item resolver returned a different ID on {name} ({Id}).");
            var compiledMounts = new EquipmentMountRequirement[mounts.Length];
            for (int i = 0; i < mounts.Length; i++)
            {
                if (mounts[i] == null) throw new ArgumentException($"Missing mount at {name}[{i}].");
                compiledMounts[i] = mounts[i].Compile(name, i);
            }
            var coverage = new string[protectionKinds.Length];
            for (int i = 0; i < coverage.Length; i++)
            {
                if (protectionKinds[i] == null) throw new ArgumentException($"Missing protection kind at {name}[{i}].");
                coverage[i] = protectionKinds[i].Id;
            }
            var compiledFeatures = new EquipmentFeature[features.Length];
            for (int i = 0; i < features.Length; i++)
            {
                if (features[i] == null) throw new ArgumentException($"Missing equipment feature at {name}[{i}].");
                features[i].ValidateGasReferences(registeredGas);
                compiledFeatures[i] = features[i].Compile();
            }
            return new EquipmentDefinition(Id, itemId, Label, layer.Compile(), compiledMounts, coverage, compiledFeatures, wearSeconds, occupiesMounts, protectBoundSlotsOnly);
        }
    }
}
