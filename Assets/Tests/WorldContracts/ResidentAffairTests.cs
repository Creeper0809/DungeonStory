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
    public static class ResidentAffairTests
    {
        private const string A = ResidentPartnershipTests.First, B = ResidentPartnershipTests.Second;
        private const string C = "resident-c", Bed = "affair-bed", Rake = "trait:rake";
        private static readonly EnvironmentStepInputs Air = new(20, 70);

        [Test]
        public static void Verify()
        {
            foreach (var frame in Frames())
                UnityEngine.Debug.Log($"AFFAIR scenario={frame.scenario} moment={frame.moment}");
        }

        public static IEnumerable<(GridWorld world, int scenario, string moment)> Frames()
        {
            CheckIndependentStartingTraits();
            var stable = ResidentNeedTests.World(settings =>
            {
                settings.FindProperty("startingTraitGroups").arraySize = 0;
                ResidentNeedTests.HoldNeedsAtFraction(settings);
                settings.FindProperty("freeSeconds").floatValue = 180;
            }, height: 3);
            var home = HouseholdSleepTests.BedtimeFamily(stable);
            Assert.That(home.Construction.Workforce.TryAdd(C, At(5), 4), Is.True);
            Assert.That(home.Residents.TryEnroll(C), Is.True);
            Assert.That(home.Facilities.TryPlaceForSetup(Bed, "double-bed", At(5), 0, out var reason), Is.True, reason);
            var places = new List<string>();
            home.Residents.ReadSleepingPlaces(places);
            Assert.That(places, Is.EqualTo(new[] { Bed }));
            foreach (var id in new[] { A, B, C }) Assert.That(home.Residents.ReadAssignedSleepingPlace(id), Is.Null);
            Partition(home, 3);
            Partition(home, 9);
            var start = ResidentNeedTests.Save(home);
            foreach (var worker in start.construction.workers)
            {
                worker.cell = new SavedCell(At(worker.id == A ? 4 : worker.id == B ? 6 : 5));
                ResidentPartnershipTests.SetSex(start, worker.id, worker.id == A ? CharacterSex.Female : CharacterSex.Male);
                worker.body.hasAge = true;
                worker.body.ageYears = 30;
            }
            // Preserve the earned marriage and give the rejection enough existing friendship to measure its full cost.
            start.residents.relationships = start.residents.relationships.Concat(new[] {
                new SavedResidentAffinity { first = A, second = C, affinity = 3 }
            }).ToArray();
            var night = Restore(home, start);
            Assert.That(night.Residents.TryGainTrait(C, Rake), Is.True);
            CheckIneligiblePairs(stable, night);
            for (int number = 1; number <= 2; number++)
            {
                night = Prepare(night, true, number == 1 ? 65535u : 1u);
                var before = night.Residents.ReadIntimacy(A, C);
                Assert.That(before.SharedNights, Is.EqualTo(number - 1));
                Assert.That(before.HasAffair, Is.False);
                Assert.That(before.NextAffairChance, Is.EqualTo(.05 * number).Within(1e-6));
                Until(night, () => Sleeping(night, A) && Sleeping(night, C), "two nonpartners choose the only double bed");
                Assert.That(night.Facilities.TryGetSnapshot(Bed, out var bed), Is.True);
                Assert.That(new[] { bed.SeatHolder(0), bed.SeatHolder(1) }, Is.EquivalentTo(new[] { A, C }));
                Assert.That(night.Residents.ReadIntimacy(A, C).SharedNights, Is.EqualTo(number - 1));
                yield return (night, number, "sleep");
                var asleep = ResidentNeedTests.Save(night);
                night = Restore(night, asleep);
                Assert.That(Sleeping(night, A) && Sleeping(night, C), Is.True, "reload resumes both occupied places");
                int marriageBefore = night.Residents.AffinityBetween(B, A);
                int participantBefore = night.Residents.AffinityBetween(A, B);
                FinishSleep(night);
                CheckMarriage(night);
                var after = night.Residents.ReadIntimacy(C, A);
                Assert.That(after.SharedNights, Is.EqualTo(number));
                Assert.That(after.HasAffair, Is.EqualTo(number == 2));
                Assert.That(Incidents(night, A, "불륜 시작"), Is.EqualTo(number == 2 ? 1 : 0));
                Assert.That(Incidents(night, C, "불륜 시작"), Is.EqualTo(number == 2 ? 1 : 0));
                CheckWitnessPosition(night, false);
                Assert.That(Incidents(night, B, "배우자 목격"), Is.EqualTo(number == 2 ? 1 : 0));
                Assert.That(night.Residents.AffinityBetween(B, A), Is.EqualTo(marriageBefore - (number == 2 ? 5 : 0)));
                Assert.That(night.Residents.AffinityBetween(A, B), Is.EqualTo(participantBefore));
                if (number == 1)
                {
                    Assert.That(after.NextAffairChance, Is.EqualTo(.10).Within(1e-6));
                    Assert.That(Read(night, A).UncomfortableRestPenalty, Is.EqualTo(.08).Within(1e-6));
                    Assert.That(Read(night, C).UncomfortableRestPenalty, Is.Zero);
                    Assert.That(Incidents(night, A, "불편한 잠자리"), Is.EqualTo(1));
                    Assert.That(Incidents(night, C, "불편한 잠자리"), Is.Zero);
                    var comfortable = Restore(night, asleep);
                    Assert.That(comfortable.Residents.TryGainTrait(A, Rake), Is.True);
                    FinishSleep(comfortable);
                    Assert.That(Read(comfortable, A).UncomfortableRestPenalty, Is.Zero);
                    Assert.That(Read(comfortable, A).Mood - Read(night, A).Mood, Is.EqualTo(.08).Within(1e-6));
                    var interrupted = Restore(night, asleep);
                    Assert.That(interrupted.Construction.Workforce.SetPaused(C, true), Is.True);
                    FinishSleep(interrupted);
                    Assert.That(interrupted.Residents.ReadIntimacy(A, C).SharedNights, Is.Zero);
                    Assert.That(Read(interrupted, A).UncomfortableRestPenalty, Is.Zero);
                }
                yield return (night, number, "wake");
                night = Restore(night, ResidentNeedTests.Save(night));
                night.Tick(.1, Air);
                Assert.That(night.Residents.AffinityBetween(B, A), Is.EqualTo(marriageBefore - (number == 2 ? 5 : 0)));
                Assert.That(night.Residents.AffinityBetween(A, B), Is.EqualTo(participantBefore));
                Assert.That(night.Residents.ReadIntimacy(A, C).SharedNights, Is.EqualTo(number));
                Assert.That(night.Residents.ReadIntimacy(A, C).HasAffair, Is.EqualTo(number == 2));
                if (number == 1)
                {
                    Assert.That(Read(night, A).UncomfortableRestPenalty, Is.EqualTo(.08).Within(1e-6));
                    RepeatedFailedNightsReachChanceCap(night);
                }
            }

            foreach (var (scenario, initiator, target, rejected, blocked, witnessed) in new[]
            {
                (3, C, A, true, false, false), // A refuses C in front of A's spouse.
                (4, A, C, false, false, true),
                (5, A, C, false, true, false),
                (6, A, C, true, false, true)   // A's spouse sees A initiate, even though C refuses.
            })
            {
                var world = Restore(home, start);
                Assert.That(world.Residents.TryGainTrait(initiator, Rake), Is.True);
                if (rejected) Assert.That(world.Residents.TryGainTrait(target, "trait:same-sex-romance"), Is.True);
                if (blocked) Partition(world, 6);
                world = Prepare(world, false, 1);
                int firstGames = Read(world, A).PlaySessions;
                int otherGames = Read(world, C).PlaySessions;
                int witnessBefore = world.Residents.AffinityBetween(B, A);
                int participantBefore = world.Residents.AffinityBetween(A, B);
                int initiatorBefore = world.Residents.AffinityBetween(initiator, target);
                int targetBefore = world.Residents.AffinityBetween(target, initiator);
                Until(world, () => Read(world, A).PartnerId == C && Read(world, C).PartnerId == A, "A and C start their game");
                yield return (world, scenario, "play");
                Until(world, () => Read(world, A).PlaySessions == firstGames + 1, "A and C finish their game");
                Assert.That(Read(world, C).PlaySessions, Is.EqualTo(otherGames + 1));
                CheckWitnessPosition(world, blocked);
                CheckMarriage(world);
                Assert.That(world.Residents.ReadIntimacy(A, C).HasAffair, Is.False);
                Assert.That(world.Residents.ReadIntimacy(A, C).SharedNights, Is.Zero);
                string eventText = rejected ? "추파 거절" : "추파 수락";
                foreach (var actor in new[] { A, C }) Assert.That(Incidents(world, actor, eventText), Is.EqualTo(1), actor);
                Assert.That(world.Residents.AffinityBetween(initiator, target), Is.EqualTo(initiatorBefore + 1 - (rejected ? 3 : 0)));
                Assert.That(world.Residents.AffinityBetween(target, initiator), Is.EqualTo(targetBefore + 1));
                Assert.That(world.Residents.AffinityBetween(B, A), Is.EqualTo(witnessBefore - (witnessed ? 5 : 0)));
                Assert.That(world.Residents.AffinityBetween(A, B), Is.EqualTo(participantBefore));
                Assert.That(Incidents(world, B, "배우자 목격"), Is.EqualTo(witnessed ? 1 : 0));
                Assert.That(Incidents(world, A, "배우자 목격"), Is.EqualTo(witnessed ? 1 : 0));
                yield return (world, scenario, "result");
                var loaded = Restore(world, ResidentNeedTests.Save(world));
                Assert.That(loaded.Residents.AffinityBetween(A, B), Is.EqualTo(world.Residents.AffinityBetween(A, B)));
                Assert.That(loaded.Residents.AffinityBetween(A, C), Is.EqualTo(world.Residents.AffinityBetween(A, C)));
                Assert.That(loaded.Residents.AffinityBetween(B, A), Is.EqualTo(world.Residents.AffinityBetween(B, A)));
                Assert.That(loaded.Residents.AffinityBetween(C, A), Is.EqualTo(world.Residents.AffinityBetween(C, A)));
                Assert.That(loaded.Residents.LastAffinityChange(initiator, target),
                    Is.EqualTo(rejected ? AffinityCause.Rejection : AffinityCause.SharedPlay));
                Assert.That(loaded.Residents.LastAffinityChange(target, initiator), Is.EqualTo(AffinityCause.SharedPlay));
                if (witnessed) Assert.That(loaded.Residents.LastAffinityChange(B, A), Is.EqualTo(AffinityCause.Witness));
                Assert.That(Incidents(loaded, B, "배우자 목격"), Is.EqualTo(witnessed ? 1 : 0));
            }
        }

        private static void CheckIneligiblePairs(GridWorld singles, GridWorld family)
        {
            Assert.That(singles.Construction.Workforce.TryAdd(C, At(5), 4), Is.True);
            Assert.That(singles.Residents.TryEnroll(C), Is.True);
            Assert.That(singles.Facilities.TryPlaceForSetup(Bed, "double-bed", At(5), 0, out var reason), Is.True, reason);
            var unpartnered = ResidentNeedTests.Save(singles);
            foreach (var worker in unpartnered.construction.workers)
            {
                worker.body.hasAge = true;
                worker.body.ageYears = 30;
                ResidentPartnershipTests.SetSex(unpartnered, worker.id, worker.id == A ? CharacterSex.Female : CharacterSex.Male);
            }
            CheckNight(Restore(singles, unpartnered), "neither sleeper has an official partner");

            var younger = ResidentNeedTests.Save(family);
            younger.construction.workers.Single(worker => worker.id == C).body.ageYears = 14;
            CheckNight(Restore(family, younger), "both sleepers must be adults");
            var incompatible = Restore(family, ResidentNeedTests.Save(family));
            Assert.That(incompatible.Residents.TryGainTrait(C, "trait:same-sex-romance"), Is.True);
            CheckNight(incompatible, "both sleepers must accept the other");

            static void CheckNight(GridWorld source, string condition)
            {
                var world = Prepare(source, true, 1);
                Assert.That(world.Residents.ReadIntimacy(A, C).NextAffairChance, Is.Zero, condition);
                Until(world, () => Sleeping(world, A) && Sleeping(world, C), condition);
                FinishSleep(world);
                var result = world.Residents.ReadIntimacy(A, C);
                Assert.That(result.SharedNights, Is.EqualTo(1), condition);
                Assert.That(result.HasAffair, Is.False, condition);
                Assert.That(Incidents(world, A, "불륜 시작"), Is.Zero);
            }
        }

        private static void CheckIndependentStartingTraits()
        {
            var world = ResidentNeedTests.World(settings =>
            {
                var groups = settings.FindProperty("startingTraitGroups");
                for (int g = 0; g < groups.arraySize; g++)
                {
                    var group = groups.GetArrayElementAtIndex(g);
                    var none = group.FindPropertyRelative("noTraitWeight");
                    var options = group.FindPropertyRelative("options");
                    int rakeWeight = 0, total = none.intValue;
                    for (int i = 0; i < options.arraySize; i++)
                    {
                        var option = options.GetArrayElementAtIndex(i);
                        int weight = option.FindPropertyRelative("weight").intValue;
                        total += weight;
                        using var trait = new UnityEditor.SerializedObject(option.FindPropertyRelative("trait").objectReferenceValue);
                        if (trait.FindProperty("id").stringValue == Rake) rakeWeight += weight;
                    }
                    if (rakeWeight > 0) Assert.That((double)rakeWeight / total, Is.EqualTo(.05).Within(1e-6));
                    none.intValue = 0; // Force a starting draw in both independent groups on the copied routine.
                }
            });
            var traits = world.Residents.GetTraits(A).Select(trait => trait.Id).ToArray();
            Assert.That(traits, Does.Contain(Rake));
            Assert.That(traits.Any(id => id == "trait:same-sex-romance" || id == "trait:bisexual-romance"), Is.True);
        }

        private static void RepeatedFailedNightsReachChanceCap(GridWorld firstNight)
        {
            var world = firstNight;
            for (int number = 2; number <= 9; number++)
            {
                world = Prepare(world, true, 65535);
                Until(world, () => Sleeping(world, A) && Sleeping(world, C), "pair starts night " + number);
                FinishSleep(world);
                var bond = world.Residents.ReadIntimacy(A, C);
                Assert.That(bond.SharedNights, Is.EqualTo(number));
                Assert.That(bond.HasAffair, Is.False);
                Assert.That(bond.NextAffairChance, Is.EqualTo(Math.Min(.40, .05 * (number + 1))).Within(1e-6));
            }
        }

        private static GridWorld Prepare(GridWorld source, bool sleep, uint seed)
        {
            var save = ResidentNeedTests.Save(source);
            save.residents.affairRandom = seed;
            save.residents.clock = sleep ? 0 : 18;
            foreach (var actor in save.residents.actors)
                foreach (var need in actor.needs)
                    need.value = actor.id != B && need.id == (sleep ? "need:sleep" : "need:fun") ? .45 : 1;
            return Restore(source, save);
        }

        private static void CheckMarriage(GridWorld world)
        {
            Assert.That(world.Residents.TryReadPartnership(A, out var partner, out var stage), Is.True);
            Assert.That(partner, Is.EqualTo(B));
            Assert.That(stage, Is.EqualTo(PartnershipStage.Married));
            Assert.That(world.Residents.TryReadPartnership(C, out _, out _), Is.False);
        }

        private static void CheckWitnessPosition(GridWorld world, bool blocked)
        {
            Assert.That(world.TryReadActorCell(B, out var observer), Is.True);
            foreach (var actor in new[] { A, C })
            {
                Assert.That(world.TryReadActorCell(actor, out var point), Is.True);
                Assert.That(Math.Abs(point.X - observer.X) + Math.Abs(point.Y - observer.Y), Is.LessThanOrEqualTo(3));
                Assert.That(world.Rooms.AreInSameRoom(point, observer), Is.EqualTo(!blocked));
            }
            Assert.That(Read(world, B).ActivityId, Is.Not.EqualTo("activity:sleep"));
        }

        private static bool Sleeping(GridWorld world, string actor)
        {
            var resident = Read(world, actor);
            return resident.UsingFacility && resident.ActivityId == "activity:sleep" &&
                resident.TargetId == Bed && resident.FacilityUseSeconds >= 1;
        }

        private static void FinishSleep(GridWorld world) => Until(world,
            () => !Read(world, A).UsingFacility && !Read(world, C).UsingFacility, "both nonpartners finish their bed visits");

        private static int Incidents(GridWorld world, string actor, string detail) =>
            world.Residents.GetRecentActivity(actor).Where(row => row.KindId == "journal:romantic-incident" &&
                row.Description.Contains(detail)).Sum(row => row.Count);

        internal static void Partition(GridWorld world, int x, BoundaryKind kind = BoundaryKind.Wall)
        {
            // A single wall at floor level blocks sight but leaves the rooms joined overhead.
            for (int y = 0; y < world.Grid.Height; y++)
                Assert.That(world.TryChangeBoundary(new BoundaryCoord(x, y, BoundaryAxis.Vertical),
                    new CellBoundary(kind), out _, out var reason), Is.True, reason.ToString());
        }

        private static CellCoord At(int x) => new(x, 0);

        private static ResidentSnapshot Read(GridWorld world, string id)
        {
            Assert.That(world.Residents.TryRead(id, out var resident), Is.True, id);
            return resident;
        }

        private static GridWorld Restore(GridWorld source, GridWorldSaveData save)
        {
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(save, source, out var world, out var reason), Is.True, reason);
            return world;
        }

        private static void Until(GridWorld world, Func<bool> reached, string description)
        {
            for (int i = 0; i < 900 && !reached(); i++) world.Tick(.1, Air);
            Assert.That(reached(), Is.True, description);
        }
    }
}
