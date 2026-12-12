using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Inventory;
using NUnit.Framework;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class FluidExchangeReservationTests
    {
        [Test]
        public void TwoInputsAndTwoOutputsCommitWithSolidsBeforeOneContentNotification()
        {
            var f = new Fixture();
            Assert.That(f.Exchange.AvailabilityWithFluids(f.Inputs, f.Outputs, f.Plan), Is.EqualTo(StockExchangeAvailability.Ready));
            Assert.That(f.Exchange.PossibleFluidExchanges(f.Inputs, f.Outputs, f.Plan), Is.EqualTo(1));
            Assert.That(f.Exchange.TryReserveWithFluids("batch", f.Inputs, f.Outputs, f.Plan, out var claim), Is.True);
            Assert.That(claim.State, Is.EqualTo(StockReservationState.Held));
            Assert.That(f.Exchange.Inventory.Available("ore"), Is.Zero);
            Assert.That(f.Water.TryDrain("water", 3), Is.False, "The four held units leave only two unreserved units.");
            Assert.That(f.Oil.TryDrain("oil", 2), Is.False);
            int notifications = 0; bool observedComplete = false;
            f.Exchange.Inventory.ContentsChanged += () =>
            {
                notifications++;
                observedComplete = claim.State == StockReservationState.Closed &&
                    f.Exchange.Inventory.Count("ore") == 0 && f.Exchange.Inventory.Count("bar") == 3 &&
                    f.Water.Units == 2 && f.Oil.Units == 1 && f.WaterOutput.Units == 3 && f.OilOutput.Units == 2;
            };
            Assert.That(claim.Consume(), Is.True);
            Assert.That(notifications, Is.EqualTo(1));
            Assert.That(observedComplete, Is.True, "Observers must see the whole exchange committed.");
            Assert.That(claim.Consume(), Is.False);
            Assert.That(claim.Release(), Is.False);
            Assert.That(notifications, Is.EqualTo(1));
            Assert.That(f.WaterOutput.Kind, Is.EqualTo("water-product"));
            Assert.That(f.OilOutput.Kind, Is.EqualTo("oil-product"));
            Assert.That(f.Exchange.Inventory.AvailableSpace, Is.Zero);
        }

        [Test]
        public void CancellationReleasesEveryFluidInputOutputSpaceAndSolidHoldAfterBlockingOtherFills()
        {
            var f = new Fixture();
            var donor = new FluidStock(3); Fill(donor, "water-product", 3);
            Assert.That(f.Exchange.TryReserveWithFluids("cancelled-batch", f.Inputs, f.Outputs, f.Plan, out var claim), Is.True);
            Assert.That(f.WaterOutput.AvailableSpace, Is.Zero);
            Assert.That(f.OilOutput.AvailableSpace, Is.Zero);
            Assert.That(f.Exchange.Inventory.AvailableSpace, Is.Zero);
            Assert.That(f.WaterOutput.TryFill("water-product", new FluidLot(null, null, 1)), Is.False);
            Assert.That(donor.TransferTo(f.WaterOutput, 1), Is.False);
            Assert.That(donor.Units, Is.EqualTo(3));
            Assert.That(f.Exchange.Inventory.TryTake("ore", 1), Is.False);
            Assert.That(f.Exchange.Inventory.TryAdd("other", 1), Is.False);
            Assert.That(claim.Release(), Is.True);
            Assert.That(claim.State, Is.EqualTo(StockReservationState.Closed));
            Assert.That(claim.Release(), Is.False);
            Assert.That(claim.Consume(), Is.False);
            Assert.That(f.WaterOutput.AvailableSpace, Is.EqualTo(3));
            Assert.That(f.OilOutput.AvailableSpace, Is.EqualTo(2));
            Assert.That(f.Exchange.Inventory.AvailableSpace, Is.EqualTo(1));
            Assert.That(f.Exchange.Inventory.Available("ore"), Is.EqualTo(2));
            Assert.That(f.Exchange.Inventory.Count("bar"), Is.Zero);
            Assert.That(f.Water.TryDrain("water", 6), Is.True);
            Assert.That(f.Oil.TryDrain("oil", 3), Is.True);
            Assert.That(donor.TransferTo(f.WaterOutput, 3), Is.True);
            Assert.That(f.OilOutput.TryFill("oil-product", new FluidLot(null, null, 2)), Is.True);
            Assert.That(f.Exchange.Inventory.TryTake("ore", 2), Is.True);
            Assert.That(f.Exchange.Inventory.TryAdd("bar", 3), Is.True);
        }

        [Test]
        public void MissingSecondInputOrSecondOutputSpaceRejectsWithoutChangingStockLotsOrHolds()
        {
            foreach (bool missingInput in new[] { true, false })
            {
                var f = new Fixture();
                var plan = missingInput ? Fixture.Recipe(oilUnits: 4) : f.Plan;
                if (!missingInput) Fill(f.OilOutput, "oil-product", 1);
                var before = new Snapshot(f);
                var expected = missingInput ? StockExchangeAvailability.MissingFluid : StockExchangeAvailability.NoSpace;
                Assert.That(f.Exchange.AvailabilityWithFluids(f.Inputs, f.Outputs, plan), Is.EqualTo(expected));
                Assert.That(f.Exchange.PossibleFluidExchanges(f.Inputs, f.Outputs, plan), Is.Zero);
                Assert.That(f.Exchange.TryReserveWithFluids("rejected", f.Inputs, f.Outputs, plan, out var rejected), Is.False);
                Assert.That(rejected.State, Is.EqualTo(StockReservationState.Closed));
                Assert.That(f.Exchange.TryApplyWithFluids(f.Inputs, f.Outputs, 1, plan), Is.False);
                before.AssertUnchanged(f);
                AssertDrainable(f.Water, "water", 6);
                AssertDrainable(f.Oil, "oil", 3);
            }
        }

        [Test]
        public void SameTankUsesNetGrowthAtFullCapacityAndSharesTwoHeldGrowthReservations()
        {
            var full = new FluidStock(4); Fill(full, "water", 4);
            var fullExchange = new StockExchange(0, null, null, tank: full);
            var recycle = new FluidExchange(new[] { new FluidIngredient(FluidExchange.PrimaryReservoir, "water", 2) },
                new[] { new FluidProduct(FluidExchange.PrimaryReservoir, "water", 2) });
            Assert.That(fullExchange.PossibleFluidExchanges(default, default, recycle), Is.EqualTo(2));
            Assert.That(fullExchange.TryReserveWithFluids("recycle", default, default, recycle, out var unchanged), Is.True);
            Assert.That(full.AvailableSpace, Is.Zero);
            Assert.That(unchanged.Consume(), Is.True);
            Assert.That(full.Units, Is.EqualTo(4));

            var growing = new FluidStock(10); Fill(growing, "water", 6);
            var exchange = new StockExchange(0, null, null, tank: growing);
            var growth = new FluidExchange(new[] { new FluidIngredient(FluidExchange.PrimaryReservoir, "water", 2) },
                new[] { new FluidProduct(FluidExchange.PrimaryReservoir, "water", 4) });
            Assert.That(exchange.PossibleFluidExchanges(default, default, growth), Is.EqualTo(2));
            Assert.That(exchange.TryReserveWithFluids("first", default, default, growth, out var first), Is.True);
            Assert.That(growing.AvailableSpace, Is.EqualTo(2));
            Assert.That(exchange.TryReserveWithFluids("first", default, default, growth, out _), Is.False);
            Assert.That(first.State, Is.EqualTo(StockReservationState.Held));
            Assert.That(growing.AvailableSpace, Is.EqualTo(2), "A rejected duplicate owner must release only its attempted fluid holds.");
            Assert.That(exchange.TryReserveWithFluids("second", default, default, growth, out var second), Is.True);
            Assert.That(growing.AvailableSpace, Is.Zero);
            Assert.That(exchange.TryReserveWithFluids("third", default, default, growth, out _), Is.False);
            Assert.That(growing.TryFill("water", new FluidLot(null, null, 1)), Is.False);
            Assert.That(first.Consume(), Is.True);
            Assert.That(growing.Units, Is.EqualTo(8));
            Assert.That(growing.AvailableSpace, Is.Zero, "The second claim still owns the remaining two growth slots.");
            Assert.That(second.State, Is.EqualTo(StockReservationState.Held));
            Assert.That(second.Consume(), Is.True);
            Assert.That(growing.Units, Is.EqualTo(10));
            Assert.That(growing.AvailableSpace, Is.Zero);
            Assert.That(first.Consume(), Is.False);
            Assert.That(second.Consume(), Is.False);
        }

        [Test]
        public void ConsumedPollutionIsDistributedByOutputUnitsAndExplicitLotMetadataIsPreserved()
        {
            var water = new FluidStock(4); Fill(water, "water", 4, "river", "raw", 8);
            var oil = new FluidStock(2); Fill(oil, "oil", 2, "well", "raw", 4);
            var a = new FluidStock(1); var b = new FluidStock(2);
            var exchange = Exchange(0, ("water", water), ("oil", oil), ("a", a), ("b", b));
            var plan = new FluidExchange(new[] { new FluidIngredient("water", "water", 2), new FluidIngredient("oil", "oil", 1) },
                new[] { new FluidProduct("a", "mixture-a", 1, "reclaimed", "mixed"), new FluidProduct("b", "mixture-b", 2, "reactor", "filtered") });
            Assert.That(exchange.TryReserveWithFluids("mix", default, default, plan, out var claim), Is.True);
            Assert.That(claim.Consume(), Is.True);
            Assert.That(Mass(a), Is.EqualTo(2).Within(1e-10));
            Assert.That(Mass(b), Is.EqualTo(4).Within(1e-10));
            Assert.That(Mass(water), Is.EqualTo(4).Within(1e-10));
            Assert.That(Mass(oil), Is.EqualTo(2).Within(1e-10));
            Assert.That(Mass(water) + Mass(oil) + Mass(a) + Mass(b), Is.EqualTo(12).Within(1e-10));
            Assert.That(a.Snapshot()[0].Origin, Is.EqualTo("reclaimed"));
            Assert.That(a.Snapshot()[0].Quality, Is.EqualTo("mixed"));
            Assert.That(b.Snapshot()[0].Origin, Is.EqualTo("reactor"));
            Assert.That(b.Snapshot()[0].Quality, Is.EqualTo("filtered"));
            Assert.That(a.Snapshot()[0].Units, Is.EqualTo(1));
            Assert.That(b.Snapshot()[0].Units, Is.EqualTo(2));
        }

        [Test]
        public void FluidOnlyBatchesUseDefaultSolidLoadsAndRespectAllReservoirLimits()
        {
            var water = new FluidStock(9); Fill(water, "water", 9);
            var oil = new FluidStock(4); Fill(oil, "oil", 4);
            var a = new FluidStock(4); var b = new FluidStock(4);
            var exchange = Exchange(0, ("water", water), ("oil", oil), ("a", a), ("b", b));
            var plan = new FluidExchange(new[] { new FluidIngredient("water", "water", 2), new FluidIngredient("oil", "oil", 1) },
                new[] { new FluidProduct("a", "a", 1), new FluidProduct("b", "b", 2) });
            Assert.That(exchange.AvailabilityWithFluids(default, default, plan), Is.EqualTo(StockExchangeAvailability.Ready));
            Assert.That(exchange.PossibleFluidExchanges(default, default, plan), Is.EqualTo(2));
            Assert.That(exchange.TryApplyWithFluids(default, default, 3, plan), Is.False);
            Assert.That(water.Units, Is.EqualTo(9)); Assert.That(oil.Units, Is.EqualTo(4));
            Assert.That(a.Units + b.Units, Is.Zero);
            Assert.That(exchange.TryApplyWithFluids(default, default, 2, plan), Is.True);
            Assert.That(water.Units, Is.EqualTo(5)); Assert.That(oil.Units, Is.EqualTo(2));
            Assert.That(a.Units, Is.EqualTo(2)); Assert.That(b.Units, Is.EqualTo(4));
            Assert.That(exchange.Inventory.Total, Is.Zero);
            Assert.That(exchange.PossibleFluidExchanges(default, default, plan), Is.Zero);
        }

        [Test]
        public void InputOnlyMainReservoirSharesLegacyHoldsAndRejectsAliasesForTheSamePhysicalTank()
        {
            var tank = new FluidStock(4); Fill(tank, "water", 4);
            var exchange = new StockExchange(2, null, null, tank: tank);
            Assert.That(exchange.Inventory.TryAdd("ore", 2), Is.True);
            var input = Load(("ore", 1)); var output = Load(("bar", 1));
            var plan = new FluidExchange(new[] { new FluidIngredient(FluidExchange.PrimaryReservoir, "water", 2) }, Array.Empty<FluidProduct>());
            Assert.That(exchange.TryReserve("legacy", input, output, out var legacy, "water", 2), Is.True);
            Assert.That(exchange.PossibleFluidExchanges(input, output, plan), Is.EqualTo(1));
            Assert.That(exchange.TryReserveWithFluids("modern", input, output, plan, out var modern), Is.True);
            Assert.That(tank.TryDrain("water", 1), Is.False);
            Assert.That(modern.Consume(), Is.True);
            Assert.That(tank.Units, Is.EqualTo(2));
            Assert.That(tank.TryDrain("water", 1), Is.False, "The legacy claim still holds the last two units.");
            Assert.That(legacy.Consume(), Is.True);
            Assert.That(tank.Units, Is.Zero);
            Assert.That(exchange.Inventory.Count("bar"), Is.EqualTo(2));
            Assert.That(exchange.Inventory.Count("ore"), Is.Zero);
            Assert.Throws<ArgumentException>(() => new StockExchange(0, null, null, tank: tank,
                reservoirs: new Dictionary<string, FluidStock> { ["alias"] = tank }));
            Assert.Throws<ArgumentException>(() => Exchange(0, ("first", tank), ("second", tank)));
            var missing = new FluidExchange(new[] { new FluidIngredient("unregistered", "water", 1) }, null);
            Assert.That(exchange.AvailabilityWithFluids(default, default, missing), Is.EqualTo(StockExchangeAvailability.InvalidRequest));
            Assert.That(exchange.TryReserveWithFluids("missing", default, default, missing, out _), Is.False);
            Assert.That(tank.Units, Is.Zero);
            Assert.That(exchange.Inventory.Count("bar"), Is.EqualTo(2));
        }

        [Test]
        public void PlanAndReservoirRegistrationCopyMutableInputsAndExposeUnmodifiableDefinitionRows()
        {
            var inputs = new[] { new FluidIngredient("source", "water", 2) };
            var outputs = new[] { new FluidProduct("sink", "brine", 1, "factory", "processed") };
            var plan = new FluidExchange(inputs, outputs);
            inputs[0] = new FluidIngredient("other", "oil", 99);
            outputs[0] = new FluidProduct("other-output", "oil", 99);
            Assert.That(plan.Inputs[0].Reservoir, Is.EqualTo("source"));
            Assert.That(plan.Inputs[0].Units, Is.EqualTo(2));
            Assert.That(plan.Outputs[0].Reservoir, Is.EqualTo("sink"));
            Assert.That(plan.Outputs[0].Origin, Is.EqualTo("factory"));
            Assert.That(plan.Inputs, Is.Not.InstanceOf<FluidIngredient[]>());
            Assert.That(plan.Outputs, Is.Not.InstanceOf<FluidProduct[]>());
            if (plan.Inputs is IList<FluidIngredient> mutableInputs)
                Assert.Throws<NotSupportedException>(() => mutableInputs[0] = inputs[0]);
            if (plan.Outputs is IList<FluidProduct> mutableOutputs)
                Assert.Throws<NotSupportedException>(() => mutableOutputs[0] = outputs[0]);
            var source = new FluidStock(2); Fill(source, "water", 2);
            var sink = new FluidStock(1);
            var registration = new Dictionary<string, FluidStock> { ["source"] = source, ["sink"] = sink };
            var exchange = new StockExchange(0, null, null, reservoirs: registration);
            registration["source"] = new FluidStock(0);
            registration.Clear();
            Assert.That(exchange.TryApplyWithFluids(default, default, 1, plan), Is.True);
            Assert.That(source.Units, Is.Zero);
            Assert.That(sink.Units, Is.EqualTo(1));
            Assert.That(sink.Snapshot()[0].Quality, Is.EqualTo("processed"));
        }

        [Test]
        public void ExpiredSolidInputReleasesAllFluidInputsAndOutputsWithoutProducingAnything()
        {
            const string food = "perishable-input";
            var life = new StockLifecycle();
            Assert.That(life.TryRegisterDefinition(food, new PerishabilityDefinition("input-life", 10,
                new TemperatureAgeRate(-10, 0), new TemperatureAgeRate(20, 1))), Is.True);
            life.ObserveClimate("warm", 20);
            var water = new FluidStock(2); Fill(water, "water", 2);
            var oil = new FluidStock(1); Fill(oil, "oil", 1);
            var waterOutput = new FluidStock(2); var oilOutput = new FluidStock(1);
            var exchange = Exchange(3, ("water", water), ("oil", oil), ("a", waterOutput), ("b", oilOutput));
            life.Bind(exchange.Inventory, "warm");
            Assert.That(exchange.Inventory.TryAdd(food, 1), Is.True);
            var plan = new FluidExchange(new[] { new FluidIngredient("water", "water", 2), new FluidIngredient("oil", "oil", 1) },
                new[] { new FluidProduct("a", "water-product", 2), new FluidProduct("b", "oil-product", 1) });
            Assert.That(exchange.TryReserveWithFluids("perishable-batch", Load((food, 1)), Load(("bar", 3)), plan, out var claim), Is.True);
            Assert.That(exchange.Inventory.AvailableSpace, Is.Zero);
            Assert.That(exchange.Inventory.ReadProductStock("bar").Incoming, Is.EqualTo(3));
            Assert.That(water.TryDrain("water", 1), Is.False);
            Assert.That(oil.TryDrain("oil", 1), Is.False);
            Assert.That(waterOutput.AvailableSpace + oilOutput.AvailableSpace, Is.Zero);

            life.Advance(11);

            Assert.That(claim.State, Is.EqualTo(StockReservationState.Expired));
            Assert.That(claim.Consume(), Is.False);
            Assert.That(exchange.Inventory.Count("bar"), Is.Zero);
            Assert.That(exchange.Inventory.ReadProductStock("bar").Incoming, Is.Zero);
            Assert.That(exchange.Inventory.SpoiledCount(food), Is.EqualTo(1), "The expired physical input remains as waste.");
            Assert.That(exchange.Inventory.AvailableSpace, Is.EqualTo(2));
            Assert.That(water.Units, Is.EqualTo(2)); Assert.That(oil.Units, Is.EqualTo(1));
            AssertDrainable(water, "water", 2); AssertDrainable(oil, "oil", 1);
            Assert.That(waterOutput.Units + oilOutput.Units, Is.Zero);
            Assert.That(waterOutput.AvailableSpace, Is.EqualTo(2));
            Assert.That(oilOutput.AvailableSpace, Is.EqualTo(1));
            Fill(waterOutput, "other-water", 2);
            Fill(oilOutput, "other-oil", 1);
            Assert.That(claim.Release(), Is.True);
            Assert.That(claim.Release(), Is.False);
            Assert.That(claim.Consume(), Is.False);
            Assert.That(exchange.Inventory.AvailableSpace, Is.EqualTo(2));
            Assert.That(waterOutput.Units, Is.EqualTo(2)); Assert.That(oilOutput.Units, Is.EqualTo(1));
        }

        [Test]
        public void ProducedLotsMayDifferFromInletMetadataAndRestoreWithoutLosingMass()
        {
            var intake = new FluidIntake(new[] { "water" }, new[] { "raw" }, new[] { "raw" }, .25);
            var vessel = new FluidStock(2, intake: intake);
            Fill(vessel, "water", 2, "raw", "raw", .5);
            var oil = new FluidStock(1); Fill(oil, "oil", 1, "well", "raw", 3.5);
            var exchange = new StockExchange(0, null, null, tank: vessel,
                reservoirs: new Dictionary<string, FluidStock> { ["oil"] = oil });
            var plan = new FluidExchange(new[]
            {
                new FluidIngredient(FluidExchange.PrimaryReservoir, "water", 2), new FluidIngredient("oil", "oil", 1)
            }, new[] { new FluidProduct(FluidExchange.PrimaryReservoir, "water", 2, "reactor", "processed") });
            Assert.That(exchange.TryApplyWithFluids(default, default, 1, plan), Is.True);
            Assert.That(vessel.Units, Is.EqualTo(2)); Assert.That(oil.Units, Is.Zero);
            Assert.That(Mass(vessel), Is.EqualTo(4).Within(1e-10));
            var produced = vessel.Snapshot();
            Assert.That(produced.Count, Is.EqualTo(1));
            Assert.That(produced[0].Origin, Is.EqualTo("reactor"));
            Assert.That(produced[0].Quality, Is.EqualTo("processed"));
            var lots = new[] { produced[0] };

            var restored = new FluidStock(2, intake: intake);
            Assert.That(restored.TryFill("water", lots[0]), Is.False, "Normal intake must still enforce origin, quality and concentration.");
            Assert.That(restored.TryRestoreContents("water", lots), Is.True);
            Assert.That(restored.Kind, Is.EqualTo("water"));
            Assert.That(restored.Units, Is.EqualTo(vessel.Units));
            Assert.That(Mass(restored), Is.EqualTo(Mass(vessel)).Within(1e-10));
            Assert.That(restored.Snapshot()[0], Is.EqualTo(lots[0]));

            var tooSmall = new FluidStock(1, intake: intake);
            Assert.That(tooSmall.TryRestoreContents("water", lots), Is.False);
            Assert.That(tooSmall.Kind, Is.Null);
            Assert.That(tooSmall.Units, Is.Zero);
            Assert.That(tooSmall.Snapshot().Count, Is.Zero);
            Assert.That(tooSmall.AvailableSpace, Is.EqualTo(1));
            var occupied = new FluidStock(4, intake: intake);
            Fill(occupied, "water", 1, "raw", "raw", .25);
            var original = occupied.Snapshot()[0];
            Assert.That(occupied.TryRestoreContents("water", lots), Is.False, "Restoration cannot append into an existing physical stock, even when it fits.");
            Assert.That(occupied.Units, Is.EqualTo(1));
            Assert.That(occupied.AvailableSpace, Is.EqualTo(3));
            Assert.That(occupied.Snapshot().Count, Is.EqualTo(1));
            Assert.That(occupied.Snapshot()[0], Is.EqualTo(original));
            Assert.That(Mass(vessel), Is.EqualTo(4).Within(1e-10));
        }

        private static StockLoad Load(params (string item, int units)[] rows) => StockLoad.FromRequirements(rows, row => row);
        private static StockExchange Exchange(int capacity, params (string key, FluidStock tank)[] rows) =>
            new(capacity, null, null, reservoirs: rows.ToDictionary(row => row.key, row => row.tank));
        private static void Fill(FluidStock tank, string kind, int units, string origin = null, string quality = null, double mass = 0) =>
            Assert.That(tank.TryFill(kind, new FluidLot(origin, quality, units, mass)), Is.True);
        private static double Mass(FluidStock tank)
        {
            var snapshot = tank.Snapshot(); double mass = 0;
            for (int i = 0; i < snapshot.Count; i++) mass += snapshot[i].PollutionMass;
            return mass;
        }
        private static void AssertDrainable(FluidStock tank, string kind, int units)
        {
            bool entered = false;
            Assert.That(tank.TryDrainIf(kind, units, () => { entered = true; return false; }), Is.False);
            Assert.That(entered, Is.True, "A failed exchange must release every fluid input hold.");
        }

        private sealed class Fixture
        {
            internal readonly FluidStock Water = new(6), Oil = new(3), WaterOutput = new(3), OilOutput = new(2);
            internal readonly StockExchange Exchange;
            internal readonly StockLoad Inputs = Load(("ore", 2)), Outputs = Load(("bar", 3));
            internal readonly FluidExchange Plan = Recipe();
            internal Fixture()
            {
                Fill(Water, "water", 6, "spring", "raw"); Fill(Oil, "oil", 3, "well", "raw");
                Exchange = FluidExchangeReservationTests.Exchange(3, ("water-in", Water), ("oil-in", Oil), ("water-out", WaterOutput), ("oil-out", OilOutput));
                Assert.That(Exchange.Inventory.TryAdd("ore", 2), Is.True);
            }
            internal static FluidExchange Recipe(int oilUnits = 2) => new(
                new[] { new FluidIngredient("water-in", "water", 4), new FluidIngredient("oil-in", "oil", oilUnits) },
                new[] { new FluidProduct("water-out", "water-product", 3), new FluidProduct("oil-out", "oil-product", 2) });
            internal FluidStock[] Tanks => new[] { Water, Oil, WaterOutput, OilOutput };
        }

        private sealed class Snapshot
        {
            private readonly InventorySnapshot inventory;
            private readonly int space;
            private readonly (string kind, int units, int space, FluidLot[] lots)[] tanks;
            internal Snapshot(Fixture f)
            {
                inventory = f.Exchange.Inventory.Snapshot; space = f.Exchange.Inventory.AvailableSpace;
                tanks = f.Tanks.Select(tank =>
                {
                    var snapshot = tank.Snapshot();
                    return (tank.Kind, tank.Units, tank.AvailableSpace, Enumerable.Range(0, snapshot.Count).Select(i => snapshot[i]).ToArray());
                }).ToArray();
            }
            internal void AssertUnchanged(Fixture f)
            {
                Assert.That(f.Exchange.Inventory.Count("ore"), Is.EqualTo(inventory.Count("ore")));
                Assert.That(f.Exchange.Inventory.Available("ore"), Is.EqualTo(inventory.Available("ore")));
                Assert.That(f.Exchange.Inventory.Count("bar"), Is.EqualTo(inventory.Count("bar")));
                Assert.That(f.Exchange.Inventory.AvailableSpace, Is.EqualTo(space));
                var current = f.Tanks;
                for (int i = 0; i < current.Length; i++)
                {
                    Assert.That(current[i].Kind, Is.EqualTo(tanks[i].kind));
                    Assert.That(current[i].Units, Is.EqualTo(tanks[i].units));
                    Assert.That(current[i].AvailableSpace, Is.EqualTo(tanks[i].space));
                    var lots = current[i].Snapshot();
                    Assert.That(lots.Count, Is.EqualTo(tanks[i].lots.Length));
                    for (int lot = 0; lot < lots.Count; lot++) Assert.That(lots[lot], Is.EqualTo(tanks[i].lots[lot]));
                }
            }
        }
    }
}
