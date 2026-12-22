using System;
using System.Collections.Generic;
using DungeonStory.World.Runtime;
using UnityEngine;

namespace DungeonStory.World.Content
{
    public abstract class BodyCapacityInputsSO : PerformanceReferenceSO
    {
        [Serializable] private struct Input
        {
            public BodyCapacitySO capacity;
            public double weight;
            public CapacityRole role;
            public double requiredThreshold;
        }

        [SerializeField] private Input[] inputs = Array.Empty<Input>();

        internal BodyCapacityFactor CompileCapacity(Dictionary<string, BodyCapacitySO> capacities)
        {
            var key = Id;
            if (inputs == null || inputs.Length == 0) throw new ArgumentException("Missing capacity inputs on " + key);
            var terms = new CapacityInput[inputs.Length];
            var used = new HashSet<BodyCapacitySO>();
            bool weighted = false;
            for (int i = 0; i < inputs.Length; i++)
            {
                var input = inputs[i];
                bool contributes = (input.role & CapacityRole.Contribution) != 0;
                if (!input.capacity || !capacities.TryGetValue(input.capacity.Id, out var known) || known != input.capacity ||
                    !used.Add(input.capacity) || (int)input.role <= 0 || ((int)input.role & ~7) != 0 ||
                    !double.IsFinite(input.weight) || input.weight < 0 || contributes != (input.weight > 0) ||
                    !double.IsFinite(input.requiredThreshold) || input.requiredThreshold < 0 || input.requiredThreshold > 1)
                    throw new ArgumentException($"Invalid capacity input {i} on {key}.");
                terms[i] = new CapacityInput(input.capacity.Id, input.role, input.weight,
                    input.requiredThreshold, input.capacity.DisplayName);
                weighted |= contributes;
            }
            if (!weighted) throw new ArgumentException("No weighted input on " + key);
            return new BodyCapacityFactor(terms);
        }

        internal bool HasApplicableContribution(BodyPlanSO plan) =>
            Array.Exists(inputs, term => (term.role & CapacityRole.Contribution) != 0 && plan.Declares(term.capacity));
    }
}
