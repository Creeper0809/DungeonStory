using System;
using System.Collections.Generic;
using DungeonStory.World.Residents;
using DungeonStory.World.WorldMap;

namespace DungeonStory.World.GameStart
{
    public readonly struct StartingSkillRange
    {
        public string Id { get; }
        public string Label { get; }
        public int Minimum { get; }
        public int Maximum { get; }
        public StartingSkillRange(string id, string label, int minimum, int maximum)
        {
            if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(label) || minimum < 0 || maximum < minimum)
                throw new ArgumentException("Invalid starting skill range.");
            _ = new InitialProficiency(id, maximum);
            Id = id; Label = label; Minimum = minimum; Maximum = maximum;
        }
    }

    public sealed class StartingResident
    {
        // Name is the stable actor key used by settlement, equipment and saves.
        public string Name { get; }
        public string DisplayName => Origin.DisplayName;
        public CharacterOriginProfile Origin { get; }
        public bool Locked { get; }
        public StartingAllocation Allocation { get; }
        internal StartingResident(string name, CharacterOriginProfile origin, bool locked, StartingAllocation allocation = null)
        { Name = name; Origin = origin; Locked = locked; Allocation = allocation; }
        internal StartingResident WithLock(bool locked) => new(Name, Origin, locked, Allocation);
    }

    public sealed class NewGameDraft
    {
        private readonly StartingResident[] residents;
        private readonly StartingSkillRange[] skills;
        private readonly Random random;
        private readonly string[] displayNames;
        public StartingBudget Budget { get; private set; }
        public DungeonStory.World.TerrainGeneration.LocalGenerationSettings Generation { get; }
        public HexWorld Region { get; private set; }
        public bool HasSettlement { get; private set; }
        public IReadOnlyList<StartingResident> Residents { get; }
        public IReadOnlyList<StartingSkillRange> Skills { get; }
        public NewGameDraft(HexWorld region, IReadOnlyList<string> names, IReadOnlyList<StartingSkillRange> ranges, int rosterSeed,
            IReadOnlyList<string> species = null, DungeonStory.World.TerrainGeneration.LocalGenerationSettings generation = null,
            IReadOnlyList<string> displayNames = null)
        {
            Generation = generation;
            Region = region ?? throw new ArgumentNullException(nameof(region));
            if (names == null || names.Count == 0 || ranges == null) throw new ArgumentException("A starting party is required.");
            if (species != null && species.Count != names.Count) throw new ArgumentException("Starting species must match the party.");
            random = new Random(rosterSeed);
            skills = new StartingSkillRange[ranges.Count];
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < skills.Length; i++)
            {
                skills[i] = ranges[i];
                if (string.IsNullOrWhiteSpace(skills[i].Id) || !seen.Add(skills[i].Id)) throw new ArgumentException("Duplicate starting skill.");
            }
            if (displayNames != null)
            {
                if (displayNames.Count <= names.Count)
                    throw new ArgumentException("Rerolling names needs at least one spare display name.", nameof(displayNames));
                this.displayNames = new string[displayNames.Count];
                seen.Clear();
                for (int i = 0; i < displayNames.Count; i++)
                {
                    string value = displayNames[i]?.Trim();
                    if (string.IsNullOrEmpty(value) || !seen.Add(value))
                        throw new ArgumentException("Blank or repeated display name at " + i, nameof(displayNames));
                    this.displayNames[i] = value;
                }
            }
            Skills = Array.AsReadOnly(skills);
            residents = new StartingResident[names.Count];
            seen.Clear();
            for (int i = 0; i < residents.Length; i++)
            {
                if (string.IsNullOrWhiteSpace(names[i]) || !seen.Add(names[i])) throw new ArgumentException("Starting names must be unique.");
                residents[i] = Roll(names[i], species?[i]);
            }
            Residents = Array.AsReadOnly(residents);
        }

        //////////////////////////////
        // 시작 준비 명령 영역
        //////////////////////////////
        // Bind only once, after the selected world's trait and aptitude catalogs have been compiled.
        public void PrepareRoster(StartingBudget budget)
        {
            if (budget == null || Budget != null) throw new InvalidOperationException("Invalid roster settings.");
            var prepared = new StartingResident[residents.Length];
            for (int i = 0; i < prepared.Length; i++)
                prepared[i] = budget.Roll(residents[i].Name, residents[i].Origin.Species, residents[i].Origin.Seed,
                    Skills, residents[i].Locked, residents[i].DisplayName, null);
            Array.Copy(prepared, residents, residents.Length);
            Budget = budget;
        }

        // Staging consumes new seeds, but leaves the displayed residents untouched until all slots match.
        private NewGameDraft(NewGameDraft source)
        {
            Generation = source.Generation; Region = source.Region; HasSettlement = source.HasSettlement;
            displayNames = source.displayNames;
            random = source.random; skills = source.skills; Skills = source.Skills; Budget = source.Budget;
            residents = (StartingResident[])source.residents.Clone();
            Residents = Array.AsReadOnly(residents);
        }
        public NewGameDraft StageReroll() => new(this);

        public bool TryChooseSettlement(HexCoord cell, out string reason)
        {
            if (!Region.TryWithHome(cell, out var selected, out reason)) return false;
            Region = selected; HasSettlement = true; return true;
        }
        public bool TryReroll(int index, Predicate<StartingResident> accept = null, bool allowSameStory = false)
        {
            if ((uint)index >= residents.Length || residents[index].Locked) return false;
            var previous = residents[index];
            var next = Roll(previous.Name, previous.Origin.Species, allowSameStory ? null : previous.Origin.StartingBackground);
            // Rejected rolls must not replace the slot used to avoid repeating its visible name or story.
            if (accept != null && !accept(next)) return false;
            residents[index] = next;
            return true;
        }
        public int RerollUnlocked()
        {
            int count = 0;
            for (int i = 0; i < residents.Length; i++) if (TryReroll(i)) count++;
            return count;
        }
        public bool TryLock(int index, bool locked)
        {
            if ((uint)index >= residents.Length) return false;
            residents[index] = residents[index].WithLock(locked); return true;
        }

        private string PickName(int seed)
        {
            // Pick from the unused names, including neither locked residents nor the outgoing candidate.
            int available = displayNames.Length;
            foreach (var resident in residents)
                if (resident != null) available--;
            int rank = new Random(seed ^ 0x4e616d65).Next(available);
            foreach (string value in displayNames)
            {
                bool taken = false;
                foreach (var resident in residents)
                    if (resident?.DisplayName == value) { taken = true; break; }
                if (!taken && rank-- == 0) return value;
            }
            throw new InvalidOperationException("No unused starting display name.");
        }

        private StartingResident Roll(string name, string species, string previousStory = null)
        {
            int seed = random.Next();
            string displayName = displayNames == null ? name : PickName(seed);
            if (Budget != null) return Budget.Roll(name, species, seed, Skills, false, displayName, previousStory);
            var originRandom = new Random(seed);
            var values = new InitialProficiency[skills.Length];
            for (int i = 0; i < skills.Length; i++)
                values[i] = new InitialProficiency(skills[i].Id, originRandom.Next(skills[i].Minimum, skills[i].Maximum + 1));
            var raw = new CharacterOriginProfile(seed, values, displayName, species);
            return new StartingResident(name, raw, false);
        }
    }
}
