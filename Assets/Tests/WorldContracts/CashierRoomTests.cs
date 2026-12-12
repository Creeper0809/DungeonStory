using System.Linq;
using DungeonStory.World.Environment;
using DungeonStory.World.Industry;
using DungeonStory.World.Spatial;
using NUnit.Framework;

namespace DungeonStory.Tests.WorldContracts
{
    public static class CashierRoomTests
    {
        [Test]
        public static void Verify()
        {
            const string cashier = ResidentNeedTests.Person, checkout = "till", shelf = "rack";
            var ambient = new EnvironmentStepInputs(20, 70);
            var oldStand = new CellCoord(1, 0);
            var till = new CellCoord(2, 0);
            var newStand = new CellCoord(3, 0);
            var world = ResidentNeedTests.World(routine =>
            {
                ResidentNeedTests.HoldNeedsAtFraction(routine);
                routine.FindProperty("workSeconds").floatValue = 120;
                routine.FindProperty("freeSeconds").floatValue = 0;
            });
            Assert.That(world.Facilities.TryPlaceForSetup(checkout, "shop-checkout", till, 0, out var error), Is.True, error);
            Assert.That(world.Facilities.TryPlaceForSetup(shelf, "shop-shelf", new CellCoord(5, 0), 0, out error), Is.True, error);
            Assert.That(world.Facilities.TryDepositItem(shelf, "drinking-water", 1), Is.True);
            Assert.That(world.Shops.TryAssignCashier(checkout, cashier), Is.True);
            Assert.That(world.Shops.TryAdmit(new CellCoord(4, 0), 10, 1), Is.True);

            for (int i = 0; i < 200 && !IsScanning(); i++) world.Tick(.1, ambient);
            Assert.That(IsScanning(), Is.True);
            Assert.That(WorkerCell(), Is.EqualTo(oldStand));
            Assert.That(world.Shops.Customers[0].Cell, Is.EqualTo(newStand));
            float progress = world.Shops.Customers[0].Progress;
            var divider = new BoundaryCoord(2, 0, BoundaryAxis.Vertical);
            Assert.That(world.TryChangeBoundary(divider, new CellBoundary(BoundaryKind.OpenDoor), out _, out var failure), Is.True, failure.ToString());
            Assert.That(world.Rooms.AreInSameRoom(oldStand, till), Is.False);
            Assert.That(world.Rooms.AreInSameRoom(newStand, till), Is.True);
            Assert.That(world.Shops.TryReadCashier(cashier, out _, out _), Is.False, "Presence must reflect the split before the next tick.");

            for (int i = 0; i < 200 && WorkerCell() != newStand; i++)
            {
                world.Tick(.1, ambient);
                if (WorkerCell() == newStand) break;
                Assert.That(world.Shops.TryReadCashier(cashier, out _, out _), Is.False);
                Assert.That(world.Shops.Customers[0].Progress, Is.EqualTo(progress));
                Assert.That(world.Shops.Customers[0].Wallet, Is.EqualTo(10));
                Assert.That(world.Shops.CompletedSales, Is.Zero);
            }
            Assert.That(WorkerCell(), Is.EqualTo(newStand));
            Assert.That(world.Shops.TryReadCashier(cashier, out var station, out _), Is.True);
            Assert.That(world.Facilities.TryGetSnapshot(checkout, out var installed), Is.True);
            Assert.That(station, Is.EqualTo(installed.Definition.InteractionStationId(checkout, FacilityInteractionKind.Checkout)));
            for (int i = 0; i < 200 && world.Shops.CompletedSales == 0; i++) world.Tick(.1, ambient);
            Assert.That(world.Shops.CompletedSales, Is.EqualTo(1));
            Assert.That(world.Shops.Customers[0].Wallet, Is.EqualTo(7));
            Assert.That(world.Shops.Revenue, Is.EqualTo(3));
            Assert.That(world.Residents.GetRecentActivity(cashier).Where(row => row.KindId == "journal:checkout").Sum(row => row.Count), Is.EqualTo(1));

            bool IsScanning() => world.Shops.TryReadCashier(cashier, out _, out bool scanning) && scanning &&
                world.Shops.Customers[0].Phase == ShopPhase.Paying && world.Shops.Customers[0].Progress > 0;
            CellCoord WorkerCell()
            {
                Assert.That(world.Construction.Workforce.TryReadWorker(cashier, out var worker), Is.True);
                return worker.Cell;
            }
        }
    }
}
