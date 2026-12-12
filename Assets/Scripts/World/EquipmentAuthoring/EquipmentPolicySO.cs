using System;
using System.Collections.Generic;
using DungeonStory.World.Equipment;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Equipment/Policy")]
    public sealed class EquipmentPolicySO : ScriptableObject
    {
        [Serializable]
        private sealed class Rule
        {
            [SerializeField] private string label;
            [SerializeField] private EquipmentDuty duty;
            [SerializeField] private bool hasMinimumTemperature;
            [Tooltip("Inclusive lower outdoor temperature, in degrees.")]
            [SerializeField] private float minimumTemperature;
            [SerializeField] private bool hasMaximumTemperature;
            [Tooltip("Exclusive upper outdoor temperature, in degrees.")]
            [SerializeField] private float maximumTemperature;
            [Tooltip("Equipment choices in priority order. The first available compatible choice is preferred.")]
            [SerializeField] private EquipmentDefinitionSO[] choices = Array.Empty<EquipmentDefinitionSO>();

            internal EquipmentPolicyRule Compile(string policy, int index, ISet<EquipmentDefinitionSO> registered, HashSet<string> usedItems)
            {
                if (string.IsNullOrWhiteSpace(label) || choices == null || choices.Length == 0)
                    throw new ArgumentException($"Equipment policy {policy} rule [{index}] needs a label and choices.");
                var items = new string[choices.Length];
                for (int i = 0; i < choices.Length; i++)
                {
                    var choice = choices[i];
                    if (choice == null || !registered.Contains(choice))
                        throw new ArgumentException($"Equipment policy {policy} rule [{index}] choice [{i}] is missing or not in its equipment catalog.");
                    if (choice.Item == null)
                        throw new ArgumentException($"Equipment policy {policy} rule [{index}] choice [{i}] has no item definition.");
                    string item = choice.Item.Id;
                    if (!usedItems.Add(item))
                        throw new ArgumentException($"Equipment policy {policy} repeats item {item} at rule [{index}] choice [{i}].");
                    items[i] = item;
                }
                try
                {
                    var condition = new EquipmentPolicyCondition(duty, hasMinimumTemperature ? minimumTemperature : null,
                        hasMaximumTemperature ? maximumTemperature : null);
                    return new EquipmentPolicyRule(label, condition, items);
                }
                catch (ArgumentException ex)
                {
                    throw new ArgumentException($"Invalid equipment policy {policy} rule [{index}] ({label}): {ex.Message}", ex);
                }
            }
        }

        [SerializeField, WorldContentIdentity] private string id;
        [SerializeField] private string label;
        [SerializeField, Range(0, 1)] private float minimumCondition = .25f;
        [SerializeField] private Rule[] rules = Array.Empty<Rule>();
        public string Id => WorldContentKey.Require(id, name);

        internal EquipmentPolicyDefinition Compile(ISet<EquipmentDefinitionSO> registered)
        {
            string key = Id;
            if (string.IsNullOrWhiteSpace(label) || !float.IsFinite(minimumCondition) || minimumCondition < 0 || minimumCondition > 1 || rules == null || rules.Length == 0)
                throw new ArgumentException($"Equipment policy {key} on {name} needs a label, a minimum condition from 0 to 1, and rules.");
            var compiled = new EquipmentPolicyRule[rules.Length];
            var usedItems = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < rules.Length; i++)
                compiled[i] = rules[i] != null ? rules[i].Compile(key, i, registered, usedItems)
                    : throw new ArgumentException($"Equipment policy {key} on {name} has a missing rule [{i}].");
            return new EquipmentPolicyDefinition(key, label, minimumCondition, compiled);
        }
    }
}
