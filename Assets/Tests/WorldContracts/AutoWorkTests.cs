using System;
using System.Collections.Generic;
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
    public static class AutoWorkTests
    {
        private const string First = ResidentNeedTests.Person, Second = "relief";
        private const string Food = "survival:preserved_food", Water = "drinking-water", Meal = "ration-plate";
        private static readonly EnvironmentStepInputs Ambient = new EnvironmentStepInputs(20, 70);

        public static void Verify()
        {
            SeparateKitchensFinishTheirOwnOrdersAfterReload();
            SoleAvailableCookKeepsTheKitchenOpenForAnotherDiner();
            OneCookServesTwoKitchens();
            KitchenAndPickupCompeteByResidentPriority(true);
            KitchenAndPickupCompeteByResidentPriority(false);
            PinnedCheckoutCanReturnToAutomaticStaffing();
            ACarrierCannotStartConstructionAfterItIsDisabledInTransit();
        }

        [Test]
        public static void SeparateKitchensFinishTheirOwnOrdersAfterReload()
        {
            var world = WorkingWorld();
            var shell = new List<BoundaryEdit>();
            for (int x = 0; x < world.Grid.Width; x++)
                shell.Add(new BoundaryEdit(new BoundaryCoord(x, 1, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Roof)));
            foreach (int x in new[] { 0, world.Grid.Width })
                shell.Add(new BoundaryEdit(new BoundaryCoord(x, 0, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.Wall)));
            shell.Add(new BoundaryEdit(new BoundaryCoord(10, 0, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.OpenDoor)));
            Assert.That(world.TryChangeBoundaries(shell, out _, out var failure), Is.True, failure.ToString());
            AddRelief(world);
            SetPriority(world, First, ResidentWorkKinds.Cooking, 1);
            SetPriority(world, Second, ResidentWorkKinds.Cooking, 2);
            MealStation(world, "west", 2, 6, 3);
            MealStation(world, "east", 13, 17, 5);
            Assert.That(world.Shops.TryAdmitDiner(At(0), 10, "west", Meal), Is.True);
            Assert.That(world.Shops.TryAdmitDiner(At(19), 10, "east", Meal), Is.True);
            var tables = new[] { "west-table", "east-table" }.Select(id =>
            {
                Assert.That(world.Facilities.TryGetSnapshot(id, out var facility), Is.True);
                return facility.Definition.DiningStationId(id);
            });
            Assert.That(world.Shops.Customers.Select(c => c.TableId), Is.EquivalentTo(tables));

            Until(world, () => world.Shops.TryReadCook("west", out _) && world.Shops.TryReadCook("east", out _),
                "Both kitchens have an order and an available worker.");
            Assert.That(world.Shops.TryReadCook("west", out var west), Is.True);
            Assert.That(world.Shops.TryReadCook("east", out var east), Is.True);
            Assert.That(new[] { west, east }, Is.EquivalentTo(new[] { First, Second }));
            world = Reload(world);
            Assert.That(world.Residents.WorkPriority(Second, ResidentWorkKinds.Cooking), Is.EqualTo(2));
            Assert.That(world.Shops.TryReadFixedStaff("west", out _), Is.False);
            Assert.That(world.Shops.TryReadFixedStaff("east", out _), Is.False);

            Until(world, () => world.Shops.TotalExited == 2, "Both diners must be served and leave.");
            Assert.That(world.Shops.CompletedSales, Is.EqualTo(2));
            Assert.That(world.Shops.Revenue, Is.EqualTo(8));
            foreach (var kitchen in new[] { "west", "east" })
            {
                Assert.That(world.Facilities.TryGetSnapshot(kitchen, out var facility), Is.True);
                Assert.That(facility.Inventory.Count(Food), Is.Zero);
                Assert.That(world.Facilities.TryGetSnapshot(kitchen + "-table", out var table), Is.True);
                Assert.That(table.OccupiedSeats, Is.Zero);
            }
            Assert.That(CheckoutCount(world, First) + CheckoutCount(world, Second), Is.EqualTo(2));
        }

        [Test]
        public static void SoleAvailableCookKeepsTheKitchenOpenForAnotherDiner()
        {
            var world = WorkingWorld();
            MealStation(world, "kitchen", 4, 9, 3);
            var saved = ResidentNeedTests.Save(world);
            saved.residents.actors.Single().needs.Single(need => need.id == ResidentNeedTests.Hunger).value = .15;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out var loaded, out var error), Is.True, error);
            world = loaded;
            for (int tick = 0; tick < 25; tick++) world.Tick(.1, Ambient);
            Assert.That(world.Residents.TryRead(First, out var diner), Is.True);
            Assert.That(diner.RestaurantMeal, Is.False, "The only possible cook cannot commit to waiting for their own order.");
            Assert.That(world.Facilities.TryGetSnapshot("kitchen-table", out var table), Is.True);
            Assert.That(table.OccupiedSeats, Is.Zero);
            AddRelief(world);
            Until(world, () => world.Residents.TryRead(First, out var fed) && fed.Meals == 1,
                "A second resident makes the order serviceable.");
            Assert.That(world.Residents.GetRecentActivity(Second).Where(e => e.KindId == "journal:facility-use" &&
                e.Description.Contains("주방")).Sum(e => e.Count), Is.EqualTo(1));
        }

        [Test]
        public static void OneCookServesTwoKitchens()
        {
            var world = WorkingWorld();
            MealStation(world, "kitchen-a", 2, 6, 3);
            MealStation(world, "kitchen-b", 13, 17, 5);
            Assert.That(world.Shops.TryAdmitDiner(At(0), 10, "kitchen-a", Meal), Is.True);
            Assert.That(world.Shops.TryAdmitDiner(At(19), 10, "kitchen-b", Meal), Is.True);
            Until(world, () => world.Shops.TotalExited == 2, "A single cook must release each kitchen to take the next order.");
            Assert.That(CheckoutCount(world, First), Is.EqualTo(2));
            Assert.That(world.Shops.Revenue, Is.EqualTo(8));
        }

        [TestCase(true)]
        [TestCase(false)]
        public static void KitchenAndPickupCompeteByResidentPriority(bool cookFirst)
        {
            var world = WorkingWorld();
            SetPriority(world, First, ResidentWorkKinds.Hauling, 0);
            SetPriority(world, First, ResidentWorkKinds.Cooking, 0);
            MealStation(world, "kitchen", 13, 16, 3);
            Assert.That(world.Shops.TryAdmitDiner(At(19), 10, "kitchen", Meal), Is.True);
            Until(world, () => world.Shops.Customers.Single().Phase == ShopPhase.AwaitingMeal,
                "The diner must reach the table before the kitchen job can compete with hauling.");
            Assert.That(world.Construction.TryAddSupply("depot", At(8), 8, out var error), Is.True, error);
            Assert.That(world.Construction.Ground.TryDrop(At(2), "wood", 1), Is.True);
            SetPriority(world, First, ResidentWorkKinds.Hauling, cookFirst ? 2 : 1);
            SetPriority(world, First, ResidentWorkKinds.Cooking, cookFirst ? 1 : 2);

            // Observe the first acquired reservation, before travel or service can affect the order.
            bool HaulClaimed() => world.Construction.Ground.PileSnapshots.Count == 0 ||
                world.Construction.Ground.PileSnapshots[0].Inventory.Available("wood") == 0;
            bool CookClaimed() => world.Shops.TryReadCook("kitchen", out var cook) && cook == First;
            Until(world, () => HaulClaimed() || CookClaimed(), "The resident must claim one of the two open jobs.");
            Assert.That(CookClaimed(), Is.EqualTo(cookFirst), "First claim must follow the resident's priority.");
            Assert.That(HaulClaimed(), Is.EqualTo(!cookFirst), "One resident may hold only one job at a time.");
            Until(world, () => world.Shops.CompletedSales == 1 &&
                world.Construction.SupplySnapshots.Single().Inventory.Count("wood") == 1,
                "After the preferred job, the resident must service the other request.");
        }

        [Test]
        public static void PinnedCheckoutCanReturnToAutomaticStaffing()
        {
            var world = WorkingWorld();
            AddRelief(world);
            Place(world, "shelf", "shop-shelf", 3);
            Place(world, "counter", "shop-checkout", 12);
            SetPriority(world, First, ResidentWorkKinds.Checkout, 1);
            SetPriority(world, Second, ResidentWorkKinds.Checkout, 1);
            Assert.That(world.Shops.TryAssignCashier("counter", Second), Is.True);
            world = Reload(world);
            Assert.That(world.Shops.TryReadFixedStaff("counter", out var pinned), Is.True);
            Assert.That(pinned, Is.EqualTo(Second));
            BuyWater(world, 1);
            Assert.That(CheckoutCount(world, Second), Is.EqualTo(1));
            Assert.That(CheckoutCount(world, First), Is.Zero);

            Assert.That(world.Shops.TryClearFixedStaff("counter"), Is.True);
            SetPriority(world, Second, ResidentWorkKinds.Checkout, 0);
            world = Reload(world);
            Assert.That(world.Shops.TryReadFixedStaff("counter", out _), Is.False);
            Assert.That(world.Residents.WorkPriority(Second, ResidentWorkKinds.Checkout), Is.Zero);
            BuyWater(world, 2);
            Assert.That(CheckoutCount(world, Second), Is.EqualTo(1));
            Assert.That(CheckoutCount(world, First), Is.EqualTo(1));
        }

        [Test]
        public static void ACarrierCannotStartConstructionAfterItIsDisabledInTransit()
        {
            var world = WorkingWorld();
            Assert.That(world.Construction.TryAddSupply("wood-store", At(2), 4, out var error), Is.True, error);
            Assert.That(world.Construction.TryDepositSupply("wood-store", "wood", 4), Is.True);
            Assert.That(world.Construction.TryStart("site", "table", At(16), 0, out error), Is.True, error);
            Until(world, () => world.Construction.Workforce.TryReadWorker(First, out var carrier) && carrier.Bag.Count("wood") == 4,
                "The carrier must physically collect the construction materials.");
            SetPriority(world, First, ResidentWorkKinds.Construction, 0);
            Until(world, () => world.Construction.SiteSnapshots.Single().RemainingNeed("wood") == 0, "Finish the committed delivery.");
            for (int i = 0; i < 20; i++) world.Tick(.1, Ambient);
            Assert.That(world.Construction.SiteSnapshots.Single().WorkDone, Is.Zero);
            SetPriority(world, First, ResidentWorkKinds.Construction, 1);
            Until(world, () => world.Facilities.TryGetSnapshot("site", out _), "Construction must resume when permitted.");
        }

        private static void BuyWater(GridWorld world, int expectedSales)
        {
            Assert.That(world.Facilities.TryDepositItem("shelf", Water, 1), Is.True);
            Assert.That(world.Shops.TryAdmit(At(0), 10, 1), Is.True);
            Until(world, () => world.Shops.TotalExited == expectedSales, "The customer must pay and exit.");
            Assert.That(world.Shops.CompletedSales, Is.EqualTo(expectedSales));
            Assert.That(world.Facilities.TryGetSnapshot("shelf", out var shelf), Is.True);
            Assert.That(shelf.Inventory.Count(Water), Is.Zero);
        }

        private static int CheckoutCount(GridWorld world, string worker) =>
            world.Residents.GetRecentActivity(worker).Where(row => row.KindId == "journal:checkout").Sum(row => row.Count);

        private static GridWorld WorkingWorld() => ResidentNeedTests.World(routine =>
        {
            ResidentNeedTests.HoldNeedsAtFraction(routine);
            routine.FindProperty("workSeconds").floatValue = 120;
            routine.FindProperty("freeSeconds").floatValue = 0;
        });

        private static void AddRelief(GridWorld world)
        {
            Assert.That(world.Construction.Workforce.TryAdd(Second, At(18), 4), Is.True);
            Assert.That(world.Residents.TryEnroll(Second), Is.True);
        }

        private static void SetPriority(GridWorld world, string worker, string kind, int value)
        {
            if (world.Residents.WorkPriority(worker, kind) != value)
                Assert.That(world.Residents.TrySetWorkPriority(worker, kind, value), Is.True);
            Assert.That(world.Residents.WorkPriority(worker, kind), Is.EqualTo(value));
        }

        private static void MealStation(GridWorld world, string id, int kitchen, int table, int price)
        {
            Place(world, id, "restaurant-kitchen", kitchen);
            Place(world, id + "-table", "table", table);
            Assert.That(world.Shops.TrySetMenuPrice(id, Meal, price), Is.True);
            Assert.That(world.Facilities.TryDepositItem(id, Food, 1), Is.True);
        }

        private static void Place(GridWorld world, string id, string type, int x) =>
            Assert.That(world.Facilities.TryPlaceForSetup(id, type, At(x), 0, out var error), Is.True, error);

        private static CellCoord At(int x) => new CellCoord(x, 0);

        private static GridWorld Reload(GridWorld world)
        {
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(ResidentNeedTests.Save(world), world, out var loaded, out var error), Is.True, error);
            return loaded;
        }

        private static void Until(GridWorld world, Func<bool> observed, string message)
        {
            for (int tick = 0; tick < 1200 && !observed(); tick++) world.Tick(.1, Ambient);
            Assert.That(observed(), Is.True, message);
        }
    }
}
