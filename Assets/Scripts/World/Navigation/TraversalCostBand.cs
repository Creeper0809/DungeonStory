using System;
using DungeonStory.World.Environment;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Navigation
{
    // Values inside the band have no effect on travel. Either end may be unbounded.
    public sealed class TraversalCostBand
    {
        public string Channel { get; }
        public float Minimum { get; }
        public float Maximum { get; }
        public int CostPerUnit { get; }

        public TraversalCostBand(string channel, float minimum, float maximum, int costPerUnit)
        {
            if (string.IsNullOrWhiteSpace(channel)) throw new ArgumentException("A readable channel is required.", nameof(channel));
            if (float.IsNaN(minimum) || float.IsNaN(maximum) || minimum > maximum
                || float.IsPositiveInfinity(minimum) || float.IsNegativeInfinity(maximum))
                throw new ArgumentException("Invalid traversal cost band.");
            if (costPerUnit <= 0) throw new ArgumentOutOfRangeException(nameof(costPerUnit));
            Channel = channel;
            Minimum = minimum;
            Maximum = maximum;
            CostPerUnit = costPerUnit;
        }

        internal bool TryGetCost(EnvironmentQuery environment, CellCoord cell, out long cost)
        {
            if (!environment.TryGetValue(Channel, cell, out float value))
                throw new InvalidOperationException($"Cannot read traversal cost channel '{Channel}' at {cell}.");
            double outside = value < Minimum ? (double)Minimum - value : Math.Max(0, (double)value - Maximum);
            double penalty = Math.Ceiling(outside * CostPerUnit);
            // Converting long.MaxValue to double rounds up to 2^63, the first invalid value.
            if (penalty >= (double)long.MaxValue) { cost = 0; return false; }
            cost = (long)penalty;
            return true;
        }
    }
}
