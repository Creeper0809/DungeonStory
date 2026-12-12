using DungeonStory.World.Inventory;
using NUnit.Framework;

namespace DungeonStory.Tests.WorldContracts
{
    public static class ProductionStockTests
    {
        [Test]
        public static void ImmediateAndReservedExchangesApplyTheSameStockAndSingleNotification()
        {
            var inputs = StockLoad.FromRequirements(new[] { ("ore", 2), ("flux", 1) }, row => row);
            var outputs = StockLoad.FromRequirements(new[] { ("ingot", 3), ("slag", 1) }, row => row);
            foreach (bool reserved in new[] { false, true })
            {
                var exchange = new StockExchange(10, null, null);
                var stock = exchange.Inventory;
                Assert.That(stock.TryAdd("ore", 4), Is.True);
                Assert.That(stock.TryAdd("flux", 2), Is.True);
                int notifications = 0;
                stock.ContentsChanged += () => notifications++;
                if (reserved)
                {
                    for (int i = 0; i < 2; i++)
                    {
                        Assert.That(exchange.TryReserve("kiln", inputs, outputs, out var ticket), Is.True);
                        int before = notifications;
                        Assert.That(ticket.Consume(), Is.True);
                        Assert.That(notifications, Is.EqualTo(before + 1));
                        Assert.That(ticket.Consume(), Is.False);
                        Assert.That(notifications, Is.EqualTo(before + 1));
                    }
                }
                else
                {
                    Assert.That(exchange.TryApply(inputs, outputs, 2), Is.True);
                    Assert.That(notifications, Is.EqualTo(1));
                    Assert.That(exchange.TryApply(inputs, outputs, 1), Is.False);
                    Assert.That(notifications, Is.EqualTo(1));
                }
                Assert.That(stock.Count("ore"), Is.Zero);
                Assert.That(stock.Count("flux"), Is.Zero);
                Assert.That(stock.Count("ingot"), Is.EqualTo(6));
                Assert.That(stock.Count("slag"), Is.EqualTo(2));
                Assert.That(stock.Total, Is.EqualTo(8));
                Assert.That(stock.AvailableSpace, Is.EqualTo(2));
            }
        }

        [Test]
        public static void ReservationsProtectInputsAndOutputSpace()
        {
            static StockLoad Load(string item, int units) =>
                StockLoad.FromRequirements(new[] { (item, units) }, row => row);

            var exchange = new StockExchange(6, null, null);
            var stock = exchange.Inventory;
            Assert.That(stock.TryAdd("ore", 2), Is.True);
            var ore = Load("ore", 2);
            var castings = Load("casting", 4);
            var crystals = Load("crystal", 2);

            // The liquid is held by the facility. Only its product occupies this inventory.
            Assert.That(exchange.TryReserve("evaporator", default, crystals, out var liquid), Is.True);
            Assert.That(exchange.TryReserve("evaporator", default, crystals, out _), Is.False);
            Assert.That(stock.AvailableSpace, Is.EqualTo(2));
            Assert.That(exchange.TryReserve("foundry", ore, castings, out var solid), Is.True);
            Assert.That(stock.AvailableSpace, Is.Zero);
            Assert.That(stock.TryTake("ore", 1), Is.False);
            Assert.That(stock.TryAdd("crate", 1), Is.False);
            Assert.That(exchange.TryReserve("other", default, crystals, out _), Is.False);

            Assert.That(solid.Release(), Is.True);
            Assert.That(stock.Available("ore"), Is.EqualTo(2));
            Assert.That(stock.AvailableSpace, Is.EqualTo(2));
            Assert.That(exchange.TryReserve("foundry", ore, castings, out var retry), Is.True);
            Assert.That(solid.Consume(), Is.False);
            Assert.That(solid.Release(), Is.False);
            Assert.That(retry.Consume(), Is.True);
            Assert.That(retry.Consume(), Is.False);
            Assert.That(liquid.Consume(), Is.True);
            Assert.That(liquid.Release(), Is.False);
            Assert.That(stock.Count("ore"), Is.Zero);
            Assert.That(stock.Count("casting"), Is.EqualTo(4));
            Assert.That(stock.Count("crystal"), Is.EqualTo(2));
            Assert.That(stock.AvailableSpace, Is.Zero);

            Assert.That(stock.TryReserve("hauler", "casting", 2, out var delivery), Is.True);
            Assert.That(delivery.TryConsumeIf("foreign", "casting", 2, () => true), Is.False);
            Assert.That(stock.Available("casting"), Is.EqualTo(2));
            Assert.That(delivery.TryConsumeIf("hauler", "casting", 2, () => true), Is.True);
            Assert.That(stock.Count("casting"), Is.EqualTo(2));
        }
    }
}
