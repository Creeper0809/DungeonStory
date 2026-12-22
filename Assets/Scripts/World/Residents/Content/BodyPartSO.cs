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
            [Tooltip("이 부위들의 기여도를 합산해 기본 능력에 곱합니다. 양쪽 귀처럼 입력을 나눠 맡는 부위에 사용합니다.")]
            public bool scalesOutput;
            [Tooltip("Apply only when this body plan defines the capacity.")]
            public bool optionalForOtherPlans;
        }

        [SerializeField, WorldContentIdentity] private string id;
        [SerializeField, Min(.001f)] private double maxHealth = 100;
        [SerializeField, Range(0, 1), Tooltip("Fraction of damaged tissue function supported by a splint. Zero disables splint treatment.")] private double splintSupport;
        [SerializeField] private Contribution[] contributions = Array.Empty<Contribution>();
        internal string Id => WorldContentKey.Require(id, name);
        internal double MaxHealth => maxHealth;
        [SerializeField, Tooltip("상위 부위의 피격 범위를 공유합니다. 같은 범위에 속한 부위는 각각의 최대 체력에 비례해 공격을 받습니다.")]
        private bool sharesParentHitRegion;
        internal bool SharesParentHitRegion => sharesParentHitRegion;
        internal double SplintSupport => splintSupport;

        internal double[] CompileContributions(Dictionary<BodyCapacitySO, int> capacities, string plan,
            int slot, List<(int slot, int capacity)> factors)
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
                if (entry.scalesOutput) factors.Add((slot, column));
            }
            return row;
        }
    }
}
