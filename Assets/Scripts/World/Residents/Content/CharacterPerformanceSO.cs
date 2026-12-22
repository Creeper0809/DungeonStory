using System;
using System.Collections.Generic;
using DungeonStory.World.Runtime;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Residents/Character Performance")]
    public class CharacterPerformanceSO : BodyCapacityInputsSO
    {
        [SerializeField] private string displayName, effectTarget, executionWorkType;
        [SerializeField] private PerformanceDomain domain;
        [SerializeField] private PerformanceChannel resultChannel;
        [SerializeField, Min(0)] private double baseValue = 1;
        [SerializeField] private WorkProficiencySO primaryProficiency, secondaryProficiency;
        [SerializeField] private string primarySelector, secondarySelector;
        [SerializeField, Range(0, 1)] private double secondaryWeight;

        internal string DisplayName => string.IsNullOrWhiteSpace(displayName) ? name : displayName;

        public bool RequiresSkillContext => !string.IsNullOrEmpty(primarySelector) || !string.IsNullOrEmpty(secondarySelector);

        public bool IsWorkSpeed => domain == PerformanceDomain.Work && resultChannel == PerformanceChannel.Speed &&
            !RequiresSkillContext;

        public bool AcceptsWorkContext(WorkProficiencySO secondary) =>
            domain == PerformanceDomain.Work && resultChannel == PerformanceChannel.Speed &&
            string.IsNullOrEmpty(primarySelector) && (secondary != null) == !string.IsNullOrEmpty(secondarySelector);

        internal CharacterPerformance CompileFormula(Dictionary<string, BodyCapacitySO> capacities,
            Dictionary<string, WorkProficiencySO> skills)
        {
            string Resolve(WorkProficiencySO skill, string selector)
            {
                if (!string.IsNullOrEmpty(selector))
                {
                    if (skill || !selector.StartsWith("selector:", StringComparison.Ordinal))
                        throw new ArgumentException("Invalid proficiency selector on " + name);
                    return selector;
                }
                if (!skill) return null;
                if (skills.TryGetValue(skill.Id, out var existing) && existing != skill)
                    throw new ArgumentException("Conflicting proficiency on " + name);
                skills[skill.Id] = skill;
                return skill.Id;
            }
            var primary = Resolve(primaryProficiency, primarySelector);
            var secondary = Resolve(secondaryProficiency, secondarySelector);
            if (!double.IsFinite(baseValue) || baseValue < 0 || !Enum.IsDefined(typeof(PerformanceChannel), resultChannel) ||
                !double.IsFinite(secondaryWeight) || secondaryWeight < 0 || secondaryWeight > 1 ||
                (secondaryWeight > 0) != (secondary != null) || (secondary != null && primary == null))
                throw new ArgumentException("Invalid performance formula " + Id);
            return new CharacterPerformance(CompileCapacity(capacities), baseValue, resultChannel, primary, secondary, secondaryWeight, DisplayName, domain);
        }
    }
}
