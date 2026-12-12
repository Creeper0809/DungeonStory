using ConstructionSite = DungeonStory.World.Construction.ConstructionSite<DungeonStory.World.Construction.IConstructionBlueprint>;
using System;
using System.Linq;
using DungeonStory.World.Construction;
using DungeonStory.World.Environment;
using DungeonStory.World.Persistence;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEngine;

namespace DungeonStory.World.Editor
{
    internal static class ConstructionVerification
    {
        private static readonly EnvironmentStepInputs Ambient = new EnvironmentStepInputs(20, 70);
        internal static void Verify()
        {
            ShortageAndCompetingWorkers();
            SharedWarehousePreservesReservationsAndSnapshots();
            NearbyOrdersSharePickupAndSurviveSave();
            RespectAnotherWorkersDelivery();
            CancelAndPauseNearbyDelivery();
            UnsupportedAssignmentsLeaveSourceUntouched();
            CrewLeavesCapacityForOtherSites();
            PauseAndRestoreCarriedCargo();
            CancelAndReturn();
            UnreachableSite();
            CommissionGenerator();
            SitingConditionAndReservedPort();
            LegacyWorlds();
        }

        private static GridWorld World() => DungeonStory.Tests.WorldContracts.ContractFacilityContent.CreateWorld(12, 1, new CellData(TerrainKind.Ground, CellArea.Interior));
        private static CellCoord At(int x) => new CellCoord(x, 0);
        private static void Supply(GridWorld world, int x, int wood)
        {
            Assert.That(world.Construction.TryAddSupply("depot", At(x), 32, out var error), Is.True, error);
            Assert.That(world.Construction.TryDepositSupply("depot", "wood", wood), Is.True);
        }
        private static void Worker(GridWorld world, string id, int x, int capacity)
        {
            Assert.That(world.Construction.Workforce.TryAdd(id, At(x), capacity), Is.True);
        }
        private static ConstructionSite Order(GridWorld world, int x)
        {
            Assert.That(world.Construction.TryStart("dining", "table", At(x), 0, out var error), Is.True, error);
            Assert.That(world.Construction.TryGetSite("dining", out var site), Is.True);
            Assert.That(site.RemainingNeed("wood"), Is.EqualTo(4));
            Assert.That(site.WorkRequired, Is.EqualTo(2).Within(.001));
            Assert.That(world.Facilities.TryReserveSeat("dining", "visitor", out _), Is.False);
            return site;
        }
        private static void Until(GridWorld world, Func<bool> reached, string reason)
        {
            for (int step = 0; step < 960 && !reached(); step++) world.Tick(.125, Ambient);
            Assert.That(reached(), Is.True, reason);
        }
        private static int Wood(GridWorld world)
        {
            var system = world.Construction;
            return system.Supplies.Sum(s => s.Inventory.Count("wood")) + system.Workforce.Workers.Sum(w => w.Bag.Count("wood"))
                + system.Sites.Sum(s => s.Delivered.Count("wood") + s.Consumed("wood")) + (world.Facilities.TryGet("dining", out _) ? 4 : 0);
        }
        private static void Finish(GridWorld world)
        {
            Until(world, () => world.Facilities.TryGet("dining", out _), "A supplied and accessible table did not finish.");
            Assert.That(world.Construction.TryGetSite("dining", out _), Is.False);
            Assert.That(world.Facilities.TryReserveSeat("dining", "visitor", out _), Is.True);
        }

        private static void ShortageAndCompetingWorkers()
        {
            var world = World();
            Supply(world, 2, 2); Worker(world, "first", 0, 3); Worker(world, "second", 1, 3);
            var site = Order(world, 9);
            Until(world, () => site.Delivered.Count("wood") == 2, "The partial shipment never arrived.");
            for (int i = 0; i < 24; i++) world.Tick(.125, Ambient);
            Assert.That(site.WorkDone, Is.EqualTo(0)); Assert.That(Wood(world), Is.EqualTo(2));
            Assert.That(world.Construction.TryDepositSupply("depot", "wood", 9), Is.True);
            Finish(world);
            Assert.That(Wood(world), Is.EqualTo(11));
            Assert.That(world.Construction.Supplies[0].Inventory.Count("wood"), Is.EqualTo(7),
                "The workers must reserve and carry only the two missing units.");
        }

        private static void SharedWarehousePreservesReservationsAndSnapshots()
        {
            var world = World();
            var facilities = world.Facilities;
            var construction = world.Construction;
            Assert.That(facilities.TryPlaceForSetup("warehouse", "warehouse", At(2), 0, out var error), Is.True, error);
            Assert.That(facilities.TryGet("warehouse", out var warehouse), Is.True);
            var supply = construction.Supplies.Single(s => s.Id == warehouse.Id);
            Assert.That(facilities.TryDepositItem(warehouse.Id, "wood", 6), Is.True);
            var before = warehouse.Inventory;
            Worker(world, "carrier", 11, 4);
            Order(world, 8);
            var carrier = construction.Workforce.Workers.Single();
            Until(world, () => carrier.Stage == ConstructionWorkerStage.ToSupply, "Expected a warehouse pickup reservation.");
            var reserved = supply.Inventory;
            Assert.That(reserved.Count("wood"), Is.EqualTo(6));
            Assert.That(reserved.Available("wood"), Is.EqualTo(2));
            Assert.That(warehouse.Inventory.Available("wood"), Is.EqualTo(2));
            Assert.That(facilities.TryWithdrawItem(warehouse.Id, "wood", 3), Is.False);
            Assert.That(construction.TryWithdrawSupply(supply.Id, "wood", 3), Is.False);
            Assert.That(construction.TryWithdrawSupply(supply.Id, "wood", 2), Is.True);
            Assert.That(warehouse.Inventory.Count("wood"), Is.EqualTo(4));
            Assert.That(warehouse.Inventory.Available("wood"), Is.Zero);
            Assert.That(construction.TryDepositSupply(supply.Id, "stone", 1), Is.True);
            var mixed = warehouse.Inventory;
            Assert.That(mixed.Count("stone"), Is.EqualTo(1));
            Until(world, () => carrier.Bag.Count("wood") == 4, "The carrier must receive the four reserved units.");
            Assert.That(supply.Inventory.Count("wood"), Is.Zero);
            Assert.That(warehouse.Inventory.Count("wood"), Is.Zero);
            Assert.That(before.Total, Is.EqualTo(6));
            Assert.That(before.Available("wood"), Is.EqualTo(6));
            Assert.That(reserved.Count("wood"), Is.EqualTo(6));
            Assert.That(reserved.Available("wood"), Is.EqualTo(2));
            Assert.That(reserved.Count("stone"), Is.Zero);
            Assert.That(mixed.Count("wood"), Is.EqualTo(4));
            Assert.That(mixed.Available("wood"), Is.Zero);
            Assert.That(mixed.Total, Is.EqualTo(5));
        }

        private static GridWorld ReservedNearbyDelivery()
        {
            var world = World();
            Supply(world, 2, 2);
            Worker(world, "carrier", 0, 6);
            var dining = Order(world, 8);
            Until(world, () => dining.Delivered.Count("wood") == 2, "The first table must still need two wood.");
            Assert.That(world.Construction.TryStart("annex", "table", At(9), 0, out var error), Is.True, error);
            Assert.That(world.Construction.TryDepositSupply("depot", "wood", 8), Is.True);
            var carrier = world.Construction.Workforce.Workers.Single();
            Until(world, () => carrier.Stage == ConstructionWorkerStage.ToSupply, "The carrier never set out for the shared depot.");
            return world;
        }

        private static void CheckNearbyAssignment(GridWorld world, bool pickedUp)
        {
            var crew = world.Construction.Workforce;
            var carrier = crew.Workers.Single();
            var stock = world.Construction.Supplies[0].Inventory;
            Assert.That(carrier.Stage, Is.EqualTo(pickedUp ? ConstructionWorkerStage.ToSite : ConstructionWorkerStage.ToSupply));
            Assert.That(carrier.SiteId, Is.EqualTo("dining"));
            Assert.That(carrier.Units, Is.EqualTo(2));
            Assert.That(crew.AssignedUnits("dining", "wood"), Is.EqualTo(2));
            Assert.That(crew.AssignedUnits("annex", "wood"), Is.EqualTo(4));
            Assert.That(carrier.Bag.Count("wood"), Is.EqualTo(pickedUp ? 6 : 0));
            Assert.That(stock.Count("wood"), Is.EqualTo(pickedUp ? 2 : 8));
            Assert.That(stock.Available("wood"), Is.EqualTo(2));
        }

        private static void NearbyOrdersSharePickupAndSurviveSave()
        {
            var world = ReservedNearbyDelivery();
            CheckNearbyAssignment(world, false);
            world = Restore(world);
            CheckNearbyAssignment(world, false);
            var carrier = world.Construction.Workforce.Workers.Single();
            Until(world, () => carrier.Stage == ConstructionWorkerStage.ToSite, "The reserved timber never entered the bag.");
            Assert.That(Math.Abs(carrier.Cell.X - 2), Is.EqualTo(1));
            CheckNearbyAssignment(world, true);
            world = Restore(world);
            CheckNearbyAssignment(world, true);
            carrier = world.Construction.Workforce.Workers.Single();
            Assert.That(world.Construction.TryGetSite("dining", out var dining), Is.True);
            Assert.That(world.Construction.TryGetSite("annex", out var annex), Is.True);
            Until(world, () => dining.Delivered.Count("wood") == 4, "The primary table did not receive its remaining timber.");
            Assert.That(Math.Abs(carrier.Cell.X - dining.Cell.X), Is.EqualTo(1));
            Assert.That(carrier.Bag.Count("wood"), Is.EqualTo(4));
            Assert.That(carrier.SiteId, Is.EqualTo("annex"));
            Assert.That(annex.Delivered.Total, Is.Zero);
            Until(world, () => annex.Delivered.Count("wood") == 4, "The same carrier did not deliver its second stop.");
            Assert.That(Math.Abs(carrier.Cell.X - annex.Cell.X), Is.EqualTo(1));
            Assert.That(carrier.Bag.Total, Is.Zero);
            Until(world, () => world.Construction.Sites.Count == 0, "Both tables must finish with the single shared pickup.");
            Assert.That(world.Facilities.TryGet("dining", out _), Is.True);
            Assert.That(world.Facilities.TryGet("annex", out _), Is.True);
            Assert.That(world.Construction.Supplies[0].Inventory.Count("wood"), Is.EqualTo(2));
        }

        private static void RespectAnotherWorkersDelivery()
        {
            var world = World();
            Supply(world, 4, 12);
            Order(world, 9);
            Assert.That(world.Construction.TryStart("annex", "table", At(10), 0, out var error), Is.True, error);
            var crew = world.Construction.Workforce;
            Worker(world, "first", 0, 4);
            Until(world, () => crew.AssignedUnits("dining", "wood") == 4, "The first table must already be covered.");
            Worker(world, "annex-carrier", 0, 2);
            Until(world, () => crew.AssignedUnits("annex", "wood") == 2, "A separate carrier must hold two of the annex units.");
            Assert.That(crew.SetPaused("first", true), Is.True);
            Worker(world, "shared-carrier", 1, 8);
            var carrier = crew.Workers.Single(w => w.Id == "shared-carrier");
            Until(world, () => carrier.Stage == ConstructionWorkerStage.ToSupply, "The third resident never reserved a pickup.");
            Assert.That(carrier.Units, Is.EqualTo(4));
            Assert.That(crew.AssignedUnits("dining", "wood"), Is.EqualTo(4));
            Assert.That(crew.AssignedUnits("annex", "wood"), Is.EqualTo(4));
            Until(world, () => carrier.Bag.Total > 0, "The shared carrier never reached the depot.");
            Assert.That(carrier.Bag.Count("wood"), Is.EqualTo(6), "Two annex units belong to the other carrier.");
            Until(world, () => world.Construction.Sites.Count == 0, "The two active residents must complete both tables.");
            Assert.That(world.Construction.Supplies[0].Inventory.Count("wood"), Is.EqualTo(4));
            Assert.That(crew.Workers.Sum(w => w.Bag.Total), Is.Zero);
        }

        private static void CancelAndPauseNearbyDelivery()
        {
            var before = ReservedNearbyDelivery();
            var world = Restore(before);
            Assert.That(before.Construction.TryCancel("annex", out var error), Is.True, error);
            var stock = before.Construction.Supplies[0].Inventory;
            var crew = before.Construction.Workforce;
            Assert.That(crew.AssignedUnits("annex", "wood"), Is.Zero);
            Assert.That(stock.Count("wood"), Is.EqualTo(8));
            Assert.That(stock.Available("wood") + crew.AssignedUnits("dining", "wood"), Is.EqualTo(8));

            crew = world.Construction.Workforce;
            var carrier = crew.Workers.Single();
            Until(world, () => carrier.Bag.Count("wood") == 6, "Expected physical timber for both orders.");
            var loaded = crew.WorkerSnapshots.Single();
            var pickup = carrier.Cell;
            Assert.That(world.Construction.TryCancel("annex", out error), Is.True, error);
            Assert.That(crew.SetPaused(carrier.Id, true), Is.True);
            Assert.That(crew.TryReadWorker(carrier.Id, out var paused), Is.True);
            Assert.That(paused.Paused, Is.True);
            Assert.That(loaded.Paused, Is.False);
            Assert.That(loaded.Stage, Is.EqualTo(ConstructionWorkerStage.ToSite));
            Assert.That(paused.Stage, Is.EqualTo(ConstructionWorkerStage.Returning));
            for (int i = 0; i < 24; i++) world.Tick(.125, Ambient);
            Assert.That(carrier.Cell, Is.EqualTo(pickup));
            Assert.That(carrier.Bag.Count("wood"), Is.EqualTo(6));
            Assert.That(crew.AssignedUnits("annex", "wood"), Is.Zero);
            Assert.That(crew.AssignedUnits("dining", "wood"), Is.Zero);
            Assert.That(Wood(world), Is.EqualTo(10));
            Assert.That(crew.SetPaused(carrier.Id, false), Is.True);
            Finish(world);
            Until(world, () => world.Construction.Supplies[0].Inventory.Count("wood") == 6, "The cancelled stop's timber did not return to storage.");
            Assert.That(carrier.Bag.Total, Is.Zero);
            Assert.That(loaded.Bag.Count("wood"), Is.EqualTo(6));
            Assert.That(crew.WorkerSnapshots[0].Bag.Total, Is.Zero);
            Assert.That(world.Facilities.TryGet("annex", out _), Is.False);
            Assert.That(Wood(world), Is.EqualTo(10));
        }

        private static void UnsupportedAssignmentsLeaveSourceUntouched()
        {
            var world = World();
            Supply(world, 4, 6);
            Worker(world, "carrier", 0, 4);
            Order(world, 9);
            var carrier = world.Construction.Workforce.Workers.Single();
            foreach (var stage in new[] { ConstructionWorkerStage.ToSupply, ConstructionWorkerStage.ToSite })
            {
                Until(world, () => carrier.Stage == stage, "Expected a legacy single-stop assignment in " + stage);
                var save = GridWorldPersistence.Capture(world);
                save.version = 4;
                var cell = carrier.Cell; int wood = carrier.Bag.Count("wood");
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(save, world, out var restored, out var error), Is.False);
                Assert.That(restored, Is.Null);
                Assert.That(error, Does.Contain("Unsupported"));
                Assert.That(carrier.Stage, Is.EqualTo(stage));
                Assert.That(carrier.Cell, Is.EqualTo(cell));
                Assert.That(carrier.Bag.Count("wood"), Is.EqualTo(wood));
                Assert.That(Wood(world), Is.EqualTo(6));
            }
        }

        private static void CrewLeavesCapacityForOtherSites()
        {
            var world = World();
            Supply(world, 2, 8);
            Worker(world, "lead", 1, 4);
            var first = Order(world, 6);
            Until(world, () => first.ReadyForWork, "The first site never received its shipment.");
            Assert.That(world.Construction.TryStart("annex", "table", At(9), 0, out var error), Is.True, error);
            for (int i = 0; i < 5; i++) Worker(world, "helper-" + i, 0, 4);
            world.Tick(.125, Ambient);
            Assert.That(world.Construction.TryGetSite(first.Id, out _), Is.True);
            Assert.That(world.Construction.Workforce.AssignedUnits("annex", "wood"), Is.EqualTo(4),
                "After both sides of the first site are staffed, other residents can supply the next site.");
            Until(world, () => world.Construction.Sites.Count == 0, "Both sites must finish.");
            Assert.That(world.Facilities.Nodes.Count, Is.EqualTo(2));
        }

        private static void PauseAndRestoreCarriedCargo()
        {
            var world = World(); Supply(world, 3, 7); Worker(world, "carrier", 0, 4);
            var site = Order(world, 10);
            var worker = world.Construction.Workforce.Workers.Single();
            Until(world, () => worker.Bag.Count("wood") == 4, "Expected a physical pickup.");
            Assert.That(Math.Abs(worker.Cell.X - 3), Is.EqualTo(1));
            var pickup = worker.Cell;
            Until(world, () => worker.Cell != pickup, "Carrier did not walk toward the delivery point.");
            Assert.That(Math.Abs(worker.Cell.X - pickup.X), Is.EqualTo(1), "Crossed more than one cell in a movement step.");
            var movingSave = Restore(world);
            var movingCarrier = movingSave.Construction.Workforce.Workers.Single();
            Assert.That(movingCarrier.Cell, Is.EqualTo(worker.Cell)); Assert.That(movingCarrier.Bag.Total, Is.EqualTo(4));
            Finish(movingSave); Assert.That(Wood(movingSave), Is.EqualTo(7));
            Assert.That(world.Construction.Workforce.SetPaused("carrier", true), Is.True);
            var pausedAt = worker.Cell;
            for (int i = 0; i < 24; i++) world.Tick(.125, Ambient);
            Assert.That(worker.Cell, Is.EqualTo(pausedAt)); Assert.That(worker.Bag.Count("wood"), Is.EqualTo(4));
            Assert.That(site.Delivered.Total, Is.Zero);
            var restored = Restore(world);
            var resumed = restored.Construction.Workforce.Workers.Single();
            Assert.That(resumed.Paused, Is.True); Assert.That(resumed.Cell, Is.EqualTo(pausedAt));
            Assert.That(resumed.Bag.Count("wood"), Is.EqualTo(4)); Assert.That(Wood(restored), Is.EqualTo(7));
            Assert.That(restored.Construction.Workforce.SetPaused("carrier", false), Is.True);
            Until(restored, () => restored.Construction.Sites.Single().Delivered.Count("wood") == 4, "Saved cargo did not arrive.");
            Assert.That(Math.Abs(resumed.Cell.X - 10), Is.EqualTo(1));
            Finish(restored); Assert.That(Wood(restored), Is.EqualTo(7));
        }
        private static GridWorld Restore(GridWorld world)
        {
            var save = JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(GridWorldPersistence.Capture(world)));
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(save, world, out var restored, out var failure), Is.True, failure);
            return restored;
        }

        private static void CancelAndReturn()
        {
            var world = World(); Supply(world, 2, 7); Worker(world, "carrier", 0, 2);
            var site = Order(world, 9); var worker = world.Construction.Workforce.Workers[0];
            Until(world, () => site.Delivered.Total == 2 && worker.Bag.Total == 2, "Expected delivered timber and a second shipment.");
            var cell = worker.Cell;
            Assert.That(world.Construction.TryCancel(site.Id, out var error), Is.True, error);
            Assert.That(site.IsCancelled, Is.True); Assert.That(site.Delivered.Total, Is.EqualTo(2));
            Assert.That(worker.Bag.Total, Is.EqualTo(2)); Assert.That(worker.Cell, Is.EqualTo(cell)); Assert.That(Wood(world), Is.EqualTo(7));
            Until(world, () => world.Construction.Supplies[0].Inventory.Count("wood") == 7, "Cancelled cargo was not hauled back.");
            Assert.That(world.Construction.Sites, Is.Empty);
            Assert.That(world.Facilities.TryGet("dining", out _), Is.False);
            Assert.That(worker.Bag.Total, Is.Zero);
        }

        private static void UnreachableSite()
        {
            var world = World(); Supply(world, 1, 4); Worker(world, "worker", 0, 4);
            GridEnvironmentTests.Edge(world, 5, 0, BoundaryAxis.Vertical, BoundaryKind.Wall);
            var site = Order(world, 9);
            for (int step = 0; step < 96; step++)
            {
                world.Tick(.125, Ambient);
                Assert.That(world.Construction.Workforce.Workers[0].Cell.X, Is.LessThan(5));
            }
            Assert.That(site.WorkDone, Is.EqualTo(0)); Assert.That(site.Delivered.Total, Is.Zero);
            Assert.That(Wood(world), Is.EqualTo(4));
            GridEnvironmentTests.Edge(world, 5, 0, BoundaryAxis.Vertical, BoundaryKind.Open);
            Finish(world);
        }

        private static void LegacyWorlds()
        {
            for (int version = 1; version <= 3; version++)
            {
                var before = World();
                if (version == 3)
                    Assert.That(before.Facilities.TryPlaceForSetup("old-table", "table", At(1), 0, out _), Is.True);
                var save = GridWorldPersistence.Capture(before);
                save.version = version; save.construction = null;
                if (version < 3) save.industry = null;
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(save, before, out var restored, out var failure), Is.False);
                Assert.That(restored, Is.Null);
                Assert.That(failure, Does.Contain("Unsupported"));
                Assert.That(before.Facilities.TryGet("old-table", out _), Is.EqualTo(version == 3));
            }
        }
        private static void CommissionGenerator()
        {
            var world = World(); Supply(world, 1, 4); Worker(world, "builder", 2, 4);
            Assert.That(world.Facilities.TryPlaceForSetup("lamp", "lamp", At(7), 0, out _), Is.True);
            Assert.That(world.Facilities.TryGet("lamp", out var lamp), Is.True);
            Assert.That(world.Construction.TryStart("generator", "generator", At(6), 0, out var error), Is.True, error);
            Assert.That(world.Construction.TryGetSite("generator", out var site), Is.True);
            Until(world, () => site.Delivered.Count("wood") == 4, "Generator lumber was not delivered.");
            Assert.That(site.RemainingNeed("stone"), Is.EqualTo(2));
            Assert.That(lamp.PowerFraction, Is.Zero);
            Assert.That(world.Construction.TryDepositSupply("depot", "stone", 2), Is.True);
            Until(world, () => lamp.PowerFraction > 0, "The completed generator did not energize its circuit.");
            Assert.That(world.Facilities.TryGet("generator", out _), Is.True);
            Assert.That(world.Construction.Sites, Is.Empty);
        }

        private static void SitingConditionAndReservedPort()
        {
            var world = World();
            var recipe = new BuildSpecification(2, new[] { new ConstructionMaterial("wood", 2) }, new IndoorBuildCondition());
            Assert.That(world.Facilities.TryDefineTable("inside-table", 2, 6, recipe), Is.True);
            Assert.That(world.Construction.TryStart("outdoor", "inside-table", At(8), 0, out _), Is.False);
            Assert.That(world.Grid.TryGetPlacement("outdoor", out _), Is.False);
            GridEnvironmentTests.Enclose(world);
            Assert.That(world.Construction.TryStart("indoor", "inside-table", At(8), 0, out _), Is.True);
            Assert.That(world.Facilities.TryPlaceForSetup("generator", "generator", At(0), 0, out _), Is.True);
            Assert.That(world.Facilities.TryPlaceForSetup("lamp", "lamp", At(2), 0, out _), Is.True);
            Assert.That(world.Construction.TryStart("future-wire", "wire", At(1), 0, out _), Is.True);
            Assert.That(world.Construction.TryStart("duplicate-wire", "wire", At(1), 2, out _), Is.False);
            Assert.That(world.Grid.TryGetPlacement("duplicate-wire", out _), Is.False);
            Assert.That(world.Facilities.TryGet("lamp", out var lamp), Is.True);
            world.Tick(.25, Ambient); Assert.That(lamp.PowerFraction, Is.Zero, "A pending wire may reserve a port but cannot conduct.");
            Assert.That(world.Construction.TryCancel("future-wire", out _), Is.True);
            Assert.That(world.Facilities.TryPlaceForSetup("finished-wire", "wire", At(1), 2, out _), Is.True);
            world.Tick(.25, Ambient); Assert.That(lamp.PowerFraction, Is.EqualTo(1));
        }
    }
}
