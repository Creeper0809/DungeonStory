using System.Collections.Generic;

namespace DungeonStory.World.Runtime
{
    // Created only by a detailed query. Normal work ticks retain their cached body factors.
    public sealed class PerformanceCalculation
    {
        private readonly List<(string Id, string Label, double Value, double Weight, double Ceiling, double Minimum, bool Blocked)> inputs = new();
        private readonly List<(string Id, double Xp, double Factor, double Weight)> skills = new();
        public IReadOnlyList<(string Id, string Label, double Value, double Weight, double Ceiling, double Minimum, bool Blocked)> Inputs { get; }
        public IReadOnlyList<(string Id, double Xp, double Factor, double Weight)> Skills { get; }
        public double BaseValue { get; internal set; }
        public double BodyAverage { get; internal set; }
        public double Ceiling { get; internal set; }
        public double BodyFactor { get; internal set; }
        public double SkillFactor { get; internal set; }
        public double TraitFactor { get; internal set; }
        public double AptitudeFactor { get; internal set; }
        public bool Inverted { get; internal set; }
        public bool Blocked { get; private set; }
        public double Value { get; internal set; }

        internal PerformanceCalculation()
        {
            Inputs = inputs.AsReadOnly();
            Skills = skills.AsReadOnly();
        }

        internal void AddCapacity(in CapacityInput input, double value, double ceiling, bool blocked)
        {
            inputs.Add((input.Id, input.Label, value, input.Weight, ceiling,
                (input.Role & CapacityRole.Required) != 0 ? input.Threshold : 0, blocked));
            Blocked |= blocked;
        }

        internal void AddSkill(string id, double xp, double factor, double weight) => skills.Add((id, xp, factor, weight));
    }
}
