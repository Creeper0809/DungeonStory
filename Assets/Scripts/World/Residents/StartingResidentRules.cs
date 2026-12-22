using System;
using System.Collections.Generic;

namespace DungeonStory.World.Residents
{
    // Detached from the simulation. Neither a search nor a cancelled roll advances the world's RNG.
    public sealed class StartingResidentRules
    {
        private readonly ResidentRoutine routine;
        private readonly ResidentAptitudePool pool;
        internal StartingResidentRules(ResidentRoutine routine, ResidentAptitudePool pool)
        {
            this.routine = routine ?? throw new InvalidOperationException("No resident routine configured.");
            this.pool = pool ?? throw new InvalidOperationException("No starting aptitudes configured.");
        }

        public (IReadOnlyList<ResidentTraitDefinition> traits, IReadOnlyList<ResidentAptitude> aptitudes)
            Draw(string actor, int seed, string background)
        {
            var traits = new ResidentTraits(routine);
            if (!traits.TryPrepareSettlement(new Random(seed), out var apply))
                throw new InvalidOperationException("Invalid starting traits for " + actor);
            apply?.Invoke();
            return (traits.Owned, pool.Select(actor, seed, AptitudeOrigin.Settlement, background,
                axis => traits.ReadPersonalityAxis(axis, default)));
        }

        public IEnumerable<ResidentAptitude> Aptitudes => pool.Options;
        public IEnumerable<ResidentTraitDefinition> Traits
        {
            get
            {
                var seen = new HashSet<string>();
                foreach (var group in routine.StartingTraits)
                    foreach (var option in group.Candidates)
                        if (seen.Add(option.trait.Id)) yield return option.trait;
            }
        }

        public string CheckSelection(ISet<string> required, ISet<string> excluded, IEnumerable<string> stories)
        {
            int wanted = 0, available = 0;
            foreach (var skill in pool.Options)
            {
                if (required.Contains(skill.SkillId)) wanted++;
                if (!excluded.Contains(skill.SkillId)) available++;
            }
            if (wanted > pool.Maximum || available < pool.Minimum)
                return $"작업 적성은 {pool.Minimum}~{pool.Maximum}개까지 선택할 수 있어요.";
            bool possible = pool.Minimum == 0;
            foreach (var story in stories)
                foreach (var skill in pool.Options)
                    if (!excluded.Contains(skill.SkillId) && (wanted < pool.Maximum || required.Contains(skill.SkillId)) &&
                        pool.AllowsFirst(story, skill.SkillId)) possible = true;
            if (!possible) return "선택한 배경과 맞는 작업 적성이 없어요.";
            foreach (var group in routine.StartingTraits)
            {
                if (!group.FillsRange)
                {
                    int requested = 0;
                    foreach (var item in group.Candidates)
                        if (required.Contains(item.trait.Id) && ++requested > 1) return "함께 가질 수 없는 특성을 골랐어요.";
                    continue;
                }
                var taken = new HashSet<string>();
                var families = new HashSet<string>();
                foreach (var (trait, family) in group.Candidates)
                {
                    string key = string.IsNullOrEmpty(family) ? trait.Id : family;
                    if (!excluded.Contains(trait.Id)) families.Add(key);
                    if (required.Contains(trait.Id) && !taken.Add(key))
                        return "함께 가질 수 없는 성격이나 특성을 골랐어요.";
                }
                if (taken.Count > group.Maximum || families.Count < group.Minimum)
                    return "필수·제외 조건에 맞는 성격이나 특성 조합이 없어요.";
            }
            return null;
        }
    }
}
