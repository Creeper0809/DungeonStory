using DungeonStory.World.Inventory;
using NUnit.Framework;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class GuerillaProductTransferTests
    {
        private const string Product = "longsword";
        private static bool Individual(string item) => item == Product;
        private static StockInventory Stock(int capacity = 10) =>
            new StockInventory(capacity, massGrams: item => item == Product ? 2000 : 1000, requiresIdentity: Individual);

        [Test]
        public void Transfer_PreservesIdentitiesAndCondition_ExcludesReservedItem_AndPublishesCompletedBatch()
        {
            var source = Stock(); var target = Stock(); var items = new ItemInstances(Individual);
            items.RegisterContainer("source", source); items.RegisterContainer("target", target);
            Assert.That(items.TryCreate("source", Product, out var first), Is.True);
            Assert.That(items.TryCreate("source", Product, out var second), Is.True);
            Assert.That(items.TryCreate("source", Product, out var held), Is.True);
            Assert.That(items.TryWear(first, .25), Is.True);
            Assert.That(items.TryReserve(held, "other", null, out var claim), Is.True);
            Assert.That(source.ProductAvailable(Product), Is.EqualTo(2));
            int observations = 0;
            bool partial = false;
            source.ContentsChanged += () => { observations++; partial |= target.IndividualCount != 2 || source.IndividualCount != 1; };
            Assert.That(source.Transfers.TryTransferProductTo(target.Transfers, Product, 2), Is.True);
            Assert.That(observations, Is.EqualTo(1)); Assert.That(partial, Is.False);
            Assert.That(items.TryRead(first, out var moved), Is.True);
            Assert.That(moved.Container, Is.EqualTo("target")); Assert.That(moved.Condition, Is.EqualTo(.75));
            Assert.That(items.TryRead(second, out moved), Is.True); Assert.That(moved.Container, Is.EqualTo("target"));
            Assert.That(items.TryRead(held, out var reserved), Is.True);
            Assert.That(reserved.Container, Is.EqualTo("source")); Assert.That(reserved.Reserved, Is.True);
            Assert.That(target.Transfers.TryTransferProductTo(source.Transfers, Product, 2), Is.True);
            Assert.That(items.TryRead(first, out moved), Is.True); Assert.That(moved.Container, Is.EqualTo("source"));
            Assert.That(moved.Condition, Is.EqualTo(.75)); Assert.That(claim.Release(), Is.True);
        }

        [Test]
        public void Transfer_IncomingClaimAndCountedWeightRejectWholeBatch_ReleaseAllowsTransfer()
        {
            var source = Stock(); var target = Stock(7); var pending = Stock();
            var items = new ItemInstances(Individual);
            items.RegisterContainer("source", source); items.RegisterContainer("target", target); items.RegisterContainer("pending", pending);
            Assert.That(items.TryCreate("source", Product, out var first), Is.True);
            Assert.That(items.TryCreate("source", Product, out var second), Is.True);
            Assert.That(items.TryCreate("pending", Product, out var inbound), Is.True);
            Assert.That(target.TryAdd("ore", 2), Is.True);
            Assert.That(items.TryReserve(inbound, "incoming", "target", out var claim), Is.True);
            Assert.That(target.FreeProductUnits(Product), Is.EqualTo(1));
            long revision = items.Revision, sourceRevision = source.Revision, targetRevision = target.Revision;
            Assert.That(source.Transfers.TryTransferProductTo(target.Transfers, Product, 2), Is.False);
            Assert.That(items.Revision, Is.EqualTo(revision)); Assert.That(source.Revision, Is.EqualTo(sourceRevision));
            Assert.That(target.Revision, Is.EqualTo(targetRevision)); Assert.That(target.IndividualCount, Is.Zero);
            Assert.That(items.TryRead(first, out var unchanged), Is.True); Assert.That(unchanged.Container, Is.EqualTo("source"));
            Assert.That(items.TryRead(second, out unchanged), Is.True); Assert.That(unchanged.Container, Is.EqualTo("source"));
            Assert.That(claim.Release(), Is.True);
            Assert.That(source.Transfers.TryTransferProductTo(target.Transfers, Product, 2, .5), Is.False);
            Assert.That(source.Transfers.TryTransferProductTo(target.Transfers, Product, 2), Is.True);
        }

        [Test]
        public void Transfer_DifferentLedgerUnregisteredAndSameContainer_AreRejected()
        {
            var source = Stock(); var target = Stock(); var unregistered = Stock();
            var items = new ItemInstances(Individual); var other = new ItemInstances(Individual);
            items.RegisterContainer("source", source); other.RegisterContainer("target", target);
            Assert.That(items.TryCreate("source", Product, out var id), Is.True);
            long revision = items.Revision;
            Assert.That(source.Transfers.TryTransferProductTo(target.Transfers, Product, 1), Is.False);
            Assert.That(source.Transfers.TryTransferProductTo(unregistered.Transfers, Product, 1), Is.False);
            Assert.That(source.Transfers.TryTransferProductTo(source.Transfers, Product, 1), Is.False);
            Assert.That(items.Revision, Is.EqualTo(revision));
            Assert.That(items.TryRead(id, out var original), Is.True); Assert.That(original.Container, Is.EqualTo("source"));
            Assert.That(source.ProductAvailable(Product), Is.EqualTo(1)); Assert.That(target.Total, Is.Zero);
        }

        [Test]
        public void Transfer_ZeroConditionDoesNotCountAsAvailable_InsufficientBatchMovesNothing()
        {
            var source = Stock(); var target = Stock(); var items = new ItemInstances(Individual);
            items.RegisterContainer("source", source); items.RegisterContainer("target", target);
            Assert.That(items.TryCreate("source", Product, out var broken), Is.True);
            Assert.That(items.TryCreate("source", Product, out var sound), Is.True);
            Assert.That(items.TryWear(broken, 1), Is.True);
            Assert.That(source.ReadProductStock(Product).OnHand, Is.EqualTo(2));
            Assert.That(source.ProductAvailable(Product), Is.EqualTo(1));
            long revision = items.Revision;
            Assert.That(source.Transfers.TryTransferProductTo(target.Transfers, Product, 2), Is.False);
            Assert.That(items.Revision, Is.EqualTo(revision)); Assert.That(target.Total, Is.Zero);
            Assert.That(source.Transfers.TryTransferProductTo(target.Transfers, Product, 1), Is.True);
            Assert.That(items.TryRead(sound, out var moved), Is.True); Assert.That(moved.Container, Is.EqualTo("target"));
            Assert.That(items.TryRead(broken, out var remaining), Is.True); Assert.That(remaining.Container, Is.EqualTo("source"));
            Assert.That(source.ProductAvailable(Product), Is.Zero);
        }

        [Test]
        public void Transfer_CountedFoodKeepsExistingLotAge_AndOtherReservation()
        {
            var life = new StockLifecycle();
            Assert.That(life.TryRegisterDefinition("meal", new PerishabilityDefinition("meal-life", 10,
                new TemperatureAgeRate(20, 1))), Is.True);
            life.ObserveClimate("source", 20); life.ObserveClimate("target", 20);
            var source = new StockInventory(10); var target = new StockInventory(10);
            life.Bind(source, "source"); life.Bind(target, "target");
            Assert.That(source.TryAdd("meal", 4), Is.True); life.Advance(3);
            Assert.That(source.TryReserve("other", "meal", 1, out var held), Is.True);
            Assert.That(source.Transfers.TryTransferProductTo(target.Transfers, "meal", 3), Is.True);
            Assert.That(source.ProductAvailable("meal"), Is.Zero); Assert.That(target.ProductAvailable("meal"), Is.EqualTo(3));
            Assert.That(source.ReadLot(0).RemainingFraction, Is.EqualTo(.7).Within(1e-9));
            Assert.That(target.ReadLot(0).RemainingFraction, Is.EqualTo(.7).Within(1e-9));
            life.Advance(2); Assert.That(target.ReadLot(0).RemainingFraction, Is.EqualTo(.5).Within(1e-9));
            Assert.That(held.Holds("meal", 1), Is.True); Assert.That(held.Release(), Is.True);
        }
    }
}
