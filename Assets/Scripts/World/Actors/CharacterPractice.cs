using System;
using System.Collections.Generic;

namespace DungeonStory.World.Residents
{
    [Serializable] public struct SavedWorkProficiency
    {
        public string id;
        public double experience;
    }

    [Serializable] public sealed class SavedActorPractice
    {
        public string actorId;
        public SavedWorkProficiency[] proficiencies;
    }

    public enum ProficiencyTier { Novice, Apprentice, Skilled, Expert, Master }

    // Read-only scale over the existing practice curve. Rates and saves still use the original XP.
    public readonly struct ProficiencyProgress
    {
        public const int MaximumLevel = 20;
        public int Level { get; }
        public ProficiencyTier Tier { get; }
        public double? NextLevelExperience { get; }

        private static readonly (double xp, int level, ProficiencyTier tier)[] Milestones =
        {
            (CharacterPractice.Novice, 0, ProficiencyTier.Novice),
            (CharacterPractice.Apprentice, 5, ProficiencyTier.Apprentice),
            (CharacterPractice.Skilled, 10, ProficiencyTier.Skilled),
            (CharacterPractice.Expert, 15, ProficiencyTier.Expert),
            (CharacterPractice.Master, 19, ProficiencyTier.Master),
            (CharacterPractice.Maximum, MaximumLevel, ProficiencyTier.Master)
        };

        public ProficiencyProgress(double experience)
        {
            if (!double.IsFinite(experience) || experience < CharacterPractice.Novice || experience > CharacterPractice.Maximum)
                throw new ArgumentOutOfRangeException(nameof(experience));
            for (int i = 1; i < Milestones.Length; i++)
            {
                var end = Milestones[i];
                if (experience >= end.xp) continue;
                var start = Milestones[i - 1];
                double cost = (end.xp - start.xp) / (end.level - start.level);
                Level = start.level + (int)((experience - start.xp) / cost);
                Tier = start.tier;
                NextLevelExperience = start.xp + (Level + 1 - start.level) * cost;
                return;
            }
            Level = MaximumLevel;
            Tier = ProficiencyTier.Master;
            NextLevelExperience = null;
        }
    }

    // Allocated only after this character earns experience, retained across jobs and visits.
    internal sealed class CharacterPractice
    {
        internal const double Novice = 0, Apprentice = 100, Skilled = 400, Expert = 1200, Master = 3000, Maximum = 3060;

        internal static double Interpolate(double xp, double a, double b, double c, double d, double e, double f)
        {
            xp = Math.Max(Novice, Math.Min(Maximum, xp));
            if (xp <= Apprentice) return Segment(xp, Novice, Apprentice, a, b);
            if (xp <= Skilled) return Segment(xp, Apprentice, Skilled, b, c);
            if (xp <= Expert) return Segment(xp, Skilled, Expert, c, d);
            if (xp <= Master) return Segment(xp, Expert, Master, d, e);
            return Segment(xp, Master, Maximum, e, f);
        }

        private static double Segment(double xp, double lower, double upper, double before, double after) =>
            before + (after - before) * ((xp - lower) / (upper - lower));
        private readonly Dictionary<string, double> experience = new(StringComparer.Ordinal);

        internal double Read(string id) => experience.TryGetValue(id, out var xp) ? xp : 0;

        internal bool Credit(string skill, double xp, double ceiling)
        {
            double before = Read(skill);
            if (before >= ceiling) return false;
            double after = Math.Min(ceiling, before + xp);
            if (before == after) return false;
            experience[skill] = after;
            return true;
        }

        internal SavedWorkProficiency[] Capture()
        {
            var rows = new SavedWorkProficiency[experience.Count];
            int index = 0;
            foreach (var pair in experience) rows[index++] = new SavedWorkProficiency { id = pair.Key, experience = pair.Value };
            return rows;
        }

        internal static CharacterPractice FromSaved(SavedWorkProficiency[] rows, HashSet<string> registered)
        {
            if (rows == null || rows.Length == 0) throw new ArgumentException("Missing character proficiency.");
            var practice = new CharacterPractice();
            foreach (var row in rows)
                if (registered == null || !registered.Contains(row.id) || !double.IsFinite(row.experience) ||
                    row.experience <= 0 || row.experience > Maximum || !practice.experience.TryAdd(row.id, row.experience))
                    throw new ArgumentException("Invalid saved character proficiency: " + row.id);
            return practice;
        }
    }
}
