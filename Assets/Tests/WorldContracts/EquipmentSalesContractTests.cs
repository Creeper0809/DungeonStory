using System;
using System.Linq;
using DungeonStory.World.Environment;
using DungeonStory.World.Inventory;
using DungeonStory.World.Persistence;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEngine;

namespace DungeonStory.Tests.WorldContracts
{
    public static class EquipmentSalesContractTests
    {
        private const string Shelf = "equipment-sales-shelf", Checkout = "equipment-sales-checkout";
        private const string Shirt = EquipmentWorldTests.Shirt;
        private static readonly CellCoord Entrance = new(0, 0);
        private static readonly EnvironmentStepInputs Ambient = new(20, 70);

        public static void Verify()
        {
            ShelfQualityBoundaryRejectsPoint79AndAcceptsPoint80();
            UnpaidEquipmentEvacuationReturnsTheSamePhysicalItemAfterJsonReload();
            BasketJsonReloadChargesOnceAndPreservesIdentityUntilThePaidLocalExit();
        }

        private static GridWorld Open(double condition, out string instance)
        {
            var world = PatronageTests.World(routine =>
            {
                ResidentNeedTests.HoldNeedsAtFraction(routine);
                routine.FindProperty("workSeconds").floatValue = 1000000;
                routine.FindProperty("freeSeconds").floatValue = 0;
            }, height: 3);
            Assert.That(world.Facilities.TryPlaceForSetup(Shelf, "shop-shelf", new CellCoord(3, 0), 0, out var reason), Is.True, reason);
            Assert.That(world.Facilities.TryPlaceForSetup(Checkout, "shop-checkout", new CellCoord(12, 0), 0, out reason), Is.True, reason);
            Assert.That(world.Facilities.TryConfigureShelf(Shelf, Shirt, 1, out reason), Is.True, reason);
            Assert.That(world.Residents.TrySetWorkPriority(ResidentNeedTests.Person, ResidentWorkKinds.Checkout, 0), Is.True);
            Assert.That(world.TryCreateIndividualItemForSetup(Shelf, Shirt, out string created), Is.True);
            instance = created;
            // A valid checkpoint is the public input for a worn garment; no runtime state setter is needed.
            var saved = Save(world);
            saved.itemInstances.Single(row => row.id == created).condition = condition;
            return Restore(saved, world);
        }

        private static void AdmitToBasket(GridWorld world)
        {
            Assert.That(world.Shops.TryAdmit(Entrance, 10, 1), Is.True);
            Until(world, () => world.Shops.Customers.Count == 1 && world.Shops.Customers[0].BasketUnits == 1,
                "The customer must lift the actual individual garment before checkout.");
            Assert.That(world.Shops.CompletedSales, Is.Zero);
        }

        [Test]
        public static void ShelfQualityBoundaryRejectsPoint79AndAcceptsPoint80()
        {
            var world = Open(.79, out string instance);
            Assert.That(world.Shops.TryAdmit(Entrance, 10, 1), Is.False, "Below-80% equipment is not an automatic sale candidate.");
            world.Tick(1, Ambient);
            Assert.That(world.IndividualItems.TryRead(instance, out var worn), Is.True);
            Assert.That(worn.Container, Is.EqualTo(IndividualContainerKey.Facility(Shelf)));
            Assert.That(worn.Condition, Is.EqualTo(.79).Within(1e-9));
            Assert.That(world.Shops.Revenue, Is.Zero);
            var saved = Save(world);
            saved.itemInstances.Single(row => row.id == instance).condition = .8;
            world = Restore(saved, world);
            AdmitToBasket(world);
            var shopper = world.Shops.Customers.Single();
            string shelfStation = Save(world).shops.customers.Single().basket.Single().shelf;
            AssertItem(world, instance, "shop-basket:" + shopper.Id + ":" + shelfStation, .8);
        }

        [Test]
        public static void UnpaidEquipmentEvacuationReturnsTheSamePhysicalItemAfterJsonReload()
        {
            var world = Open(.87, out string instance);
            AdmitToBasket(world);
            world = Restore(Save(world), world);
            world.Shops.BeginEvacuation();
            Until(world, () => world.Shops.TotalExited == 1, "The unpaid customer must return its physical basket before leaving.");
            Assert.That(world.IndividualItems.TryRead(instance, out var returned), Is.True);
            Assert.That(ItemInstances.TryReadLooseLocation(returned.Container, out string site, out int x, out int y), Is.True);
            Assert.That(site, Is.EqualTo(WorldSites.Local));
            Assert.That(x, Is.GreaterThanOrEqualTo(0)); Assert.That(y, Is.EqualTo(0));
            AssertItem(world, instance, returned.Container, .87);
            Assert.That(world.Shops.Revenue, Is.Zero);
            Assert.That(world.Shops.CompletedSales, Is.Zero);
            Assert.That(Save(world).shops.customers.Sum(row => row.basket.Length), Is.Zero);
            world = Restore(Save(world), world);
            AssertItem(world, instance, returned.Container, .87);
        }

        [Test]
        public static void BasketJsonReloadChargesOnceAndPreservesIdentityUntilThePaidLocalExit()
        {
            var world = Open(.91, out string instance);
            AdmitToBasket(world);
            var basketSave = Save(world);
            var basket = basketSave.shops.customers.Single();
            int price = basket.basket.Single().unitPrice;
            string basketContainer = "shop-basket:" + basket.id + ":" + basket.basket.Single().shelf;
            Assert.That(basket.basket.Single().food, Is.Empty, "The garment must not be reconstructed as a food/count lot.");
            world = Restore(basketSave, world);
            AssertItem(world, instance, basketContainer, .91);

            var missingPhysical = Save(world);
            missingPhysical.itemInstances = missingPhysical.itemInstances.Where(row => row.id != instance).ToArray();
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(missingPhysical, world, out _, out var reason), Is.False,
                "A basket record without its global physical item must be rejected.");
            Assert.That(reason, Is.Not.Null.And.Not.Empty);
            AssertItem(world, instance, basketContainer, .91);

            Assert.That(world.Residents.TrySetWorkPriority(ResidentNeedTests.Person, ResidentWorkKinds.Checkout, 1), Is.True);
            Assert.That(world.Shops.TryAssignCashier(Checkout, ResidentNeedTests.Person), Is.True);
            Until(world, () => world.Shops.CompletedSales == 1, "The cashier must charge the actual garment once.");
            Assert.That(world.Shops.Revenue, Is.EqualTo(price));
            AssertItem(world, instance, "shop-purchases:" + basket.id, .91);
            var paid = Save(world);
            Assert.That(paid.shops.customers.Single().basket, Is.Empty);
            Assert.That(paid.shops.customers.Single().boughtItems, Is.EqualTo(new[] { Shirt }));
            world = Restore(paid, world);
            AssertItem(world, instance, "shop-purchases:" + basket.id, .91);
            Until(world, () => world.Shops.TotalExited == 1, "The local customer takes the paid garment out of the simulated world.");
            Assert.That(world.Shops.CompletedSales, Is.EqualTo(1));
            Assert.That(world.Shops.Revenue, Is.EqualTo(price));
            Assert.That(world.IndividualItems.TryRead(instance, out _), Is.False, "Local paid possessions follow their departing owner.");
            Assert.That(Save(world).itemInstances.Count(row => row.item == Shirt), Is.Zero);
        }

        private static void AssertItem(GridWorld world, string instance, string container, double condition)
        {
            Assert.That(world.IndividualItems.TryRead(instance, out var item), Is.True);
            Assert.That(item.Item, Is.EqualTo(Shirt));
            Assert.That(item.Container, Is.EqualTo(container));
            Assert.That(item.Condition, Is.EqualTo(condition).Within(1e-9));
            var saved = Save(world);
            Assert.That(saved.itemInstances.Count(row => row.id == instance), Is.EqualTo(1));
            Assert.That(saved.itemInstances.Count(row => row.item == Shirt), Is.EqualTo(1), "No counted reconstruction or second physical garment is allowed.");
        }

        private static GridWorldSaveData Save(GridWorld world) =>
            JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(GridWorldPersistence.Capture(world)));
        private static GridWorld Restore(GridWorldSaveData data, GridWorld source)
        {
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(data, source, out var restored, out var reason), Is.True, reason);
            return restored;
        }
        private static void Until(GridWorld world, Func<bool> done, string expectation)
        {
            for (int i = 0; i < 1200 && !done(); i++) world.Tick(.1, Ambient);
            Assert.That(done(), Is.True, expectation);
        }
    }
}
