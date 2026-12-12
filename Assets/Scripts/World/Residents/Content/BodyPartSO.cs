using System;
using System.Collections.Generic;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Residents/Body Part")]
    public sealed class BodyPartSO : ScriptableObject
    {
        [Serializable]
        private struct Contribution
        {
            public BodyCapacitySO capacity;
            public double amount;
            [Tooltip("Apply only when this body plan defines the capacity.")]
            public bool optionalForOtherPlans;
        }

        [SerializeField, WorldContentIdentity] private string id;
        [SerializeField, Min(.001f)] private double maxHealth = 100;
        [SerializeField, Range(0, 1), Tooltip("Fraction of damaged tissue function supported by a splint. Zero disables splint treatment.")] private double splintSupport;
        [SerializeField] private Contribution[] contributions = Array.Empty<Contribution>();
        internal string Id => WorldContentKey.Require(id, name);
        internal double MaxHealth => maxHealth;
        internal double SplintSupport => splintSupport;

        internal double[] CompileContributions(Dictionary<BodyCapacitySO, int> capacities, string plan)
        {
            var row = new double[capacities.Count];
            if (contributions == null)
                throw new ArgumentException($"Missing contributions on body part {name} in {plan}.");
            foreach (var entry in contributions)
            {
                if (!entry.capacity || !(entry.amount > 0) || !double.IsFinite(entry.amount))
                    throw new ArgumentException($"Invalid capacity contribution on part {name} in {plan}.");
                if (!capacities.TryGetValue(entry.capacity, out int column))
                {
                    if (entry.optionalForOtherPlans) continue;
                    throw new ArgumentException($"Part {name} refers to a capacity without a baseline on {plan}.");
                }
                if (row[column] != 0)
                    throw new ArgumentException($"Duplicate contribution to {entry.capacity.name} on {name} in {plan}.");
                row[column] = entry.amount;
            }
            return row;
        }
    }
}
