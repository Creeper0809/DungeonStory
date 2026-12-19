using System;
using System.Collections.Generic;
using DungeonStory.World.Navigation;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEngine;

namespace DungeonStory.Tests.WorldContracts
{
    public static class CharacterAppearanceContractTests
    {
        public static void Verify()
        {
            SpeciesShareAnatomyWhileSelectingTheirOwnSexForms();
            GeneratedDyesFollowTheOriginSeedAndPreserveManualChanges();
            SeparateClothDyesRestoreSharedColorsFromOlderSaves();
            DyeCommandsChangeOnlyOneActorAndRejectInvalidRowsAtomically();
            AppearanceSurvivesPublicJsonCaptureAndRestore();
            RemoteVisitsKeepTheSameIdentityAndDyes();
            CapturedResidentCannotChangeVisitorRosters();
            PrisonReturnReservesAndTransfersOnlyTheRemoteGuard();
            MissingLegacyAppearanceUsesConfiguredDefault();
            InvalidSpeciesAndFormsRejectWithoutCreatingIdentity();
            AgeFormsFollowTheSameBodyClockAcrossCaptureAndRestore();
            InvalidAgeFormsRejectDefinition();
            ExplicitSpeciesSelectsItsBodyAndRejectsConflictingBody();
        }

        private static ActorPopulation Population(BodyPhysiologyRule physiology = null)
        {
            var people = new ActorPopulation();
            var plan = new BodyPlan("humanoid", new[] { "leg" }, new[] { "다리" }, new[] { -1 }, new[] { 10d },
                new[] { "walk" }, new[] { 1d }, new[] { new[] { 1d } }, physiology: physiology);
            people.ConfigureBodies(new[] { plan }, "humanoid", "walk");
            people.ConfigureSpecies(new[] { Species("human"), Species("beastfolk"), Species("varied", randomize: true),
                Species("split", randomize: true, separate: true) }, "human");
            return people;
        }

        private static CharacterSpecies Species(string id, bool randomize = false, bool separate = false) => new(id, id, "humanoid", 16,
            new[] { new CharacterSpecies.Form(id + "/female", CharacterSex.Female),
                new CharacterSpecies.Form(id + "/male", CharacterSex.Male) },
            randomizeHairDye: randomize, randomizeClothDye: randomize, separateClothDyes: separate);

        private static WorldActor Spawn(ActorPopulation people, string id, string species, int seed = 123)
        {
            var origin = new CharacterOriginProfile(seed, Array.Empty<InitialProficiency>(), species: species);
            Assert.That(people.TrySpawn(id, default, "humanoid", out var actor, origin), Is.True, id);
            return actor;
        }

        private static CharacterAppearanceView Read(ActorPopulation people, string id)
        {
            Assert.That(people.Appearance.TryRead(id, out var view), Is.True, id);
            return view;
        }

        private static SavedBody JsonCopy(SavedBody body) => JsonUtility.FromJson<SavedBody>(JsonUtility.ToJson(body));

        [Test]
        public static void AgeFormsFollowTheSameBodyClockAcrossCaptureAndRestore()
        {
            foreach (var sex in new[] { CharacterSex.Female, CharacterSex.Male })
            {
                var people = new ActorPopulation();
                var aging = new BodyAgingRule(0, 10, new[] { 0d }, new[] { "young" }, new[] { new[] { 1d } });
                var plan = new BodyPlan("humanoid", new[] { "leg" }, new[] { "leg" }, new[] { -1 }, new[] { 10d },
                    new[] { "walk" }, new[] { 1d }, new[] { new[] { 1d } }, aging: aging);
                people.ConfigureBodies(new[] { plan }, "humanoid", "walk");
                people.ConfigureSpecies(new[] { GrowingSpecies(new[] {
                    new CharacterSpecies.AgeForm(0, "young/f", "young/m"),
                    new CharacterSpecies.AgeForm(2, "adult/f", "adult/m") }) }, "growing");
                var seed = Spawn(people, "seed", "growing").CaptureBody();
                seed.sex = sex;
                seed.appearance.form = sex == CharacterSex.Female ? "adult/f" : "adult/m";
                seed.ageYears = 1.9;
                Assert.That(people.TryRestore("child", default, seed, true, out var child), Is.True);
                var young = Read(people, "child");
                Assert.That(young.Form, Is.EqualTo(sex == CharacterSex.Female ? "young/f" : "young/m"));
                var savedYoung = JsonCopy(child.CaptureBody());
                var restored = new ActorPopulation();
                people.CopyDefinitionsTo(restored);
                Assert.That(restored.TryRestore("child", default, savedYoung, true, out var resumed), Is.True);
                SameAppearance(Read(restored, "child"), young);
                people.AdvancePhysiology(1);
                restored.AdvancePhysiology(1);
                Assert.That(Read(people, "child").Form, Is.EqualTo(seed.appearance.form));
                Assert.That(Read(people, "child").Revision, Is.GreaterThan(young.Revision));
                SameAppearance(Read(restored, "child"), Read(people, "child"));
                Assert.That(people.TryFind("child", out var same), Is.True);
                Assert.That(same, Is.SameAs(child));
                Assert.That(child.CaptureBody().ageYears, Is.EqualTo(2).Within(1e-9));
                Assert.That(child.CaptureBody().appearance.form, Is.EqualTo(seed.appearance.form));
                Assert.That(restored.TryRestore("adult", default, JsonCopy(resumed.CaptureBody()), true, out _), Is.True);
                SameAppearance(Read(restored, "adult"), Read(people, "child"));
            }
        }

        private static CharacterSpecies GrowingSpecies(CharacterSpecies.AgeForm[] stages) => new("growing", "growing", "humanoid", 16,
            new[] { new CharacterSpecies.Form("young/f", CharacterSex.Female), new CharacterSpecies.Form("young/m", CharacterSex.Male),
                new CharacterSpecies.Form("adult/f", CharacterSex.Female), new CharacterSpecies.Form("adult/m", CharacterSex.Male) }, stages);

        [Test]
        public static void ExplicitSpeciesSelectsItsBodyAndRejectsConflictingBody()
        {
            var people = new ActorPopulation();
            BodyPlan Plan(string id) => new(id, new[] { "leg" }, new[] { "leg" }, new[] { -1 }, new[] { 10d },
                new[] { "walk" }, new[] { 1d }, new[] { new[] { 1d } });
            people.ConfigureBodies(new[] { Plan("humanoid"), Plan("different-body") }, "humanoid", "walk");
            people.ConfigureSpecies(new[] { Species("human"), new CharacterSpecies("different", "different", "different-body", 16,
                new[] { new CharacterSpecies.Form("f", CharacterSex.Female), new CharacterSpecies.Form("m", CharacterSex.Male) }) }, "human");
            var origin = new CharacterOriginProfile(1, Array.Empty<InitialProficiency>(), species: "different");
            Assert.That(people.TrySpawn("selected", default, null, out var actor, origin), Is.True);
            Assert.That(actor.CaptureBody().planId, Is.EqualTo("different-body"));
            Assert.That(Read(people, "selected").Species, Is.EqualTo("different"));
            Assert.That(people.TrySpawn("conflict", default, "humanoid", out _, origin), Is.False);
            Assert.That(people.HasIdentity("conflict"), Is.False);
        }

        [Test]
        public static void InvalidAgeFormsRejectDefinition()
        {
            foreach (var stages in new[] {
                new[] { new CharacterSpecies.AgeForm(1, "young/f", "young/m") },
                new[] { new CharacterSpecies.AgeForm(double.NaN, "young/f", "young/m") },
                new[] { new CharacterSpecies.AgeForm(0, "young/m", "young/f") },
                new[] { new CharacterSpecies.AgeForm(0, "missing", "young/m") },
                new[] { new CharacterSpecies.AgeForm(0, "young/f", "young/m"), new CharacterSpecies.AgeForm(0, "adult/f", "adult/m") } })
                Assert.Throws<ArgumentException>(() => GrowingSpecies(stages));
        }

        private static void SameAppearance(CharacterAppearanceView actual, CharacterAppearanceView expected)
        {
            Assert.That(actual.Species, Is.EqualTo(expected.Species));
            Assert.That(actual.Form, Is.EqualTo(expected.Form));
            Assert.That(actual.Dyes, Is.EqualTo(expected.Dyes));
        }

        [Test]
        public static void SpeciesShareAnatomyWhileSelectingTheirOwnSexForms()
        {
            var people = Population();
            foreach (string species in new[] { "human", "beastfolk" })
            {
                var actor = Spawn(people, species, species);
                var appearance = Read(people, actor.Id);
                Assert.That(appearance.Species, Is.EqualTo(species));
                Assert.That(appearance.Dyes, Is.EqualTo(CharacterDyes.Original));
                var seedBody = actor.CaptureBody();
                Assert.That(seedBody.planId, Is.EqualTo("humanoid"));
                Assert.That(appearance.Form, Is.EqualTo(species + (seedBody.sex == CharacterSex.Female ? "/female" : "/male")));
                foreach (var sex in new[] { CharacterSex.Female, CharacterSex.Male })
                {
                    var saved = JsonCopy(seedBody);
                    saved.sex = sex;
                    saved.appearance.form = species + (sex == CharacterSex.Female ? "/female" : "/male");
                    string id = species + ":" + sex;
                    Assert.That(people.TryRestore(id, default, saved, true, out var restored), Is.True, id);
                    Assert.That(restored.CaptureBody().sex, Is.EqualTo(sex));
                    Assert.That(restored.CaptureBody().planId, Is.EqualTo("humanoid"));
                    Assert.That(restored.Walking, Is.EqualTo(actor.Walking));
                    Assert.That(Read(people, id).Form, Is.EqualTo(saved.appearance.form));
                }
            }
        }

        [Test]
        public static void GeneratedDyesFollowTheOriginSeedAndPreserveManualChanges()
        {
            Assert.DoesNotThrow(() => new CharacterSpecies("small", "small", "humanoid", 1,
                Species("small").Forms, randomizeClothDye: true, separateClothDyes: true));
            var people = Population();
            var actor = Spawn(people, "candidate", "split", 0);
            var generated = Read(people, actor.Id);
            Assert.That(generated.SeparateClothDyes, Is.True);
            bool variedHair = false, variedCloth = false;
            // Cover all distinct, each matching pair and a single color on all three pieces.
            var matches = new HashSet<(bool shirtPants, bool shirtAccent, bool pantsAccent)>();
            foreach (int seed in new[] { 0, 1, 2, 3, 4, 5, 9, 21, 24, 449 })
            {
                var replay = Population();
                Spawn(replay, "shared", "varied", seed);
                var shared = Read(replay, "shared");
                Assert.That(shared.SeparateClothDyes, Is.False);
                Spawn(replay, actor.Id, "split", seed);
                var look = Read(replay, actor.Id);
                if (seed == 0) SameAppearance(look, generated);
                Assert.That(shared.Dyes, Is.EqualTo(new CharacterDyes(look.Dyes.Cloth, -1, -1, look.Dyes.Hair)));
                Assert.That(look.Dyes.Hair, Is.InRange(0, 15));
                Assert.That(look.Dyes.Cloth, Is.InRange(0, 15));
                Assert.That(look.Dyes.Trousers, Is.InRange(0, 15));
                Assert.That(look.Dyes.Accent, Is.InRange(0, 15));
                var dyes = look.Dyes;
                matches.Add((dyes.Cloth == dyes.Trousers, dyes.Cloth == dyes.Accent, dyes.Trousers == dyes.Accent));
                Assert.That(look.Dyes.Metal, Is.EqualTo(-1));
                Assert.That(look.Dyes.Leather, Is.EqualTo(-1));
                variedHair |= look.Dyes.Hair != generated.Dyes.Hair;
                variedCloth |= look.Dyes.Cloth != generated.Dyes.Cloth;
            }
            Assert.That(variedHair, Is.True, "Hair");
            Assert.That(variedCloth, Is.True, "Cloth");
            Assert.That(matches.Count, Is.EqualTo(5), "All clothing color combinations by equality");

            foreach (var invalid in new[] { new CharacterDyes(0, -1, -1, 16),
                new CharacterDyes(0, -1, -1, 5, -2, 0), new CharacterDyes(0, -1, -1, 5, 0, 16) })
            {
                Assert.That(people.Appearance.TryDye(actor.Id, invalid, out var failure), Is.False);
                Assert.That(failure, Is.Not.Null.And.Not.Empty);
            }
            SameAppearance(Read(people, actor.Id), generated);
            Assert.That(people.HasPersistentPersonalState(actor.Id), Is.False);
            Assert.That(Restore(generated.Dyes).HasPersistentPersonalState(actor.Id), Is.False);

            var chosen = new CharacterDyes(generated.Dyes.Cloth, -1, -1, generated.Dyes.Hair, 0, -1);
            Assert.That(people.Appearance.TryDye(actor.Id, chosen, out var reason), Is.True, reason);
            Assert.That(people.HasPersistentPersonalState(actor.Id), Is.True);
            Assert.That(Restore(chosen).HasPersistentPersonalState(actor.Id), Is.True);
            Assert.That(people.Appearance.TryDye(actor.Id, CharacterDyes.Original, out reason), Is.True, reason);
            Restore(CharacterDyes.Original);

            ActorPopulation Restore(CharacterDyes expected)
            {
                Assert.That(Read(people, actor.Id).Dyes, Is.EqualTo(expected));
                var restored = new ActorPopulation();
                people.CopyDefinitionsTo(restored);
                Assert.That(restored.TryRestore(actor.Id, default, JsonCopy(actor.CaptureBody()), true, out _), Is.True);
                Assert.That(Read(restored, actor.Id).Dyes, Is.EqualTo(expected));
                return restored;
            }
        }

        [Test]
        public static void SeparateClothDyesRestoreSharedColorsFromOlderSaves()
        {
            var people = Population();
            const string legacy = "{\"planId\":\"humanoid\",\"sex\":1,\"parts\":[],\"appearance\":{" +
                "\"species\":\"split\",\"form\":\"split/female\",\"cloth\":7,\"metal\":-1,\"leather\":-1,\"hair\":0}}";
            Assert.That(people.TryRestore("old", default, JsonUtility.FromJson<SavedBody>(legacy), true, out var actor), Is.True);
            var shared = new CharacterDyes(7, -1, -1, 0, 7, 7);
            Assert.That(Read(people, actor.Id).Dyes, Is.EqualTo(shared));
            Assert.That(people.HasPersistentPersonalState(actor.Id), Is.True);
            var automatic = JsonUtility.FromJson<SavedBody>(legacy);
            automatic.appearance.generatedDyes = true;
            Assert.That(people.TryRestore("auto", default, automatic, true, out _), Is.True);
            Assert.That(Read(people, "auto").Dyes, Is.EqualTo(shared));
            Assert.That(people.HasPersistentPersonalState("auto"), Is.False);
            foreach (var changed in new[] { new CharacterDyes(7, -1, -1, 0, -1, 7), new CharacterDyes(7, -1, -1, 0, -1, 0) })
            {
                long revision = Read(people, actor.Id).Revision;
                Assert.That(people.Appearance.TryDye(actor.Id, changed, out var reason), Is.True, reason);
                Assert.That(Read(people, actor.Id).Revision, Is.GreaterThan(revision));
                Assert.That(Read(people, actor.Id).Dyes, Is.EqualTo(changed));
            }
            var saved = JsonCopy(actor.CaptureBody());
            Assert.That(people.TryRestore("current", default, saved, true, out _), Is.True);
            Assert.That(Read(people, "current").Dyes, Is.EqualTo(new CharacterDyes(7, -1, -1, 0, -1, 0)));
            saved.appearance.accent = 16;
            Assert.That(people.TryRestore("bad", default, saved, true, out _), Is.False);
            Assert.That(people.HasIdentity("bad"), Is.False);
        }

        [Test]
        public static void DyeCommandsChangeOnlyOneActorAndRejectInvalidRowsAtomically()
        {
            var people = Population();
            Spawn(people, "first", "beastfolk");
            Spawn(people, "second", "beastfolk");
            var second = Read(people, "second");
            var original = Read(people, "first");
            var chosen = new CharacterDyes(0, 15, 4, 7);
            Assert.That(people.Appearance.TryDye("first", chosen, out var reason), Is.True, reason);
            var changed = Read(people, "first");
            Assert.That(changed.Dyes, Is.EqualTo(chosen));
            Assert.That(changed.Revision, Is.GreaterThan(original.Revision));
            SameAppearance(Read(people, "second"), second);
            Assert.That(Read(people, "second").Revision, Is.EqualTo(second.Revision));
            foreach (var invalid in new[] { new CharacterDyes(-2, 15, 4, 7), new CharacterDyes(0, 16, 4, 7),
                new CharacterDyes(0, 15, -2, 7), new CharacterDyes(0, 15, 4, 16), new CharacterDyes(0, 15, 4, 7, 1, 0) })
            {
                Assert.That(people.Appearance.TryDye("first", invalid, out reason), Is.False);
                Assert.That(reason, Is.Not.Null.And.Not.Empty);
                SameAppearance(Read(people, "first"), changed);
                Assert.That(Read(people, "first").Revision, Is.EqualTo(changed.Revision));
            }
            Assert.That(people.Appearance.TryDye("missing", chosen, out reason), Is.False);
            Assert.That(reason, Is.Not.Null.And.Not.Empty);
        }

        [Test]
        public static void AppearanceSurvivesPublicJsonCaptureAndRestore()
        {
            var people = Population();
            var actor = Spawn(people, "saved", "beastfolk");
            Assert.That(people.Appearance.TryDye(actor.Id, new CharacterDyes(2, 8, 15, -1), out var reason), Is.True, reason);
            var expected = Read(people, actor.Id);
            var saved = JsonCopy(actor.CaptureBody());
            var restored = new ActorPopulation();
            people.CopyDefinitionsTo(restored);
            Assert.That(restored.TryRestore(actor.Id, default, saved, true, out var resumed), Is.True);
            SameAppearance(Read(restored, actor.Id), expected);
            Assert.That(resumed.CaptureBody().sex, Is.EqualTo(saved.sex));
            Assert.That(resumed.CaptureBody().planId, Is.EqualTo(saved.planId));
            Assert.That(restored.Appearance.TryDye(actor.Id, CharacterDyes.Original, out reason), Is.True, reason);
            SameAppearance(Read(people, actor.Id), expected);
        }

        [Test]
        public static void RemoteVisitsKeepTheSameIdentityAndDyes()
        {
            var people = Population();
            var origin = new CharacterOriginProfile(22, Array.Empty<InitialProficiency>(), species: "beastfolk");
            Assert.That(people.TryRegisterRemote("traveler", origin: origin), Is.True);
            Assert.That(people.TryFindRemote("traveler", out var actor), Is.True);
            Assert.That(people.Appearance.TryDye(actor.Id, new CharacterDyes(3, -1, 11, 15), out var reason), Is.True, reason);
            var expected = Read(people, actor.Id);
            Assert.That(people.TryReceiveRemoteVisit(actor.Id, () => default), Is.True);
            Assert.That(people.TryFind(actor.Id, out var visitor), Is.True);
            Assert.That(visitor, Is.SameAs(actor));
            SameAppearance(Read(people, actor.Id), expected);
            Assert.That(people.TrySendVisitOnJourney(actor.Id), Is.True);
            Assert.That(people.TryFindRemote(actor.Id, out var returned), Is.True);
            Assert.That(returned, Is.SameAs(actor));
            SameAppearance(Read(people, actor.Id), expected);
            Assert.That(people.TryRetainRemoteVisitor(actor.Id), Is.True);
            SameAppearance(Read(people, actor.Id), expected);
            Assert.That(people.TryResumeAbsentJourney(actor.Id), Is.True);
            Assert.That(people.TryFindRemote(actor.Id, out returned), Is.True);
            Assert.That(returned, Is.SameAs(actor));
        }

        [Test]
        public static void CapturedResidentCannotChangeVisitorRosters()
        {
            var people = Population();
            var resident = Spawn(people, "resident", "human");
            var escort = Spawn(people, "escort", "human");
            Assert.That(people.SetExpeditionAway(escort.Id, true), Is.True);
            Assert.That(people.TrySendResidentCaptive(resident.Id), Is.True);
            int calls = 0;
            Assert.That(people.TryReceivePrisoner(resident.Id, escort.Id, _ => { calls++; return false; }), Is.False);
            Assert.That(calls, Is.Zero);
            Assert.That(people.TryReceiveRemoteVisit(resident.Id, () => default), Is.False);
            Assert.That(people.TryRetainRemoteVisitor(resident.Id), Is.False);
            Assert.That(people.TryEndRemoteVisit(resident.Id), Is.False);
            Assert.That(people.TryResumeAbsentJourney(resident.Id), Is.False);
            Assert.That(people.ReturnFromAway(resident.Id, () => default), Is.False);
            Assert.That(people.CanForgetAbsentVisitor(resident.Id), Is.False);
            Assert.That(people.TryForgetAbsentVisitor(resident.Id), Is.False);
            Assert.That(people.TryFindRemote(resident.Id, out var captive), Is.True);
            Assert.That(captive, Is.SameAs(resident));
            Assert.That(captive.CapturedAway && !captive.IsVisiting, Is.True);
            Assert.That(people.TryFind(resident.Id, out _), Is.False);
            Assert.That(people.RemoteMembers, Is.Empty);

            Assert.That(people.TryRegisterRemote("guest"), Is.True);
            Assert.That(people.TryRetainRemoteVisitor("guest"), Is.True);
            Assert.That(people.ReturnFromAway("guest", () => default), Is.True);
            Assert.That(people.SuspendVisit("guest"), Is.True);
            Assert.That(people.TryForgetAbsentVisitor("guest"), Is.True);
            Assert.That(people.HasIdentity("guest"), Is.False);
        }

        [Test]
        public static void PrisonReturnReservesAndTransfersOnlyTheRemoteGuard()
        {
            var people = Population(new BodyPhysiologyRule(new[] { "walk" }, 0, 0, .1, .2, .3, .4, .1, .2));
            var resident = Spawn(people, "resident", "human");
            Assert.That(people.TrySendResidentCaptive(resident.Id), Is.True);
            Assert.That(people.TrySpawn("escort", new CellCoord(3, 2), "humanoid", out var escort), Is.True);
            Assert.That(people.SetExpeditionAway(escort.Id, true), Is.True);
            Assert.That(people.TryRegisterRemote("guard"), Is.True);
            Assert.That(people.TryFindRemote("guard", out var guard), Is.True);
            var origin = guard.Cell;
            var jail = new ReturnPrison(escort.Cell);
            var custody = new CustodySimulation(jail, null, null, _ => true, () => true, () => 0,
                _ => 1, _ => false, _ => true, (_, _, _) => { }, (_, _, _) => { }, (_, _, _) => 1, _ => false, (_, _, _) => { });
            var admissions = new WorldAdmissions(people, null, null, null, null, custody, null, null, _ => true, _ => { });
            admissions.Connect(null, null, new ResidentSimulation(null, null, null, null, null));
            Assert.That(admissions.CanCaptureFortGuard(resident.Id, jail.Id, escort.Id), Is.False);
            Assert.That(admissions.CaptureFortGuard(resident.Id, "fort", escort.Id, default, jail.Id, out _), Is.False);
            Assert.That(custody.IsOccupied(jail.Id), Is.False);
            Assert.That(admissions.CanCaptureFortGuard(guard.Id, jail.Id, escort.Id), Is.True);
            Assert.That(admissions.CaptureFortGuard(guard.Id, "fort", escort.Id, default, jail.Id, out var reason), Is.True, reason);
            Assert.That(admissions.CaptureFortGuard(guard.Id, "fort", escort.Id, default, jail.Id, out _), Is.False);

            jail.Available = false;
            Assert.That(admissions.ReturnFortGuard(guard.Id, id => id == escort.Id), Is.False);
            Assert.That(custody.IsAwaitingReturn(guard.Id), Is.True);
            Assert.That(custody.Captivity.Occupied(jail.Id), Is.EqualTo(1));
            Assert.That(people.TryFind(guard.Id, out _), Is.False);
            Assert.That(people.RemoteMembers, Is.EqualTo(new[] { guard }));
            Assert.That(guard.IsVisiting, Is.False);
            Assert.That(guard.Cell, Is.EqualTo(origin));

            jail.Available = true;
            Assert.That(admissions.ReturnFortGuard(guard.Id, id => id == escort.Id), Is.True);
            Assert.That(people.TryFind(guard.Id, out var admitted), Is.True);
            Assert.That(admitted, Is.SameAs(guard));
            Assert.That(admitted.IsVisiting, Is.True);
            Assert.That(admitted.Cell, Is.EqualTo(escort.Cell));
            Assert.That(people.TryFindRemote(guard.Id, out _), Is.False);
            Assert.That(people.TryReceivePrisoner(guard.Id, escort.Id, _ => true), Is.False);
            Assert.That(custody.IsAwaitingReturn(guard.Id), Is.False);
            Assert.That(custody.Prisoners.Count, Is.EqualTo(1));
            Assert.That(custody.Captivity.Occupied(jail.Id), Is.EqualTo(1));
        }

        private sealed class ReturnPrison : ICustodyAccess, IPrisonPlace, IPrisonTerms
        {
            private readonly CellCoord cell;
            internal ReturnPrison(CellCoord cell) { this.cell = cell; }
            internal bool Available = true;
            public string Id => "prison";
            public bool IsOperational => Available;
            public IPrisonTerms Terms => this;
            public int Places => 1;
            public double SurrenderHealth => 1;
            public int InterviewsForConsent => 1;
            public double InterviewInterval => 1;
            public string FormId => "form";
            public string WorkPerformance => null;
            public string SecondaryWorkSkill => null;
            public string CarryPerformance => null;
            public string Product => null;
            public bool ContainsWorkCell(CellCoord at) => at == cell;
            public bool TryGet(string id, out IPrisonPlace prison)
            { prison = Available && id == Id ? this : null; return prison != null; }
            public PathResult FindApproach(CellCoord at, NavigationService navigation, TraversalPolicy policy) => throw new NotSupportedException();
            public int AdvancePrisonWork(double seconds, ref double fraction, out double workedSeconds) => throw new NotSupportedException();
            public bool TryReserveEscort(string id, CellCoord pickup, out ICustodyGuard guard, Predicate<TraversalPolicy> canDeliver) => throw new NotSupportedException();
            public bool TryReserveAvailableEscort(CellCoord pickup, out ICustodyGuard guard, Predicate<string> available, Predicate<TraversalPolicy> canDeliver) => throw new NotSupportedException();
            public bool TryRestoreEscort(string id, CellCoord? joinedAt, bool allowObsoleteAssignment, out ICustodyGuard guard) => throw new NotSupportedException();
        }

        [Test]
        public static void MissingLegacyAppearanceUsesConfiguredDefault()
        {
            // Public save input from before the appearance field existed.
            const string json = "{\"planId\":\"humanoid\",\"sex\":1,\"parts\":[]}";
            var legacy = JsonUtility.FromJson<SavedBody>(json);
            var restored = Population();
            Assert.That(restored.TryRestore("old", default, legacy, true, out var resumed), Is.True);
            var appearance = Read(restored, "old");
            Assert.That(appearance.Species, Is.EqualTo("human"));
            Assert.That(appearance.Form, Is.EqualTo("human/female"));
            Assert.That(appearance.Dyes, Is.EqualTo(CharacterDyes.Original));
            Assert.That(resumed.CaptureBody().sex, Is.EqualTo(CharacterSex.Female));
            Assert.That(resumed.CaptureBody().appearance.species, Is.EqualTo("human"));
        }

        [Test]
        public static void InvalidSpeciesAndFormsRejectWithoutCreatingIdentity()
        {
            var people = Population();
            var actor = Spawn(people, "existing", "human");
            var existing = Read(people, actor.Id);
            var unknownOrigin = new CharacterOriginProfile(0, Array.Empty<InitialProficiency>(), species: "unknown");
            Assert.That(people.TrySpawn("invalid-origin", default, null, out var rejected, unknownOrigin), Is.False);
            Assert.That(rejected, Is.Null);
            Assert.That(people.HasIdentity("invalid-origin"), Is.False);
            for (int kind = 0; kind < 4; kind++)
            {
                var saved = JsonCopy(actor.CaptureBody());
                if (kind == 0) saved.appearance.species = "unknown";
                if (kind == 1) saved.appearance.form = "human/unknown";
                if (kind == 2) saved.appearance.form = saved.sex == CharacterSex.Female ? "human/male" : "human/female";
                if (kind == 3) saved.appearance.hair = 16;
                string id = "invalid-restore:" + kind;
                Assert.That(people.TryRestore(id, default, saved, true, out rejected), Is.False, id);
                Assert.That(rejected, Is.Null);
                Assert.That(people.HasIdentity(id), Is.False);
                SameAppearance(Read(people, actor.Id), existing);
            }
        }
    }
}
