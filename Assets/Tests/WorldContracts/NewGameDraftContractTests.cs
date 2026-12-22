using DungeonStory.World.GameStart;
using DungeonStory.World.WorldMap;
using DungeonStory.World.TerrainGeneration;
using NUnit.Framework;

namespace DungeonStory.Tests.WorldContracts
{
    public static class NewGameDraftContractTests
    {
        public static void Verify()
        {
            RerollPreservesLockedResidentsAndSelectedMap();
            SingleRerollPreservesOtherCandidates();
            RejectedCommandsLeaveDraftUnchanged();
        }

        private static NewGameDraft Draft(LocalGenerationSettings generation = null)
        {
            // Same public map fixture shape as SettlementSelectionContractTests.
            var terrains = new[] { new HexTerrain("road", "Road", 1, 1, true, 1) };
            var rules = new[] { new HexSiteRule("target", "Target", 1, 3, true), new HexSiteRule("neutral", "Neutral", 1, 4, false, false) };
            var saved = HexWorld.Generate(new HexWorldDefinition(4, 3, 1, "road", terrains, rules), 17).Capture();
            saved.Sites[0].Q = 2; saved.Sites[0].R = 0;
            saved.Sites[1].Q = -1; saved.Sites[1].R = 0;
            return new NewGameDraft(HexWorld.Restore(saved), new[] { "First", "Second", "Third" },
                new[] { new StartingSkillRange("proficiency:construction-engineering", "Construction", 0, 400) }, 7291, generation: generation);
        }

        [Test]
        public static void StartingHealthUsesStoryRiskAndExcludesIncompatibleConditions()
        {
            var options = new[] {
                ("near", false, System.Array.Empty<string>(), "sight", 1d, 1d),
                ("far", false, System.Array.Empty<string>(), "sight", 1d, 1d),
                ("injury", false, new[] { "hand" }, "", 1d, 1d),
                ("prosthesis", true, new[] { "hand" }, "", 1d, 1d) };
            var backgrounds = new[] { ("safe", 0d, System.Array.Empty<string>()), ("exposed", 1d, new[] { "far" }) };
            var draft = Draft();
            var roll = new StartingHealthRoll(options, backgrounds, 1, 2.5);
            var budget = new StartingBudget(new[] { (18, 100, 100), (65, 200, 100) }, roll,
                new System.Collections.Generic.Dictionary<string, int>(), 0, 220, 150,
                (_, _, _) => (System.Array.Empty<string>(), System.Array.Empty<string>()));
            draft.PrepareRoster(budget);
            for (int turn = 0; turn < 2; turn++)
            {
                var pick = draft.Residents[0].Origin;
                var conditions = pick.StartingHealth;
                if (pick.StartingBackground == "safe") Assert.That(conditions, Is.Empty);
                else
                {
                    Assert.That(conditions.Count, Is.EqualTo(2));
                    Assert.That(conditions[0].Slot, Is.Not.EqualTo(conditions[1].Slot));
                }
                Assert.That(draft.TryReroll(0), Is.True);
                Assert.That(draft.Residents[0].Origin.StartingBackground, Is.Not.EqualTo(pick.StartingBackground));
            }
            Assert.Throws<System.ArgumentException>(() => new StartingHealthRoll(options,
                new[] { ("bad", 1d, new[] { "unknown" }) }, .5, 2.5));
        }

        [Test]
        public static void MapSizeSurvivesSelectionAndRerollWithoutChangingDefaults()
        {
            var defaults = TerrainGenerationTestProfiles.Settings(3, 3, 2, 1, 3, 2, 2, 100, 100);
            var selected = defaults.WithMapSize(new LocalMapSize(256, 72));
            var draft = Draft(selected);
            Assert.That(draft.TryChooseSettlement(new HexCoord(1, 0), out var reason), Is.True, reason);
            draft.RerollUnlocked();
            Assert.That(defaults.MapSize, Is.Null);
            Assert.That(draft.Generation, Is.SameAs(selected));
            Assert.That(draft.Generation.MapSize.Width, Is.EqualTo(256));
            Assert.That(draft.Generation.MapSize.UndergroundDepth, Is.EqualTo(72));
            Assert.That(draft.Generation.SurfaceLakeFrequency, Is.EqualTo(defaults.SurfaceLakeFrequency));
            Assert.Throws<System.ArgumentOutOfRangeException>(() => new LocalMapSize(0, 24));
            Assert.Throws<System.ArgumentOutOfRangeException>(() => new LocalMapSize(128, 0));
        }

        [Test]
        public static void RerollPreservesLockedResidentsAndSelectedMap()
        {
            var draft = Draft();
            Assert.That(draft.TryChooseSettlement(new HexCoord(1, 0), out var reason), Is.True, reason);
            var region = draft.Region;
            Assert.That(draft.TryLock(1, true), Is.True);
            var locked = draft.Residents[1];
            var first = draft.Residents[0];
            var third = draft.Residents[2];

            Assert.That(draft.RerollUnlocked(), Is.EqualTo(2));

            Assert.That(draft.Residents[1], Is.SameAs(locked));
            Assert.That(draft.Residents[1].Origin, Is.SameAs(locked.Origin));
            Assert.That(draft.Residents[1].Locked, Is.True);
            Assert.That(draft.Residents[0].Origin.Seed, Is.Not.EqualTo(first.Origin.Seed));
            Assert.That(draft.Residents[2].Origin.Seed, Is.Not.EqualTo(third.Origin.Seed));
            Assert.That(draft.Residents[0].Name, Is.EqualTo(first.Name));
            Assert.That(draft.Residents[2].Name, Is.EqualTo(third.Name));
            Assert.That(draft.Region, Is.SameAs(region));
            Assert.That(draft.HasSettlement, Is.True);
            Assert.That(draft.Region.Home, Is.EqualTo(new HexCoord(1, 0)));
            foreach (var resident in draft.Residents)
                Assert.That(resident.Origin.Proficiencies[0].Experience, Is.InRange(0d, 400d));
        }

        [Test]
        public static void SingleRerollPreservesOtherCandidates()
        {
            var draft = Draft();
            var region = draft.Region;
            var first = draft.Residents[0];
            var second = draft.Residents[1];
            var third = draft.Residents[2];
            Assert.That(draft.TryReroll(1), Is.True);
            Assert.That(draft.Residents[1].Origin.Seed, Is.Not.EqualTo(second.Origin.Seed));
            Assert.That(draft.Residents[1].Name, Is.EqualTo(second.Name));
            Assert.That(draft.Residents[0], Is.SameAs(first));
            Assert.That(draft.Residents[2], Is.SameAs(third));
            Assert.That(draft.Region, Is.SameAs(region));
            Assert.That(draft.HasSettlement, Is.False);
        }

        [Test]
        public static void RejectedCommandsLeaveDraftUnchanged()
        {
            var draft = Draft();
            var region = draft.Region;
            Assert.That(draft.TryChooseSettlement(new HexCoord(int.MaxValue, 0), out var reason), Is.False);
            Assert.That(reason, Is.Not.Empty);
            Assert.That(draft.Region, Is.SameAs(region));
            Assert.That(draft.HasSettlement, Is.False);
            Assert.That(draft.TryChooseSettlement(new HexCoord(1, 0), out reason), Is.True, reason);
            region = draft.Region;
            Assert.That(draft.TryLock(1, true), Is.True);
            var first = draft.Residents[0];
            var second = draft.Residents[1];
            var third = draft.Residents[2];

            Assert.That(draft.TryChooseSettlement(region.Sites[0].Cell, out reason), Is.False);
            Assert.That(reason, Is.Not.Empty);
            Assert.That(draft.TryReroll(1), Is.False);
            Assert.That(draft.TryReroll(-1), Is.False);
            Assert.That(draft.TryReroll(draft.Residents.Count), Is.False);
            Assert.That(draft.TryLock(-1, true), Is.False);
            Assert.That(draft.TryLock(draft.Residents.Count, true), Is.False);
            Assert.That(draft.Region, Is.SameAs(region));
            Assert.That(draft.HasSettlement, Is.True);
            Assert.That(draft.Region.Home, Is.EqualTo(new HexCoord(1, 0)));
            Assert.That(draft.Residents[0], Is.SameAs(first));
            Assert.That(draft.Residents[1], Is.SameAs(second));
            Assert.That(draft.Residents[2], Is.SameAs(third));
        }
    }
}
