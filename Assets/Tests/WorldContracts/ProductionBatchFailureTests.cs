using System;
using DungeonStory.World.Inventory;
using DungeonStory.World.Production;
using NUnit.Framework;

namespace DungeonStory.Tests.WorldContracts
{
    public static class ProductionBatchFailureTests
    {
        private sealed class Recipe : IProductionRecipe
        {
            private readonly StockLoad input = StockLoad.FromRequirements(new[] { ("ore", 1) }, x => x);
            private readonly StockLoad output = StockLoad.FromRequirements(new[] { ("ingot", 2) }, x => x);
            internal StockExchange.Reservation Ticket { get; private set; }
            public int UnitsPerBatch => 2;

            public bool TryReserve(StockExchange stock, string owner, out StockExchange.Reservation materials)
            {
                bool reserved = stock.TryReserve(owner, input, output, out materials);
                Ticket = materials;
                return reserved;
            }
        }

        [Test]
        public static void ReleaseFailurePreservesActiveBatch()
        {
            var order = new ProductionOrder(4);
            var recipe = new Recipe();
            var stock = new StockExchange(2, null, null);
            var inputs = new ProductionBatchInputs(recipe, stock);
            Assert.That(order.TryStart(0, inputs, "kiln"), Is.False);
            Assert.That(order.InProgress, Is.Zero);
            Assert.That(stock.Inventory.TryAdd("ore", 1), Is.True);
            Assert.That(order.TryStart(0, inputs, "kiln"), Is.True);
            Assert.That(order.TryStart(0, inputs, "kiln"), Is.False);

            // Invalidate the original ticket, then reserve the very same physical material again.
            Assert.That(recipe.Ticket.Release(), Is.True);
            var successor = new ProductionOrder(2);
            Assert.That(successor.TryStart(0, inputs, "kiln"), Is.True);
            Assert.Throws<InvalidOperationException>(() => order.Cancel());
            Assert.Throws<InvalidOperationException>(() => order.ReviseTarget(1, 0));
            Assert.Throws<InvalidOperationException>(() => order.Finish());
            Assert.That(order.Target, Is.EqualTo(4));
            Assert.That(order.InProgress, Is.EqualTo(2));
            Assert.That(order.Remaining(0), Is.EqualTo(2));
            Assert.That(stock.Inventory.Available("ore"), Is.Zero);
            successor.Finish();
            Assert.That(successor.InProgress, Is.Zero);
            Assert.That(stock.Inventory.Count("ingot"), Is.EqualTo(2));
            Assert.That(stock.Inventory.Count("ore"), Is.Zero);
        }
    }
}
