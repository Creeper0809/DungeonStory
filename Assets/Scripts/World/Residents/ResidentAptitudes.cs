using System;
using System.Collections.Generic;
using DungeonStory.World.Content;
using UnityEngine;
using Random = System.Random;

namespace DungeonStory.World.Residents
{
    // One immutable definition per proficiency. The profile owns only its selection.
    public sealed class ResidentAptitude
    {
        public string SkillId { get; }
        public string Label { get; }
        public string Scope { get; }
        public bool Combat { get; }
        public double SpeedMultiplier => Bonuses.SpeedMultiplier;
        public double ExperienceMultiplier => Bonuses.ExperienceMultiplier;
        public double FatigueMultiplier => Bonuses.FatigueMultiplier;
        public double MaxMood => Bonuses.MaxMood;
        private AptitudeBonuses Bonuses { get; }
        internal string Axis { get; }
        internal double Preference { get; }

        internal ResidentAptitude(string skill, string label, string scope, bool combat, string axis, double preference,
            AptitudeBonuses bonuses)
        {
            SkillId = skill;
            Combat = combat;
            Scope = scope;
            Label = label;
            Axis = axis;
            Preference = preference;
            Bonuses = bonuses;
        }
    }

    internal sealed class AptitudeBonuses
    {
        internal double SpeedMultiplier { get; }
        internal double ExperienceMultiplier { get; }
        internal double FatigueMultiplier { get; }
        internal double MaxMood { get; }
        internal string FatigueNeedId { get; }
        internal double MoodPerUnit { get; }
        internal double MoodDecayPerSecond { get; }

        internal AptitudeBonuses(double speed, double experience, double fatigue, string need, double mood, double gain, double decay)
        {
            SpeedMultiplier = speed;
            ExperienceMultiplier = experience;
            FatigueMultiplier = fatigue;
            FatigueNeedId = need;
            MaxMood = mood;
            MoodPerUnit = gain;
            MoodDecayPerSecond = decay;
        }
    }

    [Serializable]
    public sealed class ResidentAptitudeSettings
    {
        internal bool Configured => choices != null && choices.Length > 0;
        [Serializable] private struct Candidate
        {
            public WorkProficiencySO skill;
            public string scope;
            public bool combat;
            public ResidentPersonalityAxisSO axis;
            [Range(-1, 1)] public float preference;
        }

        [SerializeField] private Candidate[] choices = Array.Empty<Candidate>();
        [SerializeField, Min(1)] private int minimum = 1, maximum = 3;
        [SerializeField] private ResidentNeedSO fatigueNeed;
        [SerializeField, Min(1)] private double speedMultiplier = 1.1, experienceMultiplier = 1.25;
        [SerializeField, Range(0, 1)] private double fatigueMultiplier = .9;
        [SerializeField, Min(0)] private double maxMood = 5, moodPerUnit = .25, moodDecayPerSecond = .01;
        [SerializeField] private WorkProficiencySO[] dungeonBorn = Array.Empty<WorkProficiencySO>();
        [SerializeField] private WorkProficiencySO[] newcomers = Array.Empty<WorkProficiencySO>();
        [SerializeField] private WorkProficiencySO[] formerCaptives = Array.Empty<WorkProficiencySO>();

        internal ResidentAptitudePool Compile(ResidentRoutine routine, IReadOnlyDictionary<string, string[]> backgrounds,
            IReadOnlyDictionary<WorkProficiencySO, string> skills)
        {
            if (choices == null || minimum < 1 || maximum < minimum || maximum > choices.Length ||
                !fatigueNeed || !routine.TryFindNeed(fatigueNeed.Id, out _) ||
                !double.IsFinite(speedMultiplier) || speedMultiplier < 1 ||
                !double.IsFinite(experienceMultiplier) || experienceMultiplier < 1 ||
                !double.IsFinite(fatigueMultiplier) || fatigueMultiplier < 0 || fatigueMultiplier > 1 ||
                !double.IsFinite(maxMood) || maxMood < 0 || !double.IsFinite(moodPerUnit) || moodPerUnit < 0 ||
                !double.IsFinite(moodDecayPerSecond) || moodDecayPerSecond < 0)
                throw new ArgumentException("Invalid resident aptitude settings.");
            var bonuses = new AptitudeBonuses(speedMultiplier, experienceMultiplier, fatigueMultiplier, fatigueNeed.Id,
                maxMood, moodPerUnit, moodDecayPerSecond);
            var options = new ResidentAptitude[choices.Length];
            for (int i = 0; i < choices.Length; i++)
            {
                var c = choices[i];
                if (!c.skill || !skills.TryGetValue(c.skill, out var label) || string.IsNullOrWhiteSpace(label) ||
                    string.IsNullOrWhiteSpace(c.scope) ||
                    !float.IsFinite(c.preference) || Math.Abs(c.preference) > 1 || (c.preference != 0 && !c.axis))
                    throw new ArgumentException($"Invalid aptitude at {i}: {c.skill}");
                options[i] = new ResidentAptitude(c.skill.Id, label, c.scope, c.combat, c.axis ? c.axis.Id : null,
                    c.preference, bonuses);
            }
            string[] Keys(WorkProficiencySO[] set) => Array.ConvertAll(set, item =>
                item ? item.Id : throw new ArgumentException("Missing background proficiency reference."));
            return new ResidentAptitudePool(options, bonuses, minimum, maximum, backgrounds,
                Keys(dungeonBorn), Keys(newcomers), Keys(formerCaptives));
        }
    }

    internal enum AptitudeOrigin { Settlement, Birth, Recruitment, Captivity }

    internal sealed class ResidentAptitudePool
    {
        private readonly Dictionary<string, ResidentAptitude> byId = new(StringComparer.Ordinal);
        private readonly Dictionary<string, string[]> stories = new(StringComparer.Ordinal);
        private readonly ResidentAptitude[] choices;
        internal AptitudeBonuses Bonuses { get; }
        private readonly string[] born, joined, captive;
        private readonly int minimum, maximum;

        internal ResidentAptitudePool(ResidentAptitude[] choices, AptitudeBonuses bonuses, int minimum, int maximum,
            IReadOnlyDictionary<string, string[]> backgrounds, string[] born, string[] joined, string[] captive)
        {
            Bonuses = bonuses;
            this.choices = choices;
            this.minimum = minimum;
            this.maximum = maximum;
            foreach (var choice in choices) byId.Add(choice.SkillId, choice);
            string[] Validate(string[] ids)
            {
                var unique = new HashSet<string>(StringComparer.Ordinal);
                foreach (var id in ids)
                    if (string.IsNullOrEmpty(id) || !byId.ContainsKey(id) || !unique.Add(id))
                        throw new ArgumentException("Unknown or repeated background proficiency: " + id);
                return (string[])ids.Clone();
            }
            this.born = Validate(born);
            this.joined = Validate(joined);
            this.captive = Validate(captive);
            foreach (var pair in backgrounds) stories.Add(pair.Key, Validate(pair.Value));
        }

        internal int Maximum => maximum;
        internal int Minimum => minimum;
        internal IEnumerable<ResidentAptitude> Options { get { foreach (var choice in choices) yield return choice; } }
        internal bool HasBackground(string key) => stories.ContainsKey(key);
        internal bool AllowsFirst(string key, string skill) =>
            !stories.TryGetValue(key, out var pool) || pool.Length == 0 || Array.IndexOf(pool, skill) >= 0;

        internal IReadOnlyList<ResidentAptitude> Select(string id, int? seed, AptitudeOrigin origin,
            string background, Func<string, double> readAxis)
        {
            // Never advance the trait or family RNG. Legacy residents use the same seed on every load.
            int key = seed ?? 0;
            foreach (var c in id) key = unchecked(key * 31 + c);
            var random = new Random(key);
            var preferred = origin switch
            {
                AptitudeOrigin.Birth => born,
                AptitudeOrigin.Captivity => captive,
                AptitudeOrigin.Recruitment => joined,
                _ => stories.TryGetValue(background ?? id, out var story) ? story : joined
            };
            int count = random.Next(minimum, maximum + 1);
            var picked = new ResidentAptitude[count];
            var weights = new double[choices.Length];
            for (int i = 0; i < choices.Length; i++)
            {
                var choice = choices[i];
                double bias = choice.Axis == null ? 0 : readAxis(choice.Axis);
                weights[i] = Math.Pow(4, Math.Clamp(bias, -1, 1) * choice.Preference);
            }
            // Reserve the first draw for the character's story, then draw from all remaining skills.
            for (int slot = 0; slot < count; slot++)
            {
                bool Eligible(int i) => weights[i] > 0 && (slot != 0 || preferred.Length == 0 ||
                    Array.IndexOf(preferred, choices[i].SkillId) >= 0);
                double total = 0;
                for (int i = 0; i < choices.Length; i++) if (Eligible(i)) total += weights[i];
                double roll = random.NextDouble() * total;
                for (int i = 0; i < choices.Length; i++)
                {
                    if (!Eligible(i)) continue;
                    roll -= weights[i];
                    if (roll >= 0) continue;
                    picked[slot] = choices[i];
                    weights[i] = 0;
                    break;
                }
                if (picked[slot] == null) throw new InvalidOperationException("No eligible resident aptitude: " + id);
            }
            return Array.AsReadOnly(picked);
        }

        internal IReadOnlyList<ResidentAptitude> Restore(string id, string[] keys)
        {
            if (keys == null || keys.Length < minimum || keys.Length > maximum)
                throw new ArgumentException("Invalid aptitude count for " + id);
            var items = new ResidentAptitude[keys.Length];
            for (int i = 0; i < items.Length; i++)
                if (string.IsNullOrEmpty(keys[i]) || !byId.TryGetValue(keys[i], out items[i]) || Array.IndexOf(keys, keys[i]) != i)
                    throw new ArgumentException("Invalid saved aptitude for " + id + ": " + keys[i]);
            return Array.AsReadOnly(items);
        }
    }
}
