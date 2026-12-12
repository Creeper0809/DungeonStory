using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Construction;
using DungeonStory.World.Environment;
using DungeonStory.World.Inventory;
using DungeonStory.World.Persistence;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using DungeonStory.World.Trade;
using NUnit.Framework;

namespace DungeonStory.Tests.WorldContracts
{
    public static class CaravanTradeTests
    {
        public const string Caravan = "caravan:ore-traders", Store = "trading-warehouse";
        public const string Ingot = "ingot", Ore = "ore", Porter = ResidentNeedTests.Person;
        public const int StoreX = 8, EntranceX = 0;
        private static readonly CellCoord Entrance = new(EntranceX, 0);
        private static readonly EnvironmentStepInputs Ambient = new(20, 70);

        [Test]
        public static void PartialShipmentSettlesOnceAndPurchasedOreReachesStorage()
        {
            foreach (var _ in Frames()) { }
        }

        public static IEnumerable<(GridWorld world, string moment)> Frames(Action<TradeDirection, int> orderInPanel = null)
        {
            var world = CreateVisit();
            Assert.That(world.Trade.Balance, Is.Zero);
            Assert.That(world.Trade.Available(Ingot, TradeDirection.Sell), Is.EqualTo(10));
            Assert.That(world.Trade.Available(Ore, TradeDirection.Buy), Is.EqualTo(8));
            Assert.That(world.Trade.TryBuy(Ore, 1, out var reason), Is.False);
            Assert.That(reason, Is.Not.Empty);
            Assert.That(world.Trade.TrySell(Ingot, 11, Store, out reason), Is.False);
            Assert.That(reason, Is.Not.Empty);
            Assert.That(Stock(world).Available(Ingot), Is.EqualTo(10));
            yield return (world, "arrived");

            if (orderInPanel == null) Assert.That(world.Trade.TrySell(Ingot, 10, Store, out reason), Is.True, reason);
            else orderInPanel(TradeDirection.Sell, 10);
            StockAndPayment(world, 10, 0, 10, 0);
            Assert.That(world.Facilities.TryWithdrawItem(Store, Ingot, 1), Is.False);
            yield return (world, "reserved");
            Until(world, () => Worker(world).Cell.X >= 3 && Worker(world).Bag.Count(Ingot) == 0,
                "The porter must walk to the reserved stock before collection.");
            yield return (world, "to-warehouse");
            Until(world, () => Worker(world).Bag.Count(Ingot) == 4 && Worker(world).Cell.X >= 3 &&
                Worker(world).Cell.X <= StoreX - 2, "A porter must be carrying four reserved ingots towards the entrance.");
            Assert.That(world.Trade.Balance, Is.Zero);
            Assert.That(Stock(world).Count(Ingot), Is.EqualTo(6));
            Assert.That(Stock(world).Available(Ingot), Is.Zero);
            Assert.That(ShipmentEvents(world), Is.Zero);
            yield return (world, "carrying");

            var cancelled = ProductionOrderTests.Reload(world);
            Assert.That(Worker(cancelled).Bag.Count(Ingot), Is.EqualTo(4));
            Assert.That(cancelled.Trade.TryDepart(out reason), Is.True, reason);
            Assert.That(cancelled.Trade.Pending(Ingot), Is.Zero);
            Assert.That(cancelled.Trade.Balance, Is.Zero);
            Assert.That(Stock(cancelled).Available(Ingot), Is.EqualTo(6));
            Assert.That(Owned(cancelled, Ingot), Is.EqualTo(10), "Cancelling cannot take cargo away from the dungeon.");
            cancelled = ProductionOrderTests.Reload(cancelled);
            Until(cancelled, () => Stock(cancelled).Available(Ingot) == 10, "The interrupted load must return to storage.");
            Assert.That(Owned(cancelled, Ingot), Is.EqualTo(10));
            Assert.That(cancelled.Trade.Balance, Is.Zero);

            Until(world, () => world.Trade.Balance > 0, "Payment must follow the actual first handover.");
            StockAndPayment(world, 6, 0, 6, 28);
            Assert.That(Worker(world).Cell.X, Is.InRange(EntranceX, EntranceX + 1));
            Assert.That(Worker(world).Bag.Count(Ingot), Is.Zero);
            Assert.That(ShipmentEvents(world), Is.EqualTo(1));
            var deliveryId = world.Residents.GetRecentActivity(Porter).Single(row => row.KindId == "journal:shipment-delivered").EventId;
            yield return (world, "handover");

            var inconsistent = ResidentNeedTests.Save(world);
            inconsistent.trade.orders.Single().outstanding--;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(inconsistent, world, out var rejected, out reason), Is.False);
            Assert.That(rejected, Is.Null);
            Assert.That(reason, Is.Not.Empty);
            StockAndPayment(world, 6, 0, 6, 28);
            world = ProductionOrderTests.Reload(world);
            Assert.That(world.Trade.ActiveId, Is.EqualTo(Caravan));
            StockAndPayment(world, 6, 0, 6, 28);
            Assert.That(ShipmentEvents(world), Is.EqualTo(1));
            Assert.That(world.Residents.GetRecentActivity(Porter).Single(row => row.KindId == "journal:shipment-delivered").EventId,
                Is.EqualTo(deliveryId));
            yield return (world, "restored");

            // The two continuations start from the same serialized four-unit delivery.
            var market = ProductionOrderTests.Reload(world);
            Assert.That(world.Defense.TryScheduleRaid("core-siege", "trade-core", "invader:scout",
                new CellCoord(16, 0), 1, 4, out reason), Is.True, reason);
            Assert.That(world.Defense.RaidInProgress, Is.True);
            Assert.That(world.Trade.ActiveId, Is.Null.Or.Empty);
            StockAndPayment(world, 6, 6, 0, 28);
            yield return (world, "raid");

            var resumed = ProductionOrderTests.Reload(world);
            Assert.That(world.Facilities.TryWithdrawItem(Store, Ingot, 6), Is.True,
                "All unshipped goods must be immediately withdrawable after the warning.");
            Assert.That(Stock(world).Count(Ingot), Is.Zero);
            for (int i = 0; i < 20; i++) resumed.Tick(.1, Ambient);
            Assert.That(resumed.Trade.ActiveId, Is.Null.Or.Empty);
            StockAndPayment(resumed, 6, 6, 0, 28);
            Assert.That(ShipmentEvents(resumed), Is.EqualTo(1));
            Assert.That(resumed.Residents.GetRecentActivity(Porter).Single(row => row.KindId == "journal:shipment-delivered").EventId,
                Is.EqualTo(deliveryId));
            yield return (resumed, "raid-reload");

            Assert.That(market.Trade.TryDepart(out reason), Is.True, reason);
            Assert.That(market.Trade.TryRequestVisit(Caravan, Entrance, out reason), Is.True, reason);
            Assert.That(market.Trade.TryBuy(Ore, 9, out reason), Is.False);
            Assert.That(reason, Is.Not.Empty);
            Assert.That(market.Trade.Balance, Is.EqualTo(28));
            Assert.That(market.Trade.Available(Ore, TradeDirection.Buy), Is.EqualTo(8));
            yield return (market, "market");
            if (orderInPanel == null) Assert.That(market.Trade.TryBuy(Ore, 6, out reason), Is.True, reason);
            else orderInPanel(TradeDirection.Buy, 6);
            Assert.That(market.Trade.Available(Ore, TradeDirection.Buy), Is.EqualTo(2));
            Assert.That(market.Trade.Balance, Is.EqualTo(10));
            Assert.That(Ground(market, Ore), Is.EqualTo(6));
            Assert.That(market.Construction.Ground.PileSnapshots.Single(p => p.Item == Ore).Cell, Is.EqualTo(Entrance));
            yield return (market, "purchase");
            Until(market, () => Worker(market).Bag.Count(Ore) > 0 && Worker(market).Cell.X >= 2 &&
                Worker(market).Cell.X < StoreX - 1, "The first load of purchased ore must physically travel to storage.");
            Assert.That(Owned(market, Ore), Is.EqualTo(6));
            yield return (market, "ore-carried");
            Until(market, () => Stock(market).Count(Ore) == 6, "All six ore must arrive at the warehouse.");
            Assert.That(Ground(market, Ore), Is.Zero);
            Assert.That(Worker(market).Bag.Count(Ore), Is.Zero);
            Assert.That(market.Trade.Balance, Is.EqualTo(10));
            yield return (market, "stored");
        }

        private static GridWorld CreateVisit()
        {
            var world = ProductionOrderTests.WorkingWorld(height: 3);
            ProductionOrderTests.Place(world, Store, "warehouse", StoreX);
            ProductionOrderTests.Place(world, "trade-core", "dungeon-core", 18);
            ProductionOrderTests.Deposit(world, Store, Ingot, 10);
            Assert.That(world.Residents.TrySetWorkPriority(Porter, ResidentWorkKinds.Hauling, 1), Is.True);
            Assert.That(world.Trade.TryRequestVisit(Caravan, Entrance, out var reason), Is.True, reason);
            return world;
        }

        private static void StockAndPayment(GridWorld world, int onShelf, int free, int unshipped, long balance)
        {
            var shelf = Stock(world);
            Assert.That(shelf.Count(Ingot), Is.EqualTo(onShelf));
            Assert.That(shelf.Available(Ingot), Is.EqualTo(free));
            Assert.That(world.Trade.Pending(Ingot), Is.EqualTo(unshipped));
            Assert.That(world.Trade.Balance, Is.EqualTo(balance));
        }

        private static InventorySnapshot Stock(GridWorld world) => ProductionOrderTests.Facility(world, Store).Inventory;
        private static ConstructionWorkerSnapshot Worker(GridWorld world) => world.Construction.Workforce.WorkerSnapshots.Single();
        private static int Ground(GridWorld world, string item) =>
            world.Construction.Ground.PileSnapshots.Sum(p => p.Inventory.Count(item));
        private static int ShipmentEvents(GridWorld world) =>
            world.Residents.GetRecentActivity(Porter).Where(row => row.KindId == "journal:shipment-delivered").Sum(row => row.Count);
        private static int Owned(GridWorld world, string item) => Stock(world).Count(item) + Worker(world).Bag.Count(item) + Ground(world, item);
        private static void Until(GridWorld world, Func<bool> done, string explanation)
        {
            for (int i = 0; i < 1000 && !done(); i++) world.Tick(.1, Ambient);
            Assert.That(done(), Is.True, explanation);
        }
    }
}
