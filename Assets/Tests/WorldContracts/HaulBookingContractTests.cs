using DungeonStory.World.Hauling;
using DungeonStory.World.Inventory;
using NUnit.Framework;

namespace DungeonStory.Tests.WorldContracts
{
    public static class HaulBookingContractTests
    {
        private sealed class InventorySource : IHaulSource<PickupReservation>
        {
            internal readonly StockInventory Stock;
            internal InventorySource(StockInventory stock) => Stock = stock;
            public bool TryReserve(string carrier, string item, int units, out PickupReservation ticket, StockUse use = StockUse.Usable) =>
                Stock.TryReservePickup(carrier, item, units, out ticket, use);
        }

        private static StockLifecycle Life(StockInventory source, StockInventory bag)
        {
            var life = new StockLifecycle();
            Assert.That(life.TryRegisterDefinition("food", new PerishabilityDefinition("haul-food", 10,
                new TemperatureAgeRate(20, 1))), Is.True);
            life.ObserveClimate("warm", 20);
            life.Bind(source, "warm"); life.Bind(bag, "warm");
            return life;
        }

        [Test]
        public static void ExpiredRealPickup_CollectionRejectsAndReleasesEveryDestinationClaim()
        {
            var stock = new StockInventory(4);
            var bag = new StockInventory(4);
            var life = Life(stock, bag);
            Assert.That(stock.TryAdd("food", 3), Is.True);
            var first = new Destination("first", 2);
            var second = new Destination("second", 1);
            var booking = new HaulBooking<PickupReservation, StockInventory>();
            Assert.That(booking.TryStart(new InventorySource(stock), "porter", new HaulLine(first, "food", 2)), Is.True);
            Assert.That(booking.TryAddPickup(new HaulLine(second, "food", 1)), Is.True);
            Assert.That(stock.Available("food"), Is.Zero);
            life.Advance(11);
            Assert.That(booking.IsPickupUsable, Is.False);
            Assert.That(booking.TryCollect(bag, 1), Is.False);
            Assert.That(first.Held, Is.Zero);
            Assert.That(second.Held, Is.Zero);
            Assert.That(booking.Current.Destination, Is.Null);
            Assert.That(booking.Additional, Is.Empty);
            Assert.That(bag.Count("food"), Is.Zero);
            Assert.That(stock.Count("food"), Is.EqualTo(3));
            Assert.That(stock.Available("food", StockUse.Disposal), Is.EqualTo(3));
            Assert.That(stock.TryReservePickup("cleaner", "food", 3, out var waste, StockUse.Disposal), Is.True);
            waste.Release();
        }

        [Test]
        public static void DisposalBooking_RejectsFreshStock_ThenCollectsOnlySpoiledPhysicalUnits()
        {
            var stock = new StockInventory(4);
            var bag = new StockInventory(4);
            var life = Life(stock, bag);
            Assert.That(stock.TryAdd("food", 2), Is.True);
            var target = new Destination("pit", 2);
            var booking = new HaulBooking<PickupReservation, StockInventory>();
            var line = new HaulLine(target, "food", 2, StockUse.Disposal);
            Assert.That(booking.TryStart(new InventorySource(stock), "cleaner", line), Is.False);
            Assert.That(target.Held, Is.Zero);
            Assert.That(stock.Available("food"), Is.EqualTo(2));
            life.Advance(11);
            Assert.That(stock.TryAdd("food", 1), Is.True);
            Assert.That(booking.TryStart(new InventorySource(stock), "cleaner", line), Is.True);
            Assert.That(booking.IsPickupUsable, Is.True);
            Assert.That(booking.TryCollect(bag, 1), Is.True);
            Assert.That(bag.SpoiledCount("food"), Is.EqualTo(2));
            Assert.That(bag.UsableCount("food"), Is.Zero);
            Assert.That(stock.Count("food"), Is.EqualTo(1));
            Assert.That(stock.UsableCount("food"), Is.EqualTo(1));
            booking.Cancel();
            Assert.That(target.Held, Is.Zero);
            Assert.That(bag.Count("food"), Is.EqualTo(2));
        }

        [Test]
        public static void DisposalBooking_RejectsMixedUseExtension_AndCancelReleasesSourceAndDestination()
        {
            var stock = new StockInventory(4);
            var bag = new StockInventory(4);
            var life = Life(stock, bag);
            Assert.That(stock.TryAdd("food", 2), Is.True);
            life.Advance(11);
            Assert.That(stock.TryAdd("food", 1), Is.True);
            var pit = new Destination("pit", 2);
            var shelf = new Destination("shelf", 1);
            var booking = new HaulBooking<PickupReservation, StockInventory>();
            Assert.That(booking.TryStart(new InventorySource(stock), "cleaner", new HaulLine(pit, "food", 2, StockUse.Disposal)), Is.True);
            Assert.That(booking.TryAddPickup(new HaulLine(shelf, "food", 1)), Is.False);
            Assert.That(shelf.Held, Is.Zero);
            Assert.That(pit.Held, Is.EqualTo(2));
            Assert.That(stock.Available("food"), Is.EqualTo(1));
            Assert.That(stock.Available("food", StockUse.Disposal), Is.Zero);
            booking.Cancel();
            Assert.That(pit.Held, Is.Zero);
            Assert.That(stock.Available("food", StockUse.Disposal), Is.EqualTo(2));
            Assert.That(stock.Count("food"), Is.EqualTo(3));
            Assert.That(bag.Total, Is.Zero);
            Assert.That(booking.Current.Destination, Is.Null);
        }

        [Test]
        public static void FirstPickupRejectionReleasesDestination()
        {
            var source = new Source(1);
            var shelf = new Destination("shelf", 2);
            var booking = new HaulBooking<Ticket, Bag>();
            Assert.That(booking.TryStart(source, "porter", new HaulLine(shelf, "water", 2)), Is.False);
            Assert.That(shelf.Held, Is.Zero);
            Assert.That(source.Held, Is.Zero);
            Assert.That(booking.Current.Destination, Is.Null);
            Assert.That(booking.TryStart(source, "porter", new HaulLine(shelf, "water", 1)), Is.True);
            Assert.That(shelf.Held, Is.EqualTo(1));
            Assert.That(source.Held, Is.EqualTo(1));
        }

        [TestCase(true)]
        [TestCase(false)]
        public static void RejectedSecondRestoreLineReleasesAllClaims(bool destinationRejects)
        {
            var source = new Source(destinationRejects ? 5 : 2);
            var shelf = new Destination("shelf", 2);
            var site = new Destination("site", destinationRejects ? 2 : 3);
            var first = new HaulLine(shelf, "water", 2);
            var booking = new HaulBooking<Ticket, Bag>();
            Assert.That(booking.TryRestore(source, "porter", first, new[] { new HaulLine(site, "wood", 3) }), Is.False);
            Assert.That(shelf.Held, Is.Zero);
            Assert.That(site.Held, Is.Zero);
            Assert.That(source.Held, Is.Zero);
            Assert.That(booking.Current.Destination, Is.Null);
            Assert.That(booking.Additional, Is.Empty);
            Assert.That(booking.TryRestore(source, "porter", first, null), Is.True);
        }

        [Test]
        public static void RestoredCargoKeepsOnlyItsDestinationClaims()
        {
            var source = new Source(5);
            var bag = new Bag();
            var shelf = new Destination("shelf", 2);
            var site = new Destination("site", 3);
            var first = new HaulLine(shelf, "water", 2);
            var second = new HaulLine(site, "wood", 3);
            var original = new HaulBooking<Ticket, Bag>();
            Assert.That(original.TryStart(source, "porter", first), Is.True);
            Assert.That(original.TryAddPickup(second), Is.True);
            Assert.That(original.TryCollect(bag, 1), Is.True);
            Assert.That(bag.Units, Is.EqualTo(5));
            original.Cancel();

            var restored = new HaulBooking<Ticket, Bag>();
            Assert.That(restored.TryRestore(null, "porter", first, new[] { second }), Is.True);
            Assert.That(shelf.Held, Is.EqualTo(2));
            Assert.That(site.Held, Is.EqualTo(3));
            Assert.That(restored.TryCollect(bag, 1), Is.False);
            var spare = new Destination("spare", 1);
            Assert.That(restored.TryAddPickup(new HaulLine(spare, "wood", 1)), Is.False);
            Assert.That(spare.Held, Is.Zero);
            restored.AdvanceToNextStop();
            Assert.That(shelf.Held, Is.Zero);
            Assert.That(restored.Current.SiteId, Is.EqualTo(site.Id));
            Assert.That(site.Held, Is.EqualTo(3));
            restored.Cancel();
            Assert.That(site.Held, Is.Zero);
            Assert.That(source.Stock, Is.Zero);
            Assert.That(source.Held, Is.Zero);
            Assert.That(bag.Units, Is.EqualTo(5));
        }

        private sealed class Destination : IHaulDestination
        {
            private readonly int capacity;
            public string Id { get; }
            public int Held { get; private set; }
            internal Destination(string id, int capacity) { Id = id; this.capacity = capacity; }
            public bool TryReserve(string item, int units, bool restoring)
            {
                if (units > capacity - Held) return false;
                Held += units;
                return true;
            }
            public void Release(string item, int units) => Held -= units;
        }

        private sealed class Bag { internal int Units; }

        private sealed class Source : IHaulSource<Ticket>
        {
            internal int Stock;
            internal int Held;
            internal Source(int stock) => Stock = stock;
            public bool TryReserve(string carrier, string item, int units, out Ticket ticket, DungeonStory.World.Inventory.StockUse use = DungeonStory.World.Inventory.StockUse.Usable)
            {
                ticket = new Ticket(this);
                return ticket.TryExtend(item, units);
            }
        }

        private readonly struct Ticket : IHaulPickup<Bag>
        {
            private readonly Source source;
            internal Ticket(Source source) => this.source = source;
            public bool IsUsable => source != null && source.Held > 0;
            public bool TryExtend(string item, int units)
            {
                if (units > source.Stock - source.Held) return false;
                source.Held += units;
                return true;
            }
            public bool Collect(Bag bag, double capacityFactor)
            {
                bag.Units += source.Held;
                source.Stock -= source.Held;
                source.Held = 0;
                return true;
            }
            public void Release() => source.Held = 0;
        }
    }
}
