using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Environment;
using DungeonStory.World.Persistence;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using DungeonStory.World.Trade;
using NUnit.Framework;
using UnityEngine;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class MultiCaravanVisitContractTests
    {
        private const string Ingot = CaravanTradeTests.Ingot, Ore = CaravanTradeTests.Ore, Store = CaravanTradeTests.Store;
        private static readonly EnvironmentStepInputs Ambient = new(20, 70);
        private static (GridWorld world, string first, string second) Pair()
        {
            var world = CaravanTradeTests.Frames().First().world;
            var visits = Visits(world); Assert.That(visits.Count, Is.EqualTo(1));
            string first = visits[0].Id;
            Assert.That(world.Trade.TryRequestVisit(CaravanTradeTests.Caravan, new CellCoord(0, 0), out var second, out var reason), Is.True, reason);
            visits = Visits(world);
            Assert.That(visits.Select(row => row.Id).Distinct().Count(), Is.EqualTo(2));
            Assert.That(second, Is.Not.EqualTo(first));
            Assert.That(visits.All(row => row.CaravanId == CaravanTradeTests.Caravan && row.IsVisiting), Is.True);
            return (world, first, second);
        }
        private static List<CaravanVisitView> Visits(GridWorld world)
        { var rows = new List<CaravanVisitView>(); world.Trade.CollectVisits(rows); return rows; }
        private static int Shelf(GridWorld world) => ProductionOrderTests.Facility(world, Store).Inventory.Count(Ingot);
        private static int Free(GridWorld world) => ProductionOrderTests.Facility(world, Store).Inventory.Available(Ingot);
        private static int Bag(GridWorld world, string item = Ingot) => world.Construction.Workforce.WorkerSnapshots.Sum(row => row.Bag.Count(item));
        private static int Owned(GridWorld world, string item = Ingot) =>
            world.Facilities.Snapshots.Sum(row => row.Inventory.Count(item)) + Bag(world, item) +
            world.Construction.Ground.PileSnapshots.Sum(row => row.Inventory.Count(item));
        private static int Shipments(GridWorld world) => world.Residents.GetRecentActivity(CaravanTradeTests.Porter)
            .Where(row => row.KindId == "journal:shipment-delivered").Sum(row => row.Count);
        private static GridWorldSaveData Save(GridWorld world) => JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(GridWorldPersistence.CaptureForSceneReload(world)));
        private static GridWorld Reload(GridWorld world)
        {
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(Save(world), world, out var restored, out var reason), Is.True, reason);
            return restored;
        }
        private static void Until(GridWorld world, Func<bool> done, string reason)
        { for (int i = 0; i < 1000 && !done(); i++) world.Tick(.1, Ambient); Assert.That(done(), Is.True, reason); }
        private static void OrderTen(GridWorld world, string first, string second)
        {
            Assert.That(world.Trade.ReadOrderQuote(first, Ingot, TradeDirection.Sell, Store, 6).CanOrder, Is.True);
            Assert.That(world.Trade.TrySell(first, Ingot, 6, Store, out var reason), Is.True, reason);
            Assert.That(world.Trade.Available(first, Ingot, TradeDirection.Sell), Is.EqualTo(4));
            Assert.That(world.Trade.Available(second, Ingot, TradeDirection.Sell), Is.EqualTo(10));
            Assert.That(world.Trade.ReadOrderQuote(second, Ingot, TradeDirection.Sell, Store, 4).CanOrder, Is.True);
            Assert.That(world.Trade.TrySell(second, Ingot, 4, Store, out reason), Is.True, reason);
            Assert.That(Shelf(world), Is.EqualTo(10)); Assert.That(Free(world), Is.Zero);
            Assert.That(world.Trade.Pending(first, Ingot), Is.EqualTo(6)); Assert.That(world.Trade.Pending(second, Ingot), Is.EqualTo(4));
            Assert.That(world.Trade.Available(first, Ingot, TradeDirection.Sell), Is.EqualTo(4));
            Assert.That(world.Trade.Available(second, Ingot, TradeDirection.Sell), Is.EqualTo(6));
            Assert.That(world.Trade.TrySell(first, Ingot, 1, Store, out reason), Is.False);
            Assert.That(reason, Is.Not.Empty);
            Assert.That(world.Trade.TrySell(Ingot, 1, Store, out reason), Is.False, "정의가 같아도 방문이 둘이면 방문 선택이 필요합니다.");
            Assert.That(reason, Is.Not.Empty); Assert.That(Shelf(world), Is.EqualTo(10)); Assert.That(Free(world), Is.Zero);
            Assert.That(world.Trade.Pending(first, Ingot), Is.EqualTo(6)); Assert.That(world.Trade.Pending(second, Ingot), Is.EqualTo(4));
        }

        [Test]
        public void TwoVisitsReserveOnePhysicalStockAndRestoreOpenOrdersWithoutDuplicatePaymentOrJournals()
        {
            var (world, first, second) = Pair(); OrderTen(world, first, second);
            Until(world, () => Bag(world) == 4 && world.Trade.Balance == 0, "첫 표본 화물의 실제 수거");
            Assert.That(Shelf(world), Is.EqualTo(6)); Assert.That(Free(world), Is.Zero);
            Assert.That(Owned(world), Is.EqualTo(10)); Assert.That(Shipments(world), Is.Zero);
            var saved = Save(world);
            Assert.That(saved.trade.visits.Length, Is.EqualTo(2));
            Assert.That(saved.trade.visits.All(visit => visit.orders.Length == 1), Is.True);
            AssertFirstLoad(saved, first);
            var duplicateVisit = Save(world); duplicateVisit.trade.visits[1].id = duplicateVisit.trade.visits[0].id;
            RejectWithoutChanging(world, duplicateVisit, first, second);
            var duplicateOrder = Save(world);
            duplicateOrder.trade.visits[1].orders[0].shipment = duplicateOrder.trade.visits[0].orders[0].shipment;
            RejectWithoutChanging(world, duplicateOrder, first, second);
            world = Reload(world);
            Assert.That(Visits(world).Select(row => row.Id), Is.EquivalentTo(new[] { first, second }));
            Assert.That(Bag(world), Is.EqualTo(4)); Assert.That(Free(world), Is.Zero);
            Until(world, () => world.Trade.Balance > 0, "실제 첫 인도 뒤에만 대금 지급");
            Assert.That(world.Trade.Balance, Is.EqualTo(28)); Assert.That(Shipments(world), Is.EqualTo(1));
            var firstEvent = world.Residents.GetRecentActivity(CaravanTradeTests.Porter)
                .Single(row => row.KindId == "journal:shipment-delivered").EventId;
            world = Reload(world);
            Assert.That(Shipments(world), Is.EqualTo(1));
            Assert.That(world.Residents.GetRecentActivity(CaravanTradeTests.Porter)
                .Single(row => row.KindId == "journal:shipment-delivered").EventId, Is.EqualTo(firstEvent));
            Until(world, () => world.Trade.Pending(first, Ingot) + world.Trade.Pending(second, Ingot) == 0, "두 방문의 실제 운반 완료");
            Assert.That(world.Trade.Balance, Is.EqualTo(70)); Assert.That(Owned(world), Is.Zero);
            Assert.That(Shipments(world), Is.EqualTo(3), "운반량 4인 운반자가 6개와 4개 주문을 세 번 인도합니다.");
            world = Reload(world); for (int i = 0; i < 20; i++) world.Tick(.1, Ambient);
            Assert.That(world.Trade.Balance, Is.EqualTo(70)); Assert.That(Shipments(world), Is.EqualTo(3));
            Assert.That(world.Trade.TryBuy(first, Ore, 1, out var reason), Is.True, reason);
            Assert.That(world.Trade.Balance, Is.EqualTo(67));
            Assert.That(world.Trade.Available(first, Ore, TradeDirection.Buy), Is.EqualTo(7));
            Assert.That(world.Trade.Available(second, Ore, TradeDirection.Buy), Is.EqualTo(8));
            Assert.That(world.Trade.TryBuy(second, Ore, 1, out reason), Is.True, reason);
            Assert.That(world.Trade.Balance, Is.EqualTo(64)); Assert.That(Owned(world, Ore), Is.EqualTo(2));
        }

        [Test]
        public void CancellingOneVisitReturnsItsCarriedCargoWhileTheOtherOrderContinues()
        {
            var (world, first, second) = Pair(); OrderTen(world, first, second);
            Until(world, () => Bag(world) == 4 && world.Trade.Balance == 0, "취소할 방문의 실제 화물 수거");
            AssertFirstLoad(Save(world), first);
            Assert.That(world.Trade.TryDepart(first, out var reason), Is.True, reason);
            Assert.That(world.Trade.Pending(first, Ingot), Is.Zero);
            Assert.That(world.Trade.Pending(second, Ingot), Is.EqualTo(4));
            Assert.That(world.Trade.Balance, Is.Zero); Assert.That(Owned(world), Is.EqualTo(10));
            world = Reload(world);
            Until(world, () => world.Trade.Pending(second, Ingot) == 0 && Bag(world) == 0 && Free(world) == 6,
                "취소한 실물의 창고 반환과 다른 방문의 인도 완료");
            Assert.That(world.Trade.Balance, Is.EqualTo(28)); Assert.That(Owned(world), Is.EqualTo(6));
            Assert.That(Owned(world) + world.Trade.Balance / 7, Is.EqualTo(10));
            Assert.That(Shipments(world), Is.EqualTo(1));
            world = Reload(world);
            Assert.That(world.Trade.Balance, Is.EqualTo(28)); Assert.That(Owned(world), Is.EqualTo(6));
            Assert.That(world.Trade.Pending(second, Ingot), Is.Zero);
        }
        [Test]
        public void TwoActualTravellingGroupsParkAndReturnIndependentlyAcrossJson()
        {
            var world = HexCampaignTests.NewGame(111);
            Assert.That(world.Trade.TryRequestVisit(CaravanTradeTests.Caravan, new CellCoord(0, 0), out var first, out var reason), Is.True, reason);
            Assert.That(world.Trade.TryRequestVisit(CaravanTradeTests.Caravan, new CellCoord(2, 0), out var second, out reason), Is.True, reason);
            var start = Visits(world);
            Assert.That(start.Count, Is.EqualTo(2));
            Assert.That(start.All(row => row.HasJourney && !row.IsVisiting), Is.True);
            var firstTrip = start.Single(row => row.Id == first).Journey.Party;
            var secondTrip = start.Single(row => row.Id == second).Journey.Party;
            var firstMembers = firstTrip.Members.ToArray(); var secondMembers = secondTrip.Members.ToArray();
            Assert.That(firstTrip.Id, Is.Not.EqualTo(secondTrip.Id));
            Assert.That(firstMembers.Intersect(secondMembers), Is.Empty);
            world.Tick(.5, Ambient); world = Reload(world);
            Assert.That(world.Trade.TryReadVisit(first, out var firstView), Is.True);
            Assert.That(world.Trade.TryReadVisit(second, out var secondView), Is.True);
            Assert.That(firstView.Journey.Party.Members, Is.EqualTo(firstMembers));
            Assert.That(secondView.Journey.Party.Members, Is.EqualTo(secondMembers));
            var duplicatedParty = Save(world);
            duplicatedParty.trade.visits.Single(row => row.id == second).journeyParty = firstTrip.Id;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(duplicatedParty, world, out var rejected, out reason), Is.False);
            Assert.That(rejected, Is.Null); Assert.That(reason, Is.Not.Empty);
            WaitRegion(() => Visits(world).All(row => row.IsVisiting), "Both real travel groups must arrive and park.");
            Assert.That(Visits(world).All(row => row.Journey.Party.Held), Is.True);
            world = Reload(world);
            Assert.That(world.Trade.TryDepart(first, out reason), Is.True, reason);
            world.Tick(.1, Ambient); world = Reload(world);
            Assert.That(world.Trade.TryReadVisit(first, out firstView), Is.True);
            Assert.That(firstView.Journey.Phase, Is.EqualTo(CaravanJourneyPhase.Returning));
            Assert.That(world.Trade.TryReadVisit(second, out secondView) && secondView.IsVisiting && secondView.Journey.Party.Held, Is.True);
            WaitRegion(() => !world.Trade.TryReadVisit(first, out _), "Only the departed group must return home.");
            var saved = Save(world);
            Assert.That(saved.travel.parties.Any(row => row.id == firstTrip.Id), Is.False);
            Assert.That(saved.travel.parties.Any(row => row.id == secondTrip.Id), Is.True);
            Assert.That(saved.fortBodies.Any(row => firstMembers.Contains(row.id)), Is.False);
            Assert.That(saved.fortBodies.Count(row => secondMembers.Contains(row.id)), Is.EqualTo(secondMembers.Length));
            Assert.That(world.Trade.TryDepart(second, out reason), Is.True, reason);
            WaitRegion(() => Visits(world).Count == 0, "The second real group must retain its own return lifecycle.");
            world = Reload(world);
            Assert.That(Visits(world), Is.Empty);

            void WaitRegion(Func<bool> ready, string message)
            {
                for (int i = 0; i < 2400 && !ready(); i++) world.Tick(.1, Ambient);
                Assert.That(ready(), Is.True, message);
            }
        }

        private static void AssertFirstLoad(GridWorldSaveData saved, string visit)
        {
            string shipment = saved.trade.visits.Single(row => row.id == visit).orders.Single().shipment;
            Assert.That(saved.construction.shipments.Single(row => row.id == shipment).loads.Sum(load => load.units), Is.EqualTo(4),
                "취소와 복원은 실제 수거한 첫 방문의 네 개 화물을 대상으로 합니다.");
        }
        private static void RejectWithoutChanging(GridWorld world, GridWorldSaveData saved, string first, string second)
        {
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out var rejected, out var reason), Is.False);
            Assert.That(rejected, Is.Null); Assert.That(reason, Is.Not.Empty);
            Assert.That(world.Trade.Balance, Is.Zero); Assert.That(Owned(world), Is.EqualTo(10));
            Assert.That(Bag(world), Is.EqualTo(4)); Assert.That(Free(world), Is.Zero);
            Assert.That(world.Trade.Pending(first, Ingot), Is.EqualTo(6)); Assert.That(world.Trade.Pending(second, Ingot), Is.EqualTo(4));
        }
    }
}
