using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using DungeonStory.World.Environment;
using DungeonStory.World.Persistence;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEngine;

namespace DungeonStory.Tests.WorldContracts
{
    public static class FamilyPlanningTests
    {
        private const string A = ResidentPartnershipTests.First, B = ResidentPartnershipTests.Second, Bed = "family-bed";
        private static readonly EnvironmentStepInputs Air = new(20, 70);

        [Test]
        public static void Verify()
        {
            foreach (var frame in Frames())
                if (frame.moment == "wake" || frame.moment == "arrived")
                    Debug.Log($"FAMILY_PLAN scenario={frame.scenario} {frame.moment} subject={frame.subject} time={frame.elapsed:F1}");
        }

        public static IEnumerable<(GridWorld world, int scenario, string moment, string subject, double elapsed)> Frames()
        {
            VisitorKeepsSexThroughAbsenceAndRecruitment();
            var home = BedtimeSpouses();
            var bedtime = ResidentNeedTests.Save(home);
            SetPairSex(bedtime, CharacterSex.Female, CharacterSex.Male);
            bedtime.residents.familyRandom = 1;
            GridWorld expecting = null;
            string carrier = null;
            for (int scenario = 1; scenario <= 3; scenario++)
            {
                var world = Restore(home, bedtime);
                AssertSex(world, A, CharacterSex.Female);
                AssertSex(world, B, CharacterSex.Male);
                if (scenario == 1) world = ReproductiveMedicineTests.ProtectedBedtime(world, A);
                else if (scenario == 2)
                {
                    var older = ResidentNeedTests.Save(world);
                    older.construction.workers.Single(row => row.id == A).body.ageYears = 65;
                    world = Restore(world, older);
                }
                Assert.That(world.Bodies.IsContracepted(A), Is.EqualTo(scenario == 1));
                Assert.That(world.Bodies.IsContracepted(B), Is.False);
                Assert.That(world.Bodies.CanConceiveTogether(A, B), Is.EqualTo(scenario == 3));
                int tick = Until(world, () => SleepingForASecond(world, A) && SleepingForASecond(world, B), "both residents use their double bed");
                Assert.That(world.Facilities.TryGetSnapshot(Bed, out var bed), Is.True);
                Assert.That(bed.OccupiedSeats, Is.EqualTo(2));
                Assert.That(new[] { bed.SeatHolder(0), bed.SeatHolder(1) }, Is.EquivalentTo(new[] { A, B }));
                Assert.That(world.Bodies.TryReadPregnancy(A, out _) || world.Bodies.TryReadPregnancy(B, out _), Is.False);
                yield return (world, scenario, "sleep", A, tick * .1);
                if (scenario == 3)
                {
                    var asleep = ResidentNeedTests.Save(world);
                    CheckSleepingCouple(world, CharacterSex.Male, CharacterSex.Female);
                    CheckSleepingCouple(world, CharacterSex.Female, CharacterSex.Female);
                    CheckSleepingCouple(world, CharacterSex.Male, CharacterSex.Male);
                    var resumed = Restore(world, asleep);
                    Assert.That(resumed.Bodies.IsContracepted(B), Is.False);
                    asleep.residents.familyRandom = 65535;
                    var missed = Restore(world, asleep);
                    Until(missed, () => !UsingBed(missed, A) && !UsingBed(missed, B), "a second eligible couple completes the same sleep");
                    Assert.That(missed.Bodies.TryReadPregnancy(A, out _), Is.False, "An eligible couple can also miss its roll.");
                    Assert.That(StageEvents(missed, A, "초기"), Is.Zero);
                    world = resumed;
                }
                tick += Until(world, () => !UsingBed(world, A) && !UsingBed(world, B), "both residents finish sleeping");
                foreach (string id in new[] { A, B })
                    Assert.That(world.Residents.GetRecentActivity(id).Count(row => row.KindId == "journal:facility-use" &&
                        row.Description.Contains(Bed)), Is.EqualTo(1));
                bool pregnantA = world.Bodies.TryReadPregnancy(A, out _);
                bool pregnantB = world.Bodies.TryReadPregnancy(B, out _);
                Assert.That((pregnantA ? 1 : 0) + (pregnantB ? 1 : 0), Is.EqualTo(scenario == 3 ? 1 : 0));
                Assert.That(StageEvents(world, A, "초기"), Is.EqualTo(scenario == 3 ? 1 : 0));
                Assert.That(StageEvents(world, B, "초기"), Is.Zero);
                if (scenario == 3)
                {
                    Assert.That(pregnantA, Is.True);
                    carrier = A;
                    expecting = Restore(world, ResidentNeedTests.Save(world));
                    Assert.That(expecting.Bodies.TryReadPregnancy(carrier, out var initial), Is.True);
                    Assert.That(initial.Stage, Is.EqualTo("초기"));
                    Assert.That(StageEvents(expecting, A, "초기"), Is.EqualTo(1));
                }
                yield return (world, scenario, "wake", carrier ?? A, tick * .1);
            }

            var earlyRoute = new List<CellCoord>();
            double earlyFourSeconds = 0;
            int earlyArrival = 0;
            for (int scenario = 4; scenario <= 5; scenario++)
            {
                if (scenario == 5) AdvanceToLateStage(expecting, carrier);
                var route = new List<CellCoord>();
                var world = AtRouteStart(expecting, carrier);
                Assert.That(world.Bodies.TryReadPregnancy(carrier, out var stage), Is.True);
                Assert.That(stage.Stage, Is.EqualTo(scenario == 4 ? "초기" : "후기"));
                Assert.That(world.Construction.Workforce.TryReadWorker(carrier, out var walker), Is.True);
                route.Add(walker.Cell);
                yield return (world, scenario, "start", carrier, 0);
                int tick = 0;
                while (++tick <= 600)
                {
                    world.Tick(.1, Air);
                    Assert.That(world.Construction.Workforce.TryReadWorker(carrier, out walker), Is.True);
                    if (walker.Cell != route[route.Count - 1]) route.Add(walker.Cell);
                    if (tick == 40)
                    {
                        double x = walker.Cell.X + ((walker.NextCell?.X ?? walker.Cell.X) - walker.Cell.X) * walker.TravelFraction;
                        if (scenario == 4) earlyFourSeconds = x;
                        else Assert.That(x, Is.LessThan(earlyFourSeconds), "The late-stage resident covers less ground in four seconds.");
                    }
                    if (UsingBed(world, carrier)) break;
                    if (tick % 10 == 0) yield return (world, scenario, "moving", carrier, tick * .1);
                }
                Assert.That(tick, Is.InRange(41, 600));
                Assert.That(route.Count, Is.GreaterThan(4));
                Assert.That(world.Bodies.TryReadPregnancy(carrier, out var endStage), Is.True);
                Assert.That(endStage.Stage, Is.EqualTo(stage.Stage), "One stage for the entire measured walk.");
                if (scenario == 4)
                {
                    earlyArrival = tick;
                    earlyRoute = route;
                }
                else
                {
                    Assert.That(route, Is.EqualTo(earlyRoute));
                    Assert.That(tick, Is.GreaterThan(earlyArrival), "The same resident finishes the same route more slowly in late pregnancy.");
                    CheckSexSaveVersions(world);
                }
                yield return (world, scenario, "arrived", carrier, tick * .1);
            }
        }

        internal static GridWorld BedtimeSpouses()
        {
            var home = HouseholdSleepTests.BedtimeFamily(ResidentNeedTests.World(settings => ResidentNeedTests.HoldNeedsAtFraction(settings)));
            Assert.That(home.Facilities.TryPlaceForSetup(Bed, "double-bed", new CellCoord(8, 0), 0, out var reason), Is.True, reason);
            foreach (string id in new[] { A, B }) Assert.That(home.Residents.TryAssignSleepingPlace(id, Bed, out reason), Is.True, reason);
            return home;
        }

        private static void SetPairSex(GridWorldSaveData save, CharacterSex first, CharacterSex second)
        {
            save.construction.workers.Single(w => w.id == A).body.sex = first;
            save.construction.workers.Single(w => w.id == B).body.sex = second;
        }

        private static void AssertSex(GridWorld world, string actor, CharacterSex expected)
        {
            Assert.That(world.Bodies.TryReadSex(actor, out var sex), Is.True, actor);
            Assert.That(sex, Is.EqualTo(expected), actor);
        }

        private static void CheckSleepingCouple(GridWorld source, CharacterSex first, CharacterSex second)
        {
            var saved = ResidentNeedTests.Save(source);
            SetPairSex(saved, first, second);
            var world = Restore(source, saved);
            Assert.That(world.Bodies.IsContracepted(A), Is.False);
            Assert.That(world.Bodies.CanConceiveTogether(A, B), Is.EqualTo(first != second));
            Until(world, () => !UsingBed(world, A) && !UsingBed(world, B), "both partners finish their shared sleep");
            world = Restore(world, ResidentNeedTests.Save(world));
            AssertSex(world, A, first);
            AssertSex(world, B, second);
            foreach (var (id, partner, sex) in new[] { (A, B, first), (B, A, second) })
            {
                Assert.That(world.Residents.TryReadPartnership(id, out string spouse, out var stage), Is.True);
                Assert.That(spouse, Is.EqualTo(partner));
                Assert.That(stage, Is.EqualTo(DungeonStory.World.Relationships.PartnershipStage.Married));
                bool expecting = first != second && sex == CharacterSex.Female;
                Assert.That(world.Bodies.TryReadPregnancy(id, out _), Is.EqualTo(expecting), id);
                Assert.That(StageEvents(world, id, "초기"), Is.EqualTo(expecting ? 1 : 0), id);
                Assert.That(world.Residents.GetRecentActivity(id).Any(row => row.KindId == "journal:shared-rest"), Is.True);
            }
            if (first != second)
            {
                Assert.That(world.Bodies.TryReadPregnancy(B, out var before), Is.True);
                world.Tick(1, Air);
                Assert.That(world.Bodies.TryReadPregnancy(B, out var after), Is.True);
                Assert.That(after.Progress, Is.GreaterThan(before.Progress));
            }
            Debug.Log($"FAMILY_SEX partners={first}/{second} pregnant={(first == second ? "none" : B)}");
        }

        private static void CheckSexSaveVersions(GridWorld world)
        {
            Assert.That(world.Bodies.TryReadPregnancy(A, out var original), Is.True);
            var legacy = ResidentNeedTests.Save(world);
            legacy.version = 46;
            string json = Regex.Replace(JsonUtility.ToJson(legacy), @"""sex"":\d+,|,""sex"":\d+", "");
            Assert.That(json, Does.Not.Contain("\"sex\""));
            var migrated = Restore(world, JsonUtility.FromJson<GridWorldSaveData>(json));
            AssertSex(migrated, A, CharacterSex.Female);
            AssertSex(migrated, B, CharacterSex.Male);
            Assert.That(migrated.Bodies.TryReadPregnancy(A, out var continued), Is.True);
            Assert.That(continued.Progress, Is.EqualTo(original.Progress).Within(1e-9));
            migrated = Restore(migrated, ResidentNeedTests.Save(migrated));
            migrated.Tick(1, Air);
            Assert.That(migrated.Bodies.TryReadPregnancy(A, out continued), Is.True);
            Assert.That(continued.Progress, Is.GreaterThan(original.Progress));
            Assert.That(StageEvents(migrated, A, "초기"), Is.EqualTo(1));

            foreach (var invalid in new[] { CharacterSex.Unknown, (CharacterSex)99 })
            {
                var broken = ResidentNeedTests.Save(world);
                SetPairSex(broken, invalid, CharacterSex.Male);
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(broken, world, out var rejected, out var reason), Is.False);
                Assert.That(rejected, Is.Null);
                Assert.That(reason, Is.Not.Empty);
                AssertSex(world, A, CharacterSex.Female);
                Assert.That(world.Bodies.TryReadPregnancy(A, out var preserved), Is.True);
                Assert.That(preserved.Progress, Is.EqualTo(original.Progress));
            }
        }

        [Test]
        public static void VisitorKeepsSexThroughAbsenceAndRecruitment()
        {
            const string id = "visiting-trader";
            var people = new ActorPopulation();
            var plan = new BodyPlan("traveller", new[] { "leg" }, new[] { "다리" }, new[] { -1 }, new[] { 10d },
                new[] { "walk" }, new[] { 1d }, new[] { new[] { 1d } });
            people.ConfigureBodies(new[] { plan }, "traveller", "walk");
            Assert.That(people.BeginVisit(id, () => new CellCoord(2, 0), false), Is.True);
            Assert.That(people.Bodies.TryReadSex(id, out var generated), Is.True);
            Assert.That(generated, Is.EqualTo(CharacterSex.Female).Or.EqualTo(CharacterSex.Male));
            Assert.That(people.SuspendVisit(id), Is.True);
            SavedBody absent = null;
            people.CaptureAway((actor, body) => { if (actor == id) absent = body; });
            Assert.That(absent, Is.Not.Null);
            Assert.That(absent.sex, Is.EqualTo(generated));
            var restored = new ActorPopulation();
            people.CopyDefinitionsTo(restored);
            Assert.That(restored.RestoreAway(id, absent), Is.True);
            Assert.That(restored.ReturnFromAway(id, () => new CellCoord(3, 0)), Is.True);
            Assert.That(restored.Bodies.TryReadSex(id, out var returned), Is.True);
            Assert.That(returned, Is.EqualTo(generated));
            Assert.That(restored.CompleteRecruitment(id), Is.True);
            Assert.That(restored.Bodies.TryReadSex(id, out var recruited), Is.True);
            Assert.That(recruited, Is.EqualTo(generated));
        }

        private static GridWorld AtRouteStart(GridWorld source, string carrier)
        {
            var save = ResidentNeedTests.Save(source);
            var body = save.construction.workers.Single(row => row.id == carrier);
            body.cell = new SavedCell(new CellCoord(1, 0));
            foreach (var resident in save.residents.actors)
                foreach (var need in resident.needs)
                    need.value = resident.id == carrier && need.id == "need:sleep" ? .25 : 1;
            var world = Restore(source, save);
            Until(world, () => world.Residents.TryRead(carrier, out var state) && state.TargetId == Bed && !state.UsingFacility,
                "pregnant resident reserves the destination before walking");
            Assert.That(world.TryReadActorCell(carrier, out var cell), Is.True);
            Assert.That(cell, Is.EqualTo(new CellCoord(1, 0)));
            return world;
        }

        private static bool UsingBed(GridWorld world, string id) => world.Residents.TryRead(id, out var resident) &&
            resident.ActivityId == "activity:sleep" && resident.TargetId == Bed && resident.UsingFacility;

        private static bool SleepingForASecond(GridWorld world, string id) => UsingBed(world, id) &&
            world.Residents.TryRead(id, out var resident) && resident.FacilityUseSeconds >= 1;

        private static void AdvanceToLateStage(GridWorld world, string carrier)
        {
            Assert.That(world.Bodies.TryReadPregnancy(carrier, out var initial), Is.True);
            for (int i = 0; i < 90; i++)
            {
                Assert.That(world.Bodies.TryReadPregnancy(carrier, out var current), Is.True);
                if (current.Progress >= .7)
                {
                    Assert.That(current.Stage, Is.Not.EqualTo(initial.Stage));
                    Assert.That(StageEvents(world, carrier, "중기"), Is.EqualTo(1));
                    Assert.That(StageEvents(world, carrier, "후기"), Is.EqualTo(1));
                    return;
                }
                world.Tick(10, Air);
            }
            Assert.Fail("The pregnancy did not progress to late gestation.");
        }

        private static int StageEvents(GridWorld world, string id, string stage) => world.Residents.GetRecentActivity(id)
            .Where(row => row.KindId == "journal:health" && row.Description.EndsWith("임신 · " + stage, StringComparison.Ordinal))
            .Sum(row => row.Count);

        private static GridWorld Restore(GridWorld source, GridWorldSaveData save)
        {
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(save, source, out var world, out var error), Is.True, error);
            return world;
        }

        private static int Until(GridWorld world, Func<bool> reached, string reason)
        {
            int tick = 0;
            while (!reached() && tick < 900) { world.Tick(.1, Air); tick++; }
            Assert.That(reached(), Is.True, reason);
            return tick;
        }
    }
}
