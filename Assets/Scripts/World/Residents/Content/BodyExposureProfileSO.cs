using System;
using System.Collections.Generic;
using DungeonStory.World.Residents;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Health/Exposure Profile")]
    public sealed class BodyExposureProfileSO : ScriptableObject
    {
        [Serializable] private struct Symptom
        {
            public BodyCapacitySO capacity;
            public double severeFactor;
            public double stopFactor;
        }
        [SerializeField, WorldContentIdentity] private string id;
        [SerializeField] private string label;
        [SerializeField, Min(0)] private double recoveryPerSecond = .1;
        [SerializeField, Min(0)] private double warning = 30, warningReset = 25, severe = 60, stop = 100, unlock = 20;
        [SerializeField, Min(1)] private double maximumBoost = 2.2;
        [SerializeField] private Symptom[] symptoms = Array.Empty<Symptom>();
        public string Id => WorldContentKey.Require(id, name);

        internal BodyExposureProfile Compile(Dictionary<BodyCapacitySO, int> columns)
        {
            if (symptoms == null) throw new ArgumentException("Missing exposure symptoms on " + name);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var compiled = new BodyExposureSymptom[symptoms.Length];
            for (int i = 0; i < symptoms.Length; i++)
            {
                var row = symptoms[i];
                if (!row.capacity || !columns.ContainsKey(row.capacity) || !seen.Add(row.capacity.Id))
                    throw new ArgumentException($"Missing, unsupported or duplicate exposure capacity on {name} at {i}.");
                compiled[i] = new BodyExposureSymptom(row.capacity.Id, row.severeFactor, row.stopFactor);
            }
            return new BodyExposureProfile(Id, label, recoveryPerSecond, warning, warningReset, severe, stop, unlock, maximumBoost, compiled);
        }
    }
}
