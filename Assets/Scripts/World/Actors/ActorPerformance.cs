using System;
using System.Collections.Generic;
using DungeonStory.World.Residents;

namespace DungeonStory.World.Runtime
{
    public sealed class ActorPerformance
    {
        private readonly ActorPopulation actors;
        private Dictionary<string, CharacterPerformance> performance;
        private Dictionary<CharacterPerformance, string> formulaIds;
        private CharacterPerformance nutritionEfficiency;
        private Func<string, string, double> traitMultiplier;
        private Func<string, long> traitRevision;
        private Func<string, bool> hasLiveTraits;

        public ActorPerformance(ActorPopulation actors) => this.actors = actors;

        public void BindTraitMultiplier(Func<string, string, double> multiplier, Func<string, long> revision = null, Func<string, bool> hasLive = null)
        {
            traitMultiplier = multiplier;
            traitRevision = revision;
            hasLiveTraits = hasLive;
        }

        public void Configure(Dictionary<string, CharacterPerformance> definitions, IEnumerable<string> skills, CharacterPerformance nutrition)
        {
            performance = new Dictionary<string, CharacterPerformance>(definitions, definitions.Comparer);
            formulaIds = new Dictionary<CharacterPerformance, string>(performance.Count);
            foreach (var pair in performance)
                if (pair.Value != null && !formulaIds.ContainsKey(pair.Value))
                    formulaIds.Add(pair.Value, pair.Key);
            actors.ConfigureProficiencies(skills);
            nutritionEfficiency = nutrition;
        }

        public void CopyDefinitionsTo(ActorPerformance target)
        {
            target.performance = performance;
            target.formulaIds = formulaIds;
            target.nutritionEfficiency = nutritionEfficiency;
        }

        private double ScaleByTraits(string actorId, string formulaId, double value)
        {
            if (traitMultiplier == null || formulaId == null || value == 0) return value;
            return value * traitMultiplier(actorId, formulaId);
        }

        public bool TryRead(string actorId, string formulaId, out double value) =>
            TryRead(actorId, formulaId, null, null, out value);

        public bool TryRead(string actorId, string formulaId, string primarySkill, string secondarySkill, out double value)
        {
            value = 0;
            if (formulaId == null || performance == null || !performance.TryGetValue(formulaId, out var formula) ||
                !actors.TryFindParticipant(actorId, out var actor)) return false;
            if (!formula.TryEvaluate(actor, primarySkill, secondarySkill, out value)) return false;
            value = ScaleByTraits(actorId, formulaId, value);
            return true;
        }

        public Func<double?> Bind(string actorId, string formulaId)
        {
            if (performance == null || !performance.TryGetValue(formulaId, out var formula) ||
                !actors.TryFindParticipant(actorId, out var actor)) throw new InvalidOperationException("Missing resident or formula: " + actorId + " / " + formulaId);

            double? ReadCurrent() => formula.TryEvaluate(actor, null, null, out var value)
                ? ScaleByTraits(actorId, formulaId, value) : (double?)null;
            if (formula.Primary != null) return ReadCurrent;

            // Body-only formulas share the same invalidation as the worker's walking capacity and trait membership.
            long lastRevision = -1;
            long lastTraitRevision = -1;
            double? lastValue = null;
            return () =>
            {
                if (hasLiveTraits != null && hasLiveTraits(actorId)) return ReadCurrent();
                long revision = actor.CapacityRevision;
                long currentTraitRevision = traitRevision?.Invoke(actorId) ?? 0;
                if (lastRevision != revision || lastTraitRevision != currentTraitRevision)
                {
                    lastValue = ReadCurrent();
                    lastRevision = revision;
                    lastTraitRevision = currentTraitRevision;
                }
                return lastValue;
            };
        }

        public double Rate(string actorId, CharacterPerformance formula)
        {
            if (formula == null) return 1;
            if (!actors.TryFindParticipant(actorId, out var actor) || !formula.TryEvaluate(actor, null, null, out double value)) return 0;
            return formulaIds != null && formulaIds.TryGetValue(formula, out var formulaId)
                ? ScaleByTraits(actorId, formulaId, value) : value;
        }

        public double Rate(string actorId, string formulaId) =>
            formulaId == null ? 1 : TryRead(actorId, formulaId, out double value) ? value : 0;

        // A configured action can be unavailable because a required body capacity is impaired.
        // Missing configuration/identity is still an error for an execution consumer.
        public double ReadAvailableRate(string actorId, string formulaId)
        {
            if (formulaId == null || performance == null || !performance.TryGetValue(formulaId,out var formula) ||
                !actors.TryFindParticipant(actorId,out var actor))
                throw new InvalidOperationException("Missing resident or formula: " + actorId + " / " + formulaId);
            if (formula.RequiresContext) throw new InvalidOperationException("Action rate requires skill context: " + formulaId);
            if (formula.Primary != null && !actor.TryReadProficiency(formula.Primary,out _) ||
                formula.Secondary != null && !actor.TryReadProficiency(formula.Secondary,out _))
                throw new InvalidOperationException("Missing action proficiency: " + actorId + " / " + formulaId);
            return formula.TryEvaluate(actor,null,null,out double value) ? ScaleByTraits(actorId, formulaId, value) : 0;
        }

        public void Credit(string actorId, string formulaId, double units)
        {
            if (formulaId != null && performance != null && performance.TryGetValue(formulaId, out var rule))
                Credit(actorId, rule, units);
        }

        public void Credit(string actorId, CharacterPerformance rule, double units)
        {
            // These jobs credit the fixed primary trade. Workshop recipes can select a secondary trade for the rate.
            if (rule?.Primary != null) actors.CreditCompletedWork(actorId, rule.Primary, units);
        }

        public double NutritionRate(string id)
        {
            if (nutritionEfficiency == null) return 1;
            if (!actors.TryFindParticipant(id, out var actor)) throw new InvalidOperationException("Missing diner: " + id);
            if (!nutritionEfficiency.TryEvaluate(actor, null, null, out double value)) return 0;
            return formulaIds != null && formulaIds.TryGetValue(nutritionEfficiency, out var formulaId)
                ? ScaleByTraits(id, formulaId, value) : value;
        }
    }
}
