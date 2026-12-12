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
        public string Name { get; }
        public CharacterOriginProfile Origin { get; }
        public bool Locked { get; }
        internal StartingResident(string name, CharacterOriginProfile origin, bool locked)
        { Name = name; Origin = origin; Locked = locked; }
        internal StartingResident WithLock(bool locked) => new(Name, Origin, locked);
    }

    public sealed class NewGameDraft
    {
        private readonly StartingResident[] residents;
        private readonly StartingSkillRange[] skills;
        private readonly Random random;
        public DungeonStory.World.TerrainGeneration.LocalGenerationSettings Generation { get; }
        public HexWorld Region { get; private set; }
        public bool HasSettlement { get; private set; }
        public IReadOnlyList<StartingResident> Residents { get; }
        public IReadOnlyList<StartingSkillRange> Skills { get; }
        public NewGameDraft(HexWorld region, IReadOnlyList<string> names, IReadOnlyList<StartingSkillRange> ranges, int rosterSeed,
            IReadOnlyList<string> species = null, DungeonStory.World.TerrainGeneration.LocalGenerationSettings generation = null)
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
        public bool TryChooseSettlement(HexCoord cell, out string reason)
        {
            if (!Region.TryWithHome(cell, out var selected, out reason)) return false;
            Region = selected; HasSettlement = true; return true;
        }
        public bool TryReroll(int index)
        {
            if ((uint)index >= residents.Length || residents[index].Locked) return false;
            residents[index] = Roll(residents[index].Name, residents[index].Origin.Species); return true;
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

        private StartingResident Roll(string name, string species)
        {
            int seed = random.Next();
            var originRandom = new Random(seed);
            var values = new InitialProficiency[skills.Length];
            for (int i = 0; i < skills.Length; i++)
                values[i] = new InitialProficiency(skills[i].Id, originRandom.Next(skills[i].Minimum, skills[i].Maximum + 1));
            return new StartingResident(name, new CharacterOriginProfile(seed, values, name, species), false);
        }
    }
}
