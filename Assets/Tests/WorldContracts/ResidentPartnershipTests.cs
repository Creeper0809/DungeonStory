using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Environment;
using DungeonStory.World.Persistence;
using DungeonStory.World.Relationships;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;

namespace DungeonStory.Tests.WorldContracts
{
    public static class ResidentPartnershipTests
    {
        public const string First = ResidentNeedTests.Person, Second = "resident-b";
        private const string Neighbour = "resident-c";
        private const string SameSex = "trait:same-sex-romance", Bisexual = "trait:bisexual-romance";
        private static readonly EnvironmentStepInputs Air = new(20, 70);

        public static GridWorld CreatePairWorld() => CreatePairWorld(CharacterSex.Female, CharacterSex.Male);
        internal static GridWorld CreatePairWorld(int height) => CreatePairWorld(CharacterSex.Female, CharacterSex.Male, height);

        internal static void SetPairSex(GridWorldSaveData save, CharacterSex first, CharacterSex second)
        {
            SetSex(save, First, first);
            SetSex(save, Second, second);
        }

        internal static void SetSex(GridWorldSaveData save, string id, CharacterSex sex)
        {
            var body = save.construction.workers.Single(w => w.id == id).body;
            body.sex = sex;
            var look = body.appearance;
            if (string.IsNullOrEmpty(look?.species) || sex is not (CharacterSex.Female or CharacterSex.Male)) return;
            // A valid fixture must use a form belonging to the same species and sex.
            var species = UnityEditor.AssetDatabase.LoadAssetAtPath<DungeonStory.World.Content.CharacterSpeciesSO>(
                $"Assets/Settings/World/CharacterAppearance/{look.species} species.asset");
            Assert.That(species, Is.Not.Null, look.species);
            look.form = species.Compile().Forms.First(form => form.Sex == sex).Id;
        }

        private static GridWorld CreatePairWorld(CharacterSex firstSex, CharacterSex secondSex, int height = 1)
        {
            var world = ResidentNeedTests.World(settings =>
            {
                settings.FindProperty("startingTraitGroups").arraySize = 0;
                ResidentNeedTests.HoldNeedsAtFraction(settings);
                ResidentNeedTests.ConfigureNeed(settings, "need:fun", .55f, .008f);
                settings.FindProperty("workSeconds").floatValue = 1;
                settings.FindProperty("freeSeconds").floatValue = 180;
            }, height: height);
            Enroll(world, Second, 3);
            var save = ResidentNeedTests.Save(world);
            SetPairSex(save, firstSex, secondSex);
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(save, world, out var restored, out var reason), Is.True, reason);
            foreach (var id in new[] { First, Second })
            {
                Assert.That(restored.Bodies.TryReadSex(id, out var sex), Is.True, id);
                Assert.That(sex, Is.EqualTo(id == First ? firstSex : secondSex));
                Assert.That(restored.Residents.GetTraits(id).Any(trait => trait.Id == SameSex || trait.Id == Bisexual), Is.False, id);
            }
            return restored;
        }

        public static void Verify()
        {
            BothDirectionsMustReachDatingAndMarriageThresholds();
            DirectionalAffinitySurvivesJsonAndRejectsMalformedLegacyPairs();
            CompletedPlayAdvancesBothResidentsAcrossReloads();
            APartnerCanBefriendAThirdResidentWithoutDatingThem();
            LegacyHouseholdSeparatesMarriageFromSharedMembership();
        }

        [Test]
        public static void BothPartnersMustAcceptDatingAndMarriage() => VerifyRomancePreferences();

        public static IReadOnlyList<string> VerifyRomancePreferences()
        {
            var enrolled = ResidentNeedTests.World(settings =>
            {
                var group = settings.FindProperty("startingTraitGroups").GetArrayElementAtIndex(0);
                group.FindPropertyRelative("noTraitWeight").intValue = 0;
                group.FindPropertyRelative("options").arraySize = 1;
            });
            Assert.That(enrolled.Residents.GetTraits(First).Any(t => t.Id == SameSex), Is.True);
            Assert.That(enrolled.Residents.TryGainTrait(First, Bisexual), Is.False, "Conflicting romantic preferences");
            Assert.That(enrolled.Residents.TryLoseTrait(First, SameSex), Is.True);
            Assert.That(enrolled.Residents.TryUnenroll(First) && enrolled.Residents.TryEnroll(First), Is.True);
            Assert.That(Reload(enrolled).Residents.GetTraits(First).Any(t => t.Id == SameSex), Is.False,
                "A removed starting trait must not be rerolled on re-enrollment or reload.");
            var rows = new List<string> { "case\tfirstSex\tsecondSex\tfirstTraits\tsecondTraits\taffinity\tfirstGames\tsecondGames\tstage\tdatingEvents\tmarriageEvents" };
            foreach (var (label, firstSex, secondSex, firstTrait, secondTrait, expected) in new[]
            {
                ("opposite-default", CharacterSex.Female, CharacterSex.Male, (string)null, (string)null, PartnershipStage.Married),
                ("opposite-bisexual", CharacterSex.Male, CharacterSex.Female, null, Bisexual, PartnershipStage.Married),
                ("same-default", CharacterSex.Female, CharacterSex.Female, null, null, PartnershipStage.None),
                ("same-first-only", CharacterSex.Male, CharacterSex.Male, SameSex, null, PartnershipStage.None),
                ("same-second-only", CharacterSex.Female, CharacterSex.Female, null, Bisexual, PartnershipStage.None),
                ("same-both-male", CharacterSex.Male, CharacterSex.Male, Bisexual, SameSex, PartnershipStage.Married),
                ("opposite-same-only", CharacterSex.Female, CharacterSex.Male, SameSex, Bisexual, PartnershipStage.None)
            })
            {
                var world = CreatePairWorld(firstSex, secondSex);
                if (firstTrait != null) Assert.That(world.Residents.TryGainTrait(First, firstTrait), Is.True, label);
                if (secondTrait != null) Assert.That(world.Residents.TryGainTrait(Second, secondTrait), Is.True, label);
                PlayTo(world, 4);
                Observe(world, label, expected == PartnershipStage.None ? PartnershipStage.None : PartnershipStage.Dating, rows);
                PlayTo(world, 8);
                Observe(world, label, expected, rows);
            }

            var couple = CreatePairWorld(CharacterSex.Female, CharacterSex.Female);
            Assert.That(couple.Residents.TryGainTrait(First, SameSex), Is.True);
            Assert.That(couple.Residents.TryGainTrait(Second, Bisexual), Is.True);
            PlayTo(couple, 4);
            Observe(couple, "same-both-female", PartnershipStage.Dating, rows);
            Assert.That(couple.Residents.TryLoseTrait(Second, Bisexual), Is.True);
            couple = Reload(couple);
            PlayTo(couple, 8);
            Observe(couple, "dating-after-trait-loss", PartnershipStage.Dating, rows);
            Assert.That(couple.Residents.TryGainTrait(Second, Bisexual), Is.True);
            AssertPair(couple, PartnershipStage.Dating);
            PlayTo(couple, 9);
            Observe(couple, "dating-after-trait-regain", PartnershipStage.Married, rows);
            long marriageId = PairEvent(couple, "journal:marriage");
            Assert.That(couple.Residents.TryLoseTrait(First, SameSex), Is.True);
            couple = Reload(couple);
            PlayTo(couple, 12);
            Observe(couple, "married-after-trait-loss-and-reload", PartnershipStage.Married, rows);
            Assert.That(PairEvent(couple, "journal:marriage"), Is.EqualTo(marriageId));
            Assert.That(couple.Residents.TryReadHousehold(First, out var household), Is.True);
            Assert.That(couple.Residents.GetHouseholdMembers(household), Is.EquivalentTo(new[] { First, Second }));
            PairEvent(couple, "journal:household");
            return rows;
        }

        private static void PlayTo(GridWorld world, int target)
        {
            for (int next = world.Residents.AffinityBetween(First, Second) + 1; next <= target; next++)
                Until(world, () => world.Residents.AffinityBetween(First, Second) >= next, "joint play " + next);
            Assert.That(world.Residents.AffinityBetween(First, Second), Is.EqualTo(target));
        }

        private static void Observe(GridWorld world, string label, PartnershipStage expected, List<string> rows)
        {
            AssertPair(world, expected);
            int affinity = world.Residents.AffinityBetween(First, Second);
            int Events(string id, string kind) => world.Residents.GetRecentActivity(id)
                .Where(row => row.KindId == kind).Sum(row => row.Count);
            string Traits(string id) => string.Join(",", world.Residents.GetTraits(id).Select(trait => trait.Id));
            foreach (var id in new[] { First, Second })
            {
                Assert.That(Events(id, "journal:dating"), Is.EqualTo(expected == PartnershipStage.None ? 0 : 1), label);
                Assert.That(Events(id, "journal:marriage"), Is.EqualTo(expected == PartnershipStage.Married ? 1 : 0), label);
            }
            if (expected != PartnershipStage.None) PairEvent(world, "journal:dating");
            if (expected == PartnershipStage.Married) PairEvent(world, "journal:marriage");
            Assert.That(world.Residents.TryRead(First, out var first), Is.True);
            Assert.That(world.Residents.TryRead(Second, out var second), Is.True);
            Assert.That(first.PlaySessions, Is.EqualTo(affinity), label);
            Assert.That(second.PlaySessions, Is.EqualTo(affinity), label);
            Assert.That(world.Bodies.TryReadSex(First, out var firstSex), Is.True);
            Assert.That(world.Bodies.TryReadSex(Second, out var secondSex), Is.True);
            world.Residents.TryReadPartnership(First, out _, out var stage);
            rows.Add(string.Join("\t", label, firstSex, secondSex, Traits(First), Traits(Second), affinity,
                first.PlaySessions, second.PlaySessions, stage, Events(First, "journal:dating"), Events(First, "journal:marriage")));
        }

        [Test]
        public static void BothDirectionsMustReachDatingAndMarriageThresholds()
        {
            var ledger = new RelationshipLedger();
            var rules = new PartnershipRules(4, 8, 12);
            ledger.CreditHospitality(Second, First, 2);
            Assert.That(ledger.CompleteSharedActivity(Second, First, 3, rules, true), Is.EqualTo(RelationshipMilestone.None));
            Assert.That(ledger.AffinityBetween(First, Second), Is.EqualTo(3));
            Assert.That(ledger.AffinityBetween(Second, First), Is.EqualTo(5));
            Assert.That(ledger.TryReadPartnership(Second, out _, out _), Is.False);
            Assert.That(ledger.CompleteSharedActivity(First, Second, 1, rules, true), Is.EqualTo(RelationshipMilestone.Dating));

            ledger.RecordRomanticSetback(Second, First, 7);
            Assert.That(ledger.AffinityBetween(First, Second), Is.EqualTo(4));
            Assert.That(ledger.AffinityBetween(Second, First), Is.EqualTo(-1));
            var restored = new RelationshipLedger();
            ledger.VisitBonds((first, second, forward, reverse, stage, nights, affair) =>
                restored.RestoreBond(first, second, forward, stage, nights, affair, reverseAffinity: reverse));
            Assert.That(restored.Count, Is.EqualTo(1));
            Assert.That(restored.CompleteSharedActivity(First, Second, 4, rules, true), Is.EqualTo(RelationshipMilestone.None));
            Assert.That(restored.AffinityBetween(First, Second), Is.EqualTo(8));
            Assert.That(restored.AffinityBetween(Second, First), Is.EqualTo(3));
            Assert.That(restored.CompleteSharedActivity(Second, First, 5, rules, true), Is.EqualTo(RelationshipMilestone.Married));
            Assert.That(restored.TryReadPartnership(First, out var partner, out var status), Is.True);
            Assert.That(partner, Is.EqualTo(Second));
            Assert.That(status, Is.EqualTo(PartnershipStage.Married));
        }

        [Test]
        public static void DirectionalAffinitySurvivesJsonAndRejectsMalformedLegacyPairs()
        {
            var scene = CreatePairWorld();
            var saved = ResidentNeedTests.Save(scene);
            var bond = new SavedResidentAffinity { first = First, second = Second };
            saved.residents.relationships = new[] { bond };
            foreach (var (forward, reverse) in new[] { (-3, 0), (0, -2), (7, 1) })
            {
                bond.directional = true;
                bond.affinity = forward;
                bond.reverseAffinity = reverse;
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, scene, out var world, out var error), Is.True, error);
                var reloaded = Reload(world);
                Assert.That(reloaded.Residents.AffinityBetween(First, Second), Is.EqualTo(forward));
                Assert.That(reloaded.Residents.AffinityBetween(Second, First), Is.EqualTo(reverse));
                var row = ResidentNeedTests.Save(reloaded).residents.relationships.Single();
                Assert.That(row.directional, Is.True);
                Assert.That(row.affinity, Is.EqualTo(forward));
                Assert.That(row.reverseAffinity, Is.EqualTo(reverse));
            }

            bond.directional = false;
            foreach (var (forward, reverse) in new[] { (-1, 0), (3, 1) })
            {
                bond.affinity = forward;
                bond.reverseAffinity = reverse;
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, scene, out _, out var error), Is.False);
                Assert.That(error, Is.Not.Empty);
                Assert.That(scene.Residents.AffinityBetween(First, Second), Is.Zero);
                Assert.That(scene.Residents.AffinityBetween(Second, First), Is.Zero);
            }
        }

        [Test]
        public static void CompletedPlayAdvancesBothResidentsAcrossReloads()
        {
            var world = CreatePairWorld();
            Assert.That(world.Residents.AffinityBetween(First, Second), Is.Zero);
            for (int affinity = 1; affinity <= 12; affinity++)
            {
                int expected = affinity;
                Until(world, () => world.Residents.AffinityBetween(First, Second) >= expected, "joint play " + affinity);
                Assert.That(world.Residents.AffinityBetween(First, Second), Is.EqualTo(affinity));
                Assert.That(world.Residents.AffinityBetween(Second, First), Is.EqualTo(affinity));
                var stage = affinity < 4 ? PartnershipStage.None : affinity < 8 ? PartnershipStage.Dating : PartnershipStage.Married;
                AssertPair(world, stage);
                bool formed = world.Residents.TryReadHousehold(First, out var home);
                Assert.That(formed, Is.EqualTo(affinity >= 12));
                if (affinity == 1 || affinity == 4 || affinity == 8 || affinity == 12)
                    UnityEngine.Debug.Log($"PARTNERSHIP_STAGE residents={First}/{Second} affinity={affinity} stage={stage} household={home}");
                if (affinity == 4 || affinity == 8 || affinity == 12)
                {
                    var eventKind = affinity == 4 ? "journal:dating" : affinity == 8 ? "journal:marriage" : "journal:household";
                    long eventId = PairEvent(world, eventKind);
                    world = Reload(world);
                    AssertPair(world, stage);
                    Assert.That(world.Residents.TryReadHousehold(Second, out var restoredHome), Is.EqualTo(formed));
                    Assert.That(restoredHome, Is.EqualTo(home));
                    Assert.That(world.Residents.AffinityBetween(First, Second), Is.EqualTo(affinity));
                    Assert.That(world.Residents.AffinityBetween(Second, First), Is.EqualTo(affinity));
                    Assert.That(PairEvent(world, eventKind), Is.EqualTo(eventId));
                }
            }
            Until(world, () => world.Residents.AffinityBetween(First, Second) == 13, "play continues in a household");
            AssertPair(world, PartnershipStage.Married);
            foreach (string kind in new[] { "journal:dating", "journal:marriage", "journal:household" })
                PairEvent(world, kind);
        }

        [Test]
        public static void LegacyHouseholdSeparatesMarriageFromSharedMembership()
        {
            var scene = CreatePairWorld();
            Enroll(scene, Neighbour, 2);
            var legacy = ResidentNeedTests.Save(scene);
            // The current world format also contains saves from before directional scores.
            legacy.residents.households = new[] { new SavedHousehold { id = "household:1", members = new[] { First, Second } } };
            legacy.residents.relationships = new[] { new SavedResidentAffinity {
                first = First, second = Second, affinity = 12, stage = PartnershipStage.Married } };
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(legacy, scene, out var world, out var reason), Is.True, reason);
            AssertPair(world, PartnershipStage.Married);
            Assert.That(world.Residents.AffinityBetween(First, Second), Is.EqualTo(12));
            Assert.That(world.Residents.AffinityBetween(Second, First), Is.EqualTo(12));
            Assert.That(world.Residents.TryReadHousehold(First, out string household), Is.True);
            Assert.That(world.Residents.GetHouseholdMembers(household), Is.EquivalentTo(new[] { First, Second }));
            var extended = ResidentNeedTests.Save(world);
            extended.residents.households.Single().members = new[] { First, Second, Neighbour };
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(extended, world, out var largerHome, out reason), Is.True, reason);
            world = Reload(largerHome);
            Assert.That(world.Residents.TryReadHousehold(Neighbour, out string restored), Is.True);
            Assert.That(restored, Is.EqualTo(household));
            Assert.That(world.Residents.GetHouseholdMembers(household), Is.EquivalentTo(new[] { First, Second, Neighbour }));
            Assert.That(world.Residents.TryReadPartnership(Neighbour, out _, out _), Is.False);
            var invalid = ResidentNeedTests.Save(world);
            invalid.residents.households = new[] { invalid.residents.households.Single(),
                new SavedHousehold { id = "another", members = new[] { Neighbour } } };
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(invalid, world, out _, out _), Is.False,
                "One resident cannot be restored as a member of two households.");
            Assert.That(world.Residents.GetHouseholdMembers(household).Count, Is.EqualTo(3));
        }

        [Test]
        public static void APartnerCanBefriendAThirdResidentWithoutDatingThem()
        {
            var world = CreatePairWorld();
            Until(world, () => world.Residents.AffinityBetween(First, Second) >= 4, "first couple starts dating");
            AssertPair(world, PartnershipStage.Dating);
            Assert.That(world.Construction.Workforce.SetPaused(Second, true), Is.True);
            Enroll(world, Neighbour, 2);
            Assert.That(world.Residents.TryGainTrait(First, Bisexual), Is.True);
            Assert.That(world.Residents.TryGainTrait(Neighbour, Bisexual), Is.True);
            Until(world, () => world.Residents.AffinityBetween(First, Neighbour) >= 4,
                "the new neighbour builds affinity through play");
            world = Reload(world);
            AssertPair(world, PartnershipStage.Dating);
            Assert.That(world.Residents.AffinityBetween(First, Neighbour), Is.EqualTo(4));
            Assert.That(world.Residents.TryReadPartnership(Neighbour, out _, out _), Is.False);
            Assert.That(world.Residents.GetRecentActivity(Neighbour).Any(row => row.KindId == "journal:dating"), Is.False);
        }

        private static long PairEvent(GridWorld world, string kind)
        {
            var first = world.Residents.GetRecentActivity(First).Single(row => row.KindId == kind);
            var second = world.Residents.GetRecentActivity(Second).Single(row => row.KindId == kind);
            Assert.That(first.Count, Is.EqualTo(1), kind);
            Assert.That(second.Count, Is.EqualTo(1), kind);
            Assert.That(second.EventId, Is.EqualTo(first.EventId), kind);
            return first.EventId;
        }

        private static void AssertPair(GridWorld world, PartnershipStage expected)
        {
            foreach (var (resident, other) in new[] { (First, Second), (Second, First) })
            {
                bool partnered = world.Residents.TryReadPartnership(resident, out string partner, out var stage);
                Assert.That(partnered, Is.EqualTo(expected != PartnershipStage.None), resident);
                Assert.That(stage, Is.EqualTo(expected), resident);
                if (partnered) Assert.That(partner, Is.EqualTo(other), resident);
            }
        }

        private static void Enroll(GridWorld world, string id, int x)
        {
            Assert.That(world.Construction.Workforce.TryAdd(id, new CellCoord(x, 0), 4), Is.True, id);
            Assert.That(world.Residents.TryEnroll(id), Is.True, id);
        }

        private static GridWorld Reload(GridWorld world)
        {
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(ResidentNeedTests.Save(world), world,
                out var restored, out var reason), Is.True, reason);
            return restored;
        }

        private static void Until(GridWorld world, Func<bool> condition, string expected)
        {
            for (int i = 0; i < 1800 && !condition(); i++) world.Tick(.1, Air);
            Assert.That(condition(), Is.True, expected);
        }
    }
}
