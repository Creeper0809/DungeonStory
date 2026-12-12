using System;
using System.Linq;
using DungeonStory.World.Environment;
using DungeonStory.World.Industry;
using DungeonStory.World.Navigation;
using DungeonStory.World.Persistence;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;

namespace DungeonStory.Tests.WorldContracts
{
    public static class ResidentRestaurantTests
    {
        public const string Diner = "hungry-resident";
        private const string Counter = "serving-counter", BuffetMenu = "buffet-stew";
        private static readonly CellCoord CounterCell = new CellCoord(8, 0);
        private const string Cook = ResidentNeedTests.Person, Kitchen = "kitchen", Table = "table";
        private const string Food = "survival:preserved_food", Water = "drinking-water", Stew = "stew";
        private const double InitialSatiety = .15;
        private static readonly EnvironmentStepInputs Ambient = new EnvironmentStepInputs(20, 70);

        public static void Verify()
        {
            ResidentWaitsForTheCookAndFinishesAFreeMealAfterReload();
            StockedTableFeedsTheResidentBeforeTheRestaurant();
            EvacuationReleasesAnUncookedResidentOrder();
            BuffetFillsToTargetAndReleasesTheCookForConstruction();
            BuffetGuestAndResidentSharePreparedPortionsAcrossReload();
            BuffetEvacuationReleasesAnUncollectedPortion();
        }

        [Test]
        public static void ResidentChoosesShortestAccessibleTableRoute()
        {
            const string shortcutTable = "east-table";
            var world = Restaurant();
            Assert.That(world.Facilities.TryPlaceForSetup(shortcutTable, "table", new CellCoord(17, 0), 0, out var error), Is.True, error);
            // The diner starts at x=7 beside the first table. Move that table a few cells away so both routes have a cost.
            Assert.That(world.TryRemove(Table, out _, out _), Is.True);
            Assert.That(world.Facilities.TryPlaceForSetup(Table, "table", new CellCoord(11, 0), 0, out error), Is.True, error);
            var before = ResidentNeedTests.Save(world);
            Until(world, () => Actor(world).RestaurantMeal, "Dining order with both tables reachable.");
            Assert.That(Actor(world).TargetId, Is.EqualTo(Table));
            world = Reload(world, before);
            Assert.That(world.TryAddTraversalLink(new TraversalLink("dining-passage", new CellCoord(7, 0),
                new CellCoord(16, 0), TraversalKind.Stairs, 10), out _), Is.True);
            Until(world, () => Actor(world).RestaurantMeal, "Dining order after the shortcut opens.");
            Assert.That(Actor(world).TargetId, Is.EqualTo(shortcutTable));
        }

        [Test]
        public static void ResidentWaitsForTheCookAndFinishesAFreeMealAfterReload()
        {
            var world = Restaurant();
            Assert.That(world.Facilities.TryReserveSeat(Table, "other-seat-holder", out _), Is.True);
            Until(world, () => Actor(world).Action == "Waiting for meal", "The hungry resident must walk to the unstocked table.");
            Assert.That(Actor(world).RestaurantMeal, Is.True);
            Assert.That(Actor(world).TargetId, Is.EqualTo(Table));
            Assert.That(Facility(world, Table).OccupiedSeats, Is.EqualTo(2));
            Assert.That(Facility(world, Kitchen).Inventory.Count(Water), Is.EqualTo(1));
            Assert.That(Facility(world, Kitchen).Inventory.Available(Water), Is.Zero);
            AssertUnfed(world);
            Assert.That(world.Facilities.TryDepositItem(Kitchen, Food, 1), Is.True);
            Assert.That(world.Shops.TrySetMenuPrice(Kitchen, "ration-plate", 3), Is.True);
            Assert.That(world.Shops.TryAdmitDiner(new CellCoord(9, 0), 7, Kitchen, "ration-plate"), Is.False,
                "The visitor has an available ration but the resident owns the last seat.");
            // End the seat-contention probe. Keep the extra ingredient but prevent a second valid order.
            Assert.That(world.Shops.TrySetMenuPrice(Kitchen, "ration-plate", 0), Is.True);
            Assert.That(world.Facilities.TryReleaseSeat(Table, "other-seat-holder"), Is.True);
            Assert.That(world.Shops.TryAdmitDiner(new CellCoord(9, 0), 7, Kitchen, Stew), Is.False,
                "The visitor has a free seat but the resident holds the last water.");
            Assert.That(Facility(world, Table).OccupiedSeats, Is.EqualTo(1));
            world = Reload(world, ResidentNeedTests.Save(world));
            Assert.That(Facility(world, Kitchen).Inventory.Available(Water), Is.Zero);
            Until(world, () => world.Shops.TryReadCookDuty(Cook, out bool carrying) && carrying && CookCell(world).X >= 4,
                "The cook must prepare the stew and carry it from the kitchen to the resident.");
            Assert.That(Facility(world, Kitchen).Inventory.Count(Water), Is.Zero);
            Assert.That(Actor(world).Action, Is.EqualTo("Waiting for meal"));
            AssertUnfed(world);
            world = Reload(world, ResidentNeedTests.Save(world));
            Assert.That(Facility(world, Table).OccupiedSeats, Is.EqualTo(1));
            Until(world, () => Actor(world).Action == "Eating at restaurant", "The cook must serve the seated resident after reload.");
            Assert.That(Actor(world).RestaurantMeal, Is.True);
            Assert.That(Math.Abs(CookCell(world).X - 8), Is.LessThanOrEqualTo(1));
            AssertUnfed(world);
            Until(world, () => Actor(world).Meals == 1, "Finishing the served meal must relieve hunger once.");
            Assert.That(Satiety(world), Is.GreaterThan(InitialSatiety));
            Assert.That(world.Residents.GetRecentActivity(Diner).Where(row => row.KindId == "journal:meal").Sum(row => row.Count), Is.EqualTo(1));
            Assert.That(Facility(world, Table).OccupiedSeats, Is.Zero);
            Assert.That(Facility(world, Kitchen).Inventory.Count(Food), Is.EqualTo(1));
            Assert.That(Facility(world, Kitchen).Inventory.Count(Water), Is.Zero);
            AssertNoCustomerBusiness(world);
        }

        [Test]
        public static void StockedTableFeedsTheResidentBeforeTheRestaurant()
        {
            var world = Restaurant();
            Assert.That(world.Facilities.TryDepositItem(Table, "meal", 1), Is.True);
            Until(world, () => Actor(world).Meals == 1, "The hungry resident must take an available ready meal.");
            Assert.That(Facility(world, Table).Inventory.Count("meal"), Is.Zero);
            Assert.That(Facility(world, Kitchen).Inventory.Count(Food), Is.EqualTo(1));
            Assert.That(Facility(world, Kitchen).Inventory.Count(Water), Is.EqualTo(1));
            Assert.That(Satiety(world), Is.GreaterThan(InitialSatiety));
            AssertNoCustomerBusiness(world);
        }

        [Test]
        public static void WaitingResidentCanLeaveForUrgentWaterWithoutLosingMealIngredients()
        {
            var world = Restaurant();
            Until(world, () => Actor(world).Action == "Waiting for meal", "The resident must actually await service.");
            Assert.That(world.Facilities.TryPlaceForSetup("water-table", "table", new CellCoord(12, 0), 0, out var reason), Is.True, reason);
            Assert.That(world.Facilities.TryDepositItem("water-table", Water, 1), Is.True);
            var saved = ResidentNeedTests.Save(world);
            saved.residents.actors.Single(actor => actor.id == Diner).needs.Single(need => need.id == "need:thirst").value = .03;
            world = Reload(world, saved);
            Until(world, () => Actor(world).ActivityId == "activity:drink", "An unserved hungry resident must be able to address critical thirst.");
            Assert.That(Actor(world).RestaurantMeal, Is.False);
            Assert.That(Facility(world, Table).OccupiedSeats, Is.Zero);
            Assert.That(Facility(world, Kitchen).Inventory.Available(Food), Is.EqualTo(1));
            Assert.That(Facility(world, Kitchen).Inventory.Available(Water), Is.EqualTo(1));
            Until(world, () => ResidentNeedTests.Read(world, Diner, "need:thirst") > .4, "Actual drinking must complete.");
            Assert.That(Facility(world, "water-table").Inventory.Count(Water), Is.Zero);
            Assert.That(Actor(world).Meals, Is.Zero, "Leaving the queue must not grant the unserved meal.");
            Until(world, () => Actor(world).Meals == 1, "After drinking, the original hunger must be served normally.");
        }

        [Test]
        public static void EvacuationReleasesAnUncookedResidentOrder()
        {
            var world = Restaurant();
            Until(world, () => Actor(world).RestaurantMeal, "The resident must have an active restaurant order.");
            Assert.That(world.Construction.Workforce.TryReadWorker(Diner, out var diner), Is.True);
            Assert.That(world.Environment.TryAddDebugValue(EnvironmentChannels.ToxicGas, diner.Cell, 75, out _, out var error), Is.True, error);
            Until(world, () => Actor(world).Evacuating, "Gas must interrupt the resident's meal.");
            Assert.That(Actor(world).RestaurantMeal, Is.False);
            Assert.That(Facility(world, Table).OccupiedSeats, Is.Zero);
            Assert.That(Facility(world, Kitchen).Inventory.Available(Food), Is.EqualTo(1));
            Assert.That(Facility(world, Kitchen).Inventory.Available(Water), Is.EqualTo(1));
            AssertUnfed(world);
        }

        public static GridWorld EatingScene()
        {
            var world = Restaurant();
            Until(world, () => Actor(world).RestaurantMeal && Actor(world).Action == "Eating at restaurant" &&
                world.Shops.TryReadResidentMeal(Diner, out var table, out var phase, out var progress) &&
                table == Table && phase == ShopPhase.Eating && progress >= .25f,
                "Capture requires the resident to receive an actual cooked dish.");
            AssertUnfed(world);
            return world;
        }

        [Test]
        public static void BuffetFillsToTargetAndReleasesTheCookForConstruction()
        {
            var world = Buffet(4);
            Assert.That(world.Shops.TryAdmitDiner(new CellCoord(9, 0), 7, Counter, BuffetMenu), Is.False,
                "A buffet cannot sell raw ingredients as a prepared dish.");
            Until(world, () => Facility(world, Counter).Inventory.Count(Stew) == 3, "The cook must prepare the displayed portions before guests arrive.");
            Assert.That(Math.Abs(CookCell(world).X - CounterCell.X), Is.LessThanOrEqualTo(1));
            Assert.That(world.Construction.TryAddSupply("wood-stock", new CellCoord(14, 0), 4, out var error), Is.True, error);
            Assert.That(world.Construction.TryDepositSupply("wood-stock", "wood", 4), Is.True);
            Assert.That(world.Construction.TryStart("construction", "table", new CellCoord(18, 0), 0, out error), Is.True, error);
            Until(world, () => world.Construction.Workforce.TryReadWorker(Cook, out var worker) && worker.Bag.Count("wood") == 4,
                "The only worker must leave the stocked counter and physically collect materials for another job.");
            var stock = Facility(world, Counter).Inventory;
            Assert.That(stock.Count(Stew), Is.EqualTo(3));
            Assert.That(stock.Available(Food), Is.EqualTo(1));
            Assert.That(stock.Available(Water), Is.EqualTo(1));
            Assert.That(world.Residents.GetRecentActivity(Cook).Where(row => row.Description.Contains("주방 / " + Stew)).Sum(row => row.Count), Is.EqualTo(3));
            AssertNoCustomerBusiness(world);
        }

        [Test]
        public static void BuffetGuestAndResidentSharePreparedPortionsAcrossReload()
        {
            var world = Buffet(1);
            Until(world, () => Facility(world, Counter).Inventory.Count(Stew) == 1, "One set of ingredients must produce one serving.");
            Assert.That(Facility(world, Counter).Inventory.Count(Food), Is.Zero);
            Assert.That(Facility(world, Counter).Inventory.Count(Water), Is.Zero);
            Assert.That(world.Construction.Workforce.SetPaused(Cook, true), Is.True);
            world = WithHungryDiner(world, 15);
            var entrance = new CellCoord(18, 0);
            Assert.That(world.Shops.TryAdmitDiner(entrance, 10, Counter, BuffetMenu), Is.True);
            Assert.That(world.Shops.Customers.Single().TableId, Is.EqualTo(Counter));
            Assert.That(Facility(world, Counter).Inventory.Available(Stew), Is.Zero);
            Assert.That(Facility(world, Counter).Inventory.Count(Stew), Is.EqualTo(1));
            Assert.That(Facility(world, Counter).OccupiedSeats, Is.EqualTo(1));
            world = Reload(world, ResidentNeedTests.Save(world));
            Assert.That(world.Facilities.TryWithdrawItem(Counter, Stew, 1), Is.False, "The visitor owns the last prepared portion.");
            Until(world, () => world.Shops.TotalExited == 1, "The visitor must collect the portion, eat and pay while the cook is paused.");
            Assert.That(world.Shops.CompletedSales, Is.EqualTo(1));
            Assert.That(world.Shops.Revenue, Is.EqualTo(7));
            Assert.That(Actor(world).Meals, Is.Zero);
            Assert.That(Satiety(world), Is.EqualTo(InitialSatiety).Within(1e-6));
            Assert.That(Facility(world, Counter).OccupiedSeats, Is.Zero);
            Assert.That(Facility(world, Counter).Inventory.Count(Stew), Is.Zero);

            Assert.That(world.Facilities.TryDepositItem(Counter, Food, 1), Is.True);
            Assert.That(world.Facilities.TryDepositItem(Counter, Water, 1), Is.True);
            Assert.That(world.Construction.Workforce.SetPaused(Cook, false), Is.True);
            Until(world, () => Actor(world).RestaurantMeal, "The hungry resident must book the next prepared portion.");
            Assert.That(Actor(world).TargetId, Is.EqualTo(Counter));
            Assert.That(world.Construction.Workforce.SetPaused(Cook, true), Is.True);
            Assert.That(world.Shops.TryAdmitDiner(entrance, 10, Counter, BuffetMenu), Is.False, "The resident owns the last dish; the other seat remains free.");
            Until(world, () => Actor(world).Action == "Eating at restaurant", "The resident must collect the dish at the counter.");
            Assert.That(Actor(world).Meals, Is.Zero);
            Assert.That(Satiety(world), Is.EqualTo(InitialSatiety).Within(1e-6));
            world = Reload(world, ResidentNeedTests.Save(world));
            Until(world, () => Actor(world).Meals == 1, "The resident must finish the same meal after loading.");
            Assert.That(Satiety(world), Is.GreaterThan(InitialSatiety));
            Assert.That(world.Shops.TotalAdmitted, Is.EqualTo(1));
            Assert.That(world.Shops.CompletedSales, Is.EqualTo(1));
            Assert.That(world.Shops.Revenue, Is.EqualTo(7));
            Assert.That(Facility(world, Counter).Inventory.Count(Stew), Is.Zero);
            Assert.That(Facility(world, Counter).Inventory.Count(Food), Is.Zero);
            Assert.That(Facility(world, Counter).Inventory.Count(Water), Is.Zero);
            Assert.That(Facility(world, Counter).OccupiedSeats, Is.Zero);
        }

        public static GridWorld StockedBuffetScene()
        {
            var world = Buffet(3);
            Until(world, () => Facility(world, Counter).Inventory.Count(Stew) == 3, "Capture requires three actual prepared servings.");
            return world;
        }

        [Test]
        public static void BuffetEvacuationReleasesAnUncollectedPortion()
        {
            var world = Buffet(1);
            Until(world, () => Facility(world, Counter).Inventory.Count(Stew) == 1, "The counter must have a prepared serving.");
            Assert.That(world.Shops.TryAdmitDiner(new CellCoord(18, 0), 10, Counter, BuffetMenu), Is.True);
            Assert.That(Facility(world, Counter).Inventory.Available(Stew), Is.Zero);
            world.Shops.BeginEvacuation();
            Until(world, () => world.Shops.TotalExited == 1, "The visitor must evacuate before collecting the reserved dish.");
            world = Reload(world, ResidentNeedTests.Save(world));
            Assert.That(Facility(world, Counter).OccupiedSeats, Is.Zero);
            Assert.That(Facility(world, Counter).Inventory.Available(Stew), Is.EqualTo(1));
            Assert.That(world.Construction.Ground.PileSnapshots.Sum(pile => pile.Inventory.Count(Stew)), Is.Zero);
            Assert.That(world.Shops.CompletedSales, Is.Zero);
            Assert.That(world.Shops.Revenue, Is.Zero);
        }

        public static GridWorld ServeBuffetScene(GridWorld stocked)
        {
            var world = WithHungryDiner(stocked, 7);
            Assert.That(world.Shops.TryAdmitDiner(new CellCoord(9, 0), 10, Counter, BuffetMenu), Is.True);
            Until(world, () => Actor(world).Action == "Eating at restaurant" && world.Shops.Customers.Count == 1 &&
                world.Shops.Customers[0].Phase == ShopPhase.Eating, "Both diners must collect their own servings before capture.");
            Assert.That(Facility(world, Counter).Inventory.Count(Stew), Is.EqualTo(1));
            Assert.That(Facility(world, Counter).OccupiedSeats, Is.EqualTo(2));
            return world;
        }

        private static GridWorld Buffet(int portions)
        {
            var world = DiningWorld();
            Assert.That(world.Facilities.TryPlaceForSetup(Counter, "buffet-counter", CounterCell, 0, out var error), Is.True, error);
            Assert.That(world.Shops.TryAssignCook(Counter, Cook), Is.True);
            Assert.That(world.Shops.TrySetMenuPrice(Counter, BuffetMenu, 7), Is.True);
            Assert.That(world.Facilities.TryDepositItem(Counter, Food, portions), Is.True);
            Assert.That(world.Facilities.TryDepositItem(Counter, Water, portions), Is.True);
            return world;
        }

        private static GridWorld DiningWorld()
        {
            return ResidentNeedTests.World(routine =>
            {
                ResidentNeedTests.HoldNeedsAtFraction(routine);
                routine.FindProperty("workSeconds").floatValue = 120;
                routine.FindProperty("freeSeconds").floatValue = 0;
            });
        }

        private static GridWorld Restaurant()
        {
            var world = DiningWorld();
            Assert.That(world.Facilities.TryPlaceForSetup(Kitchen, "restaurant-kitchen", new CellCoord(2, 0), 0, out var error), Is.True, error);
            Assert.That(world.Facilities.TryPlaceForSetup(Table, "table", new CellCoord(8, 0), 0, out error), Is.True, error);
            Assert.That(world.Shops.TryAssignCook(Kitchen, Cook), Is.True);
            Assert.That(world.Shops.TrySetMenuPrice(Kitchen, Stew, 7), Is.True);
            Assert.That(world.Facilities.TryDepositItem(Kitchen, Food, 1), Is.True);
            Assert.That(world.Facilities.TryDepositItem(Kitchen, Water, 1), Is.True);
            return WithHungryDiner(world, 7);
        }

        private static GridWorld WithHungryDiner(GridWorld world, int x)
        {
            Assert.That(world.Construction.Workforce.TryAdd(Diner, new CellCoord(x, 0), 4), Is.True);
            Assert.That(world.Residents.TryEnroll(Diner), Is.True);
            var saved = ResidentNeedTests.Save(world);
            var diner = saved.residents.actors.Single(actor => actor.id == Diner);
            diner.needs.Single(need => need.id == ResidentNeedTests.Hunger).value = InitialSatiety;
            return Reload(world, saved);
        }

        private static void AssertUnfed(GridWorld world)
        {
            Assert.That(Actor(world).Meals, Is.Zero);
            Assert.That(Satiety(world), Is.EqualTo(InitialSatiety).Within(1e-6));
            AssertNoCustomerBusiness(world);
        }

        private static void AssertNoCustomerBusiness(GridWorld world)
        {
            Assert.That(world.Shops.Customers, Is.Empty);
            Assert.That(world.Shops.TotalAdmitted, Is.Zero);
            Assert.That(world.Shops.TotalExited, Is.Zero);
            Assert.That(world.Shops.CompletedSales, Is.Zero);
            Assert.That(world.Shops.Revenue, Is.Zero);
        }

        private static double Satiety(GridWorld world) => ResidentNeedTests.Read(world, Diner, ResidentNeedTests.Hunger);

        private static ResidentSnapshot Actor(GridWorld world)
        {
            Assert.That(world.Residents.TryRead(Diner, out var actor), Is.True);
            return actor;
        }

        private static CellCoord CookCell(GridWorld world)
        {
            Assert.That(world.Construction.Workforce.TryReadWorker(Cook, out var worker), Is.True);
            return worker.Cell;
        }

        private static FacilitySnapshot Facility(GridWorld world, string id)
        {
            Assert.That(world.Facilities.TryGetSnapshot(id, out var fixture), Is.True, id);
            return fixture;
        }

        private static GridWorld Reload(GridWorld world, GridWorldSaveData saved)
        {
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out var restored, out var error), Is.True, error);
            return restored;
        }

        private static void Until(GridWorld world, Func<bool> done, string expectation)
        {
            for (int i = 0; i < 800 && !done(); i++) world.Tick(.1, Ambient);
            Assert.That(done(), Is.True, expectation);
        }
    }
}
