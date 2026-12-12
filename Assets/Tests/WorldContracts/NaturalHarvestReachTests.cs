using System;
using System.Linq;
using DungeonStory.World.Construction;
using DungeonStory.World.Environment;
using DungeonStory.World.Navigation;
using DungeonStory.World.Persistence;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;

namespace DungeonStory.Tests.WorldContracts
{
    public static class NaturalHarvestReachTests
    {
        public static void Verify()
        {
            OneCellPillarCanBeHarvestedFromEitherBodySide(1);
            OneCellPillarCanBeHarvestedFromEitherBodySide(3);
            TwoCellPillarUsesActualStandingHeight(2, false);
            TwoCellPillarUsesActualStandingHeight(3, true);
            WallAtHandHeightRejectsHarvest();
            PartialHarvestResumesAfterReloadWithoutDuplicatingYield();
            SettledNodeKeepsBodyHeightApproach();
            HarvestedPillarWoodIsActuallyDeliveredToStorage();
            GroundPickupHonorsHeightAndHandWall(2, false, false);
            GroundPickupHonorsHeightAndHandWall(3, false, true);
            GroundPickupHonorsHeightAndHandWall(2, true, false);
            ReservedPillarPickupRestoresAndDeliversExactlyOnce();
        }

        private static GridWorld Create(int pillarHeight, int workerX = 3, int standingHeight = 2, bool handWall = false)
        {
            var air = new CellData(TerrainKind.Ground, CellArea.Interior);
            var cells = Enumerable.Repeat(air, 25).ToArray();
            for (int y = 0; y < pillarHeight; y++) cells[y * 5 + 2] = new CellData(TerrainKind.Ground, CellArea.Blocked);
            var world = ContractFacilityContent.CreateWorld(5, 5, air, initialCells: cells);
            for (int x = 0; x < 5; x++)
                Assert.That(world.TryChangeBoundary(new BoundaryCoord(x, 0, BoundaryAxis.Horizontal),
                    new CellBoundary(BoundaryKind.Floor), out _, out _), Is.True);
            if (handWall)
                for (int y = 0; y < 5; y++)
                    Assert.That(world.TryChangeBoundary(new BoundaryCoord(3, y, BoundaryAxis.Vertical),
                        new CellBoundary(BoundaryKind.Wall), out _, out _), Is.True);
            Assert.That(world.Construction.Ground.TryDefineHarvest("test:tree", "wood", 2, 1), Is.True);
            Assert.That(world.Construction.Workforce.TryAdd("gatherer", new CellCoord(workerX, 0), 4,
                new TraversalPolicy(standingHeightCells: standingHeight)), Is.True);
            return world;
        }

        private static void Order(GridWorld world, CellCoord cell, int units = 2)
        {
            Assert.That(world.Construction.Ground.TryAddNode(cell, "test:tree", units), Is.True);
            Assert.That(world.Construction.Ground.TryOrderHarvest(cell, units), Is.True);
        }

        private static void Advance(GridWorld world, int ticks = 40)
        {
            var ambient = new EnvironmentStepInputs(20, 70);
            for (int i = 0; i < ticks; i++) world.Tick(.1, ambient);
        }

        private static int Wood(GridWorld world) => world.Construction.Ground.PileSnapshots.Sum(p => p.Inventory.Count("wood"));

        [TestCase(1)]
        [TestCase(3)]
        public static void OneCellPillarCanBeHarvestedFromEitherBodySide(int workerX)
        {
            var world = Create(1, workerX);
            var target = new CellCoord(2, 1);
            Order(world, target);
            Advance(world);
            Assert.That(world.Construction.Ground.TryReadNode(target, out _), Is.False);
            Assert.That(Wood(world), Is.EqualTo(2));
            Assert.That(world.Construction.Workforce.WorkerSnapshots.Single().Cell, Is.EqualTo(new CellCoord(workerX, 0)));
            Assert.That(world.Grid.TryGetCell(new CellCoord(2, 0), out var support) && support.Area == CellArea.Blocked, Is.True);
        }

        [TestCase(2, false)]
        [TestCase(3, true)]
        public static void TwoCellPillarUsesActualStandingHeight(int standingHeight, bool succeeds)
        {
            var world = Create(2, standingHeight: standingHeight);
            var target = new CellCoord(2, 2);
            Order(world, target);
            Advance(world);
            Assert.That(world.Construction.Ground.TryReadNode(target, out var node), Is.EqualTo(!succeeds));
            if (!succeeds) Assert.That(node.Units, Is.EqualTo(2));
            Assert.That(Wood(world), Is.EqualTo(succeeds ? 2 : 0));
        }

        [Test]
        public static void WallAtHandHeightRejectsHarvest()
        {
            var world = Create(1, handWall: true);
            var target = new CellCoord(2, 1);
            Order(world, target);
            Advance(world);
            Assert.That(world.Construction.Ground.TryReadNode(target, out var node) && node.Units == 2 && node.OrderedUnits == 2, Is.True);
            Assert.That(Wood(world), Is.Zero);
        }

        [Test]
        public static void PartialHarvestResumesAfterReloadWithoutDuplicatingYield()
        {
            var world = Create(1);
            var target = new CellCoord(2, 1);
            Order(world, target, 4);
            Advance(world, 4);
            Assert.That(world.Construction.Ground.TryReadNode(target, out var pending) && pending.OrderedUnits == 4, Is.True);
            Assert.That(Wood(world), Is.Zero);
            var saved = GridWorldPersistence.CaptureForSceneReload(world);
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out var restored, out var reason), Is.True, reason);
            Advance(restored);
            Assert.That(restored.Construction.Ground.TryReadNode(target, out _), Is.False);
            Assert.That(Wood(restored), Is.EqualTo(4));
        }

        private static void AddStore(GridWorld world)
        {
            Assert.That(world.Construction.TryAddSupply("store", new CellCoord(4, 0), 16, out var reason), Is.True, reason);
        }

        private static int StoredWood(GridWorld world) => world.Construction.SupplySnapshots.Single(s => s.Id == "store").Inventory.Count("wood");

        [Test]
        public static void HarvestedPillarWoodIsActuallyDeliveredToStorage()
        {
            var world = Create(1);
            AddStore(world);
            var target = new CellCoord(2, 1);
            Order(world, target, 4);
            Advance(world, 100);
            Assert.That(world.Construction.Ground.TryReadNode(target, out _), Is.False);
            Assert.That(StoredWood(world), Is.EqualTo(4));
            Assert.That(Wood(world), Is.Zero);
            Assert.That(world.Construction.Workforce.WorkerSnapshots.Single().Bag.CountedTotal, Is.Zero);
        }

        [TestCase(2, false, false)]
        [TestCase(3, false, true)]
        [TestCase(2, true, false)]
        public static void GroundPickupHonorsHeightAndHandWall(int height, bool wall, bool succeeds)
        {
            int pillarHeight = wall ? 1 : 2;
            var world = Create(pillarHeight, standingHeight: height, handWall: wall);
            AddStore(world);
            Assert.That(world.Construction.Ground.TryDrop(new CellCoord(2, pillarHeight), "wood", 2), Is.True);
            Advance(world, 100);
            Assert.That(StoredWood(world), Is.EqualTo(succeeds ? 2 : 0));
            Assert.That(Wood(world), Is.EqualTo(succeeds ? 0 : 2));
            Assert.That(world.Construction.Workforce.WorkerSnapshots.Single().Bag.CountedTotal, Is.Zero);
        }

        [Test]
        public static void ReservedPillarPickupRestoresAndDeliversExactlyOnce()
        {
            var world = Create(1, workerX: 4);
            AddStore(world);
            var target = new CellCoord(2, 1);
            Assert.That(world.Construction.Ground.TryDrop(target, "wood", 4), Is.True);
            for (int i = 0; i < 20 && world.Construction.Workforce.WorkerSnapshots.Single().Stage != ConstructionWorkerStage.GroundPickup; i++)
                Advance(world, 1);
            Assert.That(world.Construction.Workforce.WorkerSnapshots.Single().Stage, Is.EqualTo(ConstructionWorkerStage.GroundPickup));
            Assert.That(world.Construction.Ground.ReadPilesAt(target).Single().Inventory.Available("wood"), Is.Zero);
            var saved = GridWorldPersistence.CaptureForSceneReload(world);
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out var restored, out var reason), Is.True, reason);
            Assert.That(restored.Construction.Workforce.WorkerSnapshots.Single().Stage, Is.EqualTo(ConstructionWorkerStage.GroundPickup));
            Assert.That(restored.Construction.Ground.ReadPilesAt(target).Single().Inventory.Available("wood"), Is.Zero);
            Advance(restored, 100);
            Assert.That(StoredWood(restored), Is.EqualTo(4));
            Assert.That(Wood(restored), Is.Zero);
            Assert.That(restored.Construction.Workforce.WorkerSnapshots.Single().Bag.CountedTotal, Is.Zero);
        }

        [Test]
        public static void SettledNodeKeepsBodyHeightApproach()
        {
            var world = Create(1);
            var target = new CellCoord(2, 1);
            var ground = world.Construction.Ground;
            Order(world, new CellCoord(2, 3));
            ground.SettleUnsupported(world.Grid);
            Assert.That(ground.TryReadNode(target, out var landed) && landed.OrderedUnits == 2, Is.True);
            Advance(world);
            Assert.That(ground.TryReadNode(target, out _), Is.False);
            Assert.That(Wood(world), Is.EqualTo(2));
        }
    }
}
