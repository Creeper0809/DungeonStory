using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;

namespace DungeonStory.World.Content
{
    // One compilation per world catalog so shared slots, identities and formula inputs resolve consistently.
    public sealed class BodyContentCompiler
    {
        private readonly Dictionary<string, BodyCapacitySO> capacities = new(StringComparer.Ordinal);
        private readonly Dictionary<string, NeedBurdenSO> burdens = new(StringComparer.Ordinal);
        private readonly Dictionary<string, WorkProficiencySO> proficiencies = new(StringComparer.Ordinal);

        public IEnumerable<KeyValuePair<string, ResidentNeedSO>> RequiredNeeds =>
            burdens.Select(pair => new KeyValuePair<string, ResidentNeedSO>(pair.Key, pair.Value.Need));

        public IEnumerable<string> ProficiencyIds => proficiencies.Keys;

        public BodyContentCompiler() { }

        public BodyContentCompiler(BodyPlanSO[] plans, BodyCapacitySO walkingCapacity,
            Predicate<CharacterPerformanceSO> registeredPerformance, Predicate<EnvironmentChannelSO> registeredGas,
            out BodyPlan[] compiledPlans, Predicate<WorldItemSO> registeredItem = null)
        {
            var parts = new Dictionary<string, BodyPartSO>(StringComparer.Ordinal);
            capacities.Add(walkingCapacity.Id, walkingCapacity);
            compiledPlans = Array.ConvertAll(plans, plan =>
                plan.Compile(parts, capacities, burdens, registeredPerformance, registeredGas, registeredItem));
        }

        public CharacterPerformance CompileFormula(CharacterPerformanceSO formula) =>
            formula.CompileFormula(capacities, proficiencies);

        public string RequireProficiency(WorkProficiencySO skill) =>
            skill && proficiencies.TryGetValue(skill.Id, out var known) && known == skill ? skill.Id :
            throw new ArgumentException("Missing or unregistered proficiency: " + skill?.name);
    }
}
