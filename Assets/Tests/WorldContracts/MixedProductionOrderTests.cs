using System.Linq;
using DungeonStory.World.Environment;
using DungeonStory.World.Persistence;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;
using NUnit.Framework;
using static DungeonStory.Tests.WorldContracts.ProductionOrderTests;

namespace DungeonStory.Tests.WorldContracts
{
    public static class MixedProductionOrderTests
    {
        public const string Ingot = "ingot", StoneRecipe = "kiln-dressed-stone", StoneProduct = "dressed-stone";
        private const string Kiln = "kiln", Person = ResidentNeedTests.Person;
        private static readonly EnvironmentStepInputs Ambient = new(20, 70);

        [Test]
        public static void MissingInputsDoNotBlockReadyRequests()
        {
            var world=CreateScene();
            Assert.That(world.Facilities.TryWithdrawItem(Kiln,"ore",4),Is.True);
            Assert.That(world.Facilities.TryQueueProduction(Kiln,Ingot,1),Is.True);
            Assert.That(world.Facilities.TryQueueProduction(Kiln,StoneRecipe,2),Is.True);
            Until(world, () => Order(world).RecipeKey == StoneRecipe && Facility(world, Kiln).Progress > 0,
                "A resident must begin the ready lower request while the first recipe lacks ore.");
            var running = world.Facilities.ReadProductionQueue(Kiln);
            Assert.That(running.Select(row => row.RecipeKey), Is.EqualTo(new[] { Ingot, StoneRecipe }));
            Assert.That(running[0].IsCurrent, Is.False);
            Assert.That(running[1].IsCurrent, Is.True);
            Until(world,()=>Facility(world,Kiln).Inventory.Count(StoneProduct)==2,"Ready stone request must bypass missing ore.");
            Assert.That(world.Facilities.ReadProductionQueue(Kiln).Single().RecipeKey,Is.EqualTo(Ingot));
            world=Reload(world);
            Assert.That(world.Facilities.TryDepositItem(Kiln,"ore",2),Is.True);
            Until(world,()=>Order(world).QueuedOrders==0,"Skipped order must resume after restocking.");
            Assert.That(Facility(world,Kiln).Inventory.Count(Ingot),Is.EqualTo(1));
            Assert.That(Records(world,Ingot),Is.EqualTo(1));
            Assert.That(Records(world,StoneProduct),Is.EqualTo(1));
        }

        [Test]
        public static void AutomaticWorkpieceWaitsForManualRequestThenResumes()
        {
            var world=CreateScene();
            Assert.That(world.Facilities.TrySetProductionPlan(Kiln,Ingot,0,1,DungeonStory.World.Production.ProductionStockScope.Facility),Is.True);
            Until(world,()=>Facility(world,Kiln).Progress>.3,"Automatic batch starts.");
            double retained=Facility(world,Kiln).Progress;
            Assert.That(world.Facilities.TryQueueProduction(Kiln,StoneRecipe,2),Is.True);
            Assert.That(world.Facilities.TryPrioritizeProduction(Kiln,world.Facilities.ReadProductionQueue(Kiln)[0].OrderId),Is.True);
            world=Reload(world);
            var checkpoint=GridWorldPersistence.CaptureForSceneReload(world).industry.facilities.Single(f=>f.id==Kiln);
            Assert.That(checkpoint.production.plans.Single(p=>p.recipe==Ingot).progress,Is.EqualTo(retained).Within(1e-6));
            Until(world,()=>Facility(world,Kiln).Inventory.Count(StoneProduct)==2,"Manual request finishes first.");
            Assert.That(Facility(world,Kiln).Inventory.Count(Ingot),Is.Zero);
            Until(world,()=>Facility(world,Kiln).Inventory.Count(Ingot)==1,"Stored automatic batch resumes with its reservation.");
            Assert.That(Records(world,Ingot),Is.EqualTo(1));
            Assert.That(Records(world,StoneProduct),Is.EqualTo(1));
        }

        [TestCase(false)]
        [TestCase(true)]
        public static void RestoredMixedQueueUsesEachRecipe(bool cancelHead)
        {
            var world = CreateScene();
            Assert.That(world.Facilities.TryQueueProduction(Kiln, Ingot, 2), Is.True);
            Assert.That(world.Facilities.TryQueueProduction(Kiln, StoneRecipe, 4), Is.True);
            ReachPartialHead(world);
            world = Reload(world);
            AssertPartialHead(world);
            if (cancelHead) Assert.That(world.Facilities.TryCancelProduction(Kiln), Is.True);
            ReachStoneBatch(world, cancelHead);
            FinishStoneOrder(ReloadStoneBatch(world, cancelHead), cancelHead);
        }

        public static GridWorld CreateScene()
        {
            var world = WorkingWorld();
            Place(world, "generator", "wood-generator", 5);
            Place(world, Kiln, "staffed-smelting-kiln", 8);
            Deposit(world, "generator", "wood", 6);
            Deposit(world, Kiln, "ore", 4);
            Deposit(world, Kiln, "stone", 4);
            Deposit(world, Kiln, "wood", 4);
            Assert.That(world.Residents.TrySetWorkPriority(Person, ResidentWorkKinds.Production, 1), Is.True);
            var options = Facility(world, Kiln).Definition.ProductionOptions;
            Assert.That(options.Count, Is.GreaterThanOrEqualTo(2));
            Assert.That(options[0].Key, Is.EqualTo(Ingot));
            Assert.That(options[0].UnitsPerBatch, Is.EqualTo(1));
            Assert.That(options[0].Seconds, Is.EqualTo(2));
            var stoneRecipe = options.Single(r => r.Key == StoneRecipe);
            Assert.That(stoneRecipe.UnitsPerBatch, Is.EqualTo(2));
            Assert.That(stoneRecipe.Seconds, Is.EqualTo(4));
            Assert.That(stoneRecipe.AcceptsTarget(0), Is.False);
            Assert.That(stoneRecipe.AcceptsTarget(3), Is.False);
            Assert.That(stoneRecipe.AcceptsTarget(4), Is.True);
            Assert.That(world.Facilities.TryQueueProduction(Kiln, "missing-recipe", 2), Is.False);
            Assert.That(world.Facilities.TryQueueProduction(Kiln, StoneRecipe, 3), Is.False);
            Assert.That(world.Facilities.ReadProductionQueue(Kiln), Is.Empty);
            return world;
        }

        public static void ReachPartialHead(GridWorld world)
        {
            Until(world, () => Order(world).Completed == 1 && Facility(world, Kiln).Progress > 0,
                "The first ingot must be in stock while the second batch is underway.");
            AssertPartialHead(world);
            AssertProgressStep(world, 2);
            var damaged = ResidentNeedTests.Save(world);
            var kiln = damaged.industry.facilities.Single(row => row.id == Kiln);
            kiln.production.orders[1].recipe = "missing-recipe";
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(damaged, world, out var invalid, out var reason), Is.False);
            Assert.That(invalid, Is.Null);
            Assert.That(reason, Does.Contain("missing-recipe").And.Contain(Kiln));
            AssertPartialHead(world);
            Assert.That(Facility(world, Kiln).Progress, Is.EqualTo(kiln.progress).Within(1e-6));
        }

        public static void AssertPartialHead(GridWorld world)
        {
            var queue = world.Facilities.ReadProductionQueue(Kiln);
            Assert.That(queue.Select(entry => entry.RecipeKey), Is.EqualTo(new[] { Ingot, StoneRecipe }));
            Assert.That(queue.Select(entry => entry.Product), Is.EqualTo(new[] { Ingot, StoneProduct }));
            Assert.That(queue.Select(entry => entry.Target), Is.EqualTo(new[] { 2, 4 }));
            var order = Order(world);
            Assert.That(order.Product, Is.EqualTo(Ingot));
            Assert.That(order.Completed, Is.EqualTo(1));
            Assert.That(order.InProgress, Is.EqualTo(1));
            Assert.That(Facility(world, Kiln).Progress, Is.GreaterThan(0));
            var stock = Facility(world, Kiln).Inventory;
            Assert.That(stock.Count(Ingot), Is.EqualTo(1));
            Assert.That(stock.Count("slag"), Is.EqualTo(1));
            Assert.That(stock.Count("ore"), Is.EqualTo(2));
            Assert.That(stock.Available("ore"), Is.Zero);
            Assert.That(stock.Count("wood"), Is.EqualTo(3));
            Assert.That(stock.Available("wood"), Is.EqualTo(2));
            Assert.That(stock.Available("stone"), Is.EqualTo(4));
            Assert.That(stock.Count(StoneProduct), Is.Zero);
            Assert.That(Records(world, Ingot), Is.EqualTo(1));
            Assert.That(Records(world, StoneProduct), Is.Zero);
        }

        public static void ReachStoneBatch(GridWorld world, bool cancelled)
        {
            if (cancelled)
            {
                var released = Facility(world, Kiln).Inventory;
                Assert.That(released.Available("ore"), Is.EqualTo(2));
                Assert.That(released.Available("wood"), Is.EqualTo(3));
                Assert.That(Order(world).Product, Is.EqualTo(StoneProduct));
                Assert.That(Order(world).Completed, Is.Zero);
                Assert.That(Order(world).InProgress, Is.Zero);
                Assert.That(Facility(world, Kiln).Progress, Is.Zero);
            }
            Until(world, () => Order(world).Product == StoneProduct && Facility(world, Kiln).Progress > 0,
                "The resident must begin the queued stone recipe.");
            AssertStoneReservation(world, cancelled);
            AssertProgressStep(world, 4);
        }

        public static GridWorld ReloadStoneBatch(GridWorld world, bool cancelled)
        {
            var loaded = Reload(world);
            AssertStoneReservation(loaded, cancelled);
            Assert.That(Facility(loaded, Kiln).Progress, Is.EqualTo(Facility(world, Kiln).Progress).Within(1e-6));
            return loaded;
        }

        public static void FinishStoneOrder(GridWorld world, bool cancelled)
        {
            int ingots = cancelled ? 1 : 2;
            Until(world, () => Order(world).QueuedOrders == 0, "Both stone batches must finish in the displayed world.");
            var stock = Facility(world, Kiln).Inventory;
            Assert.That(stock.Count(Ingot), Is.EqualTo(ingots));
            Assert.That(stock.Count("slag"), Is.EqualTo(ingots));
            Assert.That(stock.Count("ore"), Is.EqualTo(4 - ingots * 2));
            Assert.That(stock.Available("ore"), Is.EqualTo(stock.Count("ore")));
            Assert.That(stock.Count("wood"), Is.EqualTo(4 - ingots - 2));
            Assert.That(stock.Available("wood"), Is.EqualTo(stock.Count("wood")));
            Assert.That(stock.Count("stone"), Is.Zero);
            Assert.That(stock.Available(StoneProduct), Is.EqualTo(4));
            Assert.That(Records(world, Ingot), Is.EqualTo(ingots));
            Assert.That(Records(world, StoneProduct), Is.EqualTo(2));
        }

        private static void AssertStoneReservation(GridWorld world, bool cancelled)
        {
            int ingots = cancelled ? 1 : 2;
            var queue = world.Facilities.ReadProductionQueue(Kiln);
            Assert.That(queue.Count, Is.EqualTo(1));
            Assert.That(queue[0].RecipeKey, Is.EqualTo(StoneRecipe));
            Assert.That(queue[0].Target, Is.EqualTo(4));
            var order = Order(world);
            Assert.That(order.Product, Is.EqualTo(StoneProduct));
            Assert.That(order.InProgress, Is.EqualTo(2));
            Assert.That(order.Remaining, Is.EqualTo(2));
            var stock = Facility(world, Kiln).Inventory;
            Assert.That(stock.Count("stone"), Is.EqualTo(4));
            Assert.That(stock.Available("stone"), Is.EqualTo(2));
            Assert.That(stock.Available("ore"), Is.EqualTo(4 - 2 * ingots));
            Assert.That(stock.Count("wood"), Is.EqualTo(4 - ingots));
            Assert.That(stock.Available("wood"), Is.EqualTo(3 - ingots));
            Assert.That(stock.Count(StoneProduct), Is.Zero);
            Assert.That(Records(world, Ingot), Is.EqualTo(ingots));
            Assert.That(Records(world, StoneProduct), Is.Zero);
        }

        private static void AssertProgressStep(GridWorld world, int seconds)
        {
            var previous = Facility(world, Kiln);
            Assert.That(previous.PowerFraction, Is.EqualTo(1));
            world.Tick(.1, Ambient);
            Assert.That(Facility(world, Kiln).Progress - previous.Progress, Is.EqualTo(.1 / seconds).Within(1e-6));
        }

        private static int Records(GridWorld world, string product) => world.Residents.GetRecentActivity(Person)
            .Where(row => row.KindId == "journal:facility-use" && row.Description.Contains(Kiln + " / " + product))
            .Sum(row => row.Count);
    }
}
