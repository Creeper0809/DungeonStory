using System;
using System.Collections.Generic;
using DungeonStory.World.Residents;

namespace DungeonStory.World.GameStart
{
    public sealed class StartingAllocation
    {
        public int Budget { get; }
        public int TraitCost { get; }
        public int AptitudeCost { get; }
        public int SkillCost { get; }
        public IReadOnlyList<string> Features { get; }
        internal StartingAllocation(int budget, int traits, int aptitudes, int skills, List<string> features)
        {
            Budget = budget; TraitCost = traits; AptitudeCost = aptitudes; SkillCost = skills;
            Features = features.AsReadOnly();
        }
    }

    // One budget per candidate. Filtering never changes these rolls or the probability of a trait.
    public sealed class StartingBudget
    {
        private readonly (int age, int points, int illnessChance)[] curve;
        private readonly Dictionary<string,int> costs;
        private readonly string[] stories;
        private readonly StartingHealthRoll health;
        private readonly int extraAptitude, premiumThreshold, fullHealthCeiling;
        private readonly int aptitudeFloorXp;
        private readonly Func<string,int,string,(string[] traits,string[] aptitudes)> draw;
        public int MinimumAge => curve[0].age;
        public int MaximumAge => curve[curve.Length - 1].age;
        public int SkillCost(int xp) => xp + Math.Max(0, xp - premiumThreshold);

        public StartingBudget((int age, int points, int illnessChance)[] curve, StartingHealthRoll health,
            Dictionary<string,int> costs, int extraAptitude, int premiumThreshold, int fullHealthCeiling,
            Func<string,int,string,(string[] traits,string[] aptitudes)> draw, int minimumAptitudeLevel = 0)
        {
            this.draw = draw ?? throw new ArgumentNullException(nameof(draw));
            if (minimumAptitudeLevel < 0 || minimumAptitudeLevel > ProficiencyProgress.MaximumLevel)
                throw new ArgumentOutOfRangeException(nameof(minimumAptitudeLevel));
            var progress = new ProficiencyProgress(0);
            while (progress.Level < minimumAptitudeLevel)
            {
                aptitudeFloorXp = (int)Math.Ceiling(progress.NextLevelExperience.Value);
                progress = new ProficiencyProgress(aptitudeFloorXp);
            }
            if (curve.Length < 2 || health == null || extraAptitude < 0 ||
                premiumThreshold < 0 || fullHealthCeiling <= 0) throw new ArgumentException("Incomplete starting budget.");
            for (int i = 0; i < curve.Length; i++)
                if (curve[i].age < 0 || curve[i].points <= 0 || curve[i].illnessChance < 0 || curve[i].illnessChance > 100 ||
                    i > 0 && (curve[i].age <= curve[i-1].age || curve[i].points < curve[i-1].points))
                    throw new ArgumentException("Invalid starting age curve at " + i);
            this.curve = ((int, int, int)[])curve.Clone();
            this.health = health;
            stories = health.StoryIds;
            this.costs = new Dictionary<string,int>(costs, StringComparer.Ordinal);
            this.extraAptitude = extraAptitude;
            this.premiumThreshold = premiumThreshold;
            this.fullHealthCeiling = fullHealthCeiling;
        }

        public (int points, double illnessChance) AtAge(int age, bool healthy)
        {
            if (age < MinimumAge || age > MaximumAge) throw new ArgumentOutOfRangeException(nameof(age));
            int index = 1;
            while (age > curve[index].age) index++;
            var a = curve[index-1]; var b = curve[index];
            double t = (double)(age - a.age) / (b.age - a.age);
            int points = a.points + (int)Math.Round(t * (b.points - a.points));
            if (healthy && points > fullHealthCeiling) points -= (points - fullHealthCeiling) / 2;
            return (points, (a.illnessChance + t * (b.illnessChance - a.illnessChance)) / 100);
        }

        // Explicit skill limits, including fixed starting values, still apply.
        public int MinimumExperience(StartingSkillRange range, bool hasAptitude) =>
            hasAptitude ? Math.Clamp(aptitudeFloorXp, range.Minimum, range.Maximum) : range.Minimum;

        public int MaximumSkillBudget(int age, bool healthy, ISet<string> required, ISet<string> excluded, int wantedAptitudes)
        {
            int result = AtAge(age, healthy).points - extraAptitude * Math.Max(0, wantedAptitudes - 1);
            foreach (var pair in costs)
                if (required.Contains(pair.Key) || pair.Value < 0 && !excluded.Contains(pair.Key)) result -= pair.Value;
            return result;
        }

        internal StartingResident Roll(string name, string species, int seed, IReadOnlyList<StartingSkillRange> ranges, bool locked,
            string displayName, string previousStory)
        {
            var random = new Random(seed ^ 0x341a82d);
            int age = random.Next(MinimumAge, MaximumAge + 1);
            int excluded = previousStory != null && stories.Length > 1 ? Array.IndexOf(stories, previousStory) : -1;
            int storyIndex = random.Next(stories.Length - (excluded >= 0 ? 1 : 0));
            if (excluded >= 0 && storyIndex >= excluded) storyIndex++;
            string story = stories[storyIndex];
            var atAge = AtAge(age, false);
            var conditions = health.Draw(seed, story, (double)(age - MinimumAge) / (MaximumAge - MinimumAge), atAge.illnessChance);
            int budget = conditions.Count == 0 ? AtAge(age, true).points : atAge.points;
            var (traits, aptitudes) = draw(name, seed, story);
            int traitCost = 0;
            var features = new List<string>(traits.Length + aptitudes.Length);
            foreach (var trait in traits)
            {
                if (costs.TryGetValue(trait, out int price)) traitCost += price;
                features.Add(trait);
            }
            features.AddRange(aptitudes);
            int aptitudeCost = Math.Max(0, aptitudes.Length - 1) * extraAptitude;
            var xp = Allocate(ranges, aptitudes, budget - traitCost - aptitudeCost, random, out int spent);
            var allocation = new StartingAllocation(budget, traitCost, aptitudeCost, spent, features);
            var origin = new CharacterOriginProfile(seed, xp, displayName, species, age, startingBackground: story, startingHealth: conditions);
            return new StartingResident(name, origin, locked, allocation);
        }

        // Allocate integer points proportionally, redistributing each capped skill's surplus.
        // Exponent controls breadth. Only complete XP can be bought at the premium rate.
        private InitialProficiency[] Allocate(IReadOnlyList<StartingSkillRange> ranges, string[] aptitudes,
            int points, Random random, out int spent)
        {
            int count = ranges.Count;
            var shares = new double[count];
            var capacity = new int[count];
            var amounts = new int[count];
            double power = .8 + random.NextDouble() * 2.6;
            double total = 0;
            int remaining = points;
            for (int i = 0; i < count; i++)
            {
                var range = ranges[i];
                // Reserve the trained skill before sharing the remaining points. No free XP.
                int floor = MinimumExperience(range, Array.IndexOf(aptitudes, range.Id) >= 0);
                amounts[i] = SkillCost(floor);
                capacity[i] = SkillCost(range.Maximum) - amounts[i];
                remaining -= amounts[i];
                // Independent of the actor seed's first sample, which decides body sex.
                shares[i] = Math.Pow((1.0 + random.Next(1 + range.Maximum - range.Minimum)) /
                    (1 + range.Maximum - range.Minimum), power);
                total += shares[i];
            }
            if (remaining < 0) throw new InvalidOperationException("Starting minimums exceed the candidate budget.");
            for (int round = 0; round < count && remaining > 0 && total > 0; round++)
            {
                bool capped = false;
                for (int i = 0; i < count; i++)
                {
                    if (shares[i] <= 0 || shares[i] * remaining < capacity[i] * total) continue;
                    remaining -= capacity[i]; amounts[i] += capacity[i]; total -= shares[i]; shares[i] = 0;
                    capped = true;
                }
                if (!capped) break;
            }
            var result = new InitialProficiency[count];
            spent = 0;
            for (int i = 0; i < count; i++)
            {
                int amount = amounts[i] + (shares[i] > 0 && total > 0 ? (int)(shares[i] * remaining / total) : 0);
                int xp = Math.Min(amount, premiumThreshold) + Math.Max(0, amount - premiumThreshold) / 2;
                spent += SkillCost(xp);
                result[i] = new InitialProficiency(ranges[i].Id, xp);
            }
            for (int i = 0, index = random.Next(count); i < count && spent < points; i++, index = (index + 1) % count)
            {
                int current = (int)result[index].Experience;
                int price = SkillCost(current + 1) - SkillCost(current);
                if (current >= ranges[index].Maximum || price > points - spent) continue;
                result[index] = new InitialProficiency(ranges[index].Id, current + 1);
                spent += price;
            }
            return result;
        }
    }
}
