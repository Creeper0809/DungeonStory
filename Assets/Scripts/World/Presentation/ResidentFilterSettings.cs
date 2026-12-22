using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.GameStart;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;

namespace DungeonStory.World.Presentation
{
    [Serializable]
    internal sealed class ResidentFilterSettings
    {
        public int minAge, maxAge;
        public string sex = "";
        public bool healthyOnly;
        public string[] avoidedIllnesses = Array.Empty<string>(), species = Array.Empty<string>(), backgrounds = Array.Empty<string>(),
            required = Array.Empty<string>(), excluded = Array.Empty<string>();
        public int[] minLevels, maxLevels;

        internal bool Active(StartingBudget budget) => minAge != budget.MinimumAge || maxAge != budget.MaximumAge ||
            healthyOnly || avoidedIllnesses.Length > 0 || sex.Length > 0 || species.Length > 0 || backgrounds.Length > 0 ||
            required.Length + excluded.Length > 0 || minLevels.Any(level => level > 0) || maxLevels.Any(level => level < 10);

        internal string Validate(NewGameDraft draft, ResidentFilterOptions options, out bool singleStory)
        {
            singleStory = false;
            if (minAge > maxAge || minAge < draft.Budget.MinimumAge || maxAge > draft.Budget.MaximumAge)
                return "나이 범위를 확인해 주세요.";
            var wants = new HashSet<string>(required);
            var banned = new HashSet<string>(excluded);
            if (wants.Overlaps(banned)) return "필수와 제외 조건이 겹쳐요.";
            int minimum = 0;
            for (int i = 0; i < draft.Skills.Count; i++)
            {
                var range = draft.Skills[i];
                int trainedXp = draft.Budget.MinimumExperience(range, true);
                int trainedLevel = new ProficiencyProgress(trainedXp).Level;
                if (maxLevels[i] < trainedLevel)
                {
                    if (wants.Contains(range.Id))
                        return $"{range.Label} 적성은 최소 {trainedLevel}레벨이에요. 최대 레벨을 높여 주세요.";
                    // Even an optional aptitude can't meet this cap. Check story eligibility with it excluded.
                    banned.Add(range.Id);
                }
                int xp = wants.Contains(range.Id) ? trainedXp : range.Minimum;
                while (new ProficiencyProgress(xp).Level < minLevels[i])
                {
                    double? next = new ProficiencyProgress(xp).NextLevelExperience;
                    if (!next.HasValue || next.Value > range.Maximum) return range.Label + " 최소 레벨이 너무 높아요.";
                    xp = (int)Math.Ceiling(next.Value);
                }
                if (new ProficiencyProgress(xp).Level > maxLevels[i]) return range.Label + " 레벨 범위를 확인해 주세요.";
                minimum += draft.Budget.SkillCost(xp);
            }
            var stories = backgrounds.Length == 0 ? options.backgrounds.Select(item => item.id).ToArray() : backgrounds;
            string conflict = options.rules.CheckSelection(wants, banned, stories);
            if (conflict != null) return conflict;
            // A skill cap or a required aptitude can leave one eligible story, even without a story filter.
            singleStory = stories.Length == 1 ||
                stories.Count(id => options.rules.CheckSelection(wants, banned, new[] { id }) == null) == 1;
            int limit = draft.Budget.MaximumSkillBudget(maxAge, healthyOnly || avoidedIllnesses.Length == options.illnesses.Length, wants, banned,
                options.aptitudes.Count(skill => wants.Contains(skill.id)));
            return minimum > limit ? $"생성 점수가 부족해요. 기술 최소 {minimum:N0}점 / 가능 최대 {limit:N0}점" : null;
        }

        internal bool Matches(StartingResident resident, GridWorld preview)
        {
            var origin = resident.Origin;
            if (origin.StartingAge < minAge || origin.StartingAge > maxAge ||
                backgrounds.Length > 0 && Array.IndexOf(backgrounds, origin.StartingBackground) < 0 ||
                sex.Length > 0 && preview.Bodies.PreviewStartingSex(resident.Name, origin.Seed).ToString() != sex) return false;
            foreach (var state in origin.StartingHealth)
                if (healthyOnly || Array.IndexOf(avoidedIllnesses, state.Id) >= 0) return false;
            foreach (string key in required) if (!resident.Allocation.Features.Contains(key)) return false;
            foreach (string key in excluded) if (resident.Allocation.Features.Contains(key)) return false;
            for (int i = 0; i < minLevels.Length; i++)
            {
                int level = new ProficiencyProgress(origin.Proficiencies[i].Experience).Level;
                if (level < minLevels[i] || level > maxLevels[i]) return false;
            }
            return true;
        }
    }

    internal sealed class ResidentFilterOptions
    {
        internal readonly StartingResidentRules rules;
        internal readonly int minAge, maxAge;
        internal readonly (string id, string label)[] skills, species, backgrounds, illnesses, aptitudes, personalities, traits;

        internal ResidentFilterOptions(DemoScenarioSO scenario, GridWorld preview, NewGameDraft draft)
        {
            rules = preview.Residents.StartingRules();
            minAge = draft.Budget.MinimumAge;
            maxAge = draft.Budget.MaximumAge;
            skills = draft.Skills.Select(s => (s.Id, s.Label)).ToArray();
            var kinds = new Dictionary<string, string>();
            foreach (var slot in draft.Residents)
                if (preview.Appearance.TryRead(slot.Name, out var look)) kinds[look.Species] = look.SpeciesLabel;
            species = kinds.Select(pair => (pair.Key, pair.Value)).ToArray();
            backgrounds = scenario.BackgroundChoices;
            illnesses = scenario.IllnessChoices;
            aptitudes = rules.Aptitudes.Select(a => (a.SkillId, a.Label)).ToArray();
            personalities = rules.Traits.Where(t => t.PersonalityAxes.Count > 0).Select(t => (t.Id, t.Label)).ToArray();
            traits = rules.Traits.Where(t => t.PersonalityAxes.Count == 0).Select(t => (t.Id, t.Label)).ToArray();
        }
    }
}
