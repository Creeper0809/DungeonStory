using System;
using System.Linq;
using DungeonStory.World.Environment;
using DungeonStory.World.Industry;
using DungeonStory.World.Persistence;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;

namespace DungeonStory.Tests.WorldContracts
{
    public static class AuditFreeDiningTests
    {
        private const string Kitchen = "kitchen", Table = "dining-table", Menu = "ration-plate", Food = "survival:preserved_food";
        private static readonly CellCoord Entry = new(19, 0);
        private static readonly EnvironmentStepInputs Air = new(20, 70);

        public static void Verify()
        {
            FreeOfferAndDisabledOfferRemainDistinctAcrossReloadAndCompletion();
            InterruptedFreeMealPreservesIngredientsAndPreparedDish(false);
            InterruptedFreeMealPreservesIngredientsAndPreparedDish(true);
            FreeOffersRejectNegativeAndDuplicateSavedPrices();
        }

        [Test]
        public static void FreeOfferAndDisabledOfferRemainDistinctAcrossReloadAndCompletion()
        {
            var world = RestaurantContractTests.Restaurant();
            Assert.That(new DiningMenu("free", Food, 0, 1, 1).Price, Is.Zero);
            Assert.Throws<ArgumentException>(() => new DiningMenu("bad", Food, -1, 1, 1));
            Assert.That(world.Shops.TryReadMenuOffer(Kitchen, Menu, out _), Is.False);
            Assert.That(world.Shops.TrySetMenuOffer(Kitchen, Menu, true, 0), Is.True);
            Assert.That(world.Shops.TryReadMenuOffer(Kitchen, Menu, out int listed), Is.True);
            Assert.That(listed, Is.Zero);
            Assert.That(world.Shops.TrySetMenuOffer(Kitchen, Menu, true, -1), Is.False);
            Assert.That(world.Facilities.TryDepositItem(Kitchen, Food, 1), Is.True);
            world = Reload(world);
            Assert.That(world.Shops.TryReadMenuOffer(Kitchen, Menu, out listed), Is.True);
            Assert.That(listed, Is.Zero);
            Assert.That(world.Shops.TryAdmitDiner(Entry, -1, Kitchen, Menu), Is.False);
            Assert.That(world.Shops.TryAdmitDiner(Entry, 0, Kitchen, Menu), Is.True);
            string guest = world.Shops.Customers.Single().CharacterId;
            Assert.That(world.Facilities.TryWithdrawItem(Kitchen, Food, 1), Is.False);
            // Withdrawing the offer stops new orders while preserving the already reserved free meal.
            Assert.That(world.Shops.TrySetMenuPrice(Kitchen, Menu, 0), Is.True);
            Assert.That(world.Shops.TryReadMenuOffer(Kitchen, Menu, out _), Is.False);
            Assert.That(world.Shops.TryAdmitDiner(Entry, 0, Kitchen, Menu), Is.False);
            world = Reload(world);
            Assert.That(world.Shops.TryReadMenuOffer(Kitchen, Menu, out _), Is.False);
            Assert.That(ResidentNeedTests.Save(world).shops.orders.Single().price, Is.Zero);
            Until(world, () => world.Shops.CompletedSales == 1);
            Assert.That(world.Shops.Revenue, Is.Zero);
            Assert.That(world.Shops.Customers.Single().Wallet, Is.Zero);
            Assert.That(world.Shops.Customers.Single().CharacterId, Is.EqualTo(guest));
            Assert.That(Read(world, Kitchen).Inventory.Count(Food), Is.Zero);
            Assert.That(Read(world, Table).OccupiedSeats, Is.Zero);
            world = Reload(world);
            world.Tick(.1, Air);
            Assert.That(world.Shops.CompletedSales, Is.EqualTo(1));
            Assert.That(world.Shops.Revenue, Is.Zero);
        }

        [TestCase(false)]
        [TestCase(true)]
        public static void InterruptedFreeMealPreservesIngredientsAndPreparedDish(bool prepared)
        {
            var world = RestaurantContractTests.Restaurant();
            Assert.That(world.Shops.TrySetMenuOffer(Kitchen, Menu, true, 0), Is.True);
            Assert.That(world.Facilities.TryDepositItem(Kitchen, Food, 1), Is.True);
            Assert.That(world.Shops.TryAdmitDiner(Entry, 0, Kitchen, Menu), Is.True);
            if (prepared) Until(world, () => world.Shops.Customers.Single().MealPrepared);
            world = Reload(world);
            world.Shops.BeginEvacuation();
            Until(world, () => world.Shops.TotalExited == 1);
            world = Reload(world);
            Assert.That(world.Shops.CompletedSales, Is.Zero);
            Assert.That(world.Shops.Revenue, Is.Zero);
            Assert.That(Read(world, Table).OccupiedSeats, Is.Zero);
            Assert.That(Read(world, Kitchen).Inventory.Available(Food), Is.EqualTo(prepared ? 0 : 1));
            Assert.That(world.Construction.Ground.PileSnapshots.Sum(pile => pile.Inventory.Count(Menu)), Is.EqualTo(prepared ? 1 : 0));
        }

        [Test]
        public static void FreeOffersRejectNegativeAndDuplicateSavedPrices()
        {
            var world = RestaurantContractTests.Restaurant();
            Assert.That(world.Shops.TrySetMenuOffer(Kitchen, Menu, true, 0), Is.True);
            var saved = ResidentNeedTests.Save(world);
            var kitchen = saved.shops.kitchens.Single(row => row.kitchen == Kitchen);
            var offer = kitchen.offers.Single();
            kitchen.offers = new[] { offer, offer };
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out _, out _), Is.False);
            offer.price = -1;
            kitchen.offers = new[] { offer };
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out _, out _), Is.False);
            Assert.That(world.Shops.TryReadMenuOffer(Kitchen, Menu, out int price), Is.True);
            Assert.That(price, Is.Zero);
            Assert.That(world.Shops.TrySetMenuOffer(Kitchen, Menu, false, 0), Is.True);
            Assert.That(world.Shops.TryReadMenuOffer(Kitchen, Menu, out _), Is.False);
        }

        private static FacilitySnapshot Read(GridWorld world, string id)
        {
            Assert.That(world.Facilities.TryGetSnapshot(id, out var facility), Is.True);
            return facility;
        }
        private static GridWorld Reload(GridWorld world)
        {
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(ResidentNeedTests.Save(world), world, out var loaded, out var reason), Is.True, reason);
            return loaded;
        }
        private static void Until(GridWorld world, Func<bool> condition)
        {
            for (int i = 0; i < 1200 && !condition(); i++) world.Tick(.1, Air);
            Assert.That(condition(), Is.True);
        }
    }
}
