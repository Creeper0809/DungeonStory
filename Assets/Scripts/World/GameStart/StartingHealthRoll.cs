using System;
using System.Collections.Generic;
using DungeonStory.World.Residents;

namespace DungeonStory.World.GameStart
{
    // A starting condition may affect the whole body, one of several paired slots, or replace a part.
    public sealed class StartingHealthRoll
    {
        private readonly (string id, bool prosthesis, string[] slots, string group, double young, double old)[] choices;
        private readonly Dictionary<string, (double risk, double[] weights)> backgrounds = new(StringComparer.Ordinal);
        private readonly double additionalRate;
        internal string[] StoryIds { get; }

        public StartingHealthRoll(
            (string id, bool prosthesis, string[] slots, string group, double young, double old)[] options,
            (string id, double risk, string[] common)[] stories, double additionalRate, double commonWeight)
        {
            if (options.Length == 0 || stories.Length == 0 || !(additionalRate >= 0 && additionalRate <= 1) ||
                !double.IsFinite(commonWeight) || commonWeight <= 0)
                throw new ArgumentException("Invalid starting health distribution.");
            this.additionalRate = additionalRate;
            choices = new (string, bool, string[], string, double, double)[options.Length];
            Array.Copy(options, choices, options.Length);
            var catalog = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int i = 0; i < choices.Length; i++)
            {
                var item = choices[i];
                if (string.IsNullOrWhiteSpace(item.id) || !catalog.TryAdd(item.id, i) ||
                    !(item.young > 0 && item.old > 0) || !double.IsFinite(item.young + item.old) ||
                    item.slots == null || item.prosthesis && item.slots.Length == 0)
                    throw new ArgumentException("Invalid starting health choice: " + item.id);
                var slots = new HashSet<string>(StringComparer.Ordinal);
                foreach (var slot in item.slots)
                    if (string.IsNullOrWhiteSpace(slot) || !slots.Add(slot))
                        throw new ArgumentException("Missing or repeated body slot in " + item.id);
                choices[i].slots = (string[])item.slots.Clone();
            }
            StoryIds = new string[stories.Length];
            for (int i = 0; i < stories.Length; i++)
            {
                var story = stories[i];
                if (string.IsNullOrWhiteSpace(story.id) || !double.IsFinite(story.risk) || story.risk < 0)
                    throw new ArgumentException("Invalid health risk for " + story.id);
                var weights = new double[choices.Length];
                Array.Fill(weights, 1d);
                var used = new HashSet<string>(StringComparer.Ordinal);
                foreach (string entry in story.common)
                {
                    if (!catalog.TryGetValue(entry, out int index) || !used.Add(entry))
                        throw new ArgumentException("Unknown or repeated condition in " + story.id + ": " + entry);
                    weights[index] = commonWeight;
                }
                backgrounds.Add(story.id, (story.risk, weights));
                StoryIds[i] = story.id;
            }
        }

        internal IReadOnlyList<InitialHealthCondition> Draw(int seed, string story, double ageFraction, double baseChance)
        {
            var profile = backgrounds[story];
            double chance = Math.Min(1, profile.risk * baseChance);
            var random = new Random(seed ^ 0x4865616c);
            if (random.NextDouble() >= chance) return Array.Empty<InitialHealthCondition>();
            var result = new List<InitialHealthCondition>();
            var weights = new double[choices.Length];
            for (int i = 0; i < choices.Length; i++)
                weights[i] = (choices[i].young * (1 - ageFraction) + choices[i].old * ageFraction) * profile.weights[i];

            bool Used(string slot)
            {
                foreach (var condition in result) if (condition.Slot == slot) return true;
                return false;
            }
            int Available(string[] slots)
            {
                int count = 0;
                foreach (var slot in slots) if (!Used(slot)) count++;
                return count;
            }
            do
            {
                double total = 0;
                for (int i = 0; i < weights.Length; i++)
                {
                    var slots = choices[i].slots;
                    if (slots.Length > 0 && Available(slots) == 0) weights[i] = 0;
                    total += weights[i];
                }
                if (total == 0) break;
                double draw = random.NextDouble() * total;
                int index = 0;
                while (index < weights.Length && (draw -= weights[index]) >= 0) index++;
                if (index == weights.Length) throw new InvalidOperationException("Invalid starting health weights.");
                var choice = choices[index];
                string target = null;
                if (choice.slots.Length > 0)
                {
                    int rank = random.Next(Available(choice.slots));
                    foreach (var slot in choice.slots)
                        if (!Used(slot) && rank-- == 0) { target = slot; break; }
                }
                result.Add(new InitialHealthCondition(choice.id, target, choice.prosthesis));
                weights[index] = 0;
                if (!string.IsNullOrEmpty(choice.group))
                    for (int i = 0; i < choices.Length; i++)
                        if (choices[i].group == choice.group) weights[i] = 0;
                chance *= additionalRate;
            } while (result.Count < choices.Length && random.NextDouble() < chance);
            return result;
        }
    }
}
