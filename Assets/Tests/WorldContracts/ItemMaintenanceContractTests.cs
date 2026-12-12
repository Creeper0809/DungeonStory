using DungeonStory.World.Inventory;
using NUnit.Framework;

namespace DungeonStory.Tests.WorldContracts
{
    public static class ItemMaintenanceContractTests
    {
        public static void Verify()
        {
            BrokenItemRepairsInPlaceAndCompletesOnce();
            CancellationPreservesTargetAndMaterials();
            DismantlingUsesFreedSpaceAndPublishesCompletedExchange();
            ConflictingClaimsAndMissingInputsPreserveReservations();
            ForeignStockAndRejectedOutputCannotReserveTarget();
        }
        [Test] public static void PublicItemMaintenanceContracts() => Verify();
        private static StockLoad Load(string item, int units) =>
            StockLoad.FromRequirements(new[] { (item, units) }, row => row);
        private sealed class Fixture
        {
            internal readonly ItemInstances Items = new(item => item == "coat");
            internal readonly StockExchange Stock;
            internal readonly string Target;
            internal Fixture(int capacity = 5)
            {
                Stock = new StockExchange(capacity, item => item == "coat" || item == "cloth", item => item == "coat");
                Items.RegisterContainer("bench", Stock.Inventory);
                Assert.That(Items.TryCreate("bench", "coat", out var target), Is.True);
                Target = target;
            }
            internal ItemInstanceView Read()
            { Assert.That(Items.TryRead(Target, out var view), Is.True); return view; }
        }
        private static void BrokenItemRepairsInPlaceAndCompletesOnce()
        {
            var f = new Fixture();
            Assert.That(f.Stock.Inventory.TryAdd("cloth", 2), Is.True);
            Assert.That(f.Items.TryWear(f.Target, 1), Is.True);
            Assert.That(f.Read().Condition, Is.Zero);
            Assert.That(f.Stock.Inventory.IndividualCount, Is.EqualTo(1));
            Assert.That(f.Items.TryReserveMaintenance(f.Target, "repair", f.Stock, Load("cloth", 1), default, false, .9, out var work), Is.True);
            bool observed = false;
            f.Items.Changed += id =>
            {
                if (id != f.Target) return;
                observed = f.Read().Condition == .9 && !f.Read().Reserved && f.Stock.Inventory.Count("cloth") == 1 && work.State == StockReservationState.Closed;
            };
            Assert.That(work.Consume(), Is.True);
            Assert.That(observed, Is.True);
            Assert.That(f.Read().Id, Is.EqualTo(f.Target));
            Assert.That(work.Consume(), Is.False);
            Assert.That(work.Release(), Is.False);
            Assert.That(f.Stock.Inventory.Count("cloth"), Is.EqualTo(1));
        }
        private static void CancellationPreservesTargetAndMaterials()
        {
            var f = new Fixture();
            Assert.That(f.Items.TryWear(f.Target, .7), Is.True);
            Assert.That(f.Stock.Inventory.TryAdd("cloth", 2), Is.True);
            Assert.That(f.Items.TryReserveMaintenance(f.Target, "repair", f.Stock, Load("cloth", 1), default, false, 1, out var work), Is.True);
            Assert.That(f.Stock.Inventory.Available("cloth"), Is.EqualTo(1));
            Assert.That(work.Release(), Is.True);
            Assert.That(work.State, Is.EqualTo(StockReservationState.Closed));
            Assert.That(f.Read().Condition, Is.EqualTo(.3).Within(1e-9));
            Assert.That(f.Read().Reserved, Is.False);
            Assert.That(f.Stock.Inventory.Count("cloth"), Is.EqualTo(2));
            Assert.That(f.Stock.Inventory.Available("cloth"), Is.EqualTo(2));
            Assert.That(work.Consume(), Is.False);
            Assert.That(work.Release(), Is.False);
        }
        private static void DismantlingUsesFreedSpaceAndPublishesCompletedExchange()
        {
            var f = new Fixture(1);
            Assert.That(f.Items.TryWear(f.Target, 1), Is.True);
            Assert.That(f.Items.CanReserveMaintenance(f.Target, f.Stock, default, Load("cloth", 1), true, 0), Is.True);
            Assert.That(f.Items.TryReserveMaintenance(f.Target, "salvage", f.Stock, default, Load("cloth", 1), true, 0, out var work), Is.True);
            bool observed = false;
            f.Items.Changed += id =>
            {
                if (id == f.Target) observed = !f.Items.TryRead(id, out _) && f.Stock.Inventory.IndividualCount == 0 && f.Stock.Inventory.Count("cloth") == 1;
            };
            Assert.That(work.Consume(), Is.True);
            Assert.That(observed, Is.True);
            Assert.That(f.Items.TryRead(f.Target, out _), Is.False);
            Assert.That(f.Stock.Inventory.Total, Is.EqualTo(1));
            Assert.That(work.Consume(), Is.False);
            Assert.That(f.Stock.Inventory.Count("cloth"), Is.EqualTo(1));
        }
        private static void ConflictingClaimsAndMissingInputsPreserveReservations()
        {
            var f = new Fixture();
            Assert.That(f.Items.TryWear(f.Target, .5), Is.True);
            Assert.That(f.Stock.Inventory.TryAdd("cloth", 2), Is.True);
            Assert.That(f.Items.TryReserve(f.Target, "wearer", null, out var worn), Is.True);
            Assert.That(f.Items.TryReserveMaintenance(f.Target, "repair", f.Stock, Load("cloth", 1), default, false, 1, out _), Is.False);
            Assert.That(worn.State, Is.EqualTo(StockReservationState.Held));
            Assert.That(worn.Release(), Is.True);
            Assert.That(f.Stock.Inventory.TryReserve("other", "cloth", 2, out var other), Is.True);
            Assert.That(f.Items.TryReserveMaintenance(f.Target, "repair", f.Stock, Load("cloth", 1), default, false, 1, out _), Is.False);
            Assert.That(f.Read().Reserved, Is.False);
            Assert.That(other.State, Is.EqualTo(StockReservationState.Held));
            Assert.That(other.Release(), Is.True);
            Assert.That(f.Stock.Inventory.Available("cloth"), Is.EqualTo(2));
        }
        private static void ForeignStockAndRejectedOutputCannotReserveTarget()
        {
            var f = new Fixture();
            var foreign = new StockExchange(5, _ => true, item => item == "coat");
            Assert.That(f.Items.TryReserveMaintenance(f.Target, "salvage", foreign, default, Load("cloth", 1), true, 0, out _), Is.False);
            Assert.That(f.Items.TryReserveMaintenance(f.Target, "salvage", f.Stock, default, Load("stone", 1), true, 0, out _), Is.False);
            Assert.That(f.Read().Reserved, Is.False);
            Assert.That(f.Items.TryWear(f.Target, .4), Is.True);
            Assert.That(f.Items.TryReserveMaintenance(f.Target, "invalid-repair", f.Stock, default, Load("cloth", 1), false, 1, out _), Is.False);
            Assert.That(f.Read().Reserved, Is.False);
        }
    }
}
