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

    // A creation input, never a second owner of a living character's state.
    public sealed class CharacterOriginProfile
    {
        public int Seed { get; }
        public string Species { get; }
        public string DisplayName { get; }
        public IReadOnlyList<InitialProficiency> Proficiencies { get; }

        public CharacterOriginProfile(int seed, IReadOnlyList<InitialProficiency> proficiencies, string displayName = null, string species = null)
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
            Seed = seed;
            if (species != null && string.IsNullOrWhiteSpace(species)) throw new ArgumentException("Empty species.");
            Species = species;
            if (displayName != null && string.IsNullOrWhiteSpace(displayName)) throw new ArgumentException("Empty character name.", nameof(displayName));
            DisplayName = displayName;
            Proficiencies = Array.AsReadOnly(copy);
        }
    }
}
