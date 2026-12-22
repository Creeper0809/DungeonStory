using System;
using System.Collections.Generic;
using DungeonStory.World.Residents;

namespace DungeonStory.World.Runtime
{
    [Flags]
    public enum CapacityRole { Contribution = 1, Bottleneck = 2, Required = 4 }

    public readonly struct CapacityInput
    {
        internal readonly string Id, Label;
        internal readonly CapacityRole Role;
        internal readonly double Weight, Threshold;

        public CapacityInput(string id, CapacityRole role, double weight, double threshold, string label = null)
        {
            Id = id; Label = label; Role = role; Weight = weight; Threshold = threshold;
        }
    }

    public sealed class BodyCapacityFactor
    {
        private readonly CapacityInput[] inputs;
        private readonly Dictionary<BodyPlan, int[]> columnsByPlan = new();
        public BodyCapacityFactor(CapacityInput[] inputs) => this.inputs = (CapacityInput[])inputs.Clone();

        internal double Evaluate(WorldActor actor) => TryEvaluate(actor, out double value) ? value : 0;

        internal bool TryEvaluate(WorldActor actor, out double factor) => actor.TryEvaluateCapacity(this, out factor);

        internal bool TryCompute(ResidentBody body, out double factor, PerformanceCalculation report = null)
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
                bool blocked = (input.Role & CapacityRole.Required) != 0 && value < input.Threshold;
                if (blocked && report == null) return false;
                double ceiling = (input.Role & CapacityRole.Bottleneck) != 0 ? .25 + .75 * value : double.PositiveInfinity;
                report?.AddCapacity(input, value, ceiling, blocked);
                if ((input.Role & CapacityRole.Contribution) != 0)
                {
                    sum += value * input.Weight;
                    weights += input.Weight;
                }
                limit = Math.Min(limit, ceiling);
            }
            if (weights <= 0) return false;
            double average = sum / weights;
            if (report != null)
            {
                report.BodyAverage = average;
                report.Ceiling = limit;
                if (report.Blocked) return false;
            }
            factor = Math.Min(average, limit);
            return true;
        }

    }
}
