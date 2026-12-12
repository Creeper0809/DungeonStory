using System;
using DungeonStory.World.Construction;
using DungeonStory.World.Hauling;
using DungeonStory.World.Inventory;
using DungeonStory.World.Production;
using DungeonStory.World.Spatial;
using NUnit.Framework;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class PerishableInventoryContractTests
    {
        private const string Food = "meal";

        private static StockLoad Load(string item, int units) =>
            StockLoad.FromRequirements(new[] { (item, units) }, row => row);

        private static StockLotSnapshot FindLot(StockInventory stock, long id)
        {
            for (int i = 0; i < stock.LotCount; i++) if (stock.ReadLot(i).Id == id) return stock.ReadLot(i);
            Assert.Fail("The original physical lot must remain present: " + id);
            return default;
        }

        private static bool Exchange(StockExchange exchange, bool held, StockLoad input, StockLoad output)
        {
            if (!held) return exchange.TryApply(input, output, 1);
            if (!exchange.TryReserve("recipe", input, output, out var reservation)) return false;
            return reservation.Consume();
        }

        [TestCase(false)]
        [TestCase(true)]
        public void SameSkuExchange_EqualInputAndOutput_PreservesBothAgesIdentitiesAndAnotherOwnersReservation(bool held)
        {
            var life = CreateLifecycle();
            var exchange = new StockExchange(12, null, null);
            var stock = exchange.Inventory; life.Bind(stock, "warm");
            Assert.That(stock.TryAdd(Food, 3), Is.True);
            long old = stock.ReadLot(0).Id;
            life.Advance(4);
            Assert.That(stock.TryAdd(Food, 3), Is.True);
            long young = stock.ReadLot(1).Id;
            life.Advance(2);
            Assert.That(stock.TryReserve("other", Food, 1, out var other), Is.True);
            Assert.That(Exchange(exchange, held, Load(Food, 3), Load(Food, 3)), Is.True);
            Assert.That(stock.Count(Food), Is.EqualTo(6));
            Assert.That(stock.UsableCount(Food), Is.EqualTo(6));
            Assert.That(stock.Available(Food), Is.EqualTo(5));
            Assert.That(stock.LotCount, Is.EqualTo(2));
            Assert.That(FindLot(stock, old).Units, Is.EqualTo(3));
            Assert.That(FindLot(stock, old).ReservedUnits, Is.EqualTo(1));
            Assert.That(FindLot(stock, old).RemainingFraction, Is.EqualTo(.4).Within(1e-9));
            Assert.That(FindLot(stock, young).Units, Is.EqualTo(3));
            Assert.That(FindLot(stock, young).RemainingFraction, Is.EqualTo(.8).Within(1e-9));
            Assert.That(other.Holds(Food, 1), Is.True);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void SameSkuExchange_NetReduction_ConsumesOnlyFefoDifferenceAndPreservesUnspentLots(bool held)
        {
            var life = CreateLifecycle();
            var exchange = new StockExchange(12, null, null);
            var stock = exchange.Inventory; life.Bind(stock, "warm");
            Assert.That(stock.TryAdd(Food, 3), Is.True);
            long old = stock.ReadLot(0).Id;
            life.Advance(4);
            Assert.That(stock.TryAdd(Food, 3), Is.True);
            long young = stock.ReadLot(1).Id;
            life.Advance(2);
            Assert.That(stock.TryReserve("other", Food, 1, out var other), Is.True);
            Assert.That(Exchange(exchange, held, Load(Food, 3), Load(Food, 1)), Is.True);
            Assert.That(stock.Count(Food), Is.EqualTo(4));
            Assert.That(stock.UsableCount(Food), Is.EqualTo(4));
            Assert.That(stock.Available(Food), Is.EqualTo(3));
            Assert.That(FindLot(stock, old).Units, Is.EqualTo(1));
            Assert.That(FindLot(stock, old).ReservedUnits, Is.EqualTo(1));
            Assert.That(FindLot(stock, old).RemainingFraction, Is.EqualTo(.4).Within(1e-9));
            Assert.That(FindLot(stock, young).Units, Is.EqualTo(3));
            Assert.That(FindLot(stock, young).RemainingFraction, Is.EqualTo(.8).Within(1e-9));
            Assert.That(other.Holds(Food, 1), Is.True);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void SameSkuExchange_NetGrowth_PreservesInputsAndDoesNotRefreshAdditionalUnits_ThenRestoresTheirAge(bool held)
        {
            var life = CreateLifecycle();
            var exchange = new StockExchange(8, null, null);
            var stock = exchange.Inventory; life.Bind(stock, "warm");
            Assert.That(stock.TryAdd(Food, 3), Is.True);
            long old = stock.ReadLot(0).Id;
            life.Advance(4);
            Assert.That(stock.TryAdd(Food, 3), Is.True);
            long young = stock.ReadLot(1).Id;
            life.Advance(2);
            Assert.That(stock.TryReserve("other", Food, 1, out var other), Is.True);
            Assert.That(Exchange(exchange, held, Load(Food, 2), Load(Food, 4)), Is.True);
            Assert.That(stock.Count(Food), Is.EqualTo(8));
            Assert.That(stock.UsableCount(Food), Is.EqualTo(8));
            Assert.That(stock.Available(Food), Is.EqualTo(7));
            Assert.That(stock.AvailableSpace, Is.Zero);
            Assert.That(FindLot(stock, old).Units, Is.GreaterThanOrEqualTo(3));
            Assert.That(FindLot(stock, old).ReservedUnits, Is.EqualTo(1));
            Assert.That(FindLot(stock, old).RemainingFraction, Is.EqualTo(.4).Within(1e-9));
            Assert.That(FindLot(stock, young).Units, Is.EqualTo(3));
            Assert.That(FindLot(stock, young).RemainingFraction, Is.EqualTo(.8).Within(1e-9));
            int oldUnits = 0;
            for (int i = 0; i < stock.LotCount; i++)
            {
                var row = stock.ReadLot(i);
                if (row.Id != young)
                {
                    Assert.That(row.RemainingFraction, Is.LessThanOrEqualTo(.4 + 1e-9));
                    oldUnits += row.Units;
                }
            }
            Assert.That(oldUnits, Is.EqualTo(5));
            Assert.That(other.Holds(Food, 1), Is.True);
            Assert.That(other.Release(), Is.True);
            var food = stock.CaptureLots();
            var restored = StockInventory.FromSavedStock(8, Array.Empty<InventoryStack>(), food: food);
            var restoredLife = CreateLifecycle(); restoredLife.BindRestored(restored, "warm", food);
            Assert.That(restored.Count(Food), Is.EqualTo(8));
            Assert.That(FindLot(restored, old).RemainingFraction, Is.EqualTo(.4).Within(.001));
            Assert.That(FindLot(restored, young).RemainingFraction, Is.EqualTo(.8).Within(.001));
            restoredLife.Advance(5);
            Assert.That(restored.SpoiledCount(Food), Is.EqualTo(5));
            Assert.That(restored.UsableCount(Food), Is.EqualTo(3));
        }

        [Test]
        public void SameSkuHeldExchange_ReservesNetSpaceAndFluid_ReleaseAndExpirySettleBothWithoutChangingPhysicalFood()
        {
            var life = CreateLifecycle();
            var tank = new FluidStock(2);
            Assert.That(tank.TryFill("water", new FluidLot(null, null, 2)), Is.True);
            var exchange = new StockExchange(4, null, null, tank: tank);
            var stock = exchange.Inventory; life.Bind(stock, "warm");
            Assert.That(stock.TryAdd(Food, 2), Is.True);
            life.Advance(6);
            Assert.That(exchange.TryReserve("recipe", Load(Food, 2), Load(Food, 4), out var first, "water", 1), Is.True);
            Assert.That(stock.AvailableSpace, Is.Zero);
            Assert.That(tank.TryDrain("water", 2), Is.False);
            Assert.That(first.Release(), Is.True);
            Assert.That(first.Release(), Is.False);
            Assert.That(stock.AvailableSpace, Is.EqualTo(2));
            Assert.That(stock.Available(Food), Is.EqualTo(2));
            Assert.That(stock.TryAdd("filler", 1), Is.True);
            Assert.That(exchange.TryReserve("no-space", Load(Food, 2), Load(Food, 4), out _, "water", 1), Is.False);
            Assert.That(stock.Available(Food), Is.EqualTo(2));
            Assert.That(stock.TryReserve("clear", "filler", 1, out var clear), Is.True);
            Assert.That(clear.Consume(), Is.True);
            Assert.That(exchange.TryReserve("recipe", Load(Food, 2), Load(Food, 4), out var expired, "water", 1), Is.True);
            life.Advance(5);
            Assert.That(expired.State, Is.EqualTo(StockReservationState.Expired));
            Assert.That(expired.Consume(), Is.False);
            Assert.That(stock.Count(Food), Is.EqualTo(2));
            Assert.That(stock.SpoiledCount(Food), Is.EqualTo(2));
            Assert.That(stock.AvailableSpace, Is.EqualTo(2));
            Assert.That(tank.TryDrain("water", 2), Is.True);
            Assert.That(expired.Release(), Is.True);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void DifferentSkuExchange_ConsumesAgedInputAndCreatesFreshRecipeOutput_WithFluidSpentOnce(bool held)
        {
            var life = new StockLifecycle();
            Assert.That(life.TryRegisterDefinition(Food, new PerishabilityDefinition("raw", 10, new TemperatureAgeRate(20, 1))), Is.True);
            Assert.That(life.TryRegisterDefinition("stew", new PerishabilityDefinition("cooked", 10, new TemperatureAgeRate(20, 1))), Is.True);
            life.ObserveClimate("warm", 20);
            var tank = new FluidStock(2);
            Assert.That(tank.TryFill("water", new FluidLot(null, null, 2)), Is.True);
            var exchange = new StockExchange(4, null, null, tank: tank);
            life.Bind(exchange.Inventory, "warm");
            Assert.That(exchange.Inventory.TryAdd(Food, 2), Is.True);
            life.Advance(6);
            if (held)
            {
                Assert.That(exchange.TryReserve("cook", Load(Food, 2), Load("stew", 1), out var recipe, "water", 1), Is.True);
                Assert.That(recipe.Consume(), Is.True);
                Assert.That(recipe.Consume(), Is.False);
            }
            else Assert.That(exchange.TryApply(Load(Food, 2), Load("stew", 1), 1, "water", 1), Is.True);
            Assert.That(exchange.Inventory.Count(Food), Is.Zero);
            Assert.That(exchange.Inventory.Count("stew"), Is.EqualTo(1));
            Assert.That(exchange.Inventory.ReadLot(0).RemainingFraction, Is.EqualTo(1));
            Assert.That(tank.TryDrain("water", 1), Is.True);
            Assert.That(tank.TryDrain("water", 1), Is.False);
        }

        private sealed class ClimateProbe : IStockClimate
        {
            public string Id { get; }
            public int Calls { get; private set; }
            public ClimateProbe(string id) => Id = id;
            public double ReadTemperature() { Calls++; return 20; }
        }

        [Test]
        public void Retire_HeldReservationRejectsThenReleaseAllowsTerminalRemoval()
        {
            var life = CreateLifecycle();
            var stock = new StockInventory(4);
            life.Bind(stock, "warm");
            Assert.That(stock.TryAdd(Food, 2), Is.True);
            Assert.That(stock.TryReserve("carrier", Food, 1, out var held), Is.True);
            life.Advance(2);
            var before = stock.ReadLot(0);
            Assert.That(stock.TryRetire(), Is.False);
            Assert.That(stock.Count(Food), Is.EqualTo(2));
            Assert.That(stock.ReadLot(0).Id, Is.EqualTo(before.Id));
            Assert.That(stock.ReadLot(0).RemainingFraction, Is.EqualTo(before.RemainingFraction));
            Assert.That(held.Holds(Food, 1), Is.True);
            Assert.That(held.Release(), Is.True);
            Assert.That(stock.TryRetire(), Is.True);
            Assert.That(stock.Total, Is.Zero);
            Assert.That(stock.LotCount, Is.Zero);
            Assert.That(stock.AvailableSpace, Is.Zero);
            Assert.That(stock.TryAdd(Food, 1), Is.False);
            Assert.That(stock.TryReserve("late", Food, 1, out _), Is.False);
            Assert.That(stock.TryRetire(), Is.False);
            Assert.DoesNotThrow(() => life.Advance(100));
            Assert.That(stock.Total, Is.Zero);
        }

        [Test]
        public void Retire_OwnedRestoredClimate_RejectsExternalUseAndStopsReadingItsSource()
        {
            var life = CreateLifecycle();
            var probe = new ClimateProbe("owned-bag");
            var owner = StockInventory.FromSavedStock(4, new[] { new InventoryStack(Food, 2) });
            life.BindRestored(owner, probe, new[]
            {
                new SavedStockLot { id = 401, item = Food, units = 2, remaining = 800 }
            }, ownsClimate: true);
            var external = new StockInventory(2);
            Assert.Throws<ArgumentException>(() => life.Bind(external, probe.Id));
            var restored = StockInventory.FromSavedStock(2, new[] { new InventoryStack(Food, 1) });
            Assert.Throws<ArgumentException>(() => life.BindRestored(restored, probe.Id, new[]
            {
                new SavedStockLot { id = 402, item = Food, units = 1, remaining = 500 }
            }));
            var shared = new StockInventory(2);
            life.Bind(shared, "warm");
            Assert.Throws<ArgumentException>(() => life.Relocate(shared, probe.Id));
            life.Advance(1);
            Assert.That(probe.Calls, Is.GreaterThan(1));
            Assert.That(owner.TryRetire(), Is.True);
            int callsAtRetirement = probe.Calls;
            Assert.DoesNotThrow(() => life.Advance(100));
            Assert.That(probe.Calls, Is.EqualTo(callsAtRetirement));
            Assert.That(owner.Total, Is.Zero);
        }

        [Test]
        public void Retire_SharedClimateKeepsOtherStockAgeing_AndDurableCaptureExcludesFood()
        {
            var life = CreateLifecycle();
            var probe = new ClimateProbe("shared-world");
            var first = new StockInventory(6);
            var second = new StockInventory(6);
            life.Bind(first, probe);
            life.Bind(second, probe);
            Assert.That(first.TryAdd(Food, 1), Is.True);
            Assert.That(second.TryAdd(Food, 2), Is.True);
            Assert.That(second.TryAdd("wood", 3), Is.True);
            var durable = second.CaptureDurableStock();
            Assert.That(durable.Length, Is.EqualTo(1));
            Assert.That(durable[0].Item, Is.EqualTo("wood"));
            Assert.That(durable[0].Count, Is.EqualTo(3));
            Assert.That(second.CaptureLots().Length, Is.EqualTo(1));
            Assert.That(second.CaptureLots()[0].units, Is.EqualTo(2));
            durable[0] = new InventoryStack("stone", 6);
            Assert.That(second.Count("wood"), Is.EqualTo(3));
            Assert.That(second.Count("stone"), Is.Zero);
            life.Advance(2);
            Assert.That(first.TryRetire(), Is.True);
            life.Advance(3);
            Assert.That(second.ReadLot(0).RemainingFraction, Is.EqualTo(.5).Within(1e-9));
            life.Advance(6);
            Assert.That(second.SpoiledCount(Food), Is.EqualTo(2));
            Assert.That(second.Count("wood"), Is.EqualTo(3));
        }

        [Test]
        public void CollectIf_RejectedCommitAndCapacity_KeepAgedReservationForSuccessfulRetry()
        {
            var life = CreateLifecycle();
            var source = new StockInventory(6);
            var receiver = new StockInventory(3);
            var full = new StockInventory(0);
            life.Bind(source, "warm"); life.Bind(receiver, "cold"); life.Bind(full, "cold");
            Assert.That(source.TryAdd(Food, 4), Is.True);
            Assert.That(source.TryReserve("carrier", Food, 2, out var held), Is.True);
            Assert.That(source.TryReserve("other", Food, 2, out var other), Is.True);
            life.Advance(6);
            int calls = 0;
            Assert.That(held.CollectIf(full, 1, _ => { calls++; return true; }), Is.False);
            Assert.That(calls, Is.Zero);
            bool releasedInsideCommit = true;
            Assert.That(held.CollectIf(receiver, 1, _ =>
            {
                calls++;
                releasedInsideCommit = held.Release();
                return false;
            }), Is.False);
            Assert.That(releasedInsideCommit, Is.False);
            Assert.That(calls, Is.EqualTo(1));
            Assert.That(source.Count(Food), Is.EqualTo(4));
            Assert.That(receiver.Count(Food), Is.Zero);
            Assert.That(held.Holds(Food, 2), Is.True);
            Assert.That(other.Holds(Food, 2), Is.True);
            Assert.That(source.Available(Food), Is.Zero);
            Assert.That(source.ReadLot(0).RemainingFraction, Is.EqualTo(.4).Within(1e-9));
            Assert.That(held.CollectIf(receiver, 1, _ => { calls++; return true; }), Is.True);
            Assert.That(calls, Is.EqualTo(2));
            Assert.That(held.State, Is.EqualTo(StockReservationState.Closed));
            Assert.That(other.Holds(Food, 2), Is.True);
            Assert.That(source.Count(Food), Is.EqualTo(2));
            Assert.That(receiver.Count(Food), Is.EqualTo(2));
            Assert.That(receiver.ReadLot(0).RemainingFraction, Is.EqualTo(.4).Within(1e-9));
        }

        [Test]
        public void GroundDrop_TransfersReservedAgedFood_RejectsMismatchAndProtectsOtherReservation()
        {
            var life = CreateLifecycle();
            var bag = new StockInventory(6);
            life.Bind(bag, "warm");
            StockInventory pileStock = null;
            var ground = new GroundStock(_ => { }, (stock, _, _) => { pileStock = stock; life.Bind(stock, "cold"); });
            var cell = new CellCoord(2, 3);
            Assert.That(bag.TryAdd(Food, 4), Is.True);
            Assert.That(bag.TryReserve("drop", Food, 2, out var drop), Is.True);
            Assert.That(bag.TryReserve("other", Food, 2, out var other), Is.True);
            life.Advance(6);
            Assert.That(ground.TryDrop(cell, Food, 1, drop), Is.False);
            Assert.That(ground.TryDrop(cell, "wood", 2, drop), Is.False);
            Assert.That(ground.Piles.Count, Is.Zero);
            Assert.That(drop.Holds(Food, 2), Is.True);
            Assert.That(ground.TryDrop(cell, Food, 2, drop), Is.True);
            Assert.That(bag.Count(Food), Is.EqualTo(2));
            Assert.That(other.Holds(Food, 2), Is.True);
            Assert.That(bag.Available(Food), Is.Zero);
            Assert.That(pileStock.Count(Food), Is.EqualTo(2));
            Assert.That(pileStock.ReadLot(0).RemainingFraction, Is.EqualTo(.4).Within(1e-9));
            life.Advance(2);
            Assert.That(pileStock.ReadLot(0).RemainingFraction, Is.EqualTo(.4).Within(1e-9));
            Assert.That(bag.ReadLot(0).RemainingFraction, Is.EqualTo(.2).Within(1e-9));
        }

        [Test]
        public void GroundDrop_DisposalReservation_PreservesSpoilageAndRejectsNormalPickup()
        {
            var life = CreateLifecycle();
            var bag = new StockInventory(2);
            life.Bind(bag, "warm");
            StockInventory pileStock = null;
            var ground = new GroundStock(_ => { }, (stock, _, _) => { pileStock = stock; life.Bind(stock, "cold"); });
            var cell = new CellCoord(4, 5);
            Assert.That(bag.TryAdd(Food, 2), Is.True);
            life.Advance(11);
            Assert.That(bag.TryReserve("disposal", Food, 2, StockUse.Disposal, out var disposal), Is.True);
            Assert.That(ground.TryDrop(cell, Food, 2, disposal), Is.True);
            Assert.That(bag.Count(Food), Is.Zero);
            Assert.That(pileStock.Count(Food), Is.EqualTo(2));
            Assert.That(pileStock.SpoiledCount(Food), Is.EqualTo(2));
            Assert.That(pileStock.UsableCount(Food), Is.Zero);
            Assert.That(pileStock.AvailableSpace, Is.EqualTo(pileStock.Capacity - 2));
            Assert.That(pileStock.ReadLot(0).RemainingFraction, Is.Zero);
            Assert.That(ground.TryGetPile(cell, Food, out var pile), Is.True);
            Assert.That(pile.TryReserve("cook", 1, out _), Is.False);
            life.Advance(100);
            Assert.That(pileStock.Count(Food), Is.EqualTo(2));
            Assert.That(pileStock.SpoiledCount(Food), Is.EqualTo(2));
        }

        private static StockLifecycle CreateLifecycle()
        {
            var life = new StockLifecycle();
            Assert.That(life.TryRegisterDefinition(Food, new PerishabilityDefinition("meal-life", 10,
                new TemperatureAgeRate(-10, 0), new TemperatureAgeRate(20, 1))), Is.True);
            life.ObserveClimate("warm", 20);
            life.ObserveClimate("cold", -10);
            return life;
        }

        [Test]
        public void Transfer_SplitsAgedLot_ColdAndWarmStockKeepTheirRemainingLifetime()
        {
            var life = CreateLifecycle();
            var source = new StockInventory(10);
            var cold = new StockInventory(10);
            life.Bind(source, "warm"); life.Bind(cold, "cold");
            Assert.That(source.TryAdd(Food, 6), Is.True);
            life.Advance(6);
            Assert.That(source.TryTransferTo(cold, Food, 2), Is.True);
            Assert.That(source.Count(Food), Is.EqualTo(4));
            Assert.That(cold.Count(Food), Is.EqualTo(2));
            Assert.That(source.ReadLot(0).RemainingFraction, Is.EqualTo(.4).Within(1e-9));
            Assert.That(cold.ReadLot(0).RemainingFraction, Is.EqualTo(.4).Within(1e-9));
            life.Advance(2);
            Assert.That(source.ReadLot(0).RemainingFraction, Is.EqualTo(.2).Within(1e-9));
            Assert.That(cold.ReadLot(0).RemainingFraction, Is.EqualTo(.4).Within(1e-9));
        }

        [Test]
        public void Relocate_FreezeThenReheat_ResumesExistingAge()
        {
            var life = CreateLifecycle();
            var stock = new StockInventory(4);
            life.Bind(stock, "warm");
            Assert.That(stock.TryAdd(Food, 2), Is.True);
            life.Advance(6);
            life.Relocate(stock, "cold"); life.Advance(100);
            Assert.That(stock.ReadLot(0).RemainingFraction, Is.EqualTo(.4).Within(1e-9));
            life.Relocate(stock, "warm"); life.Advance(3);
            Assert.That(stock.ReadLot(0).RemainingFraction, Is.EqualTo(.1).Within(1e-9));
            life.Advance(2);
            Assert.That(stock.UsableCount(Food), Is.Zero);
            Assert.That(stock.SpoiledCount(Food), Is.EqualTo(2));
            Assert.That(stock.Count(Food), Is.EqualTo(2));
        }

        [Test]
        public void CollectPortion_ProtectsOtherOwnersReservation_AndPreservesAge()
        {
            var life = CreateLifecycle();
            var source = new StockInventory(10);
            var bag = new StockInventory(10);
            life.Bind(source, "warm"); life.Bind(bag, "cold");
            Assert.That(source.TryAdd(Food, 6), Is.True);
            Assert.That(source.TryReserve("a", Food, 4, out var first), Is.True);
            Assert.That(source.TryReserve("b", Food, 2, out var second), Is.True);
            life.Advance(6);
            Assert.That(source.TryTransferTo(bag, Food, 1), Is.False);
            Assert.That(first.CollectPortion(Food, 2, bag), Is.True);
            Assert.That(source.Count(Food), Is.EqualTo(4));
            Assert.That(source.Available(Food), Is.Zero);
            Assert.That(bag.ReadLot(0).RemainingFraction, Is.EqualTo(.4).Within(1e-9));
            Assert.That(second.Consume(), Is.True);
            Assert.That(source.Count(Food), Is.EqualTo(2));
            Assert.That(first.Collect(bag), Is.True);
            Assert.That(source.Count(Food), Is.Zero);
            Assert.That(bag.Count(Food), Is.EqualTo(4));
        }

        [Test]
        public void Expiry_InvalidatesUsableReservation_RetainsPhysicalCapacityUntilDisposal()
        {
            var life = CreateLifecycle();
            var stock = new StockInventory(2);
            life.Bind(stock, "warm");
            Assert.That(stock.TryAdd(Food, 2), Is.True);
            Assert.That(stock.TryReserve("cook", Food, 2, out var held), Is.True);
            Assert.That(held.State, Is.EqualTo(StockReservationState.Held));
            life.Advance(11);
            Assert.That(held.State, Is.EqualTo(StockReservationState.Expired));
            Assert.That(held.Consume(), Is.False);
            Assert.That(stock.Count(Food), Is.EqualTo(2));
            Assert.That(stock.SpoiledCount(Food), Is.EqualTo(2));
            Assert.That(stock.AvailableSpace, Is.Zero);
            Assert.That(stock.TryAdd("wood", 1), Is.False);
            Assert.That(held.Release(), Is.True);
            Assert.That(held.State, Is.EqualTo(StockReservationState.Closed));
            Assert.That(held.Release(), Is.False);
            Assert.That(stock.Count(Food), Is.EqualTo(2));
        }

        [Test]
        public void SpoiledStock_RequiresDisposalReservation_ToRemovePhysicalUnits()
        {
            var life = CreateLifecycle();
            var stock = new StockInventory(4);
            var receiver = new StockInventory(4);
            life.Bind(stock, "warm"); life.Bind(receiver, "cold");
            Assert.That(stock.TryAdd(Food, 3), Is.True);
            life.Advance(11);
            Assert.That(stock.Available(Food), Is.Zero);
            Assert.That(stock.Available(Food, StockUse.Disposal), Is.EqualTo(3));
            Assert.That(stock.TryReserve("cook", Food, 1, out _), Is.False);
            Assert.That(stock.TryTransferTo(receiver, Food, 1), Is.False);
            Assert.That(stock.TryReserve("cleaner", Food, 2, StockUse.Disposal, out var disposal), Is.True);
            Assert.That(disposal.Consume(), Is.True);
            Assert.That(disposal.Consume(), Is.False);
            Assert.That(stock.Count(Food), Is.EqualTo(1));
            Assert.That(stock.SpoiledCount(Food), Is.EqualTo(1));
            Assert.That(stock.AvailableSpace, Is.EqualTo(3));
        }

        [Test]
        public void Transfer_FullReceiver_RejectsWithoutChangingSourceLotOrReservation()
        {
            var life = CreateLifecycle();
            var source = new StockInventory(4);
            var full = new StockInventory(1);
            life.Bind(source, "warm"); life.Bind(full, "cold");
            Assert.That(source.TryAdd(Food, 3), Is.True);
            Assert.That(full.TryAdd("wood", 1), Is.True);
            life.Advance(6);
            var before = source.ReadLot(0);
            Assert.That(source.TryTransferTo(full, Food, 1), Is.False);
            Assert.That(source.TryReserve("carrier", Food, 2, out var held), Is.True);
            Assert.That(held.Collect(full), Is.False);
            Assert.That(held.State, Is.EqualTo(StockReservationState.Held));
            Assert.That(source.Count(Food), Is.EqualTo(3));
            Assert.That(source.Available(Food), Is.EqualTo(1));
            Assert.That(source.LotCount, Is.EqualTo(1));
            Assert.That(source.ReadLot(0).Id, Is.EqualTo(before.Id));
            Assert.That(source.ReadLot(0).RemainingFraction, Is.EqualTo(before.RemainingFraction));
            Assert.That(full.Count(Food), Is.Zero);
            Assert.That(full.Count("wood"), Is.EqualTo(1));
        }

        [Test]
        public void ExpiredProductionInputs_ReleaseFluidAndOutputSpaceExactlyOnce()
        {
            var life = CreateLifecycle();
            var tank = new FluidStock(4);
            Assert.That(tank.TryFill("water", new FluidLot(null, null, 2)), Is.True);
            var exchange = new StockExchange(3, null, null, tank: tank);
            life.Bind(exchange.Inventory, "warm");
            Assert.That(exchange.Inventory.TryAdd(Food, 1), Is.True);
            var input = StockLoad.FromRequirements(new[] { (Food, 1) }, row => row);
            var output = StockLoad.FromRequirements(new[] { ("stew", 3) }, row => row);
            Assert.That(exchange.TryReserve("cook", input, output, out var held, "water", 2), Is.True);
            Assert.That(exchange.Inventory.AvailableSpace, Is.Zero);
            Assert.That(tank.TryDrain("water", 1), Is.False);
            life.Advance(11);
            Assert.That(held.State, Is.EqualTo(StockReservationState.Expired));
            Assert.That(exchange.Inventory.AvailableSpace, Is.EqualTo(2));
            Assert.That(exchange.Inventory.ReadProductStock("stew").Incoming, Is.Zero);
            Assert.That(held.Consume(), Is.False);
            Assert.That(tank.TryDrain("water", 2), Is.True);
            Assert.That(held.Release(), Is.True);
            Assert.That(held.Release(), Is.False);
            Assert.That(exchange.Inventory.AvailableSpace, Is.EqualTo(2));
            Assert.That(exchange.Inventory.SpoiledCount(Food), Is.EqualTo(1));
        }

        [Test]
        public void Restore_PartiallyAgedFood_KeepsRemainingLifetimeThroughColdStorageAndReheating()
        {
            var originalLife = CreateLifecycle();
            var original = new StockInventory(4);
            originalLife.Bind(original, "warm");
            Assert.That(original.TryAdd(Food, 3), Is.True);
            originalLife.Advance(6.123);
            double before = original.ReadLot(0).RemainingFraction;
            var saved = originalLife.CaptureStock(original);

            var restoredLife = CreateLifecycle();
            var restored = StockInventory.FromSavedStock(4, new[] { new InventoryStack(Food, 3) });
            restoredLife.BindRestored(restored, "cold", saved);
            Assert.That(restored.ReadLot(0).RemainingFraction, Is.EqualTo(before).Within(.001));
            Assert.That(restored.ReadLot(0).Id, Is.EqualTo(original.ReadLot(0).Id));
            double restoredFraction = restored.ReadLot(0).RemainingFraction;
            restoredLife.Advance(100);
            Assert.That(restored.ReadLot(0).RemainingFraction, Is.EqualTo(restoredFraction).Within(1e-9));
            restoredLife.Relocate(restored, "warm");
            restoredLife.Advance(2);
            Assert.That(restored.ReadLot(0).RemainingFraction, Is.EqualTo(before - .2).Within(.001));
            restoredLife.Advance(2);
            Assert.That(restored.Count(Food), Is.EqualTo(3));
            Assert.That(restored.SpoiledCount(Food), Is.EqualTo(3));
        }

        [Test]
        public void Restore_SpoiledFood_RejectsUsableReservationAndAllowsDisposal()
        {
            var originalLife = CreateLifecycle();
            var original = new StockInventory(4);
            originalLife.Bind(original, "warm");
            Assert.That(original.TryAdd(Food, 2), Is.True);
            originalLife.Advance(11);
            var saved = originalLife.CaptureStock(original);
            Assert.That(saved[0].spoiled, Is.True);
            Assert.That(saved[0].remaining, Is.Zero);

            var restoredLife = CreateLifecycle();
            var restored = StockInventory.FromSavedStock(4, new[] { new InventoryStack(Food, 2) });
            restoredLife.BindRestored(restored, "cold", saved);
            Assert.That(restored.Count(Food), Is.EqualTo(2));
            Assert.That(restored.UsableCount(Food), Is.Zero);
            Assert.That(restored.TryReserve("cook", Food, 1, out _), Is.False);
            Assert.That(restored.TryReserve("cleaner", Food, 2, StockUse.Disposal, out var disposal), Is.True);
            Assert.That(disposal.Consume(), Is.True);
            Assert.That(restored.Count(Food), Is.Zero);
        }

        [Test]
        public void Restore_QuantityMismatchOrDuplicateIdentity_LeavesStockAvailableForValidRetry()
        {
            var life = CreateLifecycle();
            var first = StockInventory.FromSavedStock(4, new[] { new InventoryStack(Food, 2) });
            var mismatch = new[] { new SavedStockLot { id = 101, item = Food, units = 1, remaining = 400 } };
            Assert.Throws<ArgumentException>(() => life.BindRestored(first, "cold", mismatch));
            Assert.That(first.Count(Food), Is.EqualTo(2));
            Assert.That(first.LotCount, Is.Zero);
            var valid = new[] { new SavedStockLot { id = 101, item = Food, units = 2, remaining = 400 } };
            Assert.DoesNotThrow(() => life.BindRestored(first, "cold", valid));

            var second = StockInventory.FromSavedStock(4, new[] { new InventoryStack(Food, 2) });
            Assert.Throws<ArgumentException>(() => life.BindRestored(second, "warm", valid));
            Assert.That(second.Count(Food), Is.EqualTo(2));
            Assert.That(second.LotCount, Is.Zero);
            var distinct = new[] { new SavedStockLot { id = 102, item = Food, units = 2, remaining = 400 } };
            Assert.DoesNotThrow(() => life.BindRestored(second, "warm", distinct));
            life.Advance(2);
            Assert.That(first.ReadLot(0).RemainingFraction, Is.EqualTo(.4).Within(1e-9));
            Assert.That(second.ReadLot(0).RemainingFraction, Is.EqualTo(.2).Within(1e-9));
        }

        [Test]
        public void WholeTransfer_KeepsDistinctPhysicalLotIdentity_WhenAgesMatch()
        {
            var life = CreateLifecycle();
            var source = new StockInventory(4); var receiver = new StockInventory(4);
            life.Bind(source, "warm"); life.Bind(receiver, "warm");
            Assert.That(source.TryAdd(Food, 2), Is.True);
            Assert.That(receiver.TryAdd(Food, 2), Is.True);
            long moved = source.ReadLot(0).Id, existing = receiver.ReadLot(0).Id;
            Assert.That(source.TryTransferTo(receiver, Food, 2), Is.True);
            Assert.That(source.LotCount, Is.Zero);
            Assert.That(receiver.LotCount, Is.EqualTo(2));
            Assert.That(new[] { receiver.ReadLot(0).Id, receiver.ReadLot(1).Id }, Is.EquivalentTo(new[] { moved, existing }));
        }

        [Test]
        public void SimultaneousExpiry_SettlesAllReservationsBeforeNotifyingObservers()
        {
            var life = CreateLifecycle();
            var first = new StockInventory(2); var second = new StockInventory(2);
            life.Bind(first, "warm"); life.Bind(second, "warm");
            Assert.That(first.TryAdd(Food, 1), Is.True);
            Assert.That(second.TryAdd(Food, 1), Is.True);
            Assert.That(first.TryReserve("first", Food, 1, out var a), Is.True);
            Assert.That(second.TryReserve("second", Food, 1, out var b), Is.True);
            int observed = -1; StockReservationState other = StockReservationState.Held;
            first.ContentsChanged += () => { observed = second.Available(Food); other = b.State; };
            life.Advance(11);
            Assert.That(observed, Is.Zero);
            Assert.That(other, Is.EqualTo(StockReservationState.Expired));
            Assert.That(a.Release() && b.Release(), Is.True);
        }

        [Test]
        public void ProductionQueue_ExpiredBatchCancelsWithoutCreditingOutput_AndRestartsSameOrder()
        {
            var life = CreateLifecycle();
            var exchange = new StockExchange(4, null, null);
            life.Bind(exchange.Inventory, "warm");
            Assert.That(exchange.Inventory.TryAdd(Food, 1), Is.True);
            var queue = new ProductionQueue<MealRecipe>();
            Assert.That(queue.TryEnqueue(new MealRecipe(), 2), Is.True);
            Assert.That(queue.TryStart(exchange, "oven"), Is.True);
            life.Advance(11);
            Assert.That(queue.InputsExpired, Is.True);
            queue.StopBatch();
            Assert.That(queue.InProgress, Is.Zero);
            Assert.That(queue.Completed, Is.Zero);
            Assert.That(queue.ReadQueue()[0].Target, Is.EqualTo(2));
            Assert.That(exchange.Inventory.Count("stew"), Is.Zero);
            Assert.That(queue.TryStart(exchange, "oven"), Is.False);
            Assert.That(exchange.Inventory.TryAdd(Food, 1), Is.True);
            Assert.That(queue.TryStart(exchange, "oven"), Is.True);
            queue.FinishBatch();
            Assert.That(queue.Completed, Is.EqualTo(1));
            Assert.That(exchange.Inventory.SpoiledCount(Food), Is.EqualTo(1));
            Assert.That(exchange.Inventory.Count("stew"), Is.EqualTo(1));
        }

        private sealed class MealRecipe : IQueuedProductionRecipe
        {
            public string Key => "cooking";
            public string Product => "stew";
            public int UnitsPerBatch => 1;
            private static readonly StockLoad input = StockLoad.FromRequirements(new[] { (Food, 1) }, row => row);
            private static readonly StockLoad output = StockLoad.FromRequirements(new[] { ("stew", 1) }, row => row);
            public bool TryReserve(StockExchange stock, string owner, out StockExchange.Reservation materials)
                => stock.TryReserve(owner, input, output, out materials);
        }

        [Test]
        public void OneExpiredLot_InvalidatesWholeClaim_AndReleasesItsStillFreshShare()
        {
            var life = CreateLifecycle();
            var stock = new StockInventory(4);
            life.Bind(stock, "warm");
            Assert.That(stock.TryAdd(Food, 1), Is.True);
            life.Advance(6);
            Assert.That(stock.TryAdd(Food, 2), Is.True);
            Assert.That(stock.TryReserve("first", Food, 3, out var first), Is.True);
            life.Advance(5);
            Assert.That(first.State, Is.EqualTo(StockReservationState.Expired));
            Assert.That(stock.UsableCount(Food), Is.EqualTo(2));
            Assert.That(stock.Available(Food), Is.EqualTo(2));
            Assert.That(stock.TryReserve("second", Food, 2, out var second), Is.True);
            Assert.That(first.Release(), Is.True);
            Assert.That(stock.Available(Food), Is.Zero);
            Assert.That(second.Consume(), Is.True);
            Assert.That(stock.Count(Food), Is.EqualTo(1));
            Assert.That(stock.SpoiledCount(Food), Is.EqualTo(1));
        }

        [Test]
        public void ConstructionFood_ExpiredStagePausesAndRestoresItsPhysicalWasteWithoutLosingWork()
        {
            var life = CreateLifecycle();
            var bag = new StockInventory(2); life.Bind(bag, "warm");
            Assert.That(bag.TryAdd(Food, 2), Is.True);
            var blueprint = new FoodBlueprint();
            var site = new ConstructionSite<FoodBlueprint>("site", new CellCoord(0, 0), blueprint, 0,
                stock => life.Bind(stock, "warm"));
            Assert.That(site.TryDeliver(bag.Transfers, Food, 2), Is.True);
            var qualifications = new BuilderQualifications(Array.Empty<string>());
            Assert.That(site.TryApplyLabour(qualifications, 2, out _), Is.True);
            life.Advance(11);
            Assert.That(site.ReadyForWork, Is.False);
            Assert.That(site.RemainingNeed(Food), Is.EqualTo(2));
            Assert.That(site.TryApplyLabour(qualifications, 1, out _), Is.False);
            Assert.That(site.WorkDone, Is.EqualTo(2));
            var food = site.CaptureFood();
            var restoredLife = CreateLifecycle();
            var restored = ConstructionSite<FoodBlueprint>.FromSaved("site", new CellCoord(0, 0), blueprint, 0,
                site.WorkDone, false, Array.Empty<InventoryStack>(), food,
                stock => restoredLife.BindRestored(stock, "warm", food));
            Assert.That(restored.WorkDone, Is.EqualTo(2));
            Assert.That(restored.Delivered.SpoiledCount(Food), Is.EqualTo(2));
            Assert.That(restored.ReadyForWork, Is.False);
            Assert.That(restored.NeedsDelivery, Is.True);
        }

        [Test]
        public void ConstructionFood_DisposalRecoveryLeavesEmptyPartialSite_RestoreAndFreshDeliveryResumeWork()
        {
            var life = CreateLifecycle();
            var bag = new StockInventory(2);
            life.Bind(bag, "warm");
            Assert.That(bag.TryAdd(Food, 2), Is.True);
            var blueprint = new FoodBlueprint();
            var site = new ConstructionSite<FoodBlueprint>("site", new CellCoord(0, 0), blueprint, 0,
                stock => life.Bind(stock, "warm"));
            Assert.That(site.TryDeliver(bag.Transfers, Food, 2), Is.True);
            var builder = new BuilderQualifications(Array.Empty<string>());
            Assert.That(site.TryApplyLabour(builder, 2, out _), Is.True);
            life.Advance(11);
            IWorkStockSource wasteSource = site;
            Assert.That(wasteSource.TryReserve("cleaner", Food, 2, out var waste, StockUse.Disposal), Is.True);
            Assert.That(waste.Collect(bag), Is.True);
            Assert.That(bag.SpoiledCount(Food), Is.EqualTo(2));
            Assert.That(site.Delivered.Count(Food), Is.Zero);
            Assert.That(site.CaptureFood(), Is.Empty);
            var restoredLife = CreateLifecycle();
            var food = site.CaptureFood();
            var restored = ConstructionSite<FoodBlueprint>.FromSaved("site", new CellCoord(0, 0), blueprint, 0,
                site.WorkDone, false, Array.Empty<InventoryStack>(), food,
                stock => restoredLife.BindRestored(stock, "warm", food));
            Assert.That(restored.WorkDone, Is.EqualTo(2));
            Assert.That(restored.ReadyForWork, Is.False);
            Assert.That(restored.NeedsDelivery, Is.True);
            Assert.That(restored.TryApplyLabour(builder, 1, out _), Is.False);
            var fresh = new StockInventory(2);
            restoredLife.Bind(fresh, "warm");
            Assert.That(fresh.TryAdd(Food, 2), Is.True);
            Assert.That(restored.TryDeliver(fresh.Transfers, Food, 2), Is.True);
            Assert.That(restored.ReadyForWork, Is.True);
            Assert.That(restored.NeedsDelivery, Is.False);
            Assert.That(restored.TryApplyLabour(builder, 1, out _), Is.True);
            Assert.That(restored.WorkDone, Is.EqualTo(3));
        }

        [Test]
        public void ConstructionFood_RestoreAcceptsWastePlusReplacement_ButRejectsForeignOrExcessUsableMaterial()
        {
            var blueprint = new FoodBlueprint(new BuildSpecification(new[]
            {
                new ConstructionStage("food-stage", 10, new[] { new ConstructionMaterial(Food, 2) }),
                new ConstructionStage("wood-stage", 10, new[] { new ConstructionMaterial("wood", 6) })
            }));
            var life = CreateLifecycle();
            var bag = new StockInventory(4);
            life.Bind(bag, "warm");
            var site = new ConstructionSite<FoodBlueprint>("site", new CellCoord(0, 0), blueprint, 0,
                stock => life.Bind(stock, "warm"));
            Assert.That(bag.TryAdd(Food, 2), Is.True);
            Assert.That(site.TryDeliver(bag.Transfers, Food, 2), Is.True);
            var builder = new BuilderQualifications(Array.Empty<string>());
            Assert.That(site.TryApplyLabour(builder, 2, out _), Is.True);
            life.Advance(11);
            Assert.That(bag.TryAdd(Food, 2), Is.True);
            Assert.That(site.TryDeliver(bag.Transfers, Food, 2), Is.True);
            var savedFood = site.CaptureFood();
            Assert.That(site.Delivered.Count(Food), Is.EqualTo(4));
            Assert.That(site.Delivered.UsableCount(Food), Is.EqualTo(2));
            var restored = Restore(Array.Empty<InventoryStack>(), savedFood);
            Assert.That(restored.WorkDone, Is.EqualTo(2));
            Assert.That(restored.Delivered.Count(Food), Is.EqualTo(4));
            Assert.That(restored.Delivered.SpoiledCount(Food), Is.EqualTo(2));
            Assert.That(restored.ReadyForWork, Is.True);
            Assert.That(restored.TryApplyLabour(builder, 1, out _), Is.True);
            Assert.Throws<ArgumentException>(() => Restore(new[] { new InventoryStack("stone", 1) }, savedFood));
            Assert.Throws<ArgumentException>(() => Restore(Array.Empty<InventoryStack>(), new[]
            {
                new SavedStockLot { id = 701, item = Food, units = 2, remaining = 0, spoiled = true },
                new SavedStockLot { id = 702, item = Food, units = 3, remaining = 1000 }
            }));

            ConstructionSite<FoodBlueprint> Restore(InventoryStack[] durable, SavedStockLot[] food)
            {
                var restoredLife = CreateLifecycle();
                return ConstructionSite<FoodBlueprint>.FromSaved("site", new CellCoord(0, 0), blueprint, 0,
                    2, false, durable, food, stock => restoredLife.BindRestored(stock, "warm", food));
            }
        }

        private sealed class FoodBlueprint : IConstructionBlueprint
        {
            public string Id => "test-blueprint";
            public BuildSpecification Construction { get; }
            internal FoodBlueprint(BuildSpecification construction = null) =>
                Construction = construction ?? new BuildSpecification(10, new[] { new ConstructionMaterial(Food, 2) });
            private readonly Footprint shape = new(new[] { new CellCoord(0, 0) }, OccupancyLayer.Structure);
            public Footprint ShapeAt(int rotation) => shape;
        }

        [Test]
        public void Profile_RejectsInvalidInputs_AndCopiesCallerOwnedRateArray()
        {
            Assert.Throws<ArgumentException>(() => new PerishabilityDefinition("bad", 0, new TemperatureAgeRate(20, 1)));
            Assert.Throws<ArgumentException>(() => new TemperatureAgeRate(20, -1));
            Assert.Throws<ArgumentException>(() => new PerishabilityDefinition("bad", 10,
                new TemperatureAgeRate(20, 1), new TemperatureAgeRate(20, 2)));
            var rates = new[] { new TemperatureAgeRate(-10, 0), new TemperatureAgeRate(20, 1) };
            var profile = new PerishabilityDefinition("copied", 10, rates);
            rates[1] = new TemperatureAgeRate(20, 100);
            var life = new StockLifecycle();
            Assert.That(life.TryRegisterDefinition(Food, profile), Is.True);
            life.ObserveClimate("warm", 20);
            var stock = new StockInventory(1);
            life.Bind(stock, "warm");
            Assert.That(stock.TryAdd(Food, 1), Is.True);
            life.Advance(6);
            Assert.That(stock.ReadLot(0).RemainingFraction, Is.EqualTo(.4).Within(1e-9));
        }
    }
}
