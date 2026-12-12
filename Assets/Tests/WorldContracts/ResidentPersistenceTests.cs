using System;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Persistence;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace DungeonStory.Tests.WorldContracts
{
    public static class ResidentPersistenceTests
    {
        private static readonly EnvironmentStepInputs Ambient = new EnvironmentStepInputs(20, 70);

        public static void Verify()
        {
            FirstResidentJoinsTheCurrentScheduleAfterReload();
            ReservedMealSurvivesReloadAndIsConsumedOnce();
            CancelledDeliveryReturnsTheSameCargoAfterReload();
            ActiveDeliveryCannotResumeAsDiningOrEvacuation();
            UnfinishedPlayEarnsNothingUntilThePairFinishes();
            VersionSixKeepsManualDispatch();
        }

        private static GridWorld World()
        {
            var catalog = AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>(
                "Assets/Settings/World/SandboxContent/WorldCatalog.asset");
            Assert.That(catalog, Is.Not.Null);
            return catalog.CreateWorld(18, 1, new CellData(TerrainKind.Ground, CellArea.Interior));
        }

        private static void Until(GridWorld world, Func<bool> done)
        {
            for (int i = 0; i < 1000 && !done(); i++) world.Tick(.1, Ambient);
            Assert.That(done(), Is.True);
        }

        private static GridWorldSaveData Save(GridWorld world) =>
            JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(GridWorldPersistence.CaptureForSceneReload(world)));

        private static GridWorld Reload(GridWorld world, GridWorldSaveData saved)
        {
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out var restored, out var reason), Is.True, reason);
            return restored;
        }

        private static void Add(GridWorld world, string id, int x)
        {
            Assert.That(world.Construction.Workforce.TryAdd(id, new CellCoord(x, 0), 4), Is.True);
            Assert.That(world.Residents.TryEnroll(id), Is.True);
        }

        [Test]
        public static void FirstResidentJoinsTheCurrentScheduleAfterReload()
        {
            var empty = World();
            var furnished = World();
            Assert.That(furnished.Facilities.TryPlaceForSetup("dining", "table", new CellCoord(12, 0), 0, out var reason), Is.True, reason);

            foreach (var world in new[] { empty, furnished })
            {
                world.Tick(48.05, Ambient); // One full 30-second cycle, then the start of free time.
                Assert.That(world.Residents.IsFreeTime, Is.True);
                var saved = Save(world);
                Assert.That(saved.residents.clock, Is.EqualTo(18).Within(1e-8));
                Assert.That(saved.industry.remainder, Is.EqualTo(.05).Within(1e-8));

                var loaded = Reload(world, saved);
                Add(loaded, "newcomer", 1);
                loaded.Tick(.05, Ambient);
                Assert.That(loaded.Residents.TryRead("newcomer", out var resident), Is.True);
                Assert.That(resident.ActivityId, Is.EqualTo("activity:paired-play"));
                Assert.That(Save(loaded).residents.clock, Is.EqualTo(18.1).Within(1e-8));
            }
        }

        [Test]
        public static void ReservedMealSurvivesReloadAndIsConsumedOnce()
        {
            var world = World();
            const string id = "diner", table = "lunch";
            Assert.That(world.Facilities.TryPlaceForSetup(table, "table", new CellCoord(14, 0), 0, out var reason), Is.True, reason);
            Assert.That(world.Facilities.TryDepositItem(table, "meal", 1), Is.True);
            Add(world, id, 1);
            Until(world, () => world.Facilities.TryGetSnapshot(table, out var dining) && dining.OccupiedSeats == 1);
            Assert.That(world.Construction.Workforce.TryReadWorker(id, out var before), Is.True);
            var saved = Save(world);
            var restored = Reload(world, saved);
            Assert.That(restored.Construction.Workforce.TryReadWorker(id, out var after), Is.True);
            Assert.That(after.Cell, Is.EqualTo(before.Cell));
            Assert.That(restored.Construction.Workforce.SetExternalDispatch(id, false), Is.False);
            Assert.That(restored.Facilities.TryWithdrawItem(table, "meal", 1), Is.False);
            Assert.That(restored.Facilities.TryReleaseSeat(table, id), Is.False);
            Until(restored, () => restored.Residents.TryRead(id, out var resident) && resident.Meals == 1);
            Assert.That(restored.Facilities.TryGetSnapshot(table, out var emptied), Is.True);
            Assert.That(emptied.OccupiedSeats, Is.Zero);
            Assert.That(emptied.Inventory.Count("meal"), Is.Zero);
            var finished = Reload(restored, Save(restored));
            Assert.That(finished.Residents.TryRead(id, out var done), Is.True);
            Assert.That(done.Meals, Is.EqualTo(1));

            saved.industry.facilities[0].seats[0] = "another-diner";
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out var rejected, out reason), Is.False);
            Assert.That(rejected, Is.Null);
            Assert.That(world.Facilities.TryWithdrawItem(table, "meal", 1), Is.False);
        }

        [Test]
        public static void CancelledDeliveryReturnsTheSameCargoAfterReload()
        {
            var world = World();
            const string worker = "carrier";
            var construction = world.Construction;
            Assert.That(construction.TryAddSupply("depot", new CellCoord(1, 0), 12, out _), Is.True);
            Assert.That(construction.TryDepositSupply("depot", "wood", 4), Is.True);
            Assert.That(construction.TryStart("dining", "table", new CellCoord(15, 0), 0, out var error), Is.True, error);
            Add(world, worker, 3);
            Until(world, () => construction.Workforce.WorkerSnapshots[0].Bag.Count("wood") == 4);
            var restored = Reload(world, Save(world));
            Assert.That(restored.Residents.TryRead(worker, out var active), Is.True);
            Assert.That(active.TargetId, Is.EqualTo("dining"));
            Assert.That(restored.Construction.TryCancel("dining", out error), Is.True, error);
            restored = Reload(restored, Save(restored));
            Assert.That(restored.Construction.Workforce.WorkerSnapshots[0].Bag.Count("wood"), Is.EqualTo(4));
            Until(restored, () => restored.Construction.SupplySnapshots[0].Inventory.Count("wood") == 4);
            Assert.That(restored.Construction.Workforce.WorkerSnapshots[0].Bag.Total, Is.Zero);
        }

        [Test]
        public static void ActiveDeliveryCannotResumeAsDiningOrEvacuation()
        {
            var world = World();
            const string carrier = "carrier", canteen = "canteen", site = "site";
            var construction = world.Construction;
            Assert.That(construction.TryAddSupply("depot", new CellCoord(1, 0), 4, out var error), Is.True, error);
            Assert.That(construction.TryDepositSupply("depot", "wood", 4), Is.True);
            Assert.That(construction.TryStart(site, "table", new CellCoord(15, 0), 0, out error), Is.True, error);
            Add(world, carrier, 3);
            Until(world, () => construction.Workforce.WorkerSnapshots[0].Bag.Count("wood") == 4);
            Assert.That(world.Facilities.TryPlaceForSetup(canteen, "table", new CellCoord(17, 0), 0, out error), Is.True, error);
            Assert.That(world.Facilities.TryDepositItem(canteen, "meal", 1), Is.True);

            var dining = Save(world);
            var diner = dining.residents.actors[0];
            diner.activityId = "activity:eat"; diner.table = canteen; diner.food = "meal";
            Array.Find(dining.industry.facilities, f => f.id == canteen).seats[0] = carrier;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(dining, world, out var rejected, out error), Is.False);
            Assert.That(rejected, Is.Null);
            Assert.That(error, Does.Contain(carrier));

            var escape = Save(world);
            escape.residents.actors[0].activityId = "emergency:gas-evacuation";
            escape.residents.actors[0].evacuationOrigin = 1;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(escape, world, out rejected, out error), Is.False);
            Assert.That(rejected, Is.Null);
            Assert.That(error, Does.Contain(carrier));
            Assert.That(world.Residents.TryRead(carrier, out var resident), Is.True);
            Assert.That(resident.TargetId, Is.EqualTo(site));
            Assert.That(construction.Workforce.WorkerSnapshots[0].Bag.Count("wood"), Is.EqualTo(4));
            Assert.That(world.Facilities.TryGetSnapshot(canteen, out var table), Is.True);
            Assert.That(table.OccupiedSeats, Is.Zero);
            Assert.That(table.Inventory.Available("meal"), Is.EqualTo(1));
        }

        [Test]
        public static void UnfinishedPlayEarnsNothingUntilThePairFinishes()
        {
            var world = World();
            Add(world, "a", 2);
            Add(world, "b", 6);
            Until(world, () => world.Residents.TryRead("a", out var resident) && resident.PartnerId == "b");
            world = Reload(world, Save(world));
            Assert.That(world.Residents.TryRead("a", out var resumed), Is.True);
            Assert.That(resumed.PlaySessions, Is.Zero);
            Assert.That(world.Residents.AffinityBetween("a", "b"), Is.Zero);
            Until(world, () => world.Residents.TryRead("a", out var resident) && resident.PlaySessions > 0);
            Assert.That(world.Residents.TryRead("b", out var previous), Is.True);
            double previousHunger = ResidentNeedTests.Read(world, "b", ResidentNeedTests.Hunger);
            Assert.That(world.Residents.TryUnenroll("b"), Is.True);
            Assert.That(world.Construction.Workforce.SetExternalDispatch("b", true), Is.True);
            world.Tick(2, Ambient);
            var saved = Save(world);
            int earned = world.Residents.AffinityBetween("a", "b");
            Assert.That(earned, Is.GreaterThan(0));
            var restored = Reload(world, saved);
            Assert.That(restored.Residents.TryRead("b", out _), Is.False);
            Assert.That(restored.Residents.TryRead("a", out var actor), Is.True);
            Assert.That(actor.PlaySessions, Is.EqualTo(1));
            Assert.That(restored.Residents.AffinityBetween("b", "a"), Is.EqualTo(earned));
            Assert.That(restored.Residents.TryEnroll("b"), Is.False);
            Assert.That(restored.Construction.Workforce.SetExternalDispatch("b", false), Is.True);
            Assert.That(restored.Residents.TryEnroll("b"), Is.True);
            Assert.That(restored.Residents.TryRead("b", out var reactivated), Is.True);
            Assert.That(ResidentNeedTests.Read(restored, "b", ResidentNeedTests.Hunger), Is.EqualTo(previousHunger).Within(1e-6));
            Assert.That(reactivated.PlaySessions, Is.EqualTo(previous.PlaySessions));
            Assert.That(restored.Residents.TryEnroll("b"), Is.False);
        }

        [Test]
        public static void VersionSixKeepsManualDispatch()
        {
            var world = World();
            Assert.That(world.Construction.Workforce.TryAdd("manual", new CellCoord(3, 0), 4), Is.True);
            Assert.That(world.Construction.Workforce.SetExternalDispatch("manual", true), Is.True);
            var old = Save(world);
            old.version = 6;
            old.residents = null;
            var restored = Reload(world, old);
            Assert.That(restored.Residents.TryRead("manual", out _), Is.False);
            Assert.That(restored.Residents.TryEnroll("manual"), Is.False);
            Assert.That(restored.Construction.Workforce.SetExternalDispatch("manual", false), Is.True);
            Assert.That(restored.Residents.TryEnroll("manual"), Is.True);
        }
    }
}
