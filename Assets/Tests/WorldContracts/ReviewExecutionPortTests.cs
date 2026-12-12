using System.Linq;
using DungeonStory.World.Expeditions;
using DungeonStory.World.Spatial;
using DungeonStory.World.Trade;
using NUnit.Framework;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class ReviewExecutionPortTests
    {
        [Test]
        public void InformationPayment_RequiresActiveSourceAndFunds_AndUsesSameBalance()
        {
            bool accepts = true, raid = false;
            var trading = new CaravanTrading(null, () => 20, () => accepts, () => raid, _ => true,
                (_, _, _) => true, (_, _, _, cargo) => cargo.Consume());
            trading.Configure(new[] { new CaravanDefinition("merchant", "Merchant", new[] {
                new CaravanOffer("wood", TradeDirection.Buy, 1, 1) }) });
            var market = trading.Market;
            var payments = trading.InformationPayments;
            Assert.That((object)market, Is.Not.InstanceOf<IInformationPayment>());
            Assert.That((object)payments, Is.Not.InstanceOf<CaravanMarket>());
            Assert.That((object)payments, Is.Not.InstanceOf<CaravanTrading>());
            Assert.That(payments.TryPay("merchant", 5, out var reason), Is.False);
            Assert.That(reason, Is.Not.Empty);
            Assert.That(market.Balance, Is.EqualTo(20));
            Assert.That(market.TryRequestVisit("merchant", new CellCoord(0, 0), out reason), Is.True, reason);
            Assert.That(payments.TryPay("other-source", 5, out reason), Is.False);
            Assert.That(reason, Is.Not.Empty);
            Assert.That(payments.TryPay("merchant", -1, out _), Is.False);
            Assert.That(payments.TryPay("merchant", 21, out _), Is.False);
            accepts = false;
            Assert.That(payments.TryPay("merchant", 5, out _), Is.False);
            accepts = true; raid = true;
            Assert.That(payments.TryPay("merchant", 5, out _), Is.False);
            Assert.That(market.Balance, Is.EqualTo(20));
            raid = false;
            Assert.That(payments.TryPay("merchant", 7, out reason), Is.True, reason);
            Assert.That(market.Balance, Is.EqualTo(13));
            Assert.That(payments.TryPay("merchant", 14, out _), Is.False);
            Assert.That(market.Balance, Is.EqualTo(13));
            Assert.That(payments.TryPay("merchant", 13, out reason), Is.True, reason);
            Assert.That(market.Balance, Is.Zero);
        }
        [Test]
        public void PullExecution_RemainsAvailableDuringTick_AndRejectsWrongSiteOrActor()
        {
            var f = new GuardDisplacementTests.Fixture();
            Assert.That((object)f.Map, Is.Not.InstanceOf<ExpeditionSimulation>());
            Assert.That(f.Simulation.TryPull(ExpeditionContractTests.Fort, "missing", new CellCoord(0, 0)), Is.False);
            f.Depart();
            var guard = f.Map.Guards.First();
            f.AcceptsCommands = false;
            var original = guard.Cell;
            Assert.That(f.Simulation.TryPull("wrong-site", guard.Id, new CellCoord(original.X - 1, original.Y)), Is.False);
            Assert.That(f.Simulation.TryPull(ExpeditionContractTests.Fort, "missing", original), Is.False);
            Assert.That(f.Map.Guards.First(g => g.Id == guard.Id).Cell, Is.EqualTo(original));
            bool moved = false;
            foreach (int direction in new[] { -1, 1 })
            {
                var target = new CellCoord(original.X + direction, original.Y);
                if (!f.Simulation.TryPull(ExpeditionContractTests.Fort, guard.Id, target)) continue;
                Assert.That(f.Map.Guards.First(g => g.Id == guard.Id).Cell, Is.EqualTo(target));
                moved = true;
                break;
            }
            Assert.That(moved, Is.True, "Combat execution must remain active while player commands are closed.");
        }
    }
}
