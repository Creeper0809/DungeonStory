using DungeonStory.World.Construction;
using DungeonStory.World.Environment;
using DungeonStory.World.Persistence;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;

namespace DungeonStory.Tests.WorldContracts
{
    [TestFixture]
    public sealed class OperationsAuditTests
    {
        private static readonly EnvironmentStepInputs Ambient = new EnvironmentStepInputs(20, 70);
        private static CellCoord At(int x) => new CellCoord(x, 0);
        private static GridWorld World() => ContractFacilityContent.CreateWorld(12);

        private static GridWorld SupplyRun()
        {
            var world = World();
            var jobs = world.Construction;
            Assert.That(jobs.TryAddSupply("store", At(0), 4, out var error), Is.True, error);
            Assert.That(jobs.TryDepositSupply("store", "wood", 4), Is.True);
            Assert.That(jobs.TryStart("table", "table", At(10), 0, out error), Is.True, error);
            Assert.That(jobs.Workforce.TryAdd("hauler", At(8), 4), Is.True);
            return world;
        }

        [Test]
        public static void BlockedRouteCannotHideOverlappingSavedReservations()
        {
            var world = SupplyRun();
            world.Tick(.1, Ambient);
            Assert.That(world.Construction.Workforce.WorkerSnapshots[0].Stage, Is.EqualTo(ConstructionWorkerStage.ToSupply));
            var edge = new BoundaryCoord(5, 0, BoundaryAxis.Vertical);
            Assert.That(world.TryChangeBoundary(edge, new CellBoundary(BoundaryKind.Wall), out _, out _), Is.True);
            var save = GridWorldPersistence.Capture(world);
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(save, world, out var restored, out var error), Is.True, error);
            Assert.That(restored.Construction.SupplySnapshots[0].Inventory.Available("wood"), Is.EqualTo(4));
            Assert.That(restored.Construction.Workforce.WorkerSnapshots[0].Stage, Is.EqualTo(ConstructionWorkerStage.Idle));

            var first = save.construction.workers[0];
            var duplicate = new SavedConstructionWorker { id = "second", site = first.site, source = first.source,
                item = first.item, stage = first.stage, cell = first.cell, capacity = first.capacity, units = first.units,
                bag = first.bag, traversal = first.traversal, qualifications = first.qualifications };
            save.construction.workers = new[] { first, duplicate };
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(save, world, out restored, out error), Is.False);
            Assert.That(restored, Is.Null);
            Assert.That(world.Construction.SupplySnapshots[0].Inventory.Available("wood"), Is.Zero);
        }

        [Test]
        public static void ResidentCreatedDuringDoorOpeningStartsOnTheFollowingStep()
        {
            var world = SupplyRun();
            var jobs = world.Construction;
            var edge = new BoundaryCoord(5, 0, BoundaryAxis.Vertical);
            Assert.That(world.TryChangeBoundary(edge, new CellBoundary(BoundaryKind.ClosedDoor), out _, out _), Is.True);
            Assert.That(jobs.Ground.TryAddNode(At(11), "wood", 1), Is.True);
            Assert.That(jobs.Ground.TryOrderHarvest(At(11), 1), Is.True);
            bool added = false;
            world.Changed += change =>
            {
                if (!added && change.Kind == GridChangeKind.Boundary && world.Grid.GetBoundary(edge).Kind == BoundaryKind.OpenDoor)
                    added = jobs.Workforce.TryAdd("new-resident", At(10), 1);
            };
            for (int i = 0; i < 100 && !added; i++) world.Tick(.1, Ambient);
            Assert.That(added, Is.True);
            Assert.That(jobs.Workforce.TryReadWorker("new-resident", out var resident), Is.True);
            Assert.That(resident.Stage, Is.EqualTo(ConstructionWorkerStage.Idle));
            world.Tick(.1, Ambient);
            Assert.That(jobs.Workforce.TryReadWorker("new-resident", out resident), Is.True);
            Assert.That(resident.Stage, Is.EqualTo(ConstructionWorkerStage.Harvesting));
        }

        [Test]
        public static void FullHarvestPileIsHauledBeforeProductionResumes()
        {
            var world = World();
            var jobs = world.Construction;
            Assert.That(jobs.TryAddSupply("store", At(0), 1, out var error), Is.True, error);
            Assert.That(jobs.Workforce.TryAdd("worker", At(3), 1), Is.True);
            Assert.That(jobs.Ground.TryDrop(At(4), "wood", int.MaxValue), Is.True);
            Assert.That(jobs.Ground.TryAddNode(At(4), "wood", 1), Is.True);
            Assert.That(jobs.Ground.TryOrderHarvest(At(4), 1), Is.True);
            for (int i = 0; i < 150 && jobs.Ground.NodeSnapshots.Count != 0; i++) world.Tick(.1, Ambient);
            Assert.That(jobs.Ground.NodeSnapshots.Count, Is.Zero);
            Assert.That(jobs.Ground.PileSnapshots[0].Inventory.Count("wood"), Is.EqualTo(int.MaxValue));
            Assert.That(jobs.SupplySnapshots[0].Inventory.Count("wood"), Is.EqualTo(1));
            Assert.That(jobs.Workforce.WorkerSnapshots[0].Bag.Total, Is.Zero);
        }

        [Test]
        public static void AlternatingCustomGoodsKeepTheirOwnSorterRoutes()
        {
            var world = ContractFacilityContent.CreateWorld(3, 2);
            var facilities = world.Facilities;
            Assert.That(world.TryChangeBoundary(new BoundaryCoord(1, 1, BoundaryAxis.Horizontal),
                new CellBoundary(BoundaryKind.Floor), out _, out _), Is.True);
            Assert.That(facilities.TryPlaceForSetup("sorter", "belt-sorter", At(1), 0, out var error), Is.True, error);
            Assert.That(facilities.TryPlaceForSetup("straight", "warehouse", At(2), 0, out error), Is.True, error);
            Assert.That(facilities.TryPlaceForSetup("branch", "warehouse", new CellCoord(1, 1), 0, out error), Is.True, error);
            for (int i = 0; i < 20; i++)
            {
                bool branch = i % 2 == 0;
                string item = branch ? "ore" : "custom-" + i;
                Assert.That(facilities.TryDepositItem("sorter", item, 1), Is.True);
                Assert.That(facilities.IncomingUnits("branch", item), Is.EqualTo(branch ? 1 : 0));
                Assert.That(facilities.IncomingUnits("straight", item), Is.EqualTo(branch ? 0 : 1));
                Assert.That(facilities.TryWithdrawItem("sorter", item, 1), Is.True);
            }
        }

        [Test]
        public static void ReloadJustBeforeWorkStepCountsItsCompletionOnce()
        {
            var world = SupplyRun();
            world.Tick(.09, Ambient);
            var saved = GridWorldPersistence.Capture(world);
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out var restored, out var error), Is.True, error);
            Assert.That(restored.Facilities.SimulatedSeconds, Is.EqualTo(.09).Within(1e-9));
            Assert.That(restored.Facilities.SecondsSinceLastStep, Is.EqualTo(.09).Within(1e-9));
            restored.Tick(.01, Ambient);
            Assert.That(restored.Facilities.SecondsSinceLastStep, Is.Zero.Within(1e-9));
            Assert.That(restored.Construction.Workforce.WorkerSnapshots[0].Stage, Is.EqualTo(ConstructionWorkerStage.ToSupply));
            restored.Tick(.04, Ambient);
            Assert.That(restored.Facilities.SimulatedSeconds - restored.Facilities.SecondsSinceLastStep, Is.EqualTo(.1).Within(1e-9));
        }

        [Test]
        public static void CancellingLoadedDeliveryReturnsOnlyItsPhysicalCargoAfterReload()
        {
            var world = SupplyRun();
            var jobs = world.Construction;
            for (int i = 0; i < 200 && jobs.Workforce.WorkerSnapshots[0].Stage != ConstructionWorkerStage.ToSite; i++)
                world.Tick(.1, Ambient);
            Assert.That(jobs.Workforce.WorkerSnapshots[0].Bag.Count("wood"), Is.EqualTo(4));
            Assert.That(jobs.Workforce.AssignedUnits("table", "wood"), Is.EqualTo(4));
            Assert.That(jobs.TryCancel("table", out var error), Is.True, error);
            var save = GridWorldPersistence.CaptureForSceneReload(world);
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(save, world, out var restored, out error), Is.True, error);
            jobs = restored.Construction;
            Assert.That(jobs.SiteSnapshots, Is.Empty);
            Assert.That(jobs.Workforce.AssignedUnits("table", "wood"), Is.Zero);
            Assert.That(jobs.Workforce.WorkerSnapshots[0].Bag.Count("wood"), Is.EqualTo(4));
            Assert.That(jobs.SupplySnapshots[0].Inventory.Count("wood"), Is.Zero);
            for (int i = 0; i < 200 && jobs.Workforce.WorkerSnapshots[0].Bag.Total != 0; i++)
                restored.Tick(.1, Ambient);
            Assert.That(jobs.Workforce.WorkerSnapshots[0].Bag.Total, Is.Zero);
            Assert.That(jobs.SupplySnapshots[0].Inventory.Available("wood"), Is.EqualTo(4));
        }

        public static void Verify()
        {
            ReloadJustBeforeWorkStepCountsItsCompletionOnce();
            CancellingLoadedDeliveryReturnsOnlyItsPhysicalCargoAfterReload();
            BlockedRouteCannotHideOverlappingSavedReservations();
            ResidentCreatedDuringDoorOpeningStartsOnTheFollowingStep();
            FullHarvestPileIsHauledBeforeProductionResumes();
            AlternatingCustomGoodsKeepTheirOwnSorterRoutes();
        }
    }
}
