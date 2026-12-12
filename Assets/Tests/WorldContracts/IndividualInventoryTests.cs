using System;
using DungeonStory.World.Inventory;
using NUnit.Framework;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class IndividualInventoryTests
    {
        [Test]
        public void Production_PublishesOnlyTheCompletedMixedBatch_WithDistinctPhysicalOutputs()
        {
            var exchange = new StockExchange(8, _ => true, item => item == "sword", new[] { new InventoryStack("ore", 2) });
            var items = new ItemInstances(item => item == "sword"); items.RegisterContainer("workbench", exchange.Inventory);
            var produced = new System.Collections.Generic.List<ItemInstanceView>();
            bool observed = false, partial = false;
            void Observe()
            {
                observed = true; items.Collect("workbench", produced);
                partial |= produced.Count != 2 || exchange.Inventory.Count("ore") != 0 || exchange.Inventory.Count("slag") != 1;
            }
            exchange.Inventory.ContentsChanged += Observe;
            items.Changed += _ => Observe();
            var input = StockLoad.FromRequirements(new[] { (item: "ore", units: 2) }, row => row);
            var output = StockLoad.FromRequirements(new[] { (item: "sword", units: 2), (item: "slag", units: 1) }, row => row);
            Assert.That(exchange.TryApply(input, output, 1), Is.True);
            Assert.That(observed, Is.True); Assert.That(partial, Is.False);
            Assert.That(produced[0].Id, Is.Not.EqualTo(produced[1].Id));
            Assert.That(exchange.Inventory.CountedTotal, Is.EqualTo(1));
            Assert.That(exchange.Inventory.Total, Is.EqualTo(3));
        }
        private static bool IsIndividual(string item) => item == "longsword";
        private static int Mass(string item) => item == "longsword" ? 2000 : 1000;

        [Test]
        public void Reserve_SameIdentityRejectsSecondOwner_ReleasePreservesPhysicalItem()
        {
            var stock = new StockInventory(1, requiresIdentity: IsIndividual);
            var items = new ItemInstances(IsIndividual);
            items.RegisterContainer("warehouse", stock);
            Assert.That(items.TryCreate("warehouse", "longsword", out var id), Is.True);
            Assert.That(items.TryRead(id, out var before), Is.True);

            Assert.That(items.TryReserve(id, "resident-a", null, out var claim), Is.True);
            Assert.That(items.TryReserve(id, "resident-b", null, out _), Is.False);
            Assert.That(items.TryRead(id, out var reserved), Is.True);
            Assert.That(reserved.Reserved, Is.True);
            Assert.That(before.Reserved, Is.False, "A previously read view retains its values.");
            Assert.That(stock.Total, Is.EqualTo(1));

            Assert.That(claim.Release(), Is.True);
            Assert.That(claim.Release(), Is.False);
            Assert.That(items.TryRead(id, out var released), Is.True);
            Assert.That(released.Container, Is.EqualTo("warehouse"));
            Assert.That(released.Reserved, Is.False);
            Assert.That(stock.IndividualCount, Is.EqualTo(1));
            Assert.That(items.TryReserve(id, "resident-b", null, out var next), Is.True);
            Assert.That(next.Release(), Is.True);
        }

        [Test]
        public void Create_IndividualAndCountedItemsShareMassBudget()
        {
            var stock = new StockInventory(3, massGrams: Mass, requiresIdentity: IsIndividual);
            var items = new ItemInstances(IsIndividual);
            items.RegisterContainer("bag", stock);
            Assert.That(stock.TryAdd("ore", 1), Is.True);
            Assert.That(stock.TryAdd("longsword", 1), Is.False);
            Assert.That(items.TryCreate("bag", "ore", out _), Is.False);
            Assert.That(items.TryCreate("bag", "longsword", out _), Is.True);
            Assert.That(stock.TryAdd("ore", 1), Is.False);
            Assert.That(items.TryCreate("bag", "longsword", out _), Is.False);
            Assert.That(stock.Snapshot.Total, Is.EqualTo(2));
            Assert.That(stock.Snapshot.IndividualCount, Is.EqualTo(1));
            Assert.That(stock.Count("ore"), Is.EqualTo(1));
            Assert.That(stock.Count("longsword"), Is.Zero);
        }

        [Test]
        public void ReserveInbound_LastMassSpaceIsExclusive_ReleaseRestoresSpaceWithoutMovingItem()
        {
            var source = new StockInventory(4, massGrams: Mass, requiresIdentity: IsIndividual);
            var destination = new StockInventory(3, massGrams: Mass, requiresIdentity: IsIndividual);
            var items = new ItemInstances(IsIndividual);
            items.RegisterContainer("source", source);
            items.RegisterContainer("destination", destination);
            Assert.That(destination.TryAdd("ore", 1), Is.True);
            Assert.That(items.TryCreate("source", "longsword", out var first), Is.True);
            Assert.That(items.TryCreate("source", "longsword", out var second), Is.True);

            Assert.That(items.TryReserve(first, "resident-a", "destination", out var claim), Is.True);
            Assert.That(items.TryReserve(second, "resident-b", "destination", out _), Is.False);
            Assert.That(destination.TryAdd("ore", 1), Is.False);
            Assert.That(destination.IndividualCount, Is.Zero);
            Assert.That(claim.Release(), Is.True);
            Assert.That(items.TryRead(first, out var cancelled), Is.True);
            Assert.That(cancelled.Container, Is.EqualTo("source"));
            Assert.That(source.IndividualCount, Is.EqualTo(2));
            Assert.That(items.TryReserve(second, "resident-b", "destination", out var next), Is.True);
            Assert.That(next.TransferTo("destination"), Is.True);
            Assert.That(next.Release(), Is.True);
            Assert.That(destination.IndividualCount, Is.EqualTo(1));
            Assert.That(destination.Count("ore"), Is.EqualTo(1));
            Assert.That(source.IndividualCount, Is.EqualTo(1));
        }

        [Test]
        public void Transfer_ClaimMovesOnlySelectedLongsword_AndRetainsIdentityAndCondition()
        {
            var source = new StockInventory(2, requiresIdentity: IsIndividual);
            var destination = new StockInventory(1, requiresIdentity: IsIndividual);
            var items = new ItemInstances(IsIndividual);
            items.RegisterContainer("source", source);
            items.RegisterContainer("bag", destination);
            Assert.That(items.TryCreate("source", "longsword", out var first), Is.True);
            Assert.That(items.TryCreate("source", "longsword", out var selected), Is.True);
            Assert.That(items.TryWear(selected, 0.25), Is.True);
            Assert.That(items.TryReserve(selected, "resident", "bag", out var claim), Is.True);
            Assert.That(claim.TransferTo("bag"), Is.True);
            Assert.That(claim.Release(), Is.True);

            Assert.That(items.TryRead(selected, out var moved), Is.True);
            Assert.That(moved.Id, Is.EqualTo(selected));
            Assert.That(moved.Container, Is.EqualTo("bag"));
            Assert.That(moved.Condition, Is.EqualTo(0.75));
            Assert.That(items.TryRead(first, out var untouched), Is.True);
            Assert.That(untouched.Container, Is.EqualTo("source"));
            Assert.That(untouched.Condition, Is.EqualTo(1));
            Assert.That(source.Total + destination.Total, Is.EqualTo(2));
        }

        [Test]
        public void Restore_CapturedReservationResumes_AndTransfersSamePhysicalItem()
        {
            var original = new ItemInstances(IsIndividual);
            original.RegisterContainer("source", new StockInventory(1, requiresIdentity: IsIndividual));
            original.RegisterContainer("bag", new StockInventory(1, requiresIdentity: IsIndividual));
            Assert.That(original.TryCreate("source", "longsword", out var id), Is.True);
            Assert.That(original.TryWear(id, 0.4), Is.True);
            Assert.That(original.TryReserve(id, "resident", "bag", out _), Is.True);
            var saved = original.Capture();

            var source = new StockInventory(1, requiresIdentity: IsIndividual);
            var bag = new StockInventory(1, requiresIdentity: IsIndividual);
            var restored = new ItemInstances(IsIndividual);
            restored.RegisterContainer("source", source);
            restored.RegisterContainer("bag", bag);
            restored.Restore(saved);
            Assert.That(bag.TryAdd("ore", 1), Is.False);
            Assert.That(restored.TryResumeReservation(id, "other-resident", out _), Is.False);
            Assert.That(restored.TryResumeReservation(id, "resident", out var claim), Is.True);
            Assert.That(claim.TransferTo("bag"), Is.True);
            Assert.That(claim.Release(), Is.True);
            Assert.That(restored.TryRead(id, out var view), Is.True);
            Assert.That(view.Container, Is.EqualTo("bag"));
            Assert.That(view.Condition, Is.EqualTo(0.6).Within(1e-12));
            Assert.That(source.Total, Is.Zero);
            Assert.That(bag.IndividualCount, Is.EqualTo(1));
        }

        [Test]
        public void Restore_InvalidLaterRecordRejectsBatch_WithoutPhysicalItemsOrInboundHolds()
        {
            var source = new StockInventory(1, requiresIdentity: IsIndividual);
            var bag = new StockInventory(1, requiresIdentity: IsIndividual);
            var items = new ItemInstances(IsIndividual);
            items.RegisterContainer("source", source);
            items.RegisterContainer("bag", bag);
            var saved = new[]
            {
                new SavedItemInstance { id = "valid", item = "longsword", container = "source", condition = 1,
                    reservation = "resident", destination = "bag" },
                new SavedItemInstance { id = "invalid", item = "longsword", container = "missing", condition = 1 }
            };

            Assert.Throws<ArgumentException>(() => items.Restore(saved));
            Assert.That(items.TryRead("valid", out _), Is.False);
            Assert.That(items.Capture(), Is.Empty);
            Assert.That(source.Total, Is.Zero);
            Assert.That(bag.Total, Is.Zero);
            Assert.That(source.TryAdd("ore", 1), Is.True);
            Assert.That(bag.TryAdd("ore", 1), Is.True);
        }
    }
}
