using System;
using System.Collections.Generic;

namespace DungeonStory.World.Residents
{
    public readonly struct BodyCapacityPart
    {
        public string Label { get; }
        public double Weight { get; }
        public double EffectiveFactor => Weight > 0 ? Contribution / Weight : 0;
        public double Contribution { get; }
        public bool IsFactor { get; }
        public bool Damaged { get; }
        public string ImplantLabel { get; }
        public bool HasLocalIllness { get; }
        internal BodyCapacityPart(string label, double weight, double contribution, bool isFactor, bool damaged, string implantLabel, bool hasLocalIllness = false)
        { Label = label; Weight = weight; Contribution = contribution; IsFactor = isFactor; Damaged = damaged; ImplantLabel = implantLabel; HasLocalIllness = hasLocalIllness; }
    }
    public readonly struct BodyCapacityModifier
    {
        public string Label { get; }
        public double Multiplier { get; }
        internal BodyCapacityModifier(string label, double multiplier) { Label = label; Multiplier = multiplier; }
    }
    public sealed class BodyCapacityCalculation
    {
        public double Value { get; }
        public IReadOnlyList<BodyCapacityPart> Parts { get; }
        public IReadOnlyList<BodyCapacityModifier> Modifiers { get; }
        internal BodyCapacityCalculation(double value, BodyCapacityTrace trace)
        { Value = value; Parts = Array.AsReadOnly(trace.Parts.ToArray()); Modifiers = Array.AsReadOnly(trace.Modifiers.ToArray()); }
    }
    internal sealed class BodyCapacityTrace
    {
        internal readonly List<BodyCapacityPart> Parts = new();
        internal readonly List<BodyCapacityModifier> Modifiers = new();
        internal double Modify(string label, double multiplier)
        { if (multiplier != 1) Modifiers.Add(new BodyCapacityModifier(label, multiplier)); return multiplier; }
    }
}
