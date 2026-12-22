using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Environment;
using DungeonStory.World.Persistence;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;

namespace DungeonStory.Tests.WorldContracts
{
    public static class HouseholdSleepTests
    {
        private const string A = ResidentPartnershipTests.First, B = ResidentPartnershipTests.Second;
        private const string BedA = "home-bed-a", BedB = "home-bed-b", Clinic = "clinic";
        private const string Sleep = "activity:sleep";
        private static readonly EnvironmentStepInputs Air = new(20, 70);

        [Test]
        public static void Verify()
        {
            int frames = 0;
            foreach (var frame in ThreeNights())
            {
                var first = Read(frame.world, A);
                var second = Read(frame.world, B);
                UnityEngine.Debug.Log($"HOUSEHOLD_SLEEP night={frame.night} {frame.caption} " +
                    $"mood={first.Mood:F3}/{second.Mood:F3} sharedRest={first.SharedRestMoodBonus:F3}/{second.SharedRestMoodBonus:F3}");
                frames++;
            }
            Assert.That(frames, Is.EqualTo(6));
        }

        internal static GridWorld BedtimeFamily(GridWorld stableNeeds)
        {
            var family = ResidentPartnershipTests.CreatePairWorld(stableNeeds.Grid.Height);
            Until(family, () => family.Residents.TryReadHousehold(A, out _), "household formation through paired play", 3600);
            Assert.That(family.Residents.TryReadHousehold(A, out var household), Is.True);
            Assert.That(family.Residents.TryReadHousehold(B, out var otherHousehold), Is.True);
            Assert.That(otherHousehold, Is.EqualTo(household));

            // Reuse one household and one bedtime state. Only the room partition or the medical case changes.
            var source = ResidentNeedTests.Save(family);
            foreach (var actor in source.residents.actors)
                foreach (var need in actor.needs)
                    need.value = need.id == "need:sleep" ? .45 : 1;
            source.construction.workers.Single(row => row.id == A).cell = new SavedCell(At(4));
            source.construction.workers.Single(row => row.id == B).cell = new SavedCell(At(9));
            source.residents.clock = 0;
            var home = Restore(stableNeeds, source);
            Enclose(home);
            return home;
        }

        // Pause the same simulation that drives the debug window and film, first asleep and then after waking.
        public static IEnumerable<(GridWorld world, int night, string caption)> ThreeNights()
        {
            var home = BedtimeFamily(ResidentNeedTests.World(settings => ResidentNeedTests.HoldNeedsAtFraction(settings), height: 3));
            // Each bed spans three cells. Keep the partition and the clinic door outside both footprints.
            Place(home, BedA, "bed", 4);
            Place(home, BedB, "bed", 7);
            Place(home, Clinic, "medical-bed", 12);
            Assert.That(home.Residents.TryAssignSleepingPlace(A, BedA, out var reason), Is.True, reason);
            Assert.That(home.Residents.TryAssignSleepingPlace(B, BedB, out reason), Is.True, reason);
            Assert.That(home.Residents.TryAssignSleepingPlace(B, BedA, out reason), Is.False);
            Assert.That(reason, Is.Not.Empty);
            Assert.That(home.Residents.TryAssignSleepingPlace(B, Clinic, out reason), Is.False);
            Assert.That(home.Residents.ReadAssignedSleepingPlace(B), Is.EqualTo(BedB));
            var occupants = new List<string>();
            Assert.That(home.Residents.TryReadSleepingPlace(BedA, occupants, out var capacity), Is.True);
            Assert.That(capacity, Is.EqualTo(1));
            Assert.That(occupants, Is.EqualTo(new[] { A }));
            Assert.That(home.Residents.TryReadSleepingPlace(Clinic, occupants, out var unavailable), Is.False);
            Assert.That(unavailable, Is.Zero);
            Assert.That(occupants, Is.Empty);
            var bedtime = ResidentNeedTests.Save(home);
            double? sharedRoomMood = null;

            for (int night = 1; night <= 3; night++)
            {
                var world = Restore(home, bedtime);
                string name = night == 1 ? "같은 침실" : night == 2 ? "다른 침실" : "배우자 입원";
                if (night == 2)
                    for (int y = 0; y < world.Grid.Height; y++)
                        SetEdge(world, 7, y, BoundaryAxis.Vertical, BoundaryKind.Wall);
                Assert.That(world.Rooms.AreInSameRoom(At(5), At(8)), Is.EqualTo(night != 2));
                Assert.That(world.Rooms.AreInSameRoom(At(5), At(12)), Is.False);
                if (night == 3) AdmitSpouse(world);
                Until(world, () => Sleeping(world, A, BedA) && (night == 3 ? InClinic(world) : Sleeping(world, B, BedB)),
                    name + " 실제 침상 사용");
                Assert.That(Read(world, A).SharedRestMoodBonus, Is.Zero);
                Assert.That(Read(world, B).SharedRestMoodBonus, Is.Zero);
                Assert.That(FinishedVisits(world, A, BedA), Is.Zero);
                yield return (world, night, name + " · 수면 중");
                if (night == 1)
                {
                    var asleep = ResidentNeedTests.Save(world);
                    var interrupted = Restore(world, asleep);
                    Assert.That(interrupted.Construction.Workforce.SetPaused(B, true), Is.True);
                    Until(interrupted, () => !Read(interrupted, A).UsingFacility, "남은 주민이 수면을 마침");
                    Assert.That(FinishedVisits(interrupted, A, BedA), Is.EqualTo(1));
                    Assert.That(FinishedVisits(interrupted, B, BedB), Is.Zero);
                    Assert.That(Read(interrupted, A).SharedRestMoodBonus, Is.Zero);
                    Assert.That(Read(interrupted, B).SharedRestMoodBonus, Is.Zero);
                    CheckSharedRecord(interrupted, false);
                    world = Restore(world, asleep);
                }

                Until(world, () => !Read(world, A).UsingFacility && (night == 3 || !Read(world, B).UsingFacility),
                    name + " 수면 완료");
                Assert.That(FinishedVisits(world, A, BedA), Is.EqualTo(1));
                Assert.That(FinishedVisits(world, B, BedB), Is.EqualTo(night == 3 ? 0 : 1));
                Assert.That(InClinic(world), Is.EqualTo(night == 3));
                double bonus = night == 1 ? .08 : 0;
                foreach (var id in new[] { A, B })
                    Assert.That(Read(world, id).SharedRestMoodBonus, Is.EqualTo(bonus).Within(1e-6), name + " " + id);
                var eventId = CheckSharedRecord(world, night == 1);
                if (night == 1) sharedRoomMood = Read(world, A).Mood;
                else Assert.That(sharedRoomMood.Value - Read(world, A).Mood, Is.EqualTo(.08).Within(1e-6), name);
                yield return (world, night, name + " · 수면 완료");

                var restored = Restore(world, ResidentNeedTests.Save(world));
                restored.Tick(.1, Air);
                Assert.That(Read(restored, A).SharedRestMoodBonus, Is.EqualTo(bonus).Within(1e-6));
                Assert.That(FinishedVisits(restored, A, BedA), Is.EqualTo(1));
                Assert.That(CheckSharedRecord(restored, night == 1), Is.EqualTo(eventId));
            }
        }

        private static bool Sleeping(GridWorld world, string id, string bed)
        {
            var resident = Read(world, id);
            return resident.UsingFacility && resident.ActivityId == Sleep && resident.TargetId == bed &&
                resident.FacilityUseSeconds >= 1 && world.Facilities.TryGetSnapshot(bed, out var facility) &&
                facility.SeatHolder(0) == id;
        }

        private static int FinishedVisits(GridWorld world, string id, string bed) =>
            world.Residents.GetRecentActivity(id).Where(row => row.KindId == "journal:facility-use" &&
                row.Description.Contains(bed)).Sum(row => row.Count);

        private static long CheckSharedRecord(GridWorld world, bool shared)
        {
            long eventId = 0;
            foreach (var id in new[] { A, B })
            {
                var records = world.Residents.GetRecentActivity(id).Where(row => row.KindId == "journal:shared-rest").ToArray();
                Assert.That(records.Length, Is.EqualTo(shared ? 1 : 0), id);
                if (!shared) continue;
                Assert.That(records[0].Count, Is.EqualTo(1), id);
                if (id == A) eventId = records[0].EventId;
                else Assert.That(records[0].EventId, Is.EqualTo(eventId));
            }
            return eventId;
        }

        private static void AdmitSpouse(GridWorld world)
        {
            Assert.That(world.Construction.Workforce.TryAdd("ward-rescuer", At(9), 4), Is.True);
            foreach (string leg in new[] { "leg:left", "leg:right" })
            {
                Assert.That(world.Bodies.TryInjure(B, leg, 100), Is.True);
                Assert.That(world.Bodies.TrySever(B, leg), Is.True);
            }
            Until(world, () => InClinic(world), "구조 대원이 배우자를 병상에 인계");
            Assert.That(world.Facilities.TryGetSnapshot(Clinic, out var clinic), Is.True);
            Assert.That(clinic.SeatHolder(0), Is.EqualTo(B));
        }

        private static bool InClinic(GridWorld world) => world.Medicine.TryReadRescue(B, out var rescue) &&
            rescue.Phase == RescuePhase.InBed && rescue.BedId == Clinic;

        private static ResidentSnapshot Read(GridWorld world, string id)
        {
            Assert.That(world.Residents.TryRead(id, out var resident), Is.True, id);
            return resident;
        }

        private static void Enclose(GridWorld world)
        {
            for (int x = 0; x < world.Grid.Width; x++)
                SetEdge(world, x, world.Grid.Height, BoundaryAxis.Horizontal, BoundaryKind.Roof);
            for (int y = 0; y < world.Grid.Height; y++)
            {
                SetEdge(world, 0, y, BoundaryAxis.Vertical, BoundaryKind.Wall);
                SetEdge(world, world.Grid.Width, y, BoundaryAxis.Vertical, BoundaryKind.Wall);
                SetEdge(world, 10, y, BoundaryAxis.Vertical, y == 0 ? BoundaryKind.OpenDoor : BoundaryKind.Wall);
            }
            Assert.That(world.Rooms.IsExterior(At(5)), Is.False);
        }

        private static void SetEdge(GridWorld world, int x, int y, BoundaryAxis axis, BoundaryKind kind) =>
            Assert.That(world.TryChangeBoundary(new BoundaryCoord(x, y, axis), new CellBoundary(kind), out _, out var reason),
                Is.True, reason.ToString());

        private static void Place(GridWorld world, string id, string kind, int x) =>
            Assert.That(world.Facilities.TryPlaceForSetup(id, kind, At(x), 0, out var reason), Is.True, reason);

        private static GridWorld Restore(GridWorld world, GridWorldSaveData save)
        {
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(save, world, out var result, out var reason), Is.True, reason);
            return result;
        }

        private static CellCoord At(int x) => new(x, 0);

        private static void Until(GridWorld world, Func<bool> reached, string expected, int ticks = 900)
        {
            for (int i = 0; i < ticks && !reached(); i++) world.Tick(.1, Air);
            Assert.That(reached(), Is.True, expected);
        }
    }
}
