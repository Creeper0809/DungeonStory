using System;
using DungeonStory.World.Inventory;
using NUnit.Framework;

namespace DungeonStory.Tests.WorldContracts
{
    public static class IndividualPreservationContractTests
    {
        private const string Tissue = "contract-tissue", Food = "contract-food";

        public static void Verify()
        {
            TransfersPreserveAgeAndSeparateWear();
            ExpiryReleasesOnlyItsClaimAndPermitsDisposal();
            RestorePreservesAgeAndExpiresOnce();
            RestoreRejectsMissingAndInvalidPreservation();
            FoodAndIndividualsShareClockAndTemperature();
            RebindingAndClimateRelocationKeepPhysicalAge();
            LooseItemsBindAndRestoreTheirStorageClimate();
        }

        [Test]
        public static void PublicPreservationContracts() => Verify();

        private sealed class Fixture
        {
            internal readonly StockLifecycle Life = new();
            internal readonly PerishabilityDefinition Profile = new("contract-preservation", 100,
                new TemperatureAgeRate(0, .1), new TemperatureAgeRate(20, 1));
            internal readonly ItemInstances Items;
            internal readonly StockInventory Room, Cold, Bag;
            internal Fixture()
            {
                Assert.That(Life.TryRegisterDefinition(Tissue, Profile), Is.True);
                Assert.That(Life.TryRegisterDefinition(Food, Profile), Is.True);
                Life.ObserveClimate("room", 20); Life.ObserveClimate("cold", 0);
                Items = new ItemInstances(item => item == Tissue, preservation: item => item == Tissue ? Profile : null,
                    bindLooseStorage: (stock, site, x, y) => Life.Bind(stock, "room"));
                Room = Stock("room", 8, "room"); Cold = Stock("cold", 2, "cold"); Bag = Stock("bag", 2, "room");
            }
            private StockInventory Stock(string key, int capacity, string climate)
            {
                var stock = new StockInventory(capacity, requiresIdentity: item => item == Tissue);
                Life.Bind(stock, climate); Items.RegisterContainer(key, stock); return stock;
            }
            internal string Create(string container = "room")
            {
                Assert.That(Items.TryCreate(container, Tissue, out string id), Is.True); return id;
            }
            internal ItemInstanceView Read(string id)
            {
                Assert.That(Items.TryRead(id, out var view), Is.True); return view;
            }
        }

        private static void TransfersPreserveAgeAndSeparateWear()
        {
            var f = new Fixture(); string id = f.Create();
            Assert.That(f.Items.TryWear(id, .25), Is.True);
            f.Life.Advance(20);
            Assert.That(f.Items.TryReserve(id, "move", "cold", out var cold), Is.True);
            Assert.That(cold.TransferTo("cold"), Is.True);
            Assert.That(f.Read(id).Preservation, Is.EqualTo(.8).Within(1e-10));
            Assert.That(f.Read(id).PreservationSeconds, Is.EqualTo(800).Within(1e-8));
            f.Life.Advance(20);
            Assert.That(cold.Release(), Is.True);
            Assert.That(f.Items.TryReserve(id, "move-bag", "bag", out var bag), Is.True);
            Assert.That(bag.TransferTo("bag"), Is.True);
            Assert.That(f.Read(id).Preservation, Is.EqualTo(.78).Within(1e-10));
            f.Life.Advance(8);
            Assert.That(f.Read(id).Preservation, Is.EqualTo(.7).Within(1e-10));
            Assert.That(f.Read(id).Condition, Is.EqualTo(.75));
            Assert.That(f.Read(id).Id, Is.EqualTo(id));
        }

        private static void ExpiryReleasesOnlyItsClaimAndPermitsDisposal()
        {
            var f = new Fixture(); string first = f.Create();
            f.Life.Advance(50); string second = f.Create();
            Assert.That(f.Items.TryReserve(first, "first", "cold", out var a), Is.True);
            Assert.That(f.Items.TryReserve(second, "second", "cold", out var b), Is.True);
            Assert.That(f.Items.CanReceive("cold", Tissue), Is.False);
            long destinationRevision = f.Cold.Revision;
            int destinationChanges = 0;
            bool observerSawSettledClaims = false;
            f.Cold.Changed += () =>
            {
                destinationChanges++;
                observerSawSettledClaims = a.State == StockReservationState.Expired &&
                    b.State == StockReservationState.Held && f.Items.CanReceive("cold", Tissue);
            };
            f.Life.Advance(50);
            Assert.That(f.Cold.Revision, Is.GreaterThan(destinationRevision));
            Assert.That(destinationChanges, Is.GreaterThan(0));
            Assert.That(observerSawSettledClaims, Is.True);
            Assert.That(a.State, Is.EqualTo(StockReservationState.Expired));
            Assert.That(b.State, Is.EqualTo(StockReservationState.Held));
            Assert.That(f.Items.CanReceive("cold", Tissue), Is.True);
            Assert.That(f.Read(first).Spoiled, Is.True);
            Assert.That(f.Read(first).Reserved, Is.False);
            Assert.That(f.Room.IndividualCount, Is.EqualTo(2));
            Assert.That(f.Items.TryReserve(first, "use", null, out _), Is.False);
            Assert.That(f.Items.TryReserve(first, "dispose", null, out var disposal, use: StockUse.Disposal), Is.True);
            Assert.That(disposal.State, Is.EqualTo(StockReservationState.Held));
            Assert.That(disposal.Release(), Is.True);
            Assert.That(b.TransferTo("cold"), Is.True);
            Assert.That(b.Release(), Is.True);
        }

        private static void RestorePreservesAgeAndExpiresOnce()
        {
            var f = new Fixture(); string id = f.Create(); f.Life.Advance(37);
            Assert.That(f.Items.TryReserve(id, "surgery", "bag", out _), Is.True);
            var saved = f.Items.Capture(); var copy = new Fixture(); copy.Items.Restore(saved);
            Assert.That(copy.Read(id).Preservation, Is.EqualTo(f.Read(id).Preservation).Within(1e-10));
            Assert.That(copy.Read(id).PreservationSeconds, Is.EqualTo(63).Within(1e-10));
            Assert.That(copy.Items.TryResumeReservation(id, "surgery", out var claim), Is.True);
            int expired = 0;
            copy.Items.Changed += changed => { if (changed == id && copy.Read(id).Spoiled) expired++; };
            copy.Life.Advance(63); copy.Life.Advance(10);
            Assert.That(expired, Is.EqualTo(1));
            Assert.That(claim.State, Is.EqualTo(StockReservationState.Expired));
            Assert.That(copy.Items.CanReceive("bag", Tissue), Is.True);
            Assert.That(copy.Read(id).Condition, Is.EqualTo(1));
        }

        private static void RestoreRejectsMissingAndInvalidPreservation()
        {
            foreach (double remaining in new[] { -1d, 101d, double.NaN, double.PositiveInfinity })
            {
                var f = new Fixture();
                Assert.Throws<ArgumentException>(() => f.Items.Restore(new[] { Saved(true, remaining) }));
                Assert.That(f.Room.IndividualCount, Is.Zero);
            }
            var missing = new Fixture();
            Assert.Throws<ArgumentException>(() => missing.Items.Restore(new[] { Saved(false, 0) }));
            Assert.That(missing.Room.IndividualCount, Is.Zero);
            var inconsistent = new Fixture();
            Assert.Throws<ArgumentException>(() => inconsistent.Items.Restore(new[] { Saved(true, 0) }));
        }

        private static SavedItemInstance Saved(bool hasPreservation, double remaining) => new()
        { id = "saved-tissue", item = Tissue, container = "room", condition = 1,
            hasPreservation = hasPreservation, preservationRemaining = remaining };

        private static void FoodAndIndividualsShareClockAndTemperature()
        {
            var f = new Fixture(); string id = f.Create();
            Assert.That(f.Room.TryAdd(Food, 1), Is.True);
            f.Life.Advance(20);
            Assert.That(f.Read(id).Preservation, Is.EqualTo(f.Room.ReadLot(0).RemainingFraction).Within(1e-10));
            f.Life.ObserveClimate("room", 0); f.Life.Advance(20);
            Assert.That(f.Read(id).Preservation, Is.EqualTo(.78).Within(1e-10));
            Assert.That(f.Read(id).PreservationSeconds, Is.EqualTo(f.Room.ReadLot(0).RemainingSeconds).Within(1e-8));
            f.Life.ObserveClimate("room", 20); f.Life.Advance(78);
            Assert.That(f.Read(id).Spoiled, Is.True);
            Assert.That(f.Room.ReadLot(0).Spoiled, Is.True);
        }

        private static void RebindingAndClimateRelocationKeepPhysicalAge()
        {
            var f = new Fixture(); string id = f.Create("bag"); f.Life.Advance(20);
            Assert.That(f.Items.TryReserve(id, "surgery", null, out var claim), Is.True);
            var replacement = new StockInventory(2, requiresIdentity: item => item == Tissue);
            f.Life.Bind(replacement, "cold");
            Assert.That(f.Items.RebindPossessions("bag", replacement), Is.True);
            Assert.That(f.Bag.IndividualCount, Is.Zero);
            Assert.That(replacement.IndividualCount, Is.EqualTo(1));
            Assert.That(claim.State, Is.EqualTo(StockReservationState.Held));
            Assert.That(f.Read(id).Preservation, Is.EqualTo(.8).Within(1e-10));
            f.Life.Advance(20);
            Assert.That(f.Read(id).Preservation, Is.EqualTo(.78).Within(1e-10));
            f.Life.Relocate(replacement, "room");
            Assert.That(f.Read(id).Preservation, Is.EqualTo(.78).Within(1e-10));
            f.Life.Advance(8);
            Assert.That(f.Read(id).Preservation, Is.EqualTo(.7).Within(1e-10));
            Assert.That(f.Read(id).Container, Is.EqualTo("bag"));
            Assert.That(claim.Release(), Is.True);
        }

        private static void LooseItemsBindAndRestoreTheirStorageClimate()
        {
            var f = new Fixture(); string id = f.Create("cold"); f.Life.Advance(20);
            Assert.That(f.Items.TryReserve(id, "drop", null, out var claim), Is.True);
            Assert.That(claim.DropAt("home", 3, 4), Is.True);
            var dropped = f.Read(id);
            Assert.That(ItemInstances.TryReadLooseLocation(dropped.Container, out string site, out int x, out int y), Is.True);
            Assert.That(site, Is.EqualTo("home")); Assert.That(x, Is.EqualTo(3)); Assert.That(y, Is.EqualTo(4));
            Assert.That(dropped.Preservation, Is.EqualTo(.98).Within(1e-10));
            f.Life.Advance(8);
            Assert.That(f.Read(id).Preservation, Is.EqualTo(.9).Within(1e-10));
            var restored = new Fixture(); restored.Items.Restore(f.Items.Capture());
            Assert.That(restored.Read(id).Container, Is.EqualTo(dropped.Container));
            Assert.That(restored.Read(id).Preservation, Is.EqualTo(.9).Within(1e-10));
            Assert.That(restored.Items.TryResumeReservation(id, "drop", out var resumed), Is.True);
            Assert.That(resumed.Release(), Is.True);
            restored.Life.Advance(10);
            Assert.That(restored.Read(id).Preservation, Is.EqualTo(.8).Within(1e-10));
        }
    }
}
