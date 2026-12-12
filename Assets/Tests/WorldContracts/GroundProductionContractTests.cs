using DungeonStory.World.Construction;
using DungeonStory.World.Inventory;
using DungeonStory.World.Spatial;
using NUnit.Framework;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class GroundProductionContractTests
    {
        private static readonly CellCoord Cell = new(2, 0);
        private static StockLoad Output(params (string item, int units)[] rows) => StockLoad.FromRequirements(rows, row => row);
        private static int Count(GroundStock ground, string item) => ground.TryGetPile(Cell, item, out var pile) ? pile.Inventory.Count(item) : 0;

        [Test]
        public void RemovingFloorSettlesLooseStockAndHarvestNodeAndRestoresAtLanding()
        {
            var world = new DungeonStory.World.Runtime.GridWorld(6, 6, new CellData(TerrainKind.Ground, CellArea.Interior));
            var ground = world.Construction.Ground;
            var edge = new BoundaryCoord(2, 3, BoundaryAxis.Horizontal);
            Assert.That(world.TryChangeBoundary(edge, new CellBoundary(BoundaryKind.Floor), out _, out _), Is.True);
            Assert.That(ground.TryDrop(new CellCoord(2, 5), "stone", 6), Is.True);
            Assert.That(ground.TryAddNode(new CellCoord(2, 4), "wood", 4), Is.True);
            ground.SettleUnsupported(world.Grid);
            Assert.That(ground.PileSnapshots[0].Cell, Is.EqualTo(new CellCoord(2, 3)));
            Assert.That(ground.TryReadNode(new CellCoord(2, 3), out _), Is.True);
            Assert.That(world.TryChangeBoundary(edge, new CellBoundary(BoundaryKind.Open), out _, out _), Is.True);
            ground.SettleUnsupported(world.Grid);
            Assert.That(ground.PileSnapshots[0].Cell, Is.EqualTo(new CellCoord(2, 0)));
            Assert.That(ground.PileSnapshots[0].Inventory.Count("stone"), Is.EqualTo(6));
            Assert.That(ground.TryReadNode(new CellCoord(2, 0), out var node), Is.True);
            Assert.That(node.Units, Is.EqualTo(4));
            var saved = DungeonStory.World.Persistence.GridWorldPersistence.Capture(world);
            Assert.That(DungeonStory.World.Persistence.GridWorldPersistence.TryRestoreForSceneReload(saved, world, out var restored, out var failure), Is.True, failure);
            Assert.That(restored.Construction.Ground.PileSnapshots[0].Cell, Is.EqualTo(new CellCoord(2, 0)));
            Assert.That(restored.Construction.Ground.PileSnapshots[0].Inventory.Count("stone"), Is.EqualTo(6));
            Assert.That(restored.Construction.Ground.TryReadNode(new CellCoord(2, 0), out _), Is.True);
        }

        [Test]
        public void Settling_MergesQuantity_RevokesOldPickups_AndKeepsOutputAtSource()
        {
            var ground = new GroundStock(_ => { });
            var bottom = new CellCoord(2, -3);
            Assert.That(ground.TryDrop(Cell, "stone", 6), Is.True);
            Assert.That(ground.TryDrop(bottom, "stone", 4), Is.True);
            Assert.That(ground.TryGetPile(Cell, "stone", out var source), Is.True);
            Assert.That(source.TryReserve("walker", 2, out var pickup), Is.True);
            Assert.That(source.TryReservePickup("hauler", 1, out var haul), Is.True);
            Assert.That(ground.Production.TryReserve("quarry", Cell, Output(("stone", 3)), out var output), Is.True);
            int events = 0;
            ground.Settled += (from, to, item, units) =>
            {
                Assert.That(from, Is.EqualTo(Cell));
                Assert.That(to, Is.EqualTo(bottom));
                Assert.That(item, Is.EqualTo("stone"));
                Assert.That(units, Is.EqualTo(6));
                events++;
            };
            Assert.That(ground.Settle(cell => cell.Equals(Cell) ? bottom : cell), Is.EqualTo(1));
            Assert.That(events, Is.EqualTo(1));
            Assert.That(pickup.IsUsable, Is.False);
            Assert.That(haul.IsUsable, Is.False);
            Assert.That(pickup.Collect(new StockInventory(2), 1), Is.False);
            Assert.That(haul.Collect(new StockInventory(1)), Is.False);
            Assert.That(ground.TryGetPile(bottom, "stone", out var merged), Is.True);
            Assert.That(merged.Inventory.Count("stone"), Is.EqualTo(10));
            Assert.That(ground.TryGetPile(Cell, "stone", out _), Is.False);
            Assert.That(output.Consume(), Is.True);
            Assert.That(Count(ground, "stone"), Is.EqualTo(3));
            Assert.That(merged.Inventory.Count("stone"), Is.EqualTo(10));
        }

        [Test]
        public void Settling_RejectsFullDestinationWithoutRevokingPickupOrLosingStock()
        {
            var ground = new GroundStock(_ => { });
            var bottom = new CellCoord(2, -3);
            Assert.That(ground.TryDrop(Cell, "stone", 2), Is.True);
            Assert.That(ground.TryDrop(bottom, "stone", int.MaxValue), Is.True);
            Assert.That(ground.TryGetPile(Cell, "stone", out var source), Is.True);
            Assert.That(source.TryReserve("porter", 2, out var pickup), Is.True);
            Assert.That(ground.Settle(cell => bottom), Is.Zero);
            Assert.That(pickup.IsUsable, Is.True);
            Assert.That(Count(ground, "stone"), Is.EqualTo(2));
            Assert.That(pickup.Collect(new StockInventory(2), 1), Is.True);
        }

        [Test]
        public void Settling_PreservesFreshAndSpoiledLots_AndUsesDestinationClimate()
        {
            var life = new StockLifecycle();
            Assert.That(life.TryRegisterDefinition("food", new PerishabilityDefinition("fall-food", 10,
                new TemperatureAgeRate(0, 0), new TemperatureAgeRate(20, 1))), Is.True);
            life.ObserveClimate("warm", 20);
            life.ObserveClimate("cold", 0);
            var bottom = new CellCoord(2, -3);
            var ground = new GroundStock(_ => { }, (stock, cell, saved) =>
                life.BindRestored(stock, cell.Equals(bottom) ? "cold" : "warm", saved));
            Assert.That(ground.TryDrop(Cell, "food", 2), Is.True);
            life.Advance(11);
            Assert.That(ground.TryDrop(Cell, "food", 3), Is.True);
            life.Advance(2);
            Assert.That(ground.TryGetPile(Cell, "food", out var source), Is.True);
            var before = source.CaptureFood();
            var disposal = (IWorkStockSource)source;
            Assert.That(disposal.TryReserve("cleaner", "food", 2, out var pickup, StockUse.Disposal), Is.True);
            Assert.That(ground.Settle(cell => bottom), Is.EqualTo(1));
            Assert.That(pickup.IsUsable, Is.False);
            Assert.That(ground.TryGetPile(bottom, "food", out var target), Is.True);
            var after = target.CaptureFood();
            Assert.That(after.Length, Is.EqualTo(before.Length));
            foreach (var expected in before)
            {
                var actual = System.Array.Find(after, lot => lot.id == expected.id);
                Assert.That(actual, Is.Not.Null);
                Assert.That(actual.units, Is.EqualTo(expected.units));
                Assert.That(actual.remaining, Is.EqualTo(expected.remaining));
            }
            life.Advance(3);
            var chilled = target.CaptureFood();
            foreach (var expected in after)
                Assert.That(System.Array.Find(chilled, lot => lot.id == expected.id).remaining, Is.EqualTo(expected.remaining));
            Assert.That(target.Inventory.Count("food"), Is.EqualTo(5));
        }

        [Test]
        public void MixedOutput_StaysInvisibleWhileReserved_AndNotifiesOnlyAfterAllPhysicalOutputsExist()
        {
            GroundStock ground = null;
            int physicalNotifications = 0;
            bool partialObserved = false;
            ground = new GroundStock(physical =>
            {
                if (!physical) return;
                physicalNotifications++;
                partialObserved |= Count(ground, "food") != 2 || Count(ground, "seed") != 1;
            });
            Assert.That((object)ground.Production, Is.Not.InstanceOf<GroundStock>());
            Assert.That(ground.Production.TryReserve("harvest", Cell, Output(("food", 2), ("seed", 1)), out var operation), Is.True);
            Assert.That(operation.State, Is.EqualTo(StockReservationState.Held));
            Assert.That(ground.Piles, Is.Empty);
            Assert.That(ground.Snapshots, Is.Empty);
            Assert.That(ground.ReadAt(Cell), Is.Empty);
            Assert.That(ground.TryGetPile(Cell, "food", out _), Is.False);
            Assert.That(physicalNotifications, Is.Zero);
            Assert.That(operation.Consume(), Is.True);
            Assert.That(physicalNotifications, Is.EqualTo(1));
            Assert.That(partialObserved, Is.False);
            Assert.That(operation.State, Is.EqualTo(StockReservationState.Closed));
            Assert.That(operation.Consume(), Is.False);
            Assert.That(operation.Release(), Is.False);
            Assert.That(Count(ground, "food"), Is.EqualTo(2));
        }

        [Test]
        public void FullOutputItem_RejectsWholeBatch_AndFailureDoesNotPreventLaterReservation()
        {
            var ground = new GroundStock(_ => { });
            Assert.That(ground.TryDrop(Cell, "stone", int.MaxValue), Is.True);
            var outputs = Output(("food", 2), ("stone", 1));
            Assert.That(ground.Production.Availability(Cell, outputs), Is.EqualTo(StockExchangeAvailability.NoSpace));
            Assert.That(ground.Production.TryReserve("harvest", Cell, outputs, out _), Is.False);
            Assert.That(Count(ground, "food"), Is.Zero);
            Assert.That(ground.TryGetPile(Cell, "stone", out var stone), Is.True);
            Assert.That(stone.TryReserve("clear", 1, out var pickup), Is.True);
            Assert.That(pickup.Collect(new StockInventory(1), 1), Is.True);
            Assert.That(ground.Production.TryReserve("harvest", Cell, outputs, out var retry), Is.True);
            Assert.That(retry.Consume(), Is.True);
            Assert.That(Count(ground, "stone"), Is.EqualTo(int.MaxValue));
            Assert.That(Count(ground, "food"), Is.EqualTo(2));
        }

        [Test]
        public void PartialOutputReservationFailure_RollsBackEarlierCapacityWithoutDisturbingExistingPickup()
        {
            var ground = new GroundStock(_ => { });
            Assert.That(ground.TryDrop(Cell, "seed", 1), Is.True);
            Assert.That(ground.TryGetPile(Cell, "seed", out var seed), Is.True);
            Assert.That(seed.TryReserve("harvest", 1, out var pickup), Is.True);
            var outputs = Output(("food", 2), ("seed", 1));
            Assert.That(ground.Production.TryReserve("harvest", Cell, outputs, out _), Is.False);
            Assert.That(Count(ground, "food"), Is.Zero);
            Assert.That(ground.TryGetPile(Cell, "food", out _), Is.False);
            Assert.That(ground.Piles.Count, Is.EqualTo(1));
            Assert.That(ground.Snapshots.Count, Is.EqualTo(1));
            Assert.That(ground.ReadAt(Cell).Count, Is.EqualTo(1));
            Assert.That(pickup.IsUsable, Is.True);
            Assert.That(seed.Inventory.Count("seed"), Is.EqualTo(1));
            Assert.That(seed.Inventory.Available("seed"), Is.Zero);
            Assert.That(ground.Production.TryReserve("retry", Cell, outputs, out var retry), Is.True);
            Assert.That(retry.Consume(), Is.True);
            Assert.That(Count(ground, "food"), Is.EqualTo(2));
            Assert.That(Count(ground, "seed"), Is.EqualTo(2));
            Assert.That(pickup.IsUsable, Is.True);
            var bag = new StockInventory(1);
            Assert.That(pickup.Collect(bag, 1), Is.True);
            Assert.That(bag.Count("seed"), Is.EqualTo(1));
            Assert.That(Count(ground, "seed"), Is.EqualTo(1));
            Assert.That(Count(ground, "food"), Is.EqualTo(2));
        }

        [Test]
        public void HeldOutputSpace_ProtectsCapacityFromOrdinaryDrop_AndReleaseRestoresItOnce()
        {
            var ground = new GroundStock(_ => { });
            Assert.That(ground.TryDrop(Cell, "stone", int.MaxValue - 2), Is.True);
            Assert.That(ground.Production.TryReserve("quarry", Cell, Output(("stone", 2)), out var output), Is.True);
            Assert.That(ground.CanDrop(Cell, "stone", 1), Is.False);
            Assert.That(ground.TryDrop(Cell, "stone", 1), Is.False);
            Assert.That(Count(ground, "stone"), Is.EqualTo(int.MaxValue - 2));
            Assert.That(output.Release(), Is.True);
            Assert.That(output.Release(), Is.False);
            Assert.That(output.Consume(), Is.False);
            Assert.That(ground.TryDrop(Cell, "stone", 2), Is.True);
            Assert.That(Count(ground, "stone"), Is.EqualTo(int.MaxValue));
        }

        [Test]
        public void OutputCompletion_PreservesAnotherWorkersPickupClaimAndExistingUnits()
        {
            var ground = new GroundStock(_ => { });
            Assert.That(ground.TryDrop(Cell, "food", 3), Is.True);
            Assert.That(ground.TryGetPile(Cell, "food", out var pile), Is.True);
            Assert.That(pile.TryReserve("porter", 2, out var pickup), Is.True);
            Assert.That(ground.Production.TryReserve("harvest", Cell, Output(("food", 2)), out var output), Is.True);
            Assert.That(output.Consume(), Is.True);
            Assert.That(pickup.IsUsable, Is.True);
            Assert.That(pile.Inventory.Count("food"), Is.EqualTo(5));
            Assert.That(pile.Inventory.Available("food"), Is.EqualTo(3));
            var bag = new StockInventory(2);
            Assert.That(pickup.Collect(bag, 1), Is.True);
            Assert.That(bag.Count("food"), Is.EqualTo(2));
            Assert.That(Count(ground, "food"), Is.EqualTo(3));
        }

        [Test]
        public void ExistingPileEmptiedDuringOutputReservation_IsHiddenUntilCompletedOutputReappears()
        {
            var ground = new GroundStock(_ => { });
            Assert.That(ground.TryDrop(Cell, "food", 2), Is.True);
            Assert.That(ground.TryGetPile(Cell, "food", out var pile), Is.True);
            Assert.That(ground.Production.TryReserve("harvest", Cell, Output(("food", 3)), out var output), Is.True);
            Assert.That(pile.TryReserve("porter", 2, out var pickup), Is.True);
            Assert.That(pickup.Collect(new StockInventory(2), 1), Is.True);
            Assert.That(ground.Piles, Is.Empty);
            Assert.That(ground.Snapshots, Is.Empty);
            Assert.That(ground.ReadAt(Cell), Is.Empty);
            Assert.That(ground.TryGetPile(Cell, "food", out _), Is.False);
            Assert.That(output.Consume(), Is.True);
            Assert.That(ground.Piles.Count, Is.EqualTo(1));
            Assert.That(Count(ground, "food"), Is.EqualTo(3));
        }

        [Test]
        public void RevokedProductionPermission_RejectsConsume_AndReleaseAllowsNewOwnerWithoutPhantomPiles()
        {
            bool permitted = true;
            var ground = new GroundStock(_ => { }, canProduce: (_, _) => permitted);
            var outputs = Output(("food", 2), ("seed", 1));
            Assert.That(ground.Production.TryReserve("first", Cell, outputs, out var first), Is.True);
            Assert.That(ground.Production.TryReserve("first", new CellCoord(3, 0), outputs, out _), Is.False);
            permitted = false;
            Assert.That(first.Consume(), Is.False);
            Assert.That(first.State, Is.EqualTo(StockReservationState.Held));
            Assert.That(ground.Piles, Is.Empty);
            Assert.That(first.Release(), Is.True);
            Assert.That(first.Release(), Is.False);
            Assert.That(ground.Piles, Is.Empty);
            permitted = true;
            Assert.That(ground.Production.TryReserve("second", Cell, outputs, out var second), Is.True);
            Assert.That(second.Consume(), Is.True);
            Assert.That(second.Consume(), Is.False);
            Assert.That(Count(ground, "food"), Is.EqualTo(2));
            Assert.That(Count(ground, "seed"), Is.EqualTo(1));
        }

        [Test]
        public void FoodOutput_IsCreatedFreshAtCompletion_AndPickupPreservesItsIdentityAndAge()
        {
            var life = new StockLifecycle();
            Assert.That(life.TryRegisterDefinition("food", new PerishabilityDefinition("harvest-food", 10,
                new TemperatureAgeRate(20, 1))), Is.True);
            life.ObserveClimate("warm", 20);
            var ground = new GroundStock(_ => { }, (stock, _, saved) =>
            {
                if (saved == null) life.Bind(stock, "warm");
                else life.BindRestored(stock, "warm", saved);
            });
            Assert.That(ground.Production.TryReserve("harvest", Cell, Output(("food", 2)), out var output), Is.True);
            life.Advance(6);
            Assert.That(output.Consume(), Is.True);
            Assert.That(ground.TryGetPile(Cell, "food", out var pile), Is.True);
            var fresh = pile.CaptureFood();
            Assert.That(fresh.Length, Is.EqualTo(1));
            Assert.That(fresh[0].remaining, Is.EqualTo(1000));
            life.Advance(6);
            var bag = new StockInventory(2); life.Bind(bag, "warm");
            Assert.That(pile.TryReserve("porter", 2, out var pickup), Is.True);
            Assert.That(pickup.Collect(bag, 1), Is.True);
            Assert.That(bag.ReadLot(0).Id, Is.EqualTo(fresh[0].id));
            Assert.That(bag.ReadLot(0).RemainingFraction, Is.EqualTo(.4).Within(1e-9));
            Assert.That(ground.Piles, Is.Empty);
            life.Advance(5);
            Assert.That(bag.SpoiledCount("food"), Is.EqualTo(2));
        }
    }
}
