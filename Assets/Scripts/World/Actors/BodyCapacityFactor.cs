using System;
using System.Collections.Generic;
using DungeonStory.World.Residents;

namespace DungeonStory.World.Runtime
{
    [Flags]
    public enum CapacityRole { Contribution = 1, Bottleneck = 2, Required = 4 }

    public readonly struct CapacityInput
    {
        internal readonly string Id;
        internal readonly CapacityRole Role;
        internal readonly double Weight, Threshold;

        public CapacityInput(string id, CapacityRole role, double weight, double threshold)
        {
            Id = id; Role = role; Weight = weight; Threshold = threshold;
        }
    }

    public sealed class BodyCapacityFactor
    {
        private readonly CapacityInput[] inputs;
        private readonly Dictionary<BodyPlan, int[]> columnsByPlan = new();
        public BodyCapacityFactor(CapacityInput[] inputs) => this.inputs = (CapacityInput[])inputs.Clone();

        internal double Evaluate(WorldActor actor) => TryEvaluate(actor, out double value) ? value : 0;

        internal bool TryEvaluate(WorldActor actor, out double factor) => actor.TryEvaluateCapacity(this, out factor);

        internal bool TryCompute(ResidentBody body, out double factor)
        {
            factor = 0;
            if (body == null) return false;
            if (!columnsByPlan.TryGetValue(body.Plan, out var columns))
            {
                columns = new int[inputs.Length];
                for (int i = 0; i < columns.Length; i++) columns[i] = body.Plan.FindCapacity(inputs[i].Id);
                columnsByPlan.Add(body.Plan, columns);
            }
            double sum = 0, weights = 0, limit = double.PositiveInfinity;
            for (int i = 0; i < inputs.Length; i++)
            {
                // Species can lack a capacity. Only applicable inputs participate in the V27 fold.
                if (columns[i] < 0) continue;
                ref readonly var input = ref inputs[i];
                double value = body.Capacity(columns[i]);
                if ((input.Role & CapacityRole.Required) != 0 && value < input.Threshold) return false;
                if ((input.Role & CapacityRole.Contribution) != 0)
                {
                    sum += value * input.Weight;
                    weights += input.Weight;
                }
                if ((input.Role & CapacityRole.Bottleneck) != 0) limit = Math.Min(limit, .25 + .75 * value);
            }
            if (weights <= 0) return false;
            factor = Math.Min(sum / weights, limit);
            return true;
        }

    }
}
