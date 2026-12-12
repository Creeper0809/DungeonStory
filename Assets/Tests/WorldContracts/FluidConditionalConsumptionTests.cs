using System;
using DungeonStory.World.Inventory;
using NUnit.Framework;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class FluidConditionalConsumptionTests
    {
        [Test]
        public void SuccessfulCommand_ConsumesHeldUnitsOnceAndProtectsThemDuringCallback()
        {
            var tank = new FluidStock(3);
            Assert.That(tank.TryFill("water", new FluidLot("spring", "clean", 2)), Is.True);
            Assert.That(tank.TryFill("water", new FluidLot("reclaimed", "clean", 1)), Is.True);
            var receiver = new FluidStock(3);
            int calls = 0;

            Assert.That(tank.TryDrainIf("water", 2, () =>
            {
                calls++;
                Assert.That(tank.TryDrain("water", 2), Is.False);
                Assert.That(tank.TransferTo(receiver, 2), Is.True);
                Assert.That(receiver.Units, Is.EqualTo(1), "Only the unreserved unit may transfer during the command.");
                return true;
            }), Is.True);

            Assert.That(calls, Is.EqualTo(1));
            Assert.That(tank.Units, Is.Zero);
            Assert.That(tank.Kind, Is.Null);
            Assert.That(receiver.Units, Is.EqualTo(1));
            Assert.That(receiver.Snapshot()[0].Origin, Is.EqualTo("spring"));
            Assert.That(tank.TryDrainIf("water", 1, () => { calls++; return true; }), Is.False);
            Assert.That(calls, Is.EqualTo(1));
        }

        [Test]
        public void FailedCommand_PreservesLotsAndReleasesHold()
        {
            var tank = FilledTank();
            int calls = 0;

            Assert.That(tank.TryDrainIf("water", 2, () => { calls++; return false; }), Is.False);

            Assert.That(calls, Is.EqualTo(1));
            AssertOriginalLots(tank);
            Assert.That(tank.TryDrain("water", 3), Is.True);
        }

        [Test]
        public void ThrowingCommand_PropagatesExceptionAndReleasesHoldWithoutConsumption()
        {
            var tank = FilledTank();
            var failure = new InvalidOperationException("command failed");
            int calls = 0;

            var actual = Assert.Throws<InvalidOperationException>(() =>
                tank.TryDrainIf("water", 2, () => { calls++; throw failure; }));

            Assert.That(actual, Is.SameAs(failure));
            Assert.That(calls, Is.EqualTo(1));
            AssertOriginalLots(tank);
            Assert.That(tank.TryDrain("water", 3), Is.True);
        }

        [TestCase("oil", 1)]
        [TestCase(null, 1)]
        [TestCase("water", 0)]
        [TestCase("water", -1)]
        [TestCase("water", 4)]
        public void InvalidOrUnavailableRequest_RejectsBeforeCallingCommand(string kind, int units)
        {
            var tank = FilledTank();
            int calls = 0;

            Assert.That(tank.TryDrainIf(kind, units, () => { calls++; return true; }), Is.False);

            Assert.That(calls, Is.Zero);
            AssertOriginalLots(tank);
            Assert.That(tank.TryDrain("water", 3), Is.True);
        }

        [Test]
        public void MissingCommand_RejectsWithoutHoldingOrConsumingFluid()
        {
            var tank = FilledTank();

            Assert.That(tank.TryDrainIf("water", 2, (Func<bool>)null), Is.False);

            AssertOriginalLots(tank);
            Assert.That(tank.TryDrain("water", 3), Is.True);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ExistingRecipeReservation_RemainsProtectedUntilCompletionOrCancellation(bool complete)
        {
            var tank = FilledTank();
            var exchange = new StockExchange(2, null, null, tank: tank);
            Assert.That(exchange.Inventory.TryAdd("ore", 1), Is.True);
            var inputs = StockLoad.FromRequirements(new[] { ("ore", 1) }, row => row);
            var outputs = StockLoad.FromRequirements(new[] { ("ingot", 1) }, row => row);
            Assert.That(exchange.TryReserve("recipe", inputs, outputs, out var recipe, "water", 2), Is.True);
            int calls = 0;

            Assert.That(tank.TryDrainIf("water", 2, () => { calls++; return true; }), Is.False);
            Assert.That(calls, Is.Zero);
            Assert.That(tank.TryDrainIf("water", 1, () => { calls++; return true; }), Is.True);
            Assert.That(calls, Is.EqualTo(1));
            Assert.That(tank.Units, Is.EqualTo(2));
            Assert.That(tank.TryDrain("water", 1), Is.False);
            Assert.That(recipe.State, Is.EqualTo(StockReservationState.Held));

            Assert.That(complete ? recipe.Consume() : recipe.Release(), Is.True);
            Assert.That(complete ? recipe.Consume() : recipe.Release(), Is.False);
            Assert.That(exchange.Inventory.Count("ore"), Is.EqualTo(complete ? 0 : 1));
            Assert.That(exchange.Inventory.Count("ingot"), Is.EqualTo(complete ? 1 : 0));
            Assert.That(tank.Units, Is.EqualTo(complete ? 0 : 2));
            Assert.That(tank.TryDrain("water", 2), Is.EqualTo(!complete));
        }

        [Test]
        public void PollutionMass_MergeTransferDrainAndEmptyPreserveActualMass()
        {
            var source = new FluidStock(10);
            var receiver = new FluidStock(10);
            Assert.That(source.TryFill("water", new FluidLot("river", "raw", 4, 8)), Is.True);
            Assert.That(source.TryFill("water", new FluidLot("river", "raw", 2, 10)), Is.True);
            Assert.That(source.Snapshot().Count, Is.EqualTo(1));
            Assert.That(source.Snapshot()[0].PollutionMass, Is.EqualTo(18));
            Assert.That(source.TransferTo(receiver, 2), Is.True);
            Assert.That(source.Snapshot()[0].PollutionMass, Is.EqualTo(12).Within(1e-10));
            Assert.That(receiver.Snapshot()[0].PollutionMass, Is.EqualTo(6).Within(1e-10));
            Assert.That(receiver.TryDrainIf("water", 1, mass =>
            {
                Assert.That(mass, Is.EqualTo(3).Within(1e-10));
                Assert.That(receiver.TryDrain("water", 1), Is.False);
                return true;
            }), Is.True);
            Assert.That(receiver.Snapshot()[0].PollutionMass, Is.EqualTo(3).Within(1e-10));
            Assert.That(receiver.TryDrain("water", 1), Is.True);
            Assert.That(receiver.Snapshot().Count, Is.Zero);
            Assert.That(receiver.TryFill("water", new FluidLot(null, null, 1)), Is.True);
            Assert.That(receiver.Snapshot()[0].PollutionMass, Is.Zero);
        }

        [Test]
        public void PollutionMass_FifoCallbackFailureAndExceptionPreserveLots()
        {
            var tank = new FluidStock(5);
            Assert.That(tank.TryFill("water", new FluidLot("river", "raw", 2, 8)), Is.True);
            Assert.That(tank.TryFill("water", new FluidLot("spring", "clean", 3, 3)), Is.True);
            Assert.That(tank.TryDrainIf("water", 3, mass =>
            {
                Assert.That(mass, Is.EqualTo(9));
                return false;
            }), Is.False);
            Assert.Throws<InvalidOperationException>(() => tank.TryDrainIf("water", 3,
                mass => throw new InvalidOperationException("rejected")));
            Assert.That(tank.Units, Is.EqualTo(5));
            Assert.That(tank.Snapshot()[0].PollutionMass, Is.EqualTo(8));
            Assert.That(tank.Snapshot()[1].PollutionMass, Is.EqualTo(3));
            Assert.That(tank.TryDrainIf("water", 3, mass => mass == 9), Is.True);
            Assert.That(tank.Snapshot()[0].PollutionMass, Is.EqualTo(2));
        }

        [TestCase(-1d)]
        [TestCase(double.NaN)]
        [TestCase(double.PositiveInfinity)]
        public void PollutionMass_InvalidValuesAreRejected(double mass)
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new FluidLot(null, null, 1, mass));
        }

        [Test]
        public void PollutionMass_CannotExistWithoutFluid()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new FluidLot(null, null, 0, 1));
        }

        private static FluidStock FilledTank()
        {
            var tank = new FluidStock(3);
            Assert.That(tank.TryFill("water", new FluidLot("spring", "clean", 2)), Is.True);
            Assert.That(tank.TryFill("water", new FluidLot("reclaimed", "clean", 1)), Is.True);
            return tank;
        }

        private static void AssertOriginalLots(FluidStock tank)
        {
            Assert.That(tank.Units, Is.EqualTo(3));
            Assert.That(tank.Kind, Is.EqualTo("water"));
            var lots = tank.Snapshot();
            Assert.That(lots.Count, Is.EqualTo(2));
            Assert.That(lots[0].Origin, Is.EqualTo("spring"));
            Assert.That(lots[0].Quality, Is.EqualTo("clean"));
            Assert.That(lots[0].Units, Is.EqualTo(2));
            Assert.That(lots[1].Origin, Is.EqualTo("reclaimed"));
            Assert.That(lots[1].Quality, Is.EqualTo("clean"));
            Assert.That(lots[1].Units, Is.EqualTo(1));
        }
    }
}
