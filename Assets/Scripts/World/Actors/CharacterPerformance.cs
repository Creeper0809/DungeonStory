using System;
using DungeonStory.World.Residents;

namespace DungeonStory.World.Runtime
{
    public enum PerformanceDomain { Composite, Work, Combat, Medical, SurvivalSocial }
    public enum PerformanceChannel
    {
        Factor, Speed, AccidentRisk, Quality, Yield, SuccessChance, Recovery, Consumption,
        Exposure, Detection, MoodDuration, RelationshipRecovery
    }

    public sealed class CharacterPerformance
    {
        private readonly BodyCapacityFactor capacity;
        public readonly string Primary, Secondary;
        private readonly double secondaryWeight;
        private readonly bool selectPrimary, selectSecondary;
        private readonly double baseValue;
        private readonly PerformanceChannel channel;
        public bool RequiresContext => selectPrimary || selectSecondary;

        public CharacterPerformance(BodyCapacityFactor capacity, double baseValue, PerformanceChannel channel,
            string primary, string secondary, double secondaryWeight)
        {
            this.capacity = capacity ?? throw new ArgumentNullException(nameof(capacity));
            this.baseValue = baseValue;
            this.channel = channel;
            Primary = primary;
            Secondary = secondary;
            this.secondaryWeight = secondaryWeight;
            selectPrimary = primary?.StartsWith("selector:", StringComparison.Ordinal) == true;
            selectSecondary = secondary?.StartsWith("selector:", StringComparison.Ordinal) == true;
        }

        internal bool TryEvaluate(WorldActor actor, string primaryContext,
            string secondaryContext, out double value)
        {
            value = 0;
            if (!capacity.TryEvaluate(actor, out double body) ||
                !TrySkillFactor(actor, primaryContext, secondaryContext, out double skill)) return false;
            if (channel == PerformanceChannel.Consumption || channel == PerformanceChannel.Exposure || channel == PerformanceChannel.AccidentRisk)
                body = 1 / Math.Max(.05, body);
            value = baseValue * body * skill;
            return true;
        }

        public bool AllowsWork(WorldActor actor) => baseValue > 0 && capacity.Evaluate(actor) > 0;
        public double CapacityFactor(WorldActor actor) => capacity.Evaluate(actor);

        // Transport treats body capacity as a speed limit and applies skill separately.
        public double WorkRateBeforeCapacity(WorldActor actor) =>
            TrySkillFactor(actor, null, null, out double skill) ? baseValue * skill : 0;

        private bool TrySkillFactor(WorldActor actor, string primaryContext, string secondaryContext, out double factor)
        {
            factor = 1;
            if ((!selectPrimary && primaryContext != null && !actor.TryReadProficiency(primaryContext, out _)) ||
                (!selectSecondary && secondaryContext != null && !actor.TryReadProficiency(secondaryContext, out _))) return false;
            if (Primary == null) return true;
            if (!actor.TryReadProficiency(selectPrimary ? primaryContext : Primary, out double primaryXp)) return false;
            factor = SkillFactor(primaryXp);
            if (Secondary == null) return true;
            if (!actor.TryReadProficiency(selectSecondary ? secondaryContext : Secondary, out double secondaryXp)) return false;
            factor += (SkillFactor(secondaryXp) - factor) * secondaryWeight;
            return true;
        }

        // Game durations and quantities already describe an apprentice. Keep the original
        // progression curve relative to its starting point, as the two work speeds do.
        private double SkillFactor(double xp)
        {
            if (channel == PerformanceChannel.AccidentRisk)
                return CharacterPractice.Interpolate(xp, 1.25, 1.10, 1, .80, .65, .60) / 1.25;
            if (channel == PerformanceChannel.Quality || channel == PerformanceChannel.Yield || channel == PerformanceChannel.SuccessChance)
                return CharacterPractice.Interpolate(xp, 25, 40, 58, 78, 95, 100) / 25;
            return CharacterPractice.Interpolate(xp, .85, .95, 1.05, 1.15, 1.25, 1.30) / .85;
        }
    }
}
