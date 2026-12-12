using System;
using System.Collections.Generic;
using DungeonStory.World.Inventory;
using DungeonStory.World.Spatial;
using DungeonStory.World.Trade;
using NUnit.Framework;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class TravelPreservationContractTests
    {
        private sealed class Fixture
        {
            internal readonly StockLifecycle Life = new StockLifecycle();
            internal readonly List<StockInventory> Cargo = new List<StockInventory>();
            internal readonly StockInventory Receiver = new StockInventory(8);
            internal readonly CaravanTrading Trading;
            internal bool AcceptUnload = true;

            internal Fixture()
            {
                Assert.That(Life.TryRegisterDefinition("food", new PerishabilityDefinition("food-life", 10,
                    new TemperatureAgeRate(20, 1))), Is.True);
                Life.ObserveClimate("warm", 20);
                Life.Bind(Receiver, "warm");
                Trading = new CaravanTrading(null, () => 100, () => true, () => false, _ => true,
                    (_, _, _) => true, (_, _, _, ticket) => AcceptUnload && ticket.Collect(Receiver),
                    (stock, _, saved) =>
                    {
                        Cargo.Add(stock);
                        if (saved == null) Life.Bind(stock, "warm");
                        else Life.BindRestored(stock, "warm", saved);
                    });
                Trading.Configure(new[] { new CaravanDefinition("merchant", "Merchant", new[]
                {
                    new CaravanOffer("food", TradeDirection.Buy, 4, 2)
                }) });
            }

            internal void Visit() => Assert.That(Trading.Market.TryRequestVisit("merchant", new CellCoord(0, 0), out var reason), Is.True, reason);
        }

        [Test]
        public void CaravanAgedCargo_RejectedUnloadKeepsLot_ThenPurchasePreservesItsRemainingLifetime()
        {
            var f = new Fixture();
            f.Visit();
            f.Life.Advance(6);
            var checkpoint = f.Trading.Capture();
            Assert.That(checkpoint.cargo, Is.Empty, "Food physical quantities belong to the lot save representation.");
            Assert.That(checkpoint.food.Length, Is.EqualTo(1));
            Assert.That(checkpoint.food[0].units, Is.EqualTo(4));
            Assert.That(checkpoint.food[0].remaining, Is.InRange(400, 401));
            long lotId = f.Cargo[0].ReadLot(0).Id;
            f.AcceptUnload = false;
            Assert.That(f.Trading.Market.TryBuy("food", 2, out _), Is.False);
            Assert.That(f.Trading.Market.Balance, Is.EqualTo(100));
            Assert.That(f.Cargo[0].Count("food"), Is.EqualTo(4));
            Assert.That(f.Cargo[0].ReadLot(0).Id, Is.EqualTo(lotId));
            Assert.That(f.Cargo[0].Available("food"), Is.EqualTo(4));
            f.AcceptUnload = true;
            Assert.That(f.Trading.Market.TryBuy("food", 2, out var reason), Is.True, reason);
            Assert.That(f.Receiver.Count("food"), Is.EqualTo(2));
            Assert.That(f.Receiver.ReadLot(0).RemainingFraction, Is.EqualTo(.4).Within(1e-9));
            f.Life.Advance(5);
            Assert.That(f.Receiver.SpoiledCount("food"), Is.EqualTo(2));
            Assert.That(f.Cargo[0].SpoiledCount("food"), Is.EqualTo(2));
            Assert.That(f.Trading.Market.TryBuy("food", 1, out _), Is.False);
            Assert.That(f.Trading.Market.Balance, Is.EqualTo(96));
        }

        [Test]
        public void CaravanDeparture_RetiresOldCargo_AndNextVisitCreatesFreshIndependentStock()
        {
            var f = new Fixture();
            f.Visit();
            f.Life.Advance(6);
            var previous = f.Cargo[0];
            Assert.That(f.Trading.Market.TryDepart(out var reason), Is.True, reason);
            Assert.That(previous.Total, Is.Zero);
            Assert.That(previous.AvailableSpace, Is.Zero);
            Assert.That(previous.TryAdd("food", 1), Is.False);
            Assert.That(f.Trading.Capture().food, Is.Empty);
            f.Visit();
            Assert.That(f.Cargo.Count, Is.EqualTo(2));
            Assert.That(f.Cargo[1], Is.Not.SameAs(previous));
            Assert.That(f.Cargo[1].Count("food"), Is.EqualTo(4));
            Assert.That(f.Cargo[1].ReadLot(0).RemainingFraction, Is.EqualTo(1));
            f.Life.Advance(5);
            Assert.That(previous.Total, Is.Zero);
            Assert.That(f.Cargo[1].UsableCount("food"), Is.EqualTo(4));
            Assert.That(f.Cargo[1].ReadLot(0).RemainingFraction, Is.EqualTo(.5).Within(1e-9));
        }
    }
}
