using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Construction;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;
using UnityEngine;

namespace DungeonStory.World.Content
{
    public sealed class ContentRelations
    {
        private readonly HashSet<WorldTagSO> tags;
        private readonly HashSet<MonsterFormSO> forms;
        private readonly HashSet<ConstructionSkillSO> skills;
        private readonly HashSet<CharacterPerformanceSO> formulas;
        private readonly Func<WorkProficiencySO, string> requireProficiency;
        internal string WorkProficiency(WorkProficiencySO skill) => requireProficiency(skill);
        public string Performance(CharacterPerformanceSO formula) => !formula ? null :
            formulas != null && formulas.Contains(formula) ? formula.Id : throw new ArgumentException("Unregistered formula " + formula.name);
        public string WorkSpeed(CharacterPerformanceSO formula) => formula && formulas.Contains(formula) && formula.IsWorkSpeed
            ? formula.Id : throw new ArgumentException($"Missing or invalid work speed formula {formula?.name}.");
        public string Skill(ConstructionSkillSO skill) => skill && skills.Contains(skill)
            ? skill.Id : throw new ArgumentException($"Missing or unregistered construction skill '{skill?.name}'.");
        internal string MonsterForm(MonsterFormSO form) => form && forms.Contains(form)
            ? form.Id : throw new ArgumentException("Unregistered monster form.");
        public string Tag(WorldTagSO tag) => tag && tags.Contains(tag) ? tag.Key : throw new ArgumentException("Missing or unregistered tag: " + tag);
        private readonly Predicate<string> acceptsCountedItem;
        private readonly Action<string, float, int> validateSourceDefinition;
        private readonly HashSet<WorldItemSO> items;
        private readonly HashSet<EnvironmentChannelSO> channels;
        private readonly HashSet<FluidOriginSO> origins;
        private readonly HashSet<FluidQualitySO> qualities;
        public ContentRelations(Predicate<string> acceptsCountedItem, Action<string, float, int> validateSourceDefinition,
            HashSet<WorldItemSO> items, HashSet<EnvironmentChannelSO> channels,
            HashSet<FluidOriginSO> origins, HashSet<FluidQualitySO> qualities, HashSet<WorldTagSO> tags, HashSet<MonsterFormSO> forms,
            HashSet<ConstructionSkillSO> skills, HashSet<CharacterPerformanceSO> formulas,
            Func<WorkProficiencySO, string> requireProficiency)
        {
            this.acceptsCountedItem = acceptsCountedItem;
            this.validateSourceDefinition = validateSourceDefinition;
            this.tags = tags;
            this.forms = forms;
            this.skills = skills;
            this.formulas = formulas;
            this.requireProficiency = requireProficiency;
            this.items = items; this.channels = channels; this.origins = origins; this.qualities = qualities;
        }

        internal string Origin(FluidOriginSO origin) => origin != null && origins.Contains(origin)
            ? origin.Id : throw new ArgumentException("Missing or unregistered fluid origin.");
        internal string Quality(FluidQualitySO quality) => quality != null && qualities.Contains(quality)
            ? quality.Id : throw new ArgumentException("Missing or unregistered fluid quality.");

        public string Item(WorldItemSO item)
        {
            string id = RegisteredItem(item);
            if (!acceptsCountedItem(id))
                throw new ArgumentException($"Individual item {id} cannot be used as a counted material.");
            return id;
        }

        internal string RegisteredItem(WorldItemSO item) => item != null && items.Contains(item)
            ? item.Id : throw new ArgumentException($"Missing or unregistered item {item?.name}.");

        internal string Channel(EnvironmentChannelSO channel, float strength, int radius)
        {
            if (channel == null || !channels.Contains(channel))
                throw new ArgumentException($"Missing or unregistered environment channel {channel?.name}.");
            validateSourceDefinition(channel.Id, strength, radius);
            return channel.Id;
        }
    }
}

