using System.Linq;
using DungeonStory.World.Environment;
using DungeonStory.World.Persistence;
using DungeonStory.World.Residents;
using DungeonStory.World.Spatial;
using NUnit.Framework;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class NearestRestockTests
    {
        [TestCase(false)]
        [TestCase(true)]
        public void DistantStockIsAvailableToLocalHaulersUntilSearchExpands(bool local)
        {
            var world = ResidentNeedTests.World(settings =>
            {
                ResidentNeedTests.HoldNeedsAtFraction(settings, .8f);
                settings.FindProperty("maximumStationTravelSeconds").floatValue = 4;
            }, height: 3);
            void Hauler(string id)
            {
                Assert.That(world.Residents.TrySetSchedule(id, 0, 24, ResidentScheduleSlot.Work), Is.True);
                foreach (var work in world.Residents.WorkDefinitions)
                    Assert.That(world.Residents.TrySetWorkPriority(id, work.Id, work.Id == ResidentWorkKinds.Hauling ? 1 : 0), Is.True);
            }
            const string item = "drinking-water";
            Hauler(ResidentNeedTests.Person);
            Assert.That(world.Construction.TryAddSupply("source", new CellCoord(13, 0), 20, out var reason), Is.True, reason);
            Assert.That(world.Construction.TryDepositSupply("source", item, 4), Is.True);
            Assert.That(world.Facilities.TryPlaceForSetup("consumer", "table", new CellCoord(15, 0), 0, out reason), Is.True, reason);
            Assert.That(world.Facilities.TryRequestStock("consumer", item, 4), Is.True);
            var input = new EnvironmentStepInputs(20, 70);
            for (int i = 0; i < 20; i++) world.Tick(.05, input);
            Assert.That(world.Construction.Workforce.WorkerSnapshots.Single().SiteId, Is.Null.Or.Empty);
            if (local)
            {
                Assert.That(world.Construction.Workforce.TryAdd("local", new CellCoord(12, 0), 4), Is.True);
                Assert.That(world.Residents.TryEnroll("local"), Is.True);
                Hauler("local");
            }
            string owner = null;
            for (int i = 0; i < 120 && owner == null; i++)
            {
                world.Tick(.05, input);
                owner = world.Construction.Workforce.WorkerSnapshots.Where(w => w.SiteId == "consumer").Select(w => w.Id).SingleOrDefault();
            }
            Assert.That(owner, Is.EqualTo(local ? "local" : ResidentNeedTests.Person));
            for (int i = 0; i < 600; i++) world.Tick(.05, input);
            Assert.That(world.Facilities.TryGetSnapshot("consumer", out var node), Is.True);
            Assert.That(node.Inventory.Count(item), Is.EqualTo(4));
        }

        [Test]
        public void AutomaticCleanupLeavesDistantGroundStockForANearbyHauler()
        {
            var world = ResidentNeedTests.World(settings =>
            {
                ResidentNeedTests.HoldNeedsAtFraction(settings, .8f);
                settings.FindProperty("maximumStationTravelSeconds").floatValue = 5;
            }, height: 3);
            void Assign(string id)
            {
                Assert.That(world.Residents.TrySetSchedule(id, 0, 24, ResidentScheduleSlot.Work), Is.True);
                foreach (var work in world.Residents.WorkDefinitions)
                    Assert.That(world.Residents.TrySetWorkPriority(id, work.Id, work.Id == ResidentWorkKinds.Hauling ? 1 : 0), Is.True);
            }
            Assign(ResidentNeedTests.Person);
            Assert.That(world.Construction.TryAddSupply("store", new CellCoord(15, 0), 20, out var reason), Is.True, reason);
            Assert.That(world.Construction.Ground.TryDrop(new CellCoord(13, 0), "wood", 2), Is.True);
            var input = new EnvironmentStepInputs(20, 70);
            for (int i = 0; i < 20; i++) world.Tick(.05, input);
            Assert.That(world.Construction.Workforce.WorkerSnapshots.Single().Cell, Is.EqualTo(new CellCoord(1, 0)));
            Assert.That(world.Construction.Workforce.TryAdd("local", new CellCoord(12, 0), 4), Is.True);
            Assert.That(world.Residents.TryEnroll("local"), Is.True);
            Assign("local");
            bool pickedUp = false;
            for (int i = 0; i < 200; i++)
            {
                world.Tick(.05, input);
                pickedUp |= world.Construction.Workforce.WorkerSnapshots.Single(w => w.Id == "local").Bag.Count("wood") > 0;
            }
            Assert.That(pickedUp, Is.True);
            Assert.That(world.Construction.Ground.PileSnapshots, Is.Empty);
            Assert.That(world.Construction.SupplySnapshots.Single(s => s.Id == "store").Inventory.Count("wood"), Is.EqualTo(2));
        }

        [TestCase(4, "bulk")]
        [TestCase(1, "near")]
        public void SupplyChoiceUsesDeliveredQuantityWithoutDiscardingALongerFullLoad(int bulkUnits, string expected)
        {
            const string worker = ResidentNeedTests.Person, item = "drinking-water";
            var world = ResidentNeedTests.World(edit => ResidentNeedTests.HoldNeedsAtFraction(edit), height: 3);
            Assert.That(world.Residents.TrySetSchedule(worker, 0, 24, ResidentScheduleSlot.Work), Is.True);
            foreach (var work in world.Residents.WorkDefinitions)
                Assert.That(world.Residents.TrySetWorkPriority(worker, work.Id, work.Id == ResidentWorkKinds.Hauling ? 1 : 0), Is.True);
            Assert.That(world.Construction.TryAddSupply("near", new CellCoord(2, 0), 20, out var reason), Is.True, reason);
            Assert.That(world.Construction.TryAddSupply("bulk", new CellCoord(16, 0), 20, out reason), Is.True, reason);
            Assert.That(world.Construction.TryDepositSupply("near", item, 1), Is.True);
            Assert.That(world.Construction.TryDepositSupply("bulk", item, bulkUnits), Is.True);
            Assert.That(world.Facilities.TryPlaceForSetup("consumer", "table", new CellCoord(10, 0), 0, out reason), Is.True, reason);
            Assert.That(world.Facilities.TryRequestStock("consumer", item, 4), Is.True);
            for (int i = 0; i < 100 && world.Construction.Workforce.WorkerSnapshots.Single().SiteId == null; i++)
                world.Tick(.05, new EnvironmentStepInputs(20, 70));
            Assert.That(world.Construction.Workforce.WorkerSnapshots.Single().SourceId, Is.EqualTo(expected));
            var saved = ResidentNeedTests.Save(world);
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out var restored, out reason), Is.True, reason);
            world = restored;
            for (int i = 0; i < 1200; i++)
            {
                world.Facilities.TryGetSnapshot("consumer", out var node);
                if (node.Inventory.Count(item) == System.Math.Min(4, bulkUnits + 1)) break;
                world.Tick(.05, new EnvironmentStepInputs(20, 70));
            }
            Assert.That(world.Facilities.TryGetSnapshot("consumer", out var delivered), Is.True);
            Assert.That(delivered.Inventory.Count(item), Is.EqualTo(System.Math.Min(4, bulkUnits + 1)));
            int total = delivered.Inventory.Count(item) + world.Construction.SupplySnapshots.Sum(s => s.Inventory.Count(item)) +
                world.Construction.Workforce.WorkerSnapshots.Sum(w => w.Bag.Count(item));
            Assert.That(total, Is.EqualTo(bulkUnits + 1));
        }

        [Test]
        public void OneAvailableUnitDoesNotForceADistantEmptyBufferTrip()
        {
            const string worker=ResidentNeedTests.Person,item="drinking-water";
            var world=ResidentNeedTests.World(edit=>ResidentNeedTests.HoldNeedsAtFraction(edit),height:3);
            Assert.That(world.Residents.TrySetSchedule(worker,0,24,ResidentScheduleSlot.Work),Is.True);
            foreach(var work in world.Residents.WorkDefinitions)
                Assert.That(world.Residents.TrySetWorkPriority(worker,work.Id,work.Id==ResidentWorkKinds.Hauling?1:0),Is.True);
            foreach(var row in new[]{("near",4),("empty",14)})
            {
                Assert.That(world.Facilities.TryPlaceForSetup(row.Item1,"table",new CellCoord(row.Item2,0),0,out var reason),Is.True,reason);
                Assert.That(world.Facilities.TryRequestStock(row.Item1,item,4),Is.True);
            }
            Assert.That(world.Facilities.TryDepositItem("near",item,3),Is.True);
            Assert.That(world.Construction.Ground.TryDrop(new CellCoord(2,0),item,1),Is.True);
            for(int i=0;i<100 && world.Construction.Workforce.WorkerSnapshots.Single().SiteId==null;i++)world.Tick(.05,new EnvironmentStepInputs(20,70));
            Assert.That(world.Construction.Workforce.WorkerSnapshots.Single().SiteId,Is.EqualTo("near"),"An empty buffer must not force a long trip for a single unit when nearby demand can be completed.");
        }
        [Test]
        public void EmptyBufferReceivesGroundStockBeforeNearbyTopUpAndResumesAfterReload()
        {
            const string worker = ResidentNeedTests.Person, item = "drinking-water";
            var world = ResidentNeedTests.World(edit => ResidentNeedTests.HoldNeedsAtFraction(edit), height: 3);
            Assert.That(world.Residents.TrySetSchedule(worker, 0, 24, ResidentScheduleSlot.Work), Is.True);
            foreach (var work in world.Residents.WorkDefinitions)
                Assert.That(world.Residents.TrySetWorkPriority(worker, work.Id, work.Id == ResidentWorkKinds.Hauling ? 1 : 0), Is.True);
            foreach (var row in new[] { ("near", 4), ("empty", 14) })
            {
                Assert.That(world.Facilities.TryPlaceForSetup(row.Item1, "table", new CellCoord(row.Item2, 0), 0, out var why), Is.True, why);
                Assert.That(world.Facilities.TryRequestStock(row.Item1, item, 4), Is.True);
            }
            Assert.That(world.Facilities.TryDepositItem("near", item, 3), Is.True);
            Assert.That(world.Construction.Ground.TryDrop(new CellCoord(2, 0), item, 5), Is.True);
            for (int i = 0; i < 100 && world.Construction.Workforce.WorkerSnapshots.Single().SiteId == null; i++)
                world.Tick(.05, new EnvironmentStepInputs(20, 70));
            Assert.That(world.Construction.Workforce.WorkerSnapshots.Single().SiteId, Is.EqualTo("empty"));
            var saved = GridWorldPersistence.CaptureForSceneReload(world);
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out var restored, out var reason), Is.True, reason);
            world = restored;
            Assert.That(world.Construction.Workforce.WorkerSnapshots.Single().SiteId, Is.EqualTo("empty"));
            for (int i = 0; i < 1200; i++)
            {
                world.Facilities.TryGetSnapshot("empty", out var far);
                world.Facilities.TryGetSnapshot("near", out var near);
                if (far.Inventory.Count(item) == 4 && near.Inventory.Count(item) == 4) break;
                world.Tick(.05, new EnvironmentStepInputs(20, 70));
            }
            foreach (string id in new[] { "near", "empty" })
            {
                Assert.That(world.Facilities.TryGetSnapshot(id, out var node), Is.True);
                Assert.That(node.Inventory.Count(item), Is.EqualTo(4));
            }
            Assert.That(world.Construction.Ground.PileSnapshots, Is.Empty);
            Assert.That(world.Construction.Workforce.WorkerSnapshots.Single().Bag.Count(item), Is.Zero);
        }
        [Test]
        public void ConsumedFacilityStockIsReplenishedAgainBeforeUnrequestedGroundCleanup()
        {
            const string worker = ResidentNeedTests.Person, item = "drinking-water";
            var world = ResidentNeedTests.World(edit => ResidentNeedTests.HoldNeedsAtFraction(edit), height: 3);
            Assert.That(world.Residents.TrySetSchedule(worker, 0, 24, ResidentScheduleSlot.Work), Is.True);
            foreach (var work in world.Residents.WorkDefinitions)
                Assert.That(world.Residents.TrySetWorkPriority(worker, work.Id, work.Id == ResidentWorkKinds.Hauling ? 1 : 0), Is.True);
            Assert.That(world.Construction.TryAddSupply("supply", new CellCoord(2, 0), 20, out var why), Is.True, why);
            Assert.That(world.Construction.TryDepositSupply("supply", item, 8), Is.True);
            Assert.That(world.Facilities.TryPlaceForSetup("consumer", "table", new CellCoord(4, 0), 0, out why), Is.True, why);
            Assert.That(world.Facilities.TryRequestStock("consumer", item, 4), Is.True);
            for (int i = 0; i < 600; i++)
            {
                world.Facilities.TryGetSnapshot("consumer", out var node);
                if (node.Inventory.Count(item) == 4) break;
                world.Tick(.05, new EnvironmentStepInputs(20, 70));
            }
            Assert.That(world.Facilities.TryWithdrawItem("consumer", item, 4), Is.True);
            Assert.That(world.Construction.Ground.TryDrop(new CellCoord(14, 0), "wood", 4), Is.True);
            for (int i = 0; i < 600; i++)
            {
                world.Facilities.TryGetSnapshot("consumer", out var node);
                if (node.Inventory.Count(item) == 4) break;
                var porter = world.Construction.Workforce.WorkerSnapshots.Single();
                Assert.That(porter.Stage, Is.Not.EqualTo(DungeonStory.World.Construction.ConstructionWorkerStage.GroundPickup),
                    "An explicit consumption request must not alternate with a distant cleanup trip.");
                world.Tick(.05, new EnvironmentStepInputs(20, 70));
            }
            Assert.That(world.Facilities.TryGetSnapshot("consumer", out var supplied), Is.True);
            Assert.That(supplied.Inventory.Count(item), Is.EqualTo(4));
            for (int i = 0; i < 1200 && world.Construction.Ground.PileSnapshots.Count > 0; i++)
                world.Tick(.05, new EnvironmentStepInputs(20, 70));
            Assert.That(world.Construction.Ground.PileSnapshots, Is.Empty, "Loose cleanup resumes once requests are satisfied.");
        }
        [TestCase(false)]
        [TestCase(true)]
        public void RestockChoosesShortestCompleteTripAndResumesItsReservation(bool nearAlreadyFull)
        {
            const string worker = ResidentNeedTests.Person, item = "drinking-water";
            var world = ResidentNeedTests.World(edit => ResidentNeedTests.HoldNeedsAtFraction(edit), height: 3);
            Assert.That(world.Residents.TrySetSchedule(worker, 0, 24, ResidentScheduleSlot.Work), Is.True);
            foreach (var work in world.Residents.WorkDefinitions)
                Assert.That(world.Residents.TrySetWorkPriority(worker, work.Id, work.Id == ResidentWorkKinds.Hauling ? 1 : 0), Is.True);
            Assert.That(world.Construction.TryAddSupply("supply", new CellCoord(2, 0), 20, out var why), Is.True, why);
            Assert.That(world.Construction.TryDepositSupply("supply", item, 8), Is.True);
            foreach (var row in new[] { ("far", 14), ("near", 4) })
            {
                Assert.That(world.Facilities.TryPlaceForSetup(row.Item1, "table", new CellCoord(row.Item2, 0), 0, out why), Is.True, why);
                Assert.That(world.Facilities.TryRequestStock(row.Item1, item, 4), Is.True);
            }
            if (nearAlreadyFull) Assert.That(world.Facilities.TryDepositItem("near", item, 4), Is.True);
            string expected = nearAlreadyFull ? "far" : "near";
            for (int i = 0; i < 100 && world.Construction.Workforce.WorkerSnapshots.Single().SiteId == null; i++)
                world.Tick(.05, new EnvironmentStepInputs(20, 70));
            Assert.That(world.Construction.Workforce.WorkerSnapshots.Single().SiteId, Is.EqualTo(expected));
            var saved = GridWorldPersistence.CaptureForSceneReload(world);
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out var restored, out why), Is.True, why);
            world = restored;
            Assert.That(world.Construction.Workforce.WorkerSnapshots.Single().SiteId, Is.EqualTo(expected));
            for (int i = 0; i < 600; i++)
            {
                world.Facilities.TryGetSnapshot(expected, out var table);
                if (table.Inventory.Count(item) == 4) break;
                world.Tick(.05, new EnvironmentStepInputs(20, 70));
            }
            Assert.That(world.Facilities.TryGetSnapshot(expected, out var delivered), Is.True);
            Assert.That(delivered.Inventory.Count(item), Is.EqualTo(4));
            int total = world.Construction.SupplySnapshots.Where(s => s.Id == "supply").Sum(s => s.Inventory.Count(item)) +
                world.Construction.Workforce.WorkerSnapshots.Sum(w => w.Bag.Count(item));
            foreach (string id in new[] { "far", "near" })
            {
                Assert.That(world.Facilities.TryGetSnapshot(id, out var table), Is.True);
                total += table.Inventory.Count(item);
            }
            Assert.That(total, Is.EqualTo(nearAlreadyFull ? 12 : 8), "Delivery changes ownership, not the water quantity.");
        }
    }
}
