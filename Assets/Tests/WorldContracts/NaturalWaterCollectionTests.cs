using System;
using System.Linq;
using DungeonStory.World.Construction;
using DungeonStory.World.Environment;
using DungeonStory.World.Liquids;
using DungeonStory.World.Navigation;
using DungeonStory.World.Spatial;
using NUnit.Framework;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class NaturalWaterCollectionTests
    {
        public static void VerifyWadingBanks()
        {
            var tests = new NaturalWaterCollectionTests();
            tests.SupportedRainFilmAndShallowBanksPermitActualFiniteIntake();
            tests.WallBlockedUnsupportedAndDeepBanksRejectCollection();
            tests.CollectionRechecksBankAfterReservationAndCancellationKeepsSourceWater();
        }

        private static readonly CellCoord Wet = new CellCoord(1, 0);
        private static readonly CellCoord Left = new CellCoord(0, 0);
        private static readonly CellCoord Right = new CellCoord(2, 0);

        private static (WorldGridSimulation space, LiquidSimulation water, NaturalIntakeSource source) Scene(
            int units = 6, BoundaryEdit[] edges = null, CellData[] cells = null)
        {
            var space = new WorldGridSimulation(3, 3,
                cells ?? Enumerable.Repeat(new CellData(TerrainKind.Ground, CellArea.Interior), 9).ToArray(),
                edges ?? Array.Empty<BoundaryEdit>(), Array.Empty<PlacementRequest>(), ContractFacilityContent.CompileGases());
            var water = new LiquidSimulation(space.Grid, new LiquidDefinition("water", 100, 10),
                new[] { new LiquidCellVolume(Wet, "water", units) });
            space.BindFluidMedium(water);
            return (space, water, new NaturalIntakeSource(space.Grid, space.Navigation, water,"raw-water", "water"));
        }

        [Test]
        public void OppositeBanksShareFiniteReservationsAndCancellationRestoresAvailability()
        {
            var (_, water, source) = Scene();
            Assert.That(source.Item, Is.EqualTo("raw-water"));
            Assert.That(source.Banks, Does.Contain((Wet, Left)));
            Assert.That(source.Banks, Does.Contain((Wet, Right)));
            Assert.That(source.TryReserve(Left, Wet, 4, out var first), Is.True);
            Assert.That(source.AvailableAt(Right, Wet), Is.EqualTo(2));
            Assert.That(source.TryReserve(Right, Wet, 3, out _), Is.False);
            Assert.That(source.TryReserve(Right, Wet, 2, out var second), Is.True);
            Assert.That(water.TotalUnits, Is.EqualTo(6));
            first.Release();
            first.Release();
            Assert.That(first.IsUsable, Is.False);
            Assert.That(source.AvailableAt(Right, Wet), Is.EqualTo(4));
            Assert.That(source.TryReserve(Left, Wet, 4, out var replacement), Is.True);
            second.Release();
            replacement.Release();
            Assert.That(source.AvailableAt(Left, Wet), Is.EqualTo(6));
        }

        [Test]
        public void ExtensionUsesUnreservedWaterAndDrinkingProtectsPromisedUnits()
        {
            var (_, water, source) = Scene();
            Assert.That(source.TryReserve(Left, Wet, 2, out var collection), Is.True);
            Assert.That(collection.TryExtend(3), Is.True);
            Assert.That(collection.Units, Is.EqualTo(5));
            Assert.That(collection.TryExtend(2), Is.False);
            Assert.That(collection.TryExtend(0), Is.False);
            Assert.That(collection.Units, Is.EqualTo(5));
            Assert.That(source.CanDrinkAt(Right, "raw-water", 2), Is.False);
            int drinks = 0;
            Assert.That(source.TryDrinkAt(Right, "raw-water", 2, () => { drinks++; return true; }), Is.False);
            Assert.That(source.CanDrinkAt(Right, "raw-water", 1), Is.True);
            Assert.That(source.TryDrinkAt(Right, "raw-water", 1, () => { drinks++; return true; }), Is.True);
            Assert.That(drinks, Is.EqualTo(1));
            Assert.That(water.TotalUnits, Is.EqualTo(5));
            Assert.That(collection.IsUsable, Is.True);
            Assert.That(source.CanDrinkAt(Right, "raw-water", 1), Is.False);
            collection.Release();
            Assert.That(source.CanDrinkAt(Right, "raw-water", 5), Is.True);
        }

        [Test]
        public void RejectedReceiverPreservesWaterAndSuccessfulCollectionCommitsOnce()
        {
            var (_, water, source) = Scene();
            Assert.That(source.TryReserve(Left, Wet, 4, out var collection), Is.True);
            Assert.That(collection.TryCollect(() => false), Is.False);
            Assert.That(water.TotalUnits, Is.EqualTo(6));
            Assert.That(source.AvailableAt(Right, Wet), Is.EqualTo(2));
            Assert.That(collection.IsUsable, Is.True);
            int received = 0;
            Assert.That(collection.TryCollect(() => { received += collection.Units; return true; }), Is.True);
            Assert.That(received, Is.EqualTo(4));
            Assert.That(water.TotalUnits + received, Is.EqualTo(6));
            Assert.That(collection.IsUsable, Is.False);
            Assert.That(collection.TryCollect(() => { received += collection.Units; return true; }), Is.False);
            Assert.That(collection.TryExtend(1), Is.False);
            collection.Release();
            Assert.That(received, Is.EqualTo(4));
            Assert.That(source.AvailableAt(Right, Wet), Is.EqualTo(2));
        }

        [Test]
        public void ExternalWithdrawalInvalidatesPromiseWithoutConsumingAgainAndReleaseAllowsRetry()
        {
            var (_, water, source) = Scene();
            Assert.That(source.TryReserve(Left, Wet, 4, out var collection), Is.True);
            Assert.That(water.TryWithdraw(Wet, "water", 3, () => true), Is.True);
            Assert.That(collection.IsUsable, Is.False);
            bool received = false;
            Assert.That(collection.TryCollect(() => { received = true; return true; }), Is.False);
            Assert.That(received, Is.False);
            Assert.That(water.TotalUnits, Is.EqualTo(3));
            collection.Release();
            Assert.That(source.TryReserve(Right, Wet, 3, out var retry), Is.True);
            Assert.That(retry.TryCollect(() => true), Is.True);
            Assert.That(water.TotalUnits, Is.Zero);
        }

        [Test]
        public void SupportedRainFilmAndShallowBanksPermitActualFiniteIntake()
        {
            foreach (int bankUnits in new[] { 1, 40 })
            {
                var (space, water, source) = Scene();
                Assert.That(water.TryDeposit(Left, "water", bankUnits), Is.True);
                Assert.That(space.Navigation.CanOccupy(Left, new TraversalPolicy(canSwim: false)), Is.True);
                Assert.That(source.CanReach(Left, Wet), Is.True);
                Assert.That(source.Banks, Does.Contain((Wet, Left)));
                Assert.That(source.CanDrinkAt(Left, "raw-water", 1), Is.True);
                int applied = 0;
                Assert.That(source.TryDrinkAt(Left, "raw-water", 1, () => { applied++; return true; }), Is.True);
                Assert.That(applied, Is.EqualTo(1));
                Assert.That(water.UnitsAt(Wet), Is.EqualTo(5));
                Assert.That(water.UnitsAt(Left), Is.EqualTo(bankUnits));
                Assert.That(water.TotalUnits, Is.EqualTo(bankUnits + 5));
            }
        }

        [Test]
        public void WallBlockedUnsupportedAndDeepBanksRejectCollection()
        {
            var wall = new BoundaryEdit(new BoundaryCoord(1, 0, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.Wall));
            var (_, _, blocked) = Scene(edges: new[] { wall });
            Assert.That(blocked.TryReserve(Left, Wet, 1, out _), Is.False);
            Assert.That(blocked.Banks.Any(pair => pair.water == Wet && pair.bank == Left), Is.False);
            var cells = Enumerable.Repeat(new CellData(TerrainKind.Ground, CellArea.Interior), 9).ToArray();
            cells[0] = new CellData(TerrainKind.Ground, CellArea.Blocked);
            var (_, _, occupied) = Scene(cells: cells);
            Assert.That(occupied.TryReserve(Left, Wet, 1, out _), Is.False);
            var (_, water, source) = Scene();
            Assert.That(source.TryReserve(new CellCoord(0, 1), Wet, 1, out _), Is.False);
            Assert.That(water.TryDeposit(Left, "water", 70), Is.True);
            Assert.That(source.TryReserve(Left, Wet, 1, out _), Is.False);
            Assert.That(source.AvailableAt(Left, Wet), Is.Zero);
            Assert.That(source.Banks.Any(pair => pair.water == Wet && pair.bank == Left), Is.False);
            var (swimmingSpace, deepWater, swimmingSource) = Scene(units: 100);
            var waterSurface = new CellCoord(1, 1);
            Assert.That(deepWater.TryDeposit(waterSurface, "water", 1), Is.True);
            Assert.That(swimmingSpace.Navigation.CanOccupy(waterSurface, new TraversalPolicy(canSwim: true)), Is.True);
            Assert.That(swimmingSource.CanReach(waterSurface, Wet), Is.False,"A thin surface layer over deep water still requires swimming.");
            Assert.That(swimmingSource.CanDrinkAt(waterSurface, "raw-water", 1), Is.False);
        }

        [Test]
        public void CollectionRechecksBankAfterReservationAndCancellationKeepsSourceWater()
        {
            var (_, water, source) = Scene();
            Assert.That(source.TryReserve(Left, Wet, 4, out var collection), Is.True);
            Assert.That(water.TryDeposit(Left, "water", 70), Is.True);
            Assert.That(collection.IsUsable, Is.False);
            Assert.That(collection.TryCollect(() => { Assert.Fail("A swimming bank must not receive water."); return true; }), Is.False);
            collection.Release();
            Assert.That(source.AvailableAt(Right, Wet), Is.EqualTo(6));
            Assert.That(water.TotalUnits, Is.EqualTo(76));
        }

        [Test]
        public void RestrictedWorkAreaKeepsChosenBankAndUpperDiagonalTopology()
        {
            var (space, _, source) = Scene();
            var support = new Footprint(new[] { default(CellCoord) }, OccupancyLayer.Structure,
                SupportRequirement.None, providesSupport: true);
            Assert.That(space.TryPlace(new PlacementRequest("bank-support", Left, support), out _, out _), Is.True);
            var bank = new CellCoord(0, 1);
            WorkArea area = Wet;
            var policy = new TraversalPolicy(canSwim: false);
            Assert.That(area.WithUpperSideApproaches().AtStandingCell(bank).CanInteract(space.Navigation, policy, bank), Is.False);
            area = area.WithUpperSideApproaches(requireIntermediateSupport: false).AtStandingCell(bank);
            Assert.That(area.StandCount, Is.EqualTo(1));
            Assert.That(area.Stand(0), Is.EqualTo(bank));
            Assert.That(area.CanInteract(space.Navigation, policy, bank), Is.True);
            Assert.That(area.AccessibleFrom(space.Navigation, policy, 0, bank), Is.True);
            Assert.That(area.CanInteract(space.Navigation, policy, Right), Is.False);
            Assert.That(area.AccessibleFrom(space.Navigation, policy, 0, Right), Is.False);
            Assert.That(source.TryReserve(bank, Wet, 1, out var collection), Is.True);
            var wall = new BoundaryEdit(new BoundaryCoord(1, 1, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.Wall));
            Assert.That(space.TryChangeBoundaries(new[] { wall }, out _, out _), Is.True);
            Assert.That(area.CanInteract(space.Navigation, policy, bank), Is.False);
            Assert.That(collection.IsUsable, Is.False);
            collection.Release();
        }
    }
}
