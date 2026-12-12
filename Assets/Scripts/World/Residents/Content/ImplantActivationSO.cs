using System;
using System.Collections.Generic;
using DungeonStory.World.Residents;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Health/Implant Activation")]
    public sealed class ImplantActivationSO : ScriptableObject
    {
        [Serializable] private struct CapacityScale
        {
            public BodyCapacitySO capacity;
            public double factor;
        }
        [SerializeField, Range(0, 1)] private double minimumHostFunction = .5;
        [SerializeField, Min(0)] private double burdenPerSecond = 1;
        [SerializeField] private BodyExposureProfileSO exposureProfile;
        [SerializeField] private CapacityScale[] effects = Array.Empty<CapacityScale>();
        internal string ExposureProfileId => exposureProfile ? exposureProfile.Id : null;

        internal ImplantActivationRule Compile(Dictionary<BodyCapacitySO, int> columns)
        {
            if (!exposureProfile || effects == null) throw new ArgumentException("Missing implant activation profile or effects on " + name);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var compiled = new BodyCapacityScale[effects.Length];
            for (int i = 0; i < effects.Length; i++)
            {
                var row = effects[i];
                if (!row.capacity || !columns.ContainsKey(row.capacity) || !seen.Add(row.capacity.Id))
                    throw new ArgumentException($"Missing, unsupported or duplicate activation capacity on {name} at {i}.");
                compiled[i] = new BodyCapacityScale(row.capacity.Id, row.factor);
            }
            return new ImplantActivationRule(minimumHostFunction, burdenPerSecond, exposureProfile.Compile(columns), compiled);
        }
    }
}
