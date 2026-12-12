using System;
using DungeonStory.World.Inventory;
using DungeonStory.World.Production;
using NUnit.Framework;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class ProductionRefillContractTests
    {
        private static StockLoad Load(string item, int units) => StockLoad.FromRequirements(new[] { (item, units) }, row => row);

        [Test]
        public void StartPermissionIsAQueryAndOnlyObserveChangesCycleHistory()
        {
            var plan=new ProductionRefillPlan(0,3);
            Assert.That(plan.CanStart(new ProductionSupply(0,0),1),Is.True);
            Assert.That(plan.Refilling,Is.False);
            plan.Observe(new ProductionSupply(0,0));
            Assert.That(plan.CanStart(new ProductionSupply(3,0),1),Is.False);
            Assert.That(plan.Refilling,Is.True);
            plan.Observe(new ProductionSupply(3,0));Assert.That(plan.Refilling,Is.False);
        }
        [Test]
        public void ThresholdIsInclusiveAndRefillingPersistsBetweenStartAndTarget()
        {
            var plan = new ProductionRefillPlan(2, 6);
            Assert.That(plan.CanStart(new ProductionSupply(3, 0), 1), Is.False);
            Assert.That(plan.CanStart(new ProductionSupply(2, 0), 1), Is.True);
            plan.Observe(new ProductionSupply(2,0));
            Assert.That(plan.CanStart(new ProductionSupply(4, 0), 1), Is.True);
            plan.Observe(new ProductionSupply(6, 0));
            Assert.That(plan.Refilling, Is.False);
            Assert.That(plan.CanStart(new ProductionSupply(5, 0), 1), Is.False);
            Assert.That(plan.CanStart(new ProductionSupply(2, 0), 1), Is.True);
        }

        [Test]
        public void PendingOutputPreventsDuplicateBatchesAndCancellationReopensDeficit()
        {
            var plan = new ProductionRefillPlan(1, 5);
            plan.Observe(new ProductionSupply(1,0));
            Assert.That(plan.CanStart(new ProductionSupply(1, 0), 2), Is.True);
            var pending = new ProductionSupply(1, 4);
            Assert.That(plan.CanStart(pending, 1), Is.False);
            Assert.That(plan.Refilling, Is.True, "Pending output alone must not end the refill cycle.");
            var view = plan.Read(pending, 2, 2, ProductionStockScope.Settlement);
            Assert.That(view.Ready, Is.EqualTo(1)); Assert.That(view.Committed, Is.EqualTo(4));
            Assert.That(view.InProgress, Is.EqualTo(2)); Assert.That(view.Remaining, Is.Zero);
            Assert.That(view.Scope, Is.EqualTo(ProductionStockScope.Settlement));
            Assert.That(plan.CanStart(new ProductionSupply(1, 2), 2), Is.True);
            plan.Observe(new ProductionSupply(5, 0)); Assert.That(plan.Refilling, Is.False);
        }

        [Test]
        public void SignedManualCommitmentsTriggerRefillWithoutClampingCoverage()
        {
            var plan = new ProductionRefillPlan(2, 8);
            var supply = new ProductionSupply(5, -4);
            Assert.That(supply.Coverage, Is.EqualTo(1));
            plan.Observe(supply);
            Assert.That(plan.CanStart(supply, 2), Is.True);
            Assert.That(plan.Remaining(supply), Is.EqualTo(7));
            plan.Observe(new ProductionSupply(8, -1)); Assert.That(plan.Refilling, Is.True);
            plan.Observe(new ProductionSupply(8, 0)); Assert.That(plan.Refilling, Is.False);
        }

        [Test]
        public void TwoUnitBatchCannotOvershootOddTarget()
        {
            var plan = new ProductionRefillPlan(0, 5);
            plan.Observe(new ProductionSupply(0,0));
            Assert.That(plan.CanStart(new ProductionSupply(0, 0), 2), Is.True);
            Assert.That(plan.CanStart(new ProductionSupply(2, 0), 2), Is.True);
            Assert.That(plan.CanStart(new ProductionSupply(4, 0), 2), Is.False);
            Assert.That(plan.Remaining(new ProductionSupply(4, 0)), Is.EqualTo(1));
            Assert.That(plan.CanStart(new ProductionSupply(4, 0), 0), Is.False);
            Assert.That(plan.CanStart(new ProductionSupply(4, 0), -1), Is.False);
        }

        [Test]
        public void LoweringTargetPauseConfigureAndConstructorRestorePreserveCycleIntent()
        {
            var plan = new ProductionRefillPlan(2, 8);
            plan.Observe(new ProductionSupply(2,0));
            Assert.That(plan.CanStart(new ProductionSupply(2, 0), 2), Is.True);
            plan.Pause(); plan.Observe(new ProductionSupply(8, 0));
            Assert.That(plan.Paused, Is.True); Assert.That(plan.Refilling, Is.True);
            Assert.That(plan.CanStart(new ProductionSupply(2, 0), 2), Is.False);
            var restored = new ProductionRefillPlan(plan.Start, plan.Target, plan.Paused, plan.Refilling);
            Assert.That(restored.Paused, Is.True); Assert.That(restored.Refilling, Is.True);
            restored.Configure(1, 4);
            Assert.That(restored.Paused, Is.False); Assert.That(restored.Refilling, Is.True);
            Assert.That(restored.CanStart(new ProductionSupply(3, 0), 2), Is.False);
            restored.Observe(new ProductionSupply(4, 0)); Assert.That(restored.Refilling, Is.False);
        }

        [Test]
        public void InvalidConfigureLeavesSettingsPauseAndCycleUnchanged()
        {
            var plan = new ProductionRefillPlan(2, 6, true, true);
            foreach (var pair in new[] { (-1, 6), (2, 0), (7, 6) })
            {
                Assert.Catch<ArgumentException>(() => plan.Configure(pair.Item1, pair.Item2));
                Assert.That(plan.Start, Is.EqualTo(2)); Assert.That(plan.Target, Is.EqualTo(6));
                Assert.That(plan.Paused, Is.True); Assert.That(plan.Refilling, Is.True);
            }
        }

        [Test]
        public void ReservedBatchPublishesEveryOutputAndSettlesOnlyOnceOrRefundsOnCancel()
        {
            var exchange = new StockExchange(12, null, null); var stock = exchange.Inventory;
            Assert.That(stock.TryAdd("raw", 4), Is.True);
            var outputs = StockLoad.FromRequirements(new[] { ("product", 2), ("byproduct", 1) }, row => row);
            Assert.That(exchange.TryReserve("batch", Load("raw", 4), outputs, out var ticket), Is.True);
            Assert.That(stock.ReadProductStock("product").Incoming, Is.EqualTo(2));
            Assert.That(stock.ReadProductStock("byproduct").Incoming, Is.EqualTo(1));
            Assert.That(stock.ReadProductStock("raw").Available, Is.Zero);
            Assert.That(ticket.Release(), Is.True); Assert.That(ticket.Release(), Is.False); Assert.That(ticket.Consume(), Is.False);
            Assert.That(stock.ReadProductStock("product").Incoming, Is.Zero); Assert.That(stock.Available("raw"), Is.EqualTo(4));
            Assert.That(exchange.TryReserve("retry", Load("raw", 4), outputs, out ticket), Is.True);
            Assert.That(ticket.Consume(), Is.True); Assert.That(ticket.Consume(), Is.False); Assert.That(ticket.Release(), Is.False);
            var product = stock.ReadProductStock("product");
            Assert.That(product.OnHand, Is.EqualTo(2)); Assert.That(product.Available, Is.EqualTo(2)); Assert.That(product.Incoming, Is.Zero);
            Assert.That(stock.Count("raw"), Is.Zero); Assert.That(stock.Count("byproduct"), Is.EqualTo(1));
        }

        [Test]
        public void IndividualIncomingAndOnHandUsePhysicalLedgerWithoutCountedDuplication()
        {
            var items = new ItemInstances(item => item == "product");
            var source = new StockInventory(4, requiresIdentity: item => item == "product");
            var destination = new StockInventory(4, requiresIdentity: item => item == "product");
            items.RegisterContainer("source", source); items.RegisterContainer("destination", destination);
            Assert.That(items.TryCreate("source", "product", out var id), Is.True);
            Assert.That(items.TryReserve(id, "carrier", "destination", out var claim), Is.True);
            Assert.That(source.ReadProductStock("product").OnHand, Is.EqualTo(1));
            Assert.That(source.ReadProductStock("product").Available, Is.Zero);
            Assert.That(destination.ReadProductStock("product").Incoming, Is.EqualTo(1));
            Assert.That(claim.Release(), Is.True);
            Assert.That(destination.ReadProductStock("product").Incoming, Is.Zero);
            Assert.That(source.ReadProductStock("product").Available, Is.EqualTo(1));
            Assert.That(source.Count("product"), Is.Zero); Assert.That(destination.Count("product"), Is.Zero);
            Assert.That(items.Capture().Length, Is.EqualTo(1));
        }
    }
}

