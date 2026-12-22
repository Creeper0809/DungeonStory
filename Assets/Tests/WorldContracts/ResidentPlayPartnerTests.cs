using System;
using System.Linq;
using DungeonStory.World.Construction;
using DungeonStory.World.Environment;
using DungeonStory.World.Persistence;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;

namespace DungeonStory.Tests.WorldContracts
{
    public static class ResidentPlayPartnerTests
    {
        private const string A = ResidentNeedTests.Person, B = "resident-b", C = "resident-c";
        private const string PlayRecord = "journal:paired-play";
        private static readonly EnvironmentStepInputs Air = new(20, 70);

        public static void Verify()
        {
            SameNeighboursChooseByDistanceOrSavedAffinity(0, B);
            SameNeighboursChooseByDistanceOrSavedAffinity(3, C);
            PlayInvitationsUseTheAskersAffinity();
            APreferredBuilderFinishesWorkWhileTheOtherTwoPlay();
            ARestrictedPassageExcludesThePreferredNeighbour();
        }

        [TestCase(0, B)]
        [TestCase(3, C)]
        public static void SameNeighboursChooseByDistanceOrSavedAffinity(int affinity, string partner)
        {
            var world = StartFreeTime(Neighbours(), affinity);
            // Exercise the normal save writer and reader before that relationship affects a choice.
            world = Restore(world, ResidentNeedTests.Save(world));
            Assert.That(world.Residents.AffinityBetween(A, C), Is.EqualTo(affinity));
            CheckFirstGame(world, partner);
        }

        [Test]
        public static void PlayInvitationsUseTheAskersAffinity()
        {
            var world = StartFreeTime(Neighbours(), 3);
            var saved = ResidentNeedTests.Save(world);
            var pair = saved.residents.relationships.Single(row => row.first == A && row.second == C);
            pair.directional = true;
            pair.affinity = 0;
            pair.reverseAffinity = 3;
            CheckFirstGame(Restore(world, saved), B);
            pair.affinity = 3;
            pair.reverseAffinity = 0;
            CheckFirstGame(Restore(world, saved), C);
        }

        [Test]
        public static void APreferredBuilderFinishesWorkWhileTheOtherTwoPlay()
        {
            var world = Neighbours();
            foreach (string id in new[] { A, B })
                Assert.That(world.Residents.TrySetWorkPriority(id, ResidentWorkKinds.Construction, 0), Is.True);
            var stage = new ConstructionStage("assembly", 40, Array.Empty<ConstructionMaterial>());
            Assert.That(world.Facilities.TryDefineTable("long-table", 1, 1, new BuildSpecification(new[] { stage })), Is.True);
            Assert.That(world.Construction.TryStart("site", "long-table", At(5), 0, out var error), Is.True, error);
            Until(world, () => world.Construction.SiteSnapshots.Single().WorkDone > 0, "C starts building");
            world = StartFreeTime(world, 3);
            var workBefore = world.Construction.SiteSnapshots.Single().WorkDone;
            Assert.That(Worker(world, C).Stage, Is.EqualTo(ConstructionWorkerStage.Building));
            CheckFirstGame(world, B);
            Assert.That(Worker(world, C).SiteId, Is.EqualTo("site"));
            Assert.That(world.Construction.SiteSnapshots.Single().WorkDone, Is.GreaterThan(workBefore));
            Until(world, () => world.Facilities.TryGetSnapshot("site", out _), "C finishes the table");
        }

        [Test]
        public static void ARestrictedPassageExcludesThePreferredNeighbour()
        {
            var world = StartFreeTime(Neighbours(), 3);
            var door = new BoundaryCoord(4, 0, BoundaryAxis.Vertical);
            Assert.That(world.TryChangeBoundary(door, new CellBoundary(BoundaryKind.ClosedDoor, 2),
                out _, out var reason), Is.True, reason.ToString());
            CheckFirstGame(world, B);
            Assert.That(world.Grid.GetBoundary(door).Kind, Is.EqualTo(BoundaryKind.ClosedDoor));
            Assert.That(Worker(world, C).Cell, Is.EqualTo(At(4)));
        }

        private static GridWorld Neighbours()
        {
            var world = ResidentNeedTests.World(settings =>
            {
                ResidentNeedTests.HoldNeedsAtFraction(settings);
                ResidentNeedTests.ConfigureNeed(settings, "need:fun", .55f, 0);
                settings.FindProperty("freeSeconds").floatValue = 180;
            });
            foreach (var (id, x) in new[] { (B, 3), (C, 4) })
            {
                Assert.That(world.Construction.Workforce.TryAdd(id, At(x), 4), Is.True);
                Assert.That(world.Residents.TryEnroll(id), Is.True);
            }
            return world;
        }

        private static GridWorld StartFreeTime(GridWorld world, int affinity)
        {
            var checkpoint = ResidentNeedTests.Save(world);
            checkpoint.residents.clock = 18;
            if (affinity > 0)
                checkpoint.residents.relationships = new[] { new SavedResidentAffinity { first = A, second = C, affinity = affinity } };
            var restored = Restore(world, checkpoint);
            Assert.That(restored.Residents.IsFreeTime, Is.True);
            Assert.That(restored.Residents.AffinityBetween(A, B), Is.Zero);
            Assert.That(restored.Residents.AffinityBetween(A, C), Is.EqualTo(affinity));
            return restored;
        }

        private static void CheckFirstGame(GridWorld world, string expected)
        {
            string idle = expected == B ? C : B;
            Assert.That(Worker(world, A).Cell, Is.EqualTo(At(1)));
            Assert.That(Worker(world, B).Cell, Is.EqualTo(At(3)));
            Assert.That(Worker(world, C).Cell, Is.EqualTo(At(4)));
            int startingAffinity = world.Residents.AffinityBetween(A, expected);
            int reverse = world.Residents.AffinityBetween(expected, A);
            Until(world, () => Read(world, A).ActivityId == "activity:paired-play", "A asks to play");
            Assert.That(Read(world, A).PartnerId, Is.Null);
            Until(world, () => Read(world, A).PartnerId != null || Read(world, B).PartnerId != null, "first pair forms");
            Assert.That(Read(world, A).PartnerId, Is.EqualTo(expected));
            Assert.That(Read(world, expected).PartnerId, Is.EqualTo(A));
            Assert.That(Read(world, idle).PartnerId, Is.Null);
            Assert.That(Read(world, A).PlaySessions, Is.Zero);
            Until(world, () => Read(world, A).PlaySessions > 0, "the selected pair completes its game");
            Assert.That(world.Residents.AffinityBetween(A, expected), Is.EqualTo(startingAffinity + 1));
            Assert.That(world.Residents.AffinityBetween(expected, A), Is.EqualTo(reverse + 1));
            var record = world.Residents.GetRecentActivity(A).Single(row => row.KindId == PlayRecord);
            foreach (string id in new[] { A, expected })
            {
                Assert.That(Read(world, id).PlaySessions, Is.EqualTo(1));
                var entry = world.Residents.GetRecentActivity(id).Single(row => row.KindId == PlayRecord);
                Assert.That(entry.Count, Is.EqualTo(1));
                Assert.That(entry.EventId, Is.EqualTo(record.EventId));
            }
            Assert.That(Read(world, idle).PlaySessions, Is.Zero);
            Assert.That(world.Residents.GetRecentActivity(idle).Any(row => row.KindId == PlayRecord), Is.False);
        }

        private static GridWorld Restore(GridWorld world, GridWorldSaveData checkpoint)
        {
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(checkpoint, world, out var restored, out var error), Is.True, error);
            return restored;
        }

        private static ResidentSnapshot Read(GridWorld world, string id)
        {
            Assert.That(world.Residents.TryRead(id, out var resident), Is.True, id);
            return resident;
        }

        private static ConstructionWorkerSnapshot Worker(GridWorld world, string id)
        {
            Assert.That(world.Construction.Workforce.TryReadWorker(id, out var worker), Is.True, id);
            return worker;
        }

        private static CellCoord At(int x) => new(x, 0);

        private static void Until(GridWorld world, Func<bool> condition, string expected)
        {
            for (int i = 0; i < 600 && !condition(); i++) world.Tick(.1, Air);
            Assert.That(condition(), Is.True, expected);
        }
    }
}
