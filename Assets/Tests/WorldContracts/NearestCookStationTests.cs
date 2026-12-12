using System;
using System.Linq;
using DungeonStory.World.Environment;
using DungeonStory.World.Industry;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;

namespace DungeonStory.Tests.WorldContracts
{
    public static class NearestCookStationTests
    {
        private const string Cook = ResidentNeedTests.Person;
        private const string Food = "survival:preserved_food", Menu = "ration-plate";
        private static readonly EnvironmentStepInputs Ambient = new(20, 70);

        public static void Verify()
        {
            NewCookChoosesReachableNearKitchenBeforeEarlierRegisteredFarKitchen();
            UnreachableKitchenDoesNotPreventClaimingReachableKitchen();
            EvacuationAfterNearestClaimReturnsBothMealReservations();
        }

        [Test]
        public static void NewCookChoosesReachableNearKitchenBeforeEarlierRegisteredFarKitchen()
        {
            var world = WaitingRestaurants(false);
            EnableCookingAndWaitForClaim(world);
            Assert.That(world.Shops.TryReadCook("near", out var selected), Is.True);
            Assert.That(selected, Is.EqualTo(Cook));
            Assert.That(world.Shops.TryReadCook("far", out _), Is.False,
                "Registration order must not send a new cook past the nearby kitchen.");
        }

        [Test]
        public static void UnreachableKitchenDoesNotPreventClaimingReachableKitchen()
        {
            var world = WaitingRestaurants(true);
            EnableCookingAndWaitForClaim(world);
            Assert.That(world.Shops.TryReadCook("near", out var selected), Is.True);
            Assert.That(selected, Is.EqualTo(Cook));
            Assert.That(world.Shops.TryReadCook("far", out _), Is.False);
            Assert.That(world.Shops.Customers.Count(c => c.Phase == ShopPhase.AwaitingMeal), Is.EqualTo(2),
                "The inaccessible kitchen still owns its customer's valid meal reservation.");
            Assert.That(world.Facilities.TryGetSnapshot("far", out var far), Is.True);
            Assert.That(far.Inventory.Count(Food), Is.EqualTo(1));
            Assert.That(far.Inventory.Available(Food), Is.Zero);
        }

        [Test]
        public static void EvacuationAfterNearestClaimReturnsBothMealReservations()
        {
            var world = WaitingRestaurants(false);
            EnableCookingAndWaitForClaim(world);
            Assert.That(world.Shops.TryReadCook("near", out var selected), Is.True);
            Assert.That(selected, Is.EqualTo(Cook));
            world.Shops.BeginEvacuation();
            Until(world, () => world.Shops.Customers.Count == 0, "Both diners must leave after cancellation.");
            Assert.That(world.Shops.CompletedSales, Is.Zero);
            foreach (string id in new[] { "far", "near" })
            {
                Assert.That(world.Facilities.TryGetSnapshot(id, out var kitchen), Is.True);
                Assert.That(kitchen.Inventory.Count(Food), Is.EqualTo(1), id + " must retain its unconsumed physical ingredient.");
                Assert.That(kitchen.Inventory.Available(Food), Is.EqualTo(1), id + " must release its ingredient reservation.");
                Assert.That(world.Facilities.TryGetSnapshot(id + "-table", out var table), Is.True);
                Assert.That(table.OccupiedSeats, Is.Zero);
            }
        }

        private static GridWorld WaitingRestaurants(bool separateFarRoom)
        {
            var world = ResidentNeedTests.World(settings =>
            {
                ResidentNeedTests.HoldNeedsAtFraction(settings);
                settings.FindProperty("workSeconds").floatValue = 120;
                settings.FindProperty("freeSeconds").floatValue = 0;
            });
            foreach (string kind in ResidentWorkKinds.Supported)
                Assert.That(world.Residents.TrySetWorkPriority(Cook, kind, 0), Is.True);
            // The worker starts at x=1. Register the x=14 kitchen first to distinguish
            // physical route selection from the former registration-order rotation.
            Restaurant(world, "far", 14, 17);
            Restaurant(world, "near", 4, 7);
            if (separateFarRoom)
                Assert.That(world.TryChangeBoundaries(new[] {
                    new BoundaryEdit(new BoundaryCoord(10, 0, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.Wall))
                }, out _, out var failure), Is.True, failure.ToString());
            Assert.That(world.Shops.TryAdmitDiner(At(18), 10, "far", Menu), Is.True);
            Assert.That(world.Shops.TryAdmitDiner(At(8), 10, "near", Menu), Is.True);
            Until(world, () => world.Shops.Customers.Count == 2 &&
                world.Shops.Customers.All(c => c.Phase == ShopPhase.AwaitingMeal),
                "Both diners must reach their actual seats before work selection is enabled.");
            Assert.That(world.Shops.TryReadCook("far", out _), Is.False);
            Assert.That(world.Shops.TryReadCook("near", out _), Is.False);
            return world;
        }

        private static void EnableCookingAndWaitForClaim(GridWorld world)
        {
            Assert.That(world.Residents.TrySetWorkPriority(Cook, ResidentWorkKinds.Cooking, 1), Is.True);
            Until(world, () => world.Shops.TryReadCook("far", out _) || world.Shops.TryReadCook("near", out _),
                "The available resident must claim a restaurant job through GridWorld's station-work composition.");
        }

        private static void Restaurant(GridWorld world, string id, int kitchen, int table)
        {
            Assert.That(world.Facilities.TryPlaceForSetup(id, "restaurant-kitchen", At(kitchen), 0, out var failure), Is.True, failure);
            Assert.That(world.Facilities.TryPlaceForSetup(id + "-table", "table", At(table), 0, out failure), Is.True, failure);
            Assert.That(world.Facilities.TryDepositItem(id, Food, 1), Is.True);
            Assert.That(world.Shops.TrySetMenuPrice(id, Menu, 3), Is.True);
        }

        private static CellCoord At(int x) => new(x, 0);
        private static void Until(GridWorld world, Func<bool> observed, string message)
        {
            for (int tick = 0; tick < 400 && !observed(); tick++) world.Tick(.1, Ambient);
            Assert.That(observed(), Is.True, message);
        }
    }
}
