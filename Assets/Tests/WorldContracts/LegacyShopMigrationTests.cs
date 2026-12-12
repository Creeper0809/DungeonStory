using System.Linq;
using DungeonStory.World.Industry;
using DungeonStory.World.Persistence;
using DungeonStory.World.Spatial;
using NUnit.Framework;

namespace DungeonStory.Tests.WorldContracts
{
    public static class LegacyShopMigrationTests
    {
        [Test]
        public static void Verify()
        {
            OlderShelfSchemaIsRejectedAndMalformedCurrentOffersKeepLiveStock();
            var world = ResidentNeedTests.World(routine => ResidentNeedTests.HoldNeedsAtFraction(routine));
            var shelfCell = new CellCoord(3, 0);
            var customerCell = new CellCoord(6, 0);
            Assert.That(world.Facilities.TryPlaceForSetup("rack", "shop-shelf", shelfCell, 0, out var error), Is.True, error);
            Assert.That(world.Facilities.TryPlaceForSetup("till", "shop-checkout", new CellCoord(12, 0), 0, out error), Is.True, error);

            // Version 18 recorded the shelf ID and locked price, but neither the pickup cell nor the selling checkout.
            var legacy = ResidentNeedTests.Save(world);
            ResidentNeedTests.WriteLegacySandboxNeeds(legacy, 18);
            legacy.shops = new ShopCheckpoint
            {
                totalAdmitted = 2, totalExited = 1, completedSales = 1, revenue = 5,
                cashiers = new[] { new ShopCheckpoint.Cashier { resident = ResidentNeedTests.Person, checkout = "till" } },
                customers = new[] { new ShopCheckpoint.Customer
                {
                    id = 2, wallet = 10, maxItems = 2, cell = new SavedCell(customerCell),
                    phase = ShopPhase.ToCheckout, checkout = "till",
                    basket = new[]
                    {
                        new ShopCheckpoint.Line { shelf = "rack", item = "drinking-water", unitPrice = 3 },
                        new ShopCheckpoint.Line { shelf = "demolished-rack", item = "drinking-water", unitPrice = 2 }
                    }
                } }
            };
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(legacy, world, out var migrated, out error), Is.True, error);
            var current = ResidentNeedTests.Save(migrated);
            var lines = current.shops.customers[0].basket;
            Assert.That(lines[0].origin.Coordinate, Is.EqualTo(shelfCell));
            Assert.That(lines[0].returnOnly, Is.False);
            Assert.That(lines[1].origin.Coordinate, Is.EqualTo(customerCell));
            Assert.That(lines[1].returnOnly, Is.True);
            Assert.That(current.shops.revenue, Is.EqualTo(5));
            Assert.That(current.shops.tills, Is.Empty);
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(current, migrated, out var resumed, out error), Is.True, error);
            Assert.That(ResidentNeedTests.Save(resumed).shops.customers[0].basket[1].returnOnly, Is.True);

            current.shops.tills = new[] { new ShopCheckpoint.Till { checkout = "rack", revenue = 5, sales = 1 } };
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(current, migrated, out var rejected, out _), Is.False);
            Assert.That(rejected, Is.Null);
        }

        [Test]
        public static void OlderShelfSchemaIsRejectedAndMalformedCurrentOffersKeepLiveStock()
        {
            const string rack = "old-rack", water = "drinking-water";
            var world = ResidentNeedTests.World(routine => ResidentNeedTests.HoldNeedsAtFraction(routine), height: 3);
            Assert.That(world.TryChangeBoundaries(Enumerable.Range(0, world.Grid.Width).Select(x => new BoundaryEdit(new BoundaryCoord(x, 0, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Floor))).ToArray(), out _, out _), Is.True);
            Assert.That(world.Facilities.TryPlaceForSetup(rack, "shop-shelf", new CellCoord(5, 0), 0, out var error), Is.True, error);
            Assert.That(world.Facilities.TryRequestStock(rack, water, 5), Is.True);
            Assert.That(world.Facilities.TryDepositItem(rack, water, 2), Is.True);
            var save = ResidentNeedTests.Save(world);
            ResidentNeedTests.WriteLegacySandboxNeeds(save, 20);
            save.industry.facilities.Single().shelfOffers = null;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(save, world, out var rejectedOld, out error), Is.False);
            Assert.That(rejectedOld, Is.Null);
            var migrated = world;
            Assert.That(migrated.Facilities.TryReadShelfOffer(rack, out var item, out var target), Is.True);
            Assert.That(item, Is.EqualTo(water));
            Assert.That(target, Is.EqualTo(5));
            Assert.That(migrated.Facilities.TryGetSnapshot(rack, out var facility), Is.True);
            Assert.That(facility.Inventory.Count(water), Is.EqualTo(2));

            var invalid = ResidentNeedTests.Save(migrated);
            invalid.industry.facilities.Single().shelfOffers.Single().item = "unknown-product";
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(invalid, migrated, out var rejected, out error), Is.False);
            Assert.That(rejected, Is.Null);
            Assert.That(migrated.Facilities.TryReadShelfOffer(rack, out item, out target), Is.True);
            Assert.That(item, Is.EqualTo(water));
            Assert.That(target, Is.EqualTo(5));
        }
    }
}
