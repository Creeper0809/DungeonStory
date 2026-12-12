using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DungeonStory.World.Construction;
using DungeonStory.World.Environment;
using DungeonStory.World.Industry;
using DungeonStory.World.Persistence;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;

namespace DungeonStory.Tests.WorldContracts
{
    public static class RoomShopTests
    {
        private const string LeftShelf = "left-rack", RightShelf = "right-rack";
        private const string LeftTill = "left-till", RightTill = "right-till";
        private const string LeftCashier = ResidentNeedTests.Person, RightCashier = "right-cashier";
        private const string Water = "drinking-water";
        private const string Warehouse = "shop-supply";
        private static readonly CellCoord Entrance = new CellCoord(9, 0);
        private static readonly BoundaryCoord Divider = new BoundaryCoord(10, 0, BoundaryAxis.Vertical);
        private static readonly EnvironmentStepInputs Ambient = new EnvironmentStepInputs(20, 70);

        internal static void Verify()
        {
            SplittingDuringPaymentRedirectsTheShopperToTheSellingRoom();
            SplittingATwoShelfBasketSettlesEachRoomsGoodsOnce();
            ResidentsReplenishBothShopsAcrossReloadAndRepeatSales();
            OneWarehousePickupSuppliesTwoNearbyShelves();
            DemolishingABlockedRestockDestinationPreservesTheShipment();
        }

        [Test]
        public static void SplittingDuringPaymentRedirectsTheShopperToTheSellingRoom()
        {
            var world = OpenShop();
            var observations = new List<string> { "stage\twidth\tdividerX\tboundary\tfixture\tx\ty\troom\tstock\tsales\trevenue\tcashier\tcashierX\tcustomerX\tcheckout\twallet\tbasket\tphase" };
            ChangeDivider(world, BoundaryKind.Wall);
            AssertSplit(world, 0, 0);
            Capture("벽으로 나뉜 두 매장");
            ChangeDivider(world, BoundaryKind.Open);
            AssertMerged(world, 0);
            Capture("벽을 철거해 한 매장으로 합침");

            Assert.That(world.Shops.TryAdmit(Entrance, 10, 1), Is.True);
            AdvanceUntil(world, () => PayingAt(world, RightTill), "The nearest till in the merged room must start payment.");
            Assert.That(Stock(world, LeftShelf), Is.Zero);
            Assert.That(Stock(world, RightShelf), Is.EqualTo(1));
            Capture("왼쪽 상품을 들고 오른쪽 계산대에서 결제 시작");

            ChangeDivider(world, BoundaryKind.Wall);
            Capture("결제 도중 벽을 세워 매장을 다시 나눔");
            ChangeDivider(world, BoundaryKind.OpenDoor);
            AssertSplit(world, 0, 0);
            AdvanceUntil(world, () => PayingAt(world, LeftTill), "Goods from the left shelf must be taken back to its till.");
            Assert.That(world.Shops.Customers[0].Wallet, Is.EqualTo(10));
            Assert.That(world.Shops.Customers[0].BasketUnits, Is.EqualTo(1));
            Assert.That(world.Shops.Revenue, Is.Zero);
            Capture("열린 문을 지나 왼쪽 계산대에서 결제 재개");
            AdvanceUntil(world, () => world.Shops.CompletedSales == 1, "The left cashier must finish the sale.");
            Assert.That(world.Shops.Customers[0].Wallet, Is.EqualTo(7));
            Assert.That(world.Shops.Customers[0].PurchasedUnits, Is.EqualTo(1));
            Capture("왼쪽 매장 매출에 3골드 반영");
            AdvanceUntil(world, () => world.Shops.TotalExited == 1, "The customer must leave after paying.");
            AssertSplit(world, 1, 0);
            Assert.That(Stock(world, LeftShelf), Is.Zero);
            Assert.That(Stock(world, RightShelf), Is.EqualTo(1));
            Assert.That(SalesRecorded(world, LeftCashier), Is.EqualTo(1));
            Assert.That(SalesRecorded(world, RightCashier), Is.Zero);
            ChangeDivider(world, BoundaryKind.Open);
            AssertMerged(world, 1);
            Capture("다시 합친 매장에 매출 3골드 보존");
            string directory = Path.GetFullPath(Path.Combine(UnityEngine.Application.dataPath, "../Artifacts/QA/RoomShops"));
            Directory.CreateDirectory(directory);
            File.WriteAllLines(Path.Combine(directory, "room-shop-observations.tsv"), observations);

            void Capture(string stage)
            {
                var customer = world.Shops.Customers.FirstOrDefault();
                bool visiting = world.Shops.Customers.Count > 0;
                var staff = world.Construction.Workforce.WorkerSnapshots;
                foreach (string id in new[] { LeftShelf, LeftTill, RightShelf, RightTill })
                {
                    Assert.That(world.Facilities.TryGetSnapshot(id, out var fixture), Is.True);
                    Assert.That(world.Shops.TryReadShopRoom(id, out var room), Is.True);
                    var cashier = staff.FirstOrDefault(person => world.Shops.TryReadAssignedCheckout(person.Id, out var till) && till == id);
                    observations.Add(string.Join("\t", stage, world.Grid.Width, Divider.X, world.Grid.GetBoundary(Divider).Kind,
                        id, fixture.Cell.X, fixture.Cell.Y, room.RoomId, fixture.Inventory.Count(Water), room.CompletedSales, room.Revenue,
                        cashier.Id, cashier.Cell.X, visiting ? customer.Cell.X : -1, customer.CheckoutId,
                        customer.Wallet, customer.BasketUnits, visiting ? customer.Phase.ToString() : ""));
                }
            }
        }

        [Test]
        public static void SplittingATwoShelfBasketSettlesEachRoomsGoodsOnce()
        {
            var world = OpenShop();
            Assert.That(world.Shops.TryAdmit(Entrance, 10, 2), Is.True);
            AdvanceUntil(world, () => PayingAt(world, RightTill) && world.Shops.Customers[0].BasketUnits == 2,
                "The customer must reach the right till with one item from each shelf.");
            ChangeDivider(world, BoundaryKind.OpenDoor);
            AdvanceUntil(world, () => world.Shops.CompletedSales == 1, "The first till must settle its own item.");
            Assert.That(world.Shops.Customers[0].Wallet, Is.EqualTo(7));
            Assert.That(world.Shops.Customers[0].BasketUnits, Is.EqualTo(1));
            Assert.That(world.Shops.Customers[0].PurchasedUnits, Is.EqualTo(1));
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(ResidentNeedTests.Save(world), world,
                out var restored, out var error), Is.True, error);
            world = restored;
            Assert.That(world.Shops.CompletedSales, Is.EqualTo(1));
            Assert.That(world.Shops.Customers[0].Wallet, Is.EqualTo(7));
            Assert.That(world.Shops.Customers[0].BasketUnits, Is.EqualTo(1));
            Assert.That(world.Shops.Customers[0].PurchasedUnits, Is.EqualTo(1));

            AdvanceUntil(world, () => world.Shops.CompletedSales == 2, "The other cashier must settle the remaining item.");
            Assert.That(world.Shops.Customers[0].Wallet, Is.EqualTo(4));
            Assert.That(world.Shops.Customers[0].BasketUnits, Is.Zero);
            Assert.That(world.Shops.Customers[0].PurchasedUnits, Is.EqualTo(2));
            AdvanceUntil(world, () => world.Shops.TotalExited == 1, "Both purchases must finish before departure.");
            Assert.That(world.Shops.ReturnedUnits, Is.Zero);
            Assert.That(world.Shops.Revenue, Is.EqualTo(6));
            AssertSplit(world, 1, 1);
            Assert.That(Stock(world, LeftShelf), Is.Zero);
            Assert.That(Stock(world, RightShelf), Is.Zero);
            Assert.That(SalesRecorded(world, LeftCashier), Is.EqualTo(1));
            Assert.That(SalesRecorded(world, RightCashier), Is.EqualTo(1));
            ChangeDivider(world, BoundaryKind.Open);
            AssertMerged(world, 2);
        }

        [Test]
        public static void ResidentsReplenishBothShopsAcrossReloadAndRepeatSales()
        {
            const int supplied = 35;
            var world = OpenShop(0);
            ChangeDivider(world, BoundaryKind.OpenDoor);
            AssertSplit(world, 0, 0);
            Assert.That(world.Shops.TryAdmit(Entrance, 10), Is.False);
            Assert.That(world.Facilities.RequestedStock(LeftShelf, Water), Is.EqualTo(8));
            Assert.That(world.Facilities.RequestedStock(RightShelf, Water), Is.EqualTo(8));
            Assert.That(world.Facilities.TryRequestStock(RightShelf, Water, 3), Is.True);
            SupplyWarehouse(world, supplied);
            AddCarrier(world, "porter-a", 3);
            AddCarrier(world, "porter-b", 4);
            AddCarrier(world, "porter-c", 5);
            AdvanceUntil(world, () => world.Construction.Workforce.WorkerSnapshots.Any(w =>
                w.Stage == ConstructionWorkerStage.ToRestockDestination &&
                (w.SiteId == LeftShelf || w.SiteId == RightShelf) && w.Bag.Count(Water) > 0),
                "A resident must physically pick up the warehouse goods before delivery.");
            int carried = CarriedWater(world);
            Assert.That(Stock(world, Warehouse) + carried + Stock(world, LeftShelf) + Stock(world, RightShelf), Is.EqualTo(supplied));
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(ResidentNeedTests.Save(world), world,
                out var restored, out var error), Is.True, error);
            world = restored;
            Assert.That(CarriedWater(world), Is.EqualTo(carried));
            Assert.That(world.Facilities.RequestedStock(RightShelf, Water), Is.EqualTo(3));

            for (int round = 0; round <= 2; round++)
            {
                AdvanceUntil(world, () => Stock(world, LeftShelf) == 8 && Stock(world, RightShelf) == 3 && CarriedWater(world) == 0,
                    $"Both shelves must reach their individual targets after {round} sales per shop.");
                Assert.That(Stock(world, Warehouse), Is.EqualTo(supplied - 11 - 2 * round));
                AssertSplit(world, round, round);
                if (round == 2) break;
                Assert.That(world.Shops.TryAdmit(new CellCoord(7, 0), 10, 1), Is.True);
                Assert.That(world.Shops.TryAdmit(new CellCoord(17, 0), 10, 1), Is.True);
                AdvanceUntil(world, () => world.Shops.TotalExited == 2 * (round + 1), "Both paying customers must leave.");
            }
            world.Tick(2, Ambient);
            Assert.That(Stock(world, LeftShelf), Is.EqualTo(8));
            Assert.That(Stock(world, RightShelf), Is.EqualTo(3));
            Assert.That(world.Shops.Revenue, Is.EqualTo(12));
            Assert.That(world.Shops.ReturnedUnits, Is.Zero);
            Assert.That(world.Construction.Workforce.WorkerSnapshots.Any(w =>
                world.Residents.GetRecentActivity(w.Id).Any(row => row.KindId == "journal:replenishment")), Is.True,
                "The resident must record a completed physical delivery.");
        }

        [Test]
        public static void OneWarehousePickupSuppliesTwoNearbyShelves()
        {
            var world = CreateRetailWorld();
            Assert.That(world.Facilities.TryPlaceForSetup(LeftShelf, "shop-shelf", new CellCoord(11, 0), 0, out var error), Is.True, error);
            Assert.That(world.Facilities.TryPlaceForSetup(RightShelf, "shop-shelf", new CellCoord(12, 0), 0, out error), Is.True, error);
            Assert.That(world.Facilities.TryRequestStock(LeftShelf, Water, 2), Is.True);
            Assert.That(world.Facilities.TryRequestStock(RightShelf, Water, 2), Is.True);
            SupplyWarehouse(world, 6);
            AdvanceUntil(world, () => CarriedWater(world) > 0, "The only resident must pick up the shipment.");
            Assert.That(CarriedWater(world), Is.EqualTo(4));
            Assert.That(world.Facilities.IncomingUnits(LeftShelf, Water), Is.EqualTo(2));
            Assert.That(world.Facilities.IncomingUnits(RightShelf, Water), Is.EqualTo(2));
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(ResidentNeedTests.Save(world), world,
                out var restored, out error), Is.True, error);
            world = restored;
            Assert.That(world.Facilities.IncomingUnits(LeftShelf, Water), Is.EqualTo(2));
            Assert.That(world.Facilities.IncomingUnits(RightShelf, Water), Is.EqualTo(2));
            for (int step = 0; step < 1200 && CarriedWater(world) > 0; step++)
            {
                world.Tick(.1, Ambient);
                Assert.That(Stock(world, Warehouse), Is.EqualTo(2), "Both drops must come from the original pickup.");
                Assert.That(Stock(world, LeftShelf) + Stock(world, RightShelf) + CarriedWater(world), Is.EqualTo(4));
            }
            Assert.That(Stock(world, LeftShelf), Is.EqualTo(2));
            Assert.That(Stock(world, RightShelf), Is.EqualTo(2));
            Assert.That(world.Facilities.IncomingUnits(LeftShelf, Water), Is.Zero);
            Assert.That(world.Facilities.IncomingUnits(RightShelf, Water), Is.Zero);
            var records = world.Residents.GetRecentActivity(LeftCashier).Where(row => row.KindId == "journal:replenishment").ToArray();
            Assert.That(records.Length, Is.EqualTo(2));
            foreach (string shelf in new[] { LeftShelf, RightShelf })
                Assert.That(records.Any(row => row.Description.Contains(shelf) && row.Description.Contains(Water)), Is.True, shelf);
        }

        [Test]
        public static void DemolishingABlockedRestockDestinationPreservesTheShipment()
        {
            const int supplied = 9;
            var world = OpenShop(0);
            Assert.That(world.Facilities.TryRequestStock(LeftShelf, Water, 0), Is.True);
            ChangeDivider(world, BoundaryKind.OpenDoor);
            SupplyWarehouse(world, supplied);
            AddCarrier(world, "porter", 3);
            AdvanceUntil(world, () => world.Construction.Workforce.WorkerSnapshots.Any(w =>
                w.SiteId == RightShelf && w.Cell.X < Divider.X && w.Bag.Count(Water) > 0),
                "A resident must be carrying a shipment toward the far shelf.");
            ChangeDivider(world, BoundaryKind.Wall);
            world.Tick(2, Ambient);
            Assert.That(Stock(world, RightShelf), Is.Zero, "The wall blocks every route to this shelf.");
            Assert.That(world.TryRemove(RightShelf, out _, out var failure), Is.True, failure.ToString());
            for (int i = 0; i < 40; i++) world.Tick(.1, Ambient);
            Assert.That(Stock(world, Warehouse) + CarriedWater(world) +
                world.Construction.Ground.PileSnapshots.Sum(p => p.Inventory.Count(Water)), Is.EqualTo(supplied));
            Assert.That(world.Construction.Workforce.WorkerSnapshots.Any(w => w.SiteId == RightShelf), Is.False);
            ChangeDivider(world, BoundaryKind.OpenDoor);
            Assert.That(world.Facilities.TryPlaceForSetup(RightShelf, "shop-shelf", new CellCoord(16, 0), 0, out var error), Is.True, error);
            AdvanceUntil(world, () => Stock(world, RightShelf) == 8, "The replacement shelf must accept a fresh delivery.");
            Assert.That(Stock(world, LeftShelf), Is.Zero);
            Assert.That(Stock(world, Warehouse) + CarriedWater(world) +
                world.Construction.Ground.PileSnapshots.Sum(p => p.Inventory.Count(Water)), Is.EqualTo(1));
        }

        private static void SupplyWarehouse(GridWorld world, int units)
        {
            Assert.That(world.Facilities.TryPlaceForSetup(Warehouse, "warehouse", new CellCoord(0, 0), 0, out var error), Is.True, error);
            Assert.That(world.Facilities.TryDepositItem(Warehouse, Water, units), Is.True);
        }

        private static void AddCarrier(GridWorld world, string id, int x)
        {
            Assert.That(world.Construction.Workforce.TryAdd(id, new CellCoord(x, 0), 4), Is.True);
            Assert.That(world.Residents.TryEnroll(id), Is.True);
        }

        private static int CarriedWater(GridWorld world) =>
            world.Construction.Workforce.WorkerSnapshots.Sum(w => w.Bag.Count(Water));

        private static GridWorld CreateRetailWorld() =>
            ResidentNeedTests.World(routine =>
            {
                ResidentNeedTests.HoldNeedsAtFraction(routine);
                routine.FindProperty("workSeconds").floatValue = 120;
                routine.FindProperty("freeSeconds").floatValue = 0;
            });

        private static GridWorld OpenShop(int stockPerShelf = 1)
        {
            var world = CreateRetailWorld();
            Assert.That(world.Construction.Workforce.TryAdd(RightCashier, new CellCoord(13, 0), 4), Is.True);
            Assert.That(world.Residents.TryEnroll(RightCashier), Is.True);
            Place(LeftTill, "shop-checkout", 2);
            Place(LeftShelf, "shop-shelf", 8);
            Place(RightTill, "shop-checkout", 12);
            Place(RightShelf, "shop-shelf", 16);
            if (stockPerShelf > 0)
            {
                Assert.That(world.Facilities.TryDepositItem(LeftShelf, Water, stockPerShelf), Is.True);
                Assert.That(world.Facilities.TryDepositItem(RightShelf, Water, stockPerShelf), Is.True);
            }
            Assert.That(world.Shops.TryAssignCashier(LeftTill, LeftCashier), Is.True);
            Assert.That(world.Shops.TryAssignCashier(RightTill, RightCashier), Is.True);
            return world;

            void Place(string id, string definition, int x) =>
                Assert.That(world.Facilities.TryPlaceForSetup(id, definition, new CellCoord(x, 0), 0, out var error), Is.True, error);
        }

        private static void ChangeDivider(GridWorld world, BoundaryKind kind) =>
            Assert.That(world.TryChangeBoundary(Divider, new CellBoundary(kind), out _, out var error), Is.True, error.ToString());

        private static void AssertSplit(GridWorld world, int leftSales, int rightSales)
        {
            int leftRoom = AssertRoom(world, LeftShelf, 8, 1, leftSales);
            int rightRoom = AssertRoom(world, RightShelf, 16, 1, rightSales);
            Assert.That(leftRoom, Is.Not.EqualTo(rightRoom));
            Assert.That(AssertRoom(world, LeftTill, 2, 1, leftSales), Is.EqualTo(leftRoom));
            Assert.That(AssertRoom(world, RightTill, 12, 1, rightSales), Is.EqualTo(rightRoom));
        }

        private static void AssertMerged(GridWorld world, int sales)
        {
            int merged = AssertRoom(world, LeftShelf, 8, 2, sales);
            Assert.That(AssertRoom(world, RightShelf, 16, 2, sales), Is.EqualTo(merged));
            Assert.That(AssertRoom(world, LeftTill, 2, 2, sales), Is.EqualTo(merged));
            Assert.That(AssertRoom(world, RightTill, 12, 2, sales), Is.EqualTo(merged));
        }

        private static int AssertRoom(GridWorld world, string fixture, int x, int count, int sales)
        {
            Assert.That(world.Rooms.TryGetRoom(new CellCoord(x, 0), out var area), Is.True, fixture);
            Assert.That(world.Shops.TryReadShopRoom(fixture, out var room), Is.True, fixture);
            Assert.That(room.RoomId, Is.EqualTo(area.Id), fixture);
            Assert.That(room.ShelfCount, Is.EqualTo(count), fixture);
            Assert.That(room.CheckoutCount, Is.EqualTo(count), fixture);
            Assert.That(room.CashierCount, Is.EqualTo(count), fixture);
            Assert.That(room.Revenue, Is.EqualTo(3 * sales), fixture);
            Assert.That(room.CompletedSales, Is.EqualTo(sales), fixture);
            return room.RoomId;
        }

        private static bool PayingAt(GridWorld world, string till) =>
            world.Shops.Customers.Count == 1 && world.Shops.Customers[0].Phase == ShopPhase.Paying &&
            world.Facilities.TryGetSnapshot(till, out var fixture) &&
            world.Shops.Customers[0].CheckoutId == fixture.Definition.InteractionStationId(till, FacilityInteractionKind.Checkout) &&
            world.Shops.Customers[0].Progress > 0;

        private static void AdvanceUntil(GridWorld world, Func<bool> observed, string expectation)
        {
            for (int step = 0; step < 1200 && !observed(); step++) world.Tick(.1, Ambient);
            Assert.That(observed(), Is.True, expectation);
        }

        private static int Stock(GridWorld world, string shelf)
        {
            Assert.That(world.Facilities.TryGetSnapshot(shelf, out var facility), Is.True);
            return facility.Inventory.Count(Water);
        }

        private static int SalesRecorded(GridWorld world, string cashier) =>
            world.Residents.GetRecentActivity(cashier).Where(row => row.KindId == "journal:checkout").Sum(row => row.Count);
    }
}
