using System;
using System.Collections.Generic;
using DungeonStory.World.Residents;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Health/Substance")]
    public sealed class BodySubstanceSO : ScriptableObject
    {
        [Serializable] private struct CapacityEffect
        {
            public BodyCapacitySO capacity;
            [Min(0)] public double factor;
        }
        [SerializeField, WorldContentIdentity] private string id;
        [SerializeField] private string label;
        [SerializeField, Min(.000001f)] private double clearancePerSecond = .01;
        [SerializeField, Min(.000001f)] private double effectiveDose = 1;
        [SerializeField, Min(.000001f)] private double toxicDose = 5;
        [SerializeField, Min(0)] private double toleranceGainPerSecond, toleranceRecoveryPerSecond;
        [SerializeField, Min(0)] private double dependenceGainPerSecond, dependenceRecoveryPerSecond;
        [SerializeField, Min(0)] private double immuneResponseFactor = 1;
        [SerializeField, Range(.001f, 1)] private double withdrawalThreshold = .2;
        [SerializeField] private CapacityEffect[] active = Array.Empty<CapacityEffect>();
        [SerializeField] private CapacityEffect[] withdrawal = Array.Empty<CapacityEffect>();
        [SerializeField] private CapacityEffect[] toxicity = Array.Empty<CapacityEffect>();
        public string Id => WorldContentKey.Require(id, name);

        internal BodySubstanceRule Compile(Dictionary<BodyCapacitySO, int> columns) =>
            new BodySubstanceRule(Id, label, clearancePerSecond, effectiveDose, toxicDose,
                toleranceGainPerSecond, toleranceRecoveryPerSecond, dependenceGainPerSecond, dependenceRecoveryPerSecond,
                CompileEffects(active, columns), CompileEffects(withdrawal, columns), CompileEffects(toxicity, columns),
                immuneResponseFactor, withdrawalThreshold);

        private BodyCapacityEffect[] CompileEffects(CapacityEffect[] entries, Dictionary<BodyCapacitySO, int> columns)
        {
            if (entries == null) throw new ArgumentException("Missing capacity effects on " + name);
            var seen = new HashSet<BodyCapacitySO>();
            return Array.ConvertAll(entries, entry =>
            {
                if (!entry.capacity || !columns.ContainsKey(entry.capacity) || !seen.Add(entry.capacity))
                    throw new ArgumentException("Missing, unsupported or repeated capacity effect on " + name);
                return new BodyCapacityEffect(entry.capacity.Id, entry.factor);
            });
        }
    }
}
