using System;
using System.Collections.Generic;

namespace DungeonStory.World.Residents
{
    public readonly struct InitialProficiency
    {
        public string SkillId { get; }
        public double Experience { get; }

        public InitialProficiency(string skillId, double experience)
        {
            if (string.IsNullOrWhiteSpace(skillId)) throw new ArgumentException("Missing initial proficiency ID.", nameof(skillId));
            if (!double.IsFinite(experience) || experience < 0 || experience > CharacterPractice.Maximum)
                throw new ArgumentOutOfRangeException(nameof(experience));
            SkillId = skillId;
            Experience = experience;
        }
    }

    public readonly struct InitialHealthCondition
    {
        public string Id { get; }
        public string Slot { get; }
        public bool IsImplant { get; }

        public InitialHealthCondition(string id, string slot = null, bool isImplant = false)
        {
            if (string.IsNullOrWhiteSpace(id) || ((slot != null || isImplant) && string.IsNullOrWhiteSpace(slot)))
                throw new ArgumentException("Missing initial condition ID or body slot.");
            Id = id;
            Slot = slot;
            IsImplant = isImplant;
        }
    }

    // A creation input, never a second owner of a living character's state.
    public sealed class CharacterOriginProfile
    {
        public int Seed { get; }
        public double? StartingAge { get; }
        public IReadOnlyList<InitialHealthCondition> StartingHealth { get; }
        public string StartingBackground { get; }
        public string Species { get; }
        public string DisplayName { get; }
        public IReadOnlyList<InitialProficiency> Proficiencies { get; }

        public CharacterOriginProfile(int seed, IReadOnlyList<InitialProficiency> proficiencies, string displayName = null, string species = null,
            double? startingAge = null, string startingIllness = null, string startingBackground = null,
            IReadOnlyList<InitialHealthCondition> startingHealth = null)
        {
            if (proficiencies == null) throw new ArgumentNullException(nameof(proficiencies));
            var copy = new InitialProficiency[proficiencies.Count];
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < copy.Length; i++)
            {
                var entry = proficiencies[i];
                if (string.IsNullOrWhiteSpace(entry.SkillId) || !seen.Add(entry.SkillId) ||
                    !double.IsFinite(entry.Experience) || entry.Experience < 0 || entry.Experience > CharacterPractice.Maximum)
                    throw new ArgumentException("Invalid or repeated initial proficiency.", nameof(proficiencies));
                copy[i] = entry;
            }
            if (startingAge is double age && (!double.IsFinite(age) || age < 0))
                throw new ArgumentOutOfRangeException(nameof(startingAge));
            if (startingIllness != null)
            {
                if (startingHealth != null) throw new ArgumentException("Specify starting health only once.");
                startingHealth = new[] { new InitialHealthCondition(startingIllness) };
            }
            if (startingHealth == null || startingHealth.Count == 0) StartingHealth = Array.Empty<InitialHealthCondition>();
            else
            {
                seen.Clear();
                var slots = new HashSet<string>(StringComparer.Ordinal);
                var conditions = new InitialHealthCondition[startingHealth.Count];
                for (int i = 0; i < conditions.Length; i++)
                {
                    var c = startingHealth[i];
                    if (string.IsNullOrWhiteSpace(c.Id) || !seen.Add(c.Id) || c.Slot != null && !slots.Add(c.Slot))
                        throw new ArgumentException("Invalid or repeated starting condition or slot: " + c.Id, nameof(startingHealth));
                    conditions[i] = c;
                }
                StartingHealth = Array.AsReadOnly(conditions);
            }
            if (startingBackground != null && string.IsNullOrWhiteSpace(startingBackground))
                throw new ArgumentException("Empty starting background.", nameof(startingBackground));
            StartingAge = startingAge;
            StartingBackground = startingBackground;
            Seed = seed;
            if (species != null && string.IsNullOrWhiteSpace(species)) throw new ArgumentException("Empty species.");
            Species = species;
            if (displayName != null && string.IsNullOrWhiteSpace(displayName)) throw new ArgumentException("Empty character name.", nameof(displayName));
            DisplayName = displayName;
            Proficiencies = Array.AsReadOnly(copy);
        }
    }
}
