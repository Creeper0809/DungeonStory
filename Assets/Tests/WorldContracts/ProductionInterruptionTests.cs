using System.Linq;
using DungeonStory.World.Content;
using DungeonStory.World.Inventory;
using DungeonStory.World.Residents;
using DungeonStory.World.Spatial;
using UnityEditor;
using UnityEngine;
using DungeonStory.World.Environment;
using DungeonStory.World.Industry;
using DungeonStory.World.Persistence;
using DungeonStory.World.Runtime;
using NUnit.Framework;
using static DungeonStory.Tests.WorldContracts.ProductionOrderTests;

namespace DungeonStory.Tests.WorldContracts
{
    public static class ProductionInterruptionTests
    {
        private const string Kiln = "kiln", Generator = "generator", Buffet = "buffet";
        private const string Stone = MixedProductionOrderTests.StoneProduct;
        private const string Food = "survival:preserved_food", Water = "drinking-water";
        private static readonly EnvironmentStepInputs Ambient = new(20, 70);

        [Test]
        public static void ProducerCrossesOpenDoorToTheStationsRoomBeforeCompletingWork()
        {
            const string folder = "Assets/Settings/World/SandboxContent/";
            const string person = "door-producer", smith = "door-smith";
            var catalog = Object.Instantiate(AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>(folder + "WorldCatalog.asset"));
            var routine = Object.Instantiate(AssetDatabase.LoadAssetAtPath<ResidentRoutineSO>(folder + "Daily resident routine.asset"));
            try
            {
                using (var edit = new SerializedObject(routine))
                {
                    ResidentNeedTests.HoldNeedsAtFraction(edit);
                    edit.FindProperty("workSeconds").floatValue = 120;
                    edit.FindProperty("freeSeconds").floatValue = 0;
                    edit.ApplyModifiedPropertiesWithoutUndo();
                }
                using (var edit = new SerializedObject(catalog))
                {
                    edit.FindProperty("residentRoutine").objectReferenceValue = routine;
                    edit.ApplyModifiedPropertiesWithoutUndo();
                }
                var world = catalog.CreateWorld(24, 1, new CellData(TerrainKind.Ground, CellArea.Interior));
                var origin = new CellCoord(19, 0);
                var outside = new CellCoord(20, 0);
                Assert.That(world.TryChangeBoundary(new BoundaryCoord(20, 0, BoundaryAxis.Vertical),
                    new CellBoundary(BoundaryKind.OpenDoor), out _, out var failure), Is.True, failure.ToString());
                Assert.That(world.Facilities.TryPlaceForSetup(smith, "blacksmith-workbench", origin, 0, out var reason), Is.True, reason);
                Assert.That(world.Rooms.AreInSameRoom(origin, outside), Is.False);
                Assert.That(world.Construction.Workforce.TryAdd(person, outside, 4), Is.True);
                Assert.That(world.Residents.TryEnroll(person), Is.True);
                Assert.That(world.Residents.TrySetWorkPriority(person, ResidentWorkKinds.Production, 1), Is.True);
                Deposit(world, smith, "ingot", 2);
                Deposit(world, smith, "wood", 1);
                Assert.That(world.Facilities.TryQueueProduction(smith, "outfitting:longsword", 1), Is.True);
                bool observedProducing = false;
                for (int i = 0; i < 250 && world.Facilities.ReadProductionQueue(smith).Count > 0; i++)
                {
                    world.Tick(.1, Ambient);
                    Assert.That(world.Residents.TryRead(person, out var resident), Is.True);
                    if (resident.TargetId != smith || resident.Action != "Producing") continue;
                    observedProducing = true;
                    Assert.That(world.Construction.Workforce.TryReadWorker(person, out var worker), Is.True);
                    Assert.That(world.Rooms.AreInSameRoom(origin, worker.Cell), Is.True);
                    Assert.That(worker.Cell, Is.EqualTo(new CellCoord(18, 0)));
                }
                Assert.That(observedProducing, Is.True, "The producer must cross the open door to a same-room interaction position.");
                var products = new System.Collections.Generic.List<ItemInstanceView>();
                world.IndividualItems.Collect(IndividualContainerKey.Facility(smith), products);
                Assert.That(products.Count(item => item.Item == "equipment-item:weapon:longsword"), Is.EqualTo(1));
                Assert.That(world.Facilities.ReadProductionQueue(smith), Is.Empty);
                Assert.That(Facility(world, smith).Inventory.Count("ingot"), Is.Zero);
                Assert.That(Facility(world, smith).Inventory.Count("wood"), Is.Zero);
            }
            finally
            {
                Object.DestroyImmediate(routine);
                Object.DestroyImmediate(catalog);
            }
        }

        [Test]
        public static void FuelOutagePreservesTheActiveKilnBatchUntilRefuelled()
        {
            var world = CreateKiln();
            Assert.That(world.Facilities.TryQueueProduction(Kiln, MixedProductionOrderTests.StoneRecipe, 4), Is.True);
            double progress = ReachOutage(world);
            Deposit(world, Generator, "wood", 1);
            ResumeKiln(world, progress);
        }

        public static GridWorld CreateKiln()
        {
            var world = WorkingWorld();
            Place(world, Generator, "wood-generator", 7);
            Place(world, Kiln, "smelting-kiln", 8);
            Deposit(world, Generator, "wood", 1); // Five seconds of power for two four-second batches.
            Deposit(world, Kiln, "stone", 4);
            Deposit(world, Kiln, "wood", 2);
            return world;
        }

        public static double ReachOutage(GridWorld world)
        {
            Until(world, () => Order(world).Completed == 2 && Facility(world, Kiln).PowerFraction == 0,
                "Fuel must run out during the second stone batch.");
            double progress = Facility(world, Kiln).Progress;
            Assert.That(progress, Is.GreaterThan(0).And.LessThan(1));
            CheckPausedBatch();
            world.Tick(5, Ambient);
            CheckPausedBatch();
            return progress;

            void CheckPausedBatch()
            {
                var kiln = Facility(world, Kiln);
                var order = Order(world);
                Assert.That(kiln.PowerFraction, Is.Zero);
                Assert.That(kiln.Progress, Is.EqualTo(progress));
                Assert.That(order.Product, Is.EqualTo(Stone));
                Assert.That(order.Target, Is.EqualTo(4));
                Assert.That(order.Completed, Is.EqualTo(2));
                Assert.That(order.InProgress, Is.EqualTo(2));
                Assert.That(kiln.Inventory.Count(Stone), Is.EqualTo(2));
                Assert.That(kiln.Inventory.Count("stone"), Is.EqualTo(2));
                Assert.That(kiln.Inventory.Available("stone"), Is.Zero);
                Assert.That(kiln.Inventory.Count("wood"), Is.EqualTo(1));
                Assert.That(kiln.Inventory.Available("wood"), Is.Zero);
            }
        }

        public static void ResumeKiln(GridWorld world, double progress)
        {
            world.Tick(.1, Ambient);
            var kiln = Facility(world, Kiln);
            Assert.That(kiln.PowerFraction, Is.EqualTo(1));
            Assert.That(kiln.Progress, Is.EqualTo(progress + .1 / 4).Within(1e-6));
            Until(world, () => Order(world).QueuedOrders == 0, "The refuelled kiln must finish the interrupted batch.");
            var stock = Facility(world, Kiln).Inventory;
            Assert.That(stock.Count("stone"), Is.Zero);
            Assert.That(stock.Count("wood"), Is.Zero);
            Assert.That(stock.Available(Stone), Is.EqualTo(4));
            Assert.That(stock.Total, Is.EqualTo(4));
            Assert.That(world.Residents.GetRecentActivity(ResidentNeedTests.Person).Any(row =>
                row.Description.Contains(Kiln + " / " + Stone)), Is.False);
        }

        [Test]
        public static void LoweringBuffetTargetKeepsOrReleasesOnlyTheActiveServing()
        {
            var world = CreateUnattendedBuffet();
            ChangeTarget(1, 4);
            double elapsed = ReachActiveServing(world, 4);
            ChangeTarget(1, 2);
            AssertRetainedServing(world, elapsed);
            ChangeTarget(0, 1);
            AssertReleasedServing(world, 1, false);
            ChangeTarget(1, 2);
            ReachActiveServing(world, 2);
            Assert.That(world.Shops.TryCancelBuffetPlan(Buffet), Is.True);
            AssertReleasedServing(world, 2, true);

            void ChangeTarget(int start, int target) =>
                Assert.That(world.Shops.TrySetBuffetPlan(Buffet, BuffetPlanTests.Menu, start, target), Is.True);
        }

        public static double ReachActiveServing(GridWorld world, int target)
        {
            Until(world, () =>
            {
                var plan = ReadBuffet(world);
                return plan.Ready == 1 && plan.InProgress == 1;
            }, "An unattended buffet must reserve the serving following its first finished meal.");
            AssertServing(world, target, true, false);
            var elapsed = PrepSeconds(world);
            Assert.That(elapsed, Is.GreaterThan(0));
            return elapsed;
        }

        public static void AssertRetainedServing(GridWorld world, double elapsed)
        {
            AssertServing(world, 2, true, false);
            Assert.That(PrepSeconds(world), Is.EqualTo(elapsed));
            var resumed = Reload(world);
            Until(resumed, () => ReadBuffet(resumed).Ready == 2, "The kept reservation must finish exactly one serving.");
            FinishUnattendedBuffet(resumed);
        }

        public static void AssertReleasedServing(GridWorld world, int target, bool paused)
        {
            AssertServing(world, target, false, paused);
            Assert.That(PrepSeconds(world), Is.Zero);
            world.Tick(4, Ambient);
            AssertServing(world, target, false, paused);
        }

        private static void AssertServing(GridWorld world, int target, bool active, bool paused)
        {
            var plan = ReadBuffet(world);
            Assert.That(plan.Target, Is.EqualTo(target));
            Assert.That(plan.Selected, Is.True);
            Assert.That(plan.Paused, Is.EqualTo(paused));
            Assert.That(plan.Ready, Is.EqualTo(1));
            Assert.That(plan.InProgress, Is.EqualTo(active ? 1 : 0));
            Assert.That(plan.Remaining, Is.EqualTo(paused ? 0 : target - 1 - (active ? 1 : 0)));
            var stock = Facility(world, Buffet).Inventory;
            Assert.That(stock.Count("stew"), Is.EqualTo(1));
            foreach (var ingredient in new[] { Food, Water })
            {
                Assert.That(stock.Count(ingredient), Is.EqualTo(2));
                Assert.That(stock.Available(ingredient), Is.EqualTo(active ? 1 : 2));
            }
            Assert.That(world.Residents.GetRecentActivity(ResidentNeedTests.Person).Any(row =>
                row.Description.Contains("주방 / stew")), Is.False);
        }

        private static BuffetPlanSnapshot ReadBuffet(GridWorld world)
        {
            Assert.That(world.Shops.TryReadBuffetPlan(Buffet, BuffetPlanTests.Menu, out var plan), Is.True);
            return plan;
        }

        private static double PrepSeconds(GridWorld world) =>
            GridWorldPersistence.CaptureForSceneReload(world).shops.kitchens.Single(row => row.kitchen == Buffet).batchSeconds;
    }
}
