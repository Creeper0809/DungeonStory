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
