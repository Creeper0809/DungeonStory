using DungeonStory.World.Inventory;
using System.Linq;
using DungeonStory.World.Environment;
using DungeonStory.World.Industry;
using DungeonStory.World.Persistence;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;

namespace DungeonStory.Tests.WorldContracts
{
    public static class BuffetPlanTests
    {
        public const string Counter = "east-buffet", Menu = "buffet-stew";
        private const string Other = "west-buffet", OtherMenu = "buffet-ration-plate";
        private const string Food = "survival:preserved_food", Water = "drinking-water";
        private const string Stew = "stew", Plate = "ration-plate", Relief = "relief-cook";
        private static readonly EnvironmentStepInputs Ambient = new(20, 70);

        [Test]
        public static void TwoCooksStopAtTheSelectedCountersTargetAfterReload()
        {
            var world = CreateScene();
            Assert.That(world.Shops.TrySetBuffetPlan(Counter, Menu, 3, 10), Is.True);
            AdvanceToLastDish(world);
            var restored = ReloadLastDish(world);
            FillAndCheck(restored);
        }

        [TestCase(false)]
        [TestCase(true)]
        public static void InterruptedCookingPreservesItsBatchAcrossJsonReload(bool cancel)
        {
            var world = CreateScene();
            Assert.That(world.Residents.TrySetWorkPriority(Relief, ResidentWorkKinds.Cooking, 0), Is.True);
            Assert.That(world.Facilities.TryWithdrawItem(Counter, Stew, 4), Is.True);
            Assert.That(world.Shops.TrySetBuffetPlan(Counter, Menu, 0, 1), Is.True);
            double Progress() => GridWorldPersistence.CaptureForSceneReload(world).shops.kitchens
                .Single(row => row.kitchen == Counter).batchSeconds;
            ProductionOrderTests.Until(world, () => Progress() > 0, "The first cook must start a real reserved batch.");
            Assert.That(world.Shops.TryReadCook(Counter, out var first), Is.True);
            Assert.That(first, Is.EqualTo(ResidentNeedTests.Person));
            double retained = Progress();
            Assert.That(world.CharacterOrderCommands.TrySetDrafted(first, true, out var reason), Is.True, reason);
            ProductionOrderTests.Until(world, () => !world.Shops.TryReadCook(Counter, out _),
                "Drafting releases the ordinary station claim.");
            Assert.That(Progress(), Is.GreaterThanOrEqualTo(retained));
            retained = Progress();
            Assert.That(CookingRecords(world, Stew), Is.Zero);
            AssertReservedBatch(world);
            world = ProductionOrderTests.Reload(world); // Reload includes a JSON round trip.
            Assert.That(Progress(), Is.EqualTo(retained).Within(1e-6));
            AssertReservedBatch(world);
            for (int i = 0; i < 10; i++) world.Tick(.1, Ambient);
            Assert.That(Progress(), Is.EqualTo(retained).Within(1e-6), "An unattended resident kitchen must retain its work.");
            if (cancel)
            {
                Assert.That(world.Shops.TryCancelBuffetPlan(Counter), Is.True);
                Assert.That(world.Shops.TryCancelBuffetPlan(Counter), Is.False);
                world = ProductionOrderTests.Reload(world);
                Assert.That(Plan(world, Counter, Menu).InProgress, Is.Zero);
                foreach (string item in new[] { Food, Water })
                {
                    Assert.That(Stock(world, Counter).Count(item), Is.EqualTo(9));
                    Assert.That(Stock(world, Counter).Available(item), Is.EqualTo(9));
                }
                Assert.That(Stock(world, Counter).Count(Stew), Is.Zero);
                Assert.That(CookingRecords(world, Stew), Is.Zero);
                return;
            }
            Assert.That(world.Residents.TrySetWorkPriority(Relief, ResidentWorkKinds.Cooking, 1), Is.True);
            ProductionOrderTests.Until(world, () => world.Shops.TryReadCook(Counter, out var cook) && cook == Relief,
                "Another eligible resident must inherit the retained batch.");
            Assert.That(Progress(), Is.GreaterThanOrEqualTo(retained));
            AssertReservedBatch(world);
            ProductionOrderTests.Until(world, () => Plan(world, Counter, Menu).Ready == 1,
                "The replacement cook must finish the original batch.");
            Assert.That(Plan(world, Counter, Menu).InProgress, Is.Zero);
            foreach (string item in new[] { Food, Water })
            {
                Assert.That(Stock(world, Counter).Count(item), Is.EqualTo(8));
                Assert.That(Stock(world, Counter).Available(item), Is.EqualTo(8));
            }
            Assert.That(CookingRecords(world, Stew), Is.EqualTo(1));
            Assert.That(world.Residents.GetRecentActivity(first).Any(row => row.Description.Contains("주방 / " + Stew)), Is.False);
        }

        private static void AssertReservedBatch(GridWorld world)
        {
            Assert.That(Plan(world, Counter, Menu).InProgress, Is.EqualTo(1));
            foreach (string item in new[] { Food, Water })
            {
                Assert.That(Stock(world, Counter).Count(item), Is.EqualTo(9));
                Assert.That(Stock(world, Counter).Available(item), Is.EqualTo(8), "Retained ingredients must be reserved once.");
            }
        }

        public static GridWorld CreateScene()
        {
            var world = ResidentNeedTests.World(routine =>
            {
                ResidentNeedTests.HoldNeedsAtFraction(routine);
                routine.FindProperty("workSeconds").floatValue = 120;
                routine.FindProperty("freeSeconds").floatValue = 0;
            },height:3);
            Assert.That(world.Construction.Workforce.TryAdd(Relief, new CellCoord(6, 0), 4), Is.True);
            Assert.That(world.Residents.TryEnroll(Relief), Is.True);
            foreach (var person in new[] { ResidentNeedTests.Person, Relief })
                Assert.That(world.Residents.TrySetWorkPriority(person, ResidentWorkKinds.Cooking, 1), Is.True);

            foreach (var (id, x) in new[] { (Counter, 8), (Other, 15) })
            {
                Assert.That(world.Facilities.TryPlaceForSetup(id, "buffet-counter", new CellCoord(x, 0), 0, out var error), Is.True, error);
                Assert.That(world.Shops.TrySetMenuPrice(id, Menu, 7), Is.True);
                Assert.That(world.Shops.TrySetMenuPrice(id, OtherMenu, 3), Is.True);
            }
            // Start with a different recipe so applying the stew choice has an observable effect.
            Assert.That(world.Shops.TrySetBuffetPlan(Counter, OtherMenu, 0, 2), Is.True);
            Assert.That(world.Shops.TrySetBuffetPlan(Other, OtherMenu, 1, 2), Is.True);
            Deposit(world, Counter, Stew, 4);
            Deposit(world, Counter, Food, 9);
            Deposit(world, Counter, Water, 9);
            Deposit(world, Other, Plate, 2);
            Deposit(world, Other, Food, 2);
            Deposit(world, Other, Water, 2);
            return world;
        }

        public static void AdvanceToLastDish(GridWorld world)
        {
            AssertPlan(world, 4, 0);
            Assert.That(world.Shops.TrySetBuffetPlan(Counter, Menu, -1, 10), Is.False);
            Assert.That(world.Shops.TrySetBuffetPlan(Counter, Menu, 11, 10), Is.False);
            Assert.That(world.Shops.TrySetBuffetPlan(Counter, Menu, 3, Stock(world, Counter).Capacity + 1), Is.False);
            for (int i = 0; i < 65; i++)
            {
                world.Tick(.1, Ambient);
                AssertPlan(world, 4, 0);
            }
            Assert.That(CookingRecords(world, Stew), Is.Zero);
            Assert.That(Stock(world, Counter).Available(Food), Is.EqualTo(9));
            Assert.That(Stock(world, Counter).Available(Water), Is.EqualTo(9));

            Assert.That(world.Shops.TryAdmitDiner(new CellCoord(9, 0), 7, Counter, Menu), Is.True);
            bool startedAtThree = false;
            for (int i = 0; i < 800; i++)
            {
                world.Tick(.1, Ambient);
                var plan = Plan(world, Counter, Menu);
                Assert.That(plan.Ready + plan.InProgress, Is.LessThanOrEqualTo(10));
                Assert.That(plan.InProgress, Is.InRange(0, 1));
                if (plan.Ready == 3 && plan.InProgress == 1) startedAtThree = true;
                if (plan.Ready != 9 || plan.InProgress != 1) continue;
                // Capture after cooking has actually begun, while the final ingredients are still reserved.
                var save = GridWorldPersistence.CaptureForSceneReload(world);
                if (save.shops.kitchens.Single(row => row.kitchen == Counter).batchSeconds <= 0) continue;
                Assert.That(startedAtThree, Is.True);
                Assert.That(world.Shops.CompletedSales, Is.EqualTo(1));
                Assert.That(world.Shops.Revenue, Is.EqualTo(7));
                AssertLastDish(world);
                return;
            }
            Assert.Fail("Two available cooks did not reach nine ready servings and one active stew.");
        }

        public static GridWorld ReloadLastDish(GridWorld world)
        {
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(ResidentNeedTests.Save(world), world,
                out var loaded, out var reason), Is.True, reason);
            AssertLastDish(loaded);
            return loaded;
        }

        public static void FillAndCheck(GridWorld world)
        {
            for (int i = 0; i < 200 && Plan(world, Counter, Menu).Ready < 10; i++) world.Tick(.1, Ambient);
            for (int i = 0; i < 65; i++)
            {
                AssertPlan(world, 10, 0);
                world.Tick(.1, Ambient);
            }
            AssertPlan(world, 10, 0);
            var stock = Stock(world, Counter);
            Assert.That(stock.Count(Stew), Is.EqualTo(10));
            Assert.That(stock.Count(Food), Is.EqualTo(2));
            Assert.That(stock.Available(Food), Is.EqualTo(2));
            Assert.That(stock.Count(Water), Is.EqualTo(2));
            Assert.That(stock.Available(Water), Is.EqualTo(2));
            Assert.That(CookingRecords(world, Stew), Is.EqualTo(7));
            Assert.That(world.Shops.TotalExited, Is.EqualTo(1));
            AssertIndependentCounter(world);
        }

        private static void AssertLastDish(GridWorld world)
        {
            AssertPlan(world, 9, 1);
            Assert.That(CookingRecords(world, Stew), Is.EqualTo(6));
            var stock = Stock(world, Counter);
            Assert.That(stock.Count(Stew), Is.EqualTo(9));
            foreach (var ingredient in new[] { Food, Water })
            {
                Assert.That(stock.Count(ingredient), Is.EqualTo(3));
                Assert.That(stock.Available(ingredient), Is.EqualTo(2));
            }
            AssertIndependentCounter(world);
        }

        private static void AssertIndependentCounter(GridWorld world)
        {
            var second = Plan(world, Other, OtherMenu);
            Assert.That(second.Selected, Is.True);
            Assert.That(second.Start, Is.EqualTo(1));
            Assert.That(second.Target, Is.EqualTo(2));
            Assert.That(second.Ready, Is.EqualTo(2));
            Assert.That(second.InProgress, Is.Zero);
            Assert.That(Plan(world, Other, Menu).Selected, Is.False);
            Assert.That(Stock(world, Other).Total, Is.EqualTo(6));
            Assert.That(Stock(world, Other).Available(Food), Is.EqualTo(2));
            Assert.That(Stock(world, Other).Available(Water), Is.EqualTo(2));
            Assert.That(Stock(world, Counter).Count(Plate), Is.Zero);
            Assert.That(CookingRecords(world, Plate), Is.Zero);
        }

        private static void AssertPlan(GridWorld world, int ready, int active)
        {
            var plan = Plan(world, Counter, Menu);
            Assert.That(plan.Selected, Is.True);
            Assert.That(plan.Start, Is.EqualTo(3));
            Assert.That(plan.Target, Is.EqualTo(10));
            Assert.That(plan.Ready, Is.EqualTo(ready));
            Assert.That(plan.InProgress, Is.EqualTo(active));
        }

        private static BuffetPlanSnapshot Plan(GridWorld world, string counter, string menu)
        {
            Assert.That(world.Shops.TryReadBuffetPlan(counter, menu, out var plan), Is.True, counter + " / " + menu);
            return plan;
        }

        private static int CookingRecords(GridWorld world, string dish) =>
            new[] { ResidentNeedTests.Person, Relief }.SelectMany(world.Residents.GetRecentActivity)
                .Where(row => row.Description.Contains("주방 / " + dish)).Sum(row => row.Count);

        private static InventorySnapshot Stock(GridWorld world, string counter)
        {
            Assert.That(world.Facilities.TryGetSnapshot(counter, out var facility), Is.True, counter);
            return facility.Inventory;
        }

        private static void Deposit(GridWorld world, string id, string item, int count) =>
            Assert.That(world.Facilities.TryDepositItem(id, item, count), Is.True, id + " / " + item);
    }
}
