using System;
using System.Collections.Generic;
using DungeonStory.World.Equipment;
using DungeonStory.World.Combat;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Equipment/Catalog")]
    public sealed class EquipmentCatalogSO : ScriptableObject
    {
        [SerializeField] private EquipmentDefinitionSO[] definitions = Array.Empty<EquipmentDefinitionSO>();
        [SerializeField] private EquipmentPolicySO[] policies = Array.Empty<EquipmentPolicySO>();
        [SerializeField] private WeaponMaterialSO[] materials = Array.Empty<WeaponMaterialSO>();
        [SerializeField] private AmmunitionSpecSO[] ammunition = Array.Empty<AmmunitionSpecSO>();

        public EquipmentPolicyDefinition[] CompilePolicies()
        {
            if (definitions == null || policies == null) throw new ArgumentException($"Missing equipment definitions or policies on {name}.");
            var registered = new HashSet<EquipmentDefinitionSO>();
            var definitionIds = new HashSet<string>(StringComparer.Ordinal);
            var items = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < definitions.Length; i++)
            {
                var definition = definitions[i];
                if (definition == null || !registered.Add(definition) || !definitionIds.Add(definition.Id))
                    throw new ArgumentException($"Missing or duplicate equipment definition on {name}[{i}].");
                if (definition.Item == null || !items.Add(definition.Item.Id))
                    throw new ArgumentException($"Missing or repeated equipment item on {name}[{i}].");
            }
            var result = new EquipmentPolicyDefinition[policies.Length];
            var policyIds = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < policies.Length; i++)
            {
                var policy = policies[i];
                if (policy == null || !policyIds.Add(policy.Id))
                    throw new ArgumentException($"Missing or duplicate equipment policy on {name}[{i}].");
                result[i] = policy.Compile(registered);
            }
            return result;
        }

        public AmmunitionSpec[] CompileAmmunition(Predicate<EnvironmentChannelSO> registeredGas = null)
        {
            if (ammunition == null) throw new ArgumentException($"Missing equipment ammunition on {name}.");
            var result = new AmmunitionSpec[ammunition.Length];
            var ids = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < ammunition.Length; i++)
            {
                if (ammunition[i] == null) throw new ArgumentException($"Missing equipment ammunition on {name}[{i}].");
                ammunition[i].ValidateGasReferences(registeredGas);
                result[i] = ammunition[i].Compile();
                if (!ids.Add(result[i].Item)) throw new ArgumentException($"Duplicate equipment ammunition {result[i].Item} on {name}.");
            }
            return result;
        }

        public WeaponMaterialSpec[] CompileMaterials()
        {
            if (materials == null) throw new ArgumentException($"Missing equipment materials on {name}.");
            var result = new WeaponMaterialSpec[materials.Length];
            var ids = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < materials.Length; i++)
            {
                if (materials[i] == null) throw new ArgumentException($"Missing equipment material on {name}[{i}].");
                result[i] = materials[i].Compile();
                if (!ids.Add(result[i].Id)) throw new ArgumentException($"Duplicate equipment material {result[i].Id} on {name}.");
            }
            return result;
        }

        public EquipmentDefinition[] Compile(Func<WorldItemSO, string> requireIndividual, Predicate<EnvironmentChannelSO> registeredGas = null)
        {
            if (requireIndividual == null) throw new ArgumentNullException(nameof(requireIndividual));
            if (definitions == null) throw new ArgumentException($"Missing equipment definitions on {name}.");
            var result = new EquipmentDefinition[definitions.Length];
            var ids = new HashSet<string>(StringComparer.Ordinal);
            var items = new HashSet<string>(StringComparer.Ordinal);
            var layers = new Dictionary<string, EquipmentWearLayerSO>(StringComparer.Ordinal);
            for (int i = 0; i < definitions.Length; i++)
            {
                var definition = definitions[i];
                if (definition == null) throw new ArgumentException($"Missing equipment definition at {name}[{i}].");
                if (!ids.Add(definition.Id)) throw new ArgumentException($"Duplicate equipment definition {definition.Id} on {name}.");
                var compiled = definition.Compile(requireIndividual, registeredGas);
                if (!items.Add(compiled.Item)) throw new ArgumentException($"Multiple equipment profiles for item {compiled.Item} on {name}.");
                if (layers.TryGetValue(compiled.Layer.Id, out var existing) && existing != definition.Layer)
                    throw new ArgumentException($"Duplicate equipment layer ID {compiled.Layer.Id} on {name}.");
                layers[compiled.Layer.Id] = definition.Layer;
                result[i] = compiled;
            }
            return result;
        }
    }
}
