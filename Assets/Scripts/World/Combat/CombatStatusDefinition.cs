using System;
using System.Collections.Generic;

namespace DungeonStory.World.Combat
{
    // These are engine operations, not a fixed list of content keywords.
    public enum CombatFactor { Movement, AttackSpeed, Accuracy, Armor, KnockbackResistance, DamageTaken }
    public enum StatusStacking { Add, Maximum, Replace }
    public enum StatusDuration { Refresh, Extend, Preserve }

    public readonly struct CombatStatusModifier
    {
        public CombatFactor Factor { get; }
        public double PerUnit { get; }
        public double Minimum { get; }
        public double Maximum { get; }
        public CombatStatusModifier(CombatFactor factor, double perUnit, double minimum, double maximum)
        {
            if (!Enum.IsDefined(typeof(CombatFactor), factor) || !double.IsFinite(perUnit) ||
                !CombatDefinitionRules.Nonnegative(minimum) || !double.IsFinite(maximum) || maximum < minimum)
                throw new ArgumentException("Invalid combat status modifier.");
            Factor = factor; PerUnit = perUnit; Minimum = minimum; Maximum = maximum;
        }
        public double At(double amount) => Math.Clamp(1 + PerUnit * amount, Minimum, Maximum);
    }

    public sealed class CombatStatusDefinition
    {
        public string Id { get; }
        public string Label { get; }
        public double Maximum { get; }
        public double Seconds { get; }
        public double DecayPerSecond { get; }
        public double Interval { get; }
        public StatusStacking Stacking { get; }
        public StatusDuration Duration { get; }
        public bool BlocksActions { get; }
        public IReadOnlyList<CombatStatusModifier> Modifiers { get; }
        public CombatStatusDefinition(string id, string label, double maximum, double seconds, double decayPerSecond,
            double interval, StatusStacking stacking, StatusDuration duration, bool blocksActions,
            CombatStatusModifier[] modifiers = null)
        {
            CombatDefinitionRules.Key(id);
            if (string.IsNullOrWhiteSpace(label) || !CombatDefinitionRules.Positive(maximum) ||
                !CombatDefinitionRules.Positive(seconds) || !CombatDefinitionRules.Nonnegative(decayPerSecond) ||
                !CombatDefinitionRules.Nonnegative(interval) || !Enum.IsDefined(typeof(StatusStacking), stacking) ||
                !Enum.IsDefined(typeof(StatusDuration), duration)) throw new ArgumentException("Invalid combat status: " + id);
            Id = id; Label = label; Maximum = maximum; Seconds = seconds; DecayPerSecond = decayPerSecond;
            Interval = interval; Stacking = stacking; Duration = duration; BlocksActions = blocksActions;
            Modifiers = Array.AsReadOnly((CombatStatusModifier[])(modifiers ?? Array.Empty<CombatStatusModifier>()).Clone());
        }
    }

    internal static class CombatDefinitionRules
    {
        internal static bool Nonnegative(double value) => double.IsFinite(value) && value >= 0;
        internal static bool Positive(double value) => double.IsFinite(value) && value > 0;
        internal static void Key(string key)
        { if (string.IsNullOrWhiteSpace(key)) throw new ArgumentException("Missing combat definition key."); }
    }
}
