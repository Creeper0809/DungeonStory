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
    public static class GroundHaulingTests
    {
        private static readonly EnvironmentStepInputs Ambient = new EnvironmentStepInputs(20, 70);
        private static CellCoord At(int x) => new CellCoord(x, 0);
        private static GridWorld World() => new GridWorld(12, 1, new CellData(TerrainKind.Ground, CellArea.Interior));
        private static ConstructionSupply Store(GridWorld world, string id, int x, int capacity)
        {
            Assert.That(world.Construction.TryAddSupply(id, At(x), capacity, out var error), Is.True, error);
            return world.Construction.Supplies.Single(s => s.Id == id);
        }
        private static ConstructionWorker Hauler(GridWorld world, int x, int capacity)
        {
            Assert.That(world.Construction.Workforce.TryAdd("hauler", At(x), capacity), Is.True);
            return world.Construction.Workforce.Workers.Single();
        }
        private static void Until(GridWorld world, Func<bool> ready, string expectation)
        {
            for (int i = 0; i < 480 && !ready(); i++) world.Tick(.125, Ambient);
            Assert.That(ready(), Is.True, expectation);
        }
        private static GridWorld Reload(GridWorld world)
        {
            var saved = JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(GridWorldPersistence.Capture(world)));
            Assert.That(GridWorldPersistence.TryCreateWorld(saved, out var restored, out var error), Is.True, error);
            return restored;
        }

        [Test]
        public static void MixedGroundCargoSharesOneTripAndInaccessiblePileStaysBehindWall()
        {
            var world = World();
            var ground = world.Construction.Ground;
            var store = Store(world, "depot", 10, 12);
            var resident = Hauler(world, 1, 6);
            GridEnvironmentTests.Edge(world, 1, 0, BoundaryAxis.Vertical, BoundaryKind.Wall);
            Assert.That(ground.TryDrop(At(0), "ore", 1), Is.True);
            Assert.That(ground.TryDrop(At(2), "wood", 2), Is.True);
            Assert.That(ground.TryDrop(At(5), "stone", 3), Is.True);
            Until(world, () => resident.Bag.Count("wood") == 2 && resident.Bag.Count("stone") == 3,
                "The second pickup must enter the same bag before the first deposit.");
            Assert.That(store.Inventory.Total, Is.Zero);
            Assert.That(Math.Abs(resident.Cell.X - 5), Is.EqualTo(1));
            Assert.That(resident.Bag.Count("ore"), Is.Zero);
            Until(world, () => store.Inventory.Total == 5, "Mixed cargo must reach the stockpile.");
            for (int i = 0; i < 96; i++) world.Tick(.125, Ambient);
            Assert.That(store.Inventory.Count("wood"), Is.EqualTo(2));
            Assert.That(store.Inventory.Count("stone"), Is.EqualTo(3));
            Assert.That(resident.Bag.Total, Is.Zero);
            Assert.That(ground.Piles.Count, Is.EqualTo(1));
            Assert.That(ground.TryGetPile(At(0), "ore", out var blocked), Is.True);
            Assert.That(blocked.Inventory.Available("ore"), Is.EqualTo(1));
        }

        [TestCase(false)]
        [TestCase(true)]
        public static void ReservedPickupSurvivesRestoreAndLoadReachesAnotherStore(bool removeOriginal)
        {
            var world = World();
            Store(world, "original", 10, 4);
            var resident = Hauler(world, 0, 4);
            Assert.That(world.Construction.Ground.TryDrop(At(4), "wood", 4), Is.True);
            Until(world, () => resident.Stage == ConstructionWorkerStage.GroundPickup && resident.Bag.Total == 0,
                "Expected a reserved pile before walking to pickup.");
            world = Reload(world);
            resident = world.Construction.Workforce.Workers.Single();
            Assert.That(resident.Id, Is.EqualTo("hauler"));
            Assert.That(resident.Stage, Is.EqualTo(ConstructionWorkerStage.GroundPickup));
            Assert.That(world.Construction.Ground.TryGetPile(At(4), "wood", out var claimed), Is.True);
            Assert.That(claimed.Inventory.Count("wood"), Is.EqualTo(4));
            Assert.That(claimed.Inventory.Available("wood"), Is.Zero);
            Until(world, () => resident.Bag.Count("wood") == 4, "The original claimant must collect its reserved stack once.");
            Assert.That(world.Construction.Ground.Piles, Is.Empty);

            if (removeOriginal)
            {
                Assert.That(world.TryRemove("original", out _, out _), Is.True);
                Assert.That(world.Construction.Workforce.SetPaused(resident.Id, true), Is.True);
                var pausedAt = resident.Cell;
                world = Reload(world);
                resident = world.Construction.Workforce.Workers.Single();
                for (int i = 0; i < 12; i++) world.Tick(.125, Ambient);
                Assert.That(resident.Paused, Is.True);
                Assert.That(resident.Cell, Is.EqualTo(pausedAt)); Assert.That(resident.Bag.Count("wood"), Is.EqualTo(4));
                Assert.That(world.Construction.Workforce.SetPaused(resident.Id, false), Is.True);
            }
            else
            {
                var original = world.Construction.Supplies.Single();
                Assert.That(world.Construction.TryDepositSupply(original.Id, "crate", 4), Is.True);
            }
            var next = Store(world, "replacement", 7, 4);
            Until(world, () => next.Inventory.Count("wood") == 4, "The loaded resident must find usable storage.");
            Assert.That(resident.Bag.Total, Is.Zero);
            Assert.That(world.Construction.Ground.Piles, Is.Empty);
            Assert.That(world.Construction.Supplies.Sum(s => s.Inventory.Count("wood")), Is.EqualTo(4));
            if (!removeOriginal) Assert.That(world.Construction.Supplies.Single(s => s.Id == "original").Inventory.Count("crate"), Is.EqualTo(4));
        }

        [Test]
        public static void DesignatedRockIsWorkedIntoLooseStoneAndPhysicallyStored()
        {
            var world = World(); var ground = world.Construction.Ground;
            var store = Store(world, "store", 10, 8);
            var resident = Hauler(world, 2, 5);
            Assert.That(ground.TryAddNode(At(3), "stone", 5), Is.True);
            Assert.That(ground.TryOrderHarvest(At(3), 3), Is.True);
            Assert.That(ground.TryOrderHarvest(At(3), 3), Is.False);
            world.Tick(.5, Ambient);
            Assert.That(ground.TryGetNode(At(3), out var rock), Is.True);
            Assert.That(rock.Units, Is.EqualTo(5)); Assert.That(ground.Piles, Is.Empty);
            Until(world, () => ground.TryGetPile(At(3), "stone", out _), "A completed unit of harvesting must create a loose pile.");
            Assert.That(rock.Units, Is.EqualTo(4)); Assert.That(rock.OrderedUnits, Is.EqualTo(2));
            Assert.That(store.Inventory.Total, Is.Zero);
            Until(world, () => resident.Bag.Count("stone") == 3, "Finished harvest must enter the resident's bag.");
            Until(world, () => store.Inventory.Count("stone") == 3, "Stone must reach storage.");
            Assert.That(rock.Units, Is.EqualTo(2)); Assert.That(rock.OrderedUnits, Is.Zero);
            Assert.That(ground.TryOrderHarvest(At(3), 2), Is.True);
            Until(world, () => store.Inventory.Count("stone") == 5, "Remaining finite stone must be harvested and hauled.");
            Assert.That(ground.Nodes, Is.Empty); Assert.That(ground.Piles, Is.Empty); Assert.That(resident.Bag.Total, Is.Zero);
        }
    }
}
