using System;
using DungeonStory.World.Inventory;
using NUnit.Framework;

namespace DungeonStory.Tests.WorldContracts
{
    public static class IndividualExchangeContractTests
    {
        public static void Verify()
        {
            ConditionalConsumptionKeepsRejectedClaimsAndOtherItems();
            CreationReservesSpaceAndCommitsOnceWithOwnerClaim();
            ExpiredOrUncollectedInputsCannotBeConsumed();
            CreationSpaceCanBeReleasedAndReconstructedAfterSave();
            CreationUsesItsReservedCapacityFactor();
            CreationRechecksCurrentCapacityWithoutLosingItsReservation();
        }

        [Test] public static void PublicIndividualExchangeContracts() => Verify();

        private sealed class Fixture
        {
            internal readonly StockLifecycle Life = new();
            internal readonly ItemInstances Items;
            internal readonly StockInventory Bag = new(2, requiresIdentity: item => item == "tissue");
            internal readonly StockInventory Store = new(2, requiresIdentity: item => item == "tissue");
            internal Fixture()
            {
                var profile = new PerishabilityDefinition("tissue-life", 10, new TemperatureAgeRate(20, 1));
                Assert.That(Life.TryRegisterDefinition("tissue", profile), Is.True);
                Life.ObserveClimate("room", 20); Life.Bind(Bag, "room"); Life.Bind(Store, "room");
                Items = new ItemInstances(item => item == "tissue", preservation: item => profile);
                Items.RegisterContainer("bag", Bag); Items.RegisterContainer("store", Store);
            }
            internal string Create()
            { Assert.That(Items.TryCreate("bag", "tissue", out string id), Is.True); return id; }
        }

        private static void ConditionalConsumptionKeepsRejectedClaimsAndOtherItems()
        {
            var f = new Fixture(); string input = f.Create(), other = f.Create();
            Assert.That(f.Items.TryReserve(input, "operation", null, out var claim), Is.True);
            Assert.That(f.Items.TryReserve(other, "other", "store", out var otherClaim), Is.True);
            long revision = f.Items.Revision;
            Assert.That(claim.TryConsumeIf(() => false), Is.False);
            Assert.Throws<InvalidOperationException>(() => claim.TryConsumeIf(() => throw new InvalidOperationException("business failure")));
            Assert.That(f.Items.Revision, Is.EqualTo(revision));
            Assert.That(claim.State, Is.EqualTo(StockReservationState.Held));
            Assert.That(f.Bag.IndividualCount, Is.EqualTo(2));
            bool observedComplete = false;
            f.Items.Changed += id =>
            { if (id == input) observedComplete = !f.Items.TryRead(input, out _) && claim.State == StockReservationState.Closed; };
            Assert.That(claim.TryConsumeIf(() => { Assert.That(claim.Release(), Is.False); return true; }), Is.True);
            Assert.That(observedComplete, Is.True);
            Assert.That(f.Bag.IndividualCount, Is.EqualTo(1));
            Assert.That(otherClaim.State, Is.EqualTo(StockReservationState.Held));
            Assert.That(claim.TryConsumeIf(() => throw new Exception("must not run twice")), Is.False);
            Assert.That(otherClaim.Release(), Is.True);
            f.Life.Advance(10);
            Assert.That(f.Items.TryRead(input, out _), Is.False);
        }

        private static void CreationReservesSpaceAndCommitsOnceWithOwnerClaim()
        {
            var f = new Fixture(); string other = f.Create();
            Assert.That(f.Items.TryReserve(other, "other", null, out var otherClaim), Is.True);
            Assert.That(f.Items.TryReserveCreation("bag", "tissue", "extraction", out var output), Is.True);
            Assert.That(f.Items.CanReceive("bag", "tissue"), Is.False);
            long revision = f.Items.Revision;
            Assert.That(output.TryCreateIf(_ => false, out var rejected, out _), Is.False);
            Assert.That(rejected, Is.Null);
            Assert.Throws<InvalidOperationException>(() => output.TryCreateIf(_ => throw new InvalidOperationException("business failure"), out _, out _));
            Assert.That(f.Items.Revision, Is.EqualTo(revision));
            Assert.That(f.Bag.IndividualCount, Is.EqualTo(1));
            string callbackId = null;
            Assert.That(output.TryCreateIf(id =>
            {
                callbackId = id;
                Assert.That(f.Items.TryRead(id, out _), Is.False);
                Assert.That(output.Release(), Is.False);
                return true;
            }, out string created, out var claim), Is.True);
            Assert.That(created, Is.EqualTo(callbackId));
            Assert.That(f.Items.TryRead(created, out var view), Is.True);
            Assert.That(view.Reserved, Is.True);
            Assert.That(claim.State, Is.EqualTo(StockReservationState.Held));
            Assert.That(otherClaim.State, Is.EqualTo(StockReservationState.Held));
            Assert.That(output.TryCreateIf(_ => throw new Exception("must not run twice"), out _, out _), Is.False);
            Assert.That(output.Release(), Is.False);
            Assert.That(claim.TransferTo("store"), Is.True);
            Assert.That(f.Items.CanReceive("bag", "tissue"), Is.True);
            Assert.That(claim.Release(), Is.True);
        }

        private static void ExpiredOrUncollectedInputsCannotBeConsumed()
        {
            var f = new Fixture(); string id = f.Create();
            Assert.That(f.Items.TryReserve(id, "operation", "store", out var claim), Is.True);
            Assert.That(claim.TryConsumeIf(() => throw new Exception("must collect first")), Is.False);
            Assert.That(claim.TransferTo("store"), Is.True);
            f.Life.Advance(10);
            Assert.That(claim.State, Is.EqualTo(StockReservationState.Expired));
            Assert.That(claim.TryConsumeIf(() => throw new Exception("expired input")), Is.False);
            Assert.That(f.Items.TryReserve(id, "disposal", null, out var disposal, use: StockUse.Disposal), Is.True);
            Assert.That(disposal.TryConsumeIf(() => throw new Exception("disposal is not implantation")), Is.False);
            Assert.That(disposal.Release(), Is.True);
            Assert.That(f.Store.IndividualCount, Is.EqualTo(1));
        }

        private static void CreationSpaceCanBeReleasedAndReconstructedAfterSave()
        {
            var f = new Fixture(); f.Create();
            Assert.That(f.Items.TryReserveCreation("bag", "tissue", "extraction", out var output), Is.True);
            var saved = f.Items.Capture();
            var copy = new Fixture(); copy.Items.Restore(saved);
            Assert.That(copy.Items.TryReserveCreation("bag", "tissue", "extraction", out var restored), Is.True);
            Assert.That(copy.Items.CanReceive("bag", "tissue"), Is.False);
            Assert.That(restored.Release(), Is.True);
            Assert.That(restored.Release(), Is.False);
            Assert.That(copy.Items.CanReceive("bag", "tissue"), Is.True);
            Assert.That(output.Release(), Is.True);
            Assert.That(f.Items.CanReceive("bag", "tissue"), Is.True);
        }

        private static void CreationUsesItsReservedCapacityFactor()
        {
            var f = new Fixture();
            Assert.That(f.Items.TryReserveCreation("bag", "tissue", "weak-clinician", out var output, .5), Is.True);
            string other = f.Create();
            Assert.That(output.TryCreateIf(_ => throw new Exception("reserved carrying factor must be checked"), out _, out _), Is.False);
            Assert.That(f.Items.TryReserveCreation("bag", "tissue", "another", out _, .5), Is.False);
            Assert.That(f.Items.TryReserve(other, "remove-other", null, out var otherClaim), Is.True);
            Assert.That(otherClaim.TryConsumeIf(() => true), Is.True);
            Assert.That(output.TryCreateIf(_ => true, out _, out var createdClaim), Is.True);
            Assert.That(f.Bag.IndividualCount, Is.EqualTo(1));
            Assert.That(createdClaim.Release(), Is.True);
        }

        private static void CreationRechecksCurrentCapacityWithoutLosingItsReservation()
        {
            var f = new Fixture(); string other = f.Create();
            Assert.That(f.Items.TryReserve(other, "another-owner", null, out var otherClaim), Is.True);
            Assert.That(f.Items.TryReserveCreation("bag", "tissue", "extraction", out var output), Is.True);
            long revision = f.Items.Revision;
            Assert.That(output.IsUsable(1), Is.True);
            Assert.That(output.IsUsable(.5), Is.False);
            Assert.That(output.TryCreateIf(_ => throw new Exception("current capacity must reject before callback"), out var rejected, out _, .5), Is.False);
            Assert.That(rejected, Is.Null);
            Assert.That(f.Items.Revision, Is.EqualTo(revision));
            Assert.That(f.Items.CanReceive("bag", "tissue"), Is.False);
            Assert.That(otherClaim.State, Is.EqualTo(StockReservationState.Held));
            Assert.That(output.IsUsable(1), Is.True);
            Assert.That(output.TryCreateIf(_ => true, out var created, out var claim, 1), Is.True);
            Assert.That(created, Is.Not.Null);
            Assert.That(claim.State, Is.EqualTo(StockReservationState.Held));
            Assert.That(output.IsUsable(1), Is.False);
            Assert.That(claim.Release(), Is.True);
            Assert.That(otherClaim.Release(), Is.True);
        }
    }
}
