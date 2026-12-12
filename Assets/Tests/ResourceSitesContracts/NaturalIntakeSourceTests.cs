using System;
using System.Linq;
using DungeonStory.World.Environment;
using DungeonStory.World.Liquids;
using DungeonStory.World.Spatial;
using NUnit.Framework;

namespace DungeonStory.Tests.ResourceSitesContracts
{
    public sealed class NaturalIntakeSourceTests
    {
        private static (WorldGridSimulation space, LiquidSimulation water, NaturalIntakeSource source) Scene(CellCoord wet, int units = 2, BoundaryEdit[] edges = null, CellData[] cells = null)
        {
            var initial = cells ?? Enumerable.Repeat(new CellData(TerrainKind.Ground, CellArea.Interior), 9).ToArray();
            var space = new WorldGridSimulation(3, 3, initial, edges ?? Array.Empty<BoundaryEdit>(), Array.Empty<PlacementRequest>(), System.Array.Empty<DungeonStory.World.Environment.GasDefinition>());
            var water = new LiquidSimulation(space.Grid, new LiquidDefinition("water", 100, 10), new[] { new LiquidCellVolume(wet, "water", units) });
            space.BindFluidMedium(water);
            return (space, water, new NaturalIntakeSource(space.Grid, space.Navigation, water,"raw-water", "water"));
        }
        [Test]
        public void DrySupportedBankDrinksExactFiniteUnitsWithActualRawItemOnly()
        {
            var (_, water, source) = Scene(new CellCoord(1, 0)); var bank = new CellCoord(0, 0);
            int effects = 0;
            Assert.That(source.CanDrinkAt(bank, "raw-water", 1), Is.True);
            Assert.That(source.TryDrinkAt(bank, "safe-water", 1, () => { effects++; return true; }), Is.False);
            Assert.That(source.TryDrinkAt(bank, "raw-water", 1, () => { effects++; return true; }), Is.True);
            Assert.That(water.TotalUnits, Is.EqualTo(1)); Assert.That(effects, Is.EqualTo(1));
            Assert.That(source.TryDrinkAt(bank, "raw-water", 1, () => { effects++; return true; }), Is.True);
            Assert.That(source.TryDrinkAt(bank, "raw-water", 1, () => { effects++; return true; }), Is.False);
            Assert.That(water.TotalUnits, Is.Zero); Assert.That(effects, Is.EqualTo(2));
        }
        [Test]
        public void RejectedCommitAndCompetingWithdrawDoNotConsumeOrApplyEffect()
        {
            var (_, water, source) = Scene(new CellCoord(1, 0), 1); var bank = new CellCoord(0, 0);
            Assert.That(source.TryDrinkAt(bank, "raw-water", 1, () => false), Is.False);
            Assert.That(water.TotalUnits, Is.EqualTo(1));
            Assert.That(source.CanDrinkAt(bank, "raw-water", 1), Is.True);
            Assert.That(water.TryWithdraw(new CellCoord(1, 0), "water", 1, () => true), Is.True);
            bool applied = false;
            Assert.That(source.TryDrinkAt(bank, "raw-water", 1, () => { applied = true; return true; }), Is.False);
            Assert.That(applied, Is.False);
        }
        [Test]
        public void WallAndUnsupportedBankRejectInteraction()
        {
            var wall = new BoundaryEdit(new BoundaryCoord(1, 0, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.Wall));
            var (_, _, blocked) = Scene(new CellCoord(1, 0), edges: new[] { wall });
            Assert.That(blocked.CanDrinkAt(new CellCoord(0, 0), "raw-water", 1), Is.False);
            var (_, _, unsupported) = Scene(new CellCoord(1, 0));
            Assert.That(unsupported.CanDrinkAt(new CellCoord(0, 1), "raw-water", 1), Is.False);
        }
        [Test]
        public void SupportedUpperDiagonalBankUsesExistingTwoFaceInteraction()
        {
            var (space, water, source) = Scene(new CellCoord(1, 0));
            var support = new Footprint(new[] { default(CellCoord) }, OccupancyLayer.Structure, SupportRequirement.None, providesSupport: true);
            Assert.That(space.TryPlace(new PlacementRequest("bank-support", default, support), out _, out _), Is.True);
            Assert.That(space.TryPlace(new PlacementRequest("upper-support", new CellCoord(1, 0), support), out _, out _), Is.True);
            Assert.That(source.CanDrinkAt(new CellCoord(0, 1), "raw-water", 1), Is.True);
            Assert.That(source.TryDrinkAt(new CellCoord(0, 1), "raw-water", 1, () => true), Is.True);
            Assert.That(water.TotalUnits, Is.EqualTo(1));
            Assert.That(space.TryChangeBoundaries(new[] { new BoundaryEdit(new BoundaryCoord(1, 1, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.Wall)) }, out _, out _), Is.True);
            Assert.That(source.CanDrinkAt(new CellCoord(0, 1), "raw-water", 1), Is.False);
        }
        [Test]
        public void WetAndRemotePositionsCannotDrink()
        {
            var (_, _, source) = Scene(new CellCoord(1, 0));
            Assert.That(source.CanDrinkAt(new CellCoord(1, 0), "raw-water", 1), Is.False);
            Assert.That(source.CanDrinkAt(new CellCoord(0, 2), "raw-water", 1), Is.False);
            Assert.That(source.CanDrinkAt(new CellCoord(-1, 0), "raw-water", 1), Is.False);
        }
        private static (LiquidSimulation liquids, NaturalIntakeSource intake) MixedScene()
        {
            var space = new WorldGridSimulation(5, 3,
                new CellData(TerrainKind.Ground, CellArea.Interior), Array.Empty<GasDefinition>());
            var definition = new LiquidDefinition(new[] {
                new LiquidMaterialDefinition("water", 1), new LiquidMaterialDefinition("oil", .8) }, 100, 10);
            var liquids = new LiquidSimulation(space.Grid, definition);
            space.BindFluidMedium(liquids);
            Assert.That(liquids.TryDeposit(new CellCoord(1, 0), "water", 6, 12), Is.True);
            Assert.That(liquids.TryDeposit(new CellCoord(3, 0), "oil", 6, 18), Is.True);
            return (liquids, new NaturalIntakeSource(space.Grid, space.Navigation, liquids, "counted-water", "water"));
        }
        [Test]
        public void TypedIntakeCollectsAndDrinksOnlyItsPhysicalMaterialAndPreservesRejectedReceivers()
        {
            var (liquids, intake) = MixedScene();
            var water = new CellCoord(1, 0); var oil = new CellCoord(3, 0); var bank = new CellCoord(2, 0);
            Assert.That(intake.Item, Is.EqualTo("counted-water"));
            Assert.That(intake.Banks.Any(pair => pair.water == water), Is.True);
            Assert.That(intake.Banks.Any(pair => pair.water == oil), Is.False);
            Assert.That(intake.AvailableAt(bank, oil), Is.Zero);
            Assert.That(intake.TryReserve(bank, oil, 1, out _), Is.False);
            Assert.That(intake.CanDrinkAt(bank, "water", 1), Is.False, "Physical material is distinct from the counted intake item.");
            Assert.That(intake.ContaminationAt(bank, "counted-water", 1), Is.EqualTo(2));
            Assert.That(intake.TryReserve(bank, water, 2, out var collection), Is.True);
            int received = 0, drinks = 0;
            Assert.That(collection.TryCollect(() => false), Is.False);
            Assert.That(intake.TryDrinkAt(bank, "counted-water", 1, () => false), Is.False);
            Assert.That(liquids.UnitsAt(water), Is.EqualTo(6)); Assert.That(liquids.UnitsAt(oil), Is.EqualTo(6));
            Assert.That(liquids.PollutionMassAt(water), Is.EqualTo(12)); Assert.That(liquids.PollutionMassAt(oil), Is.EqualTo(18));
            Assert.That(liquids.TotalPollutionMass, Is.EqualTo(30));
            Assert.That(collection.IsUsable, Is.True);
            Assert.That(collection.TryCollect(() => { received += collection.Units; return true; }), Is.True);
            Assert.That(collection.TryCollect(() => { received += collection.Units; return true; }), Is.False);
            Assert.That(intake.TryDrinkAt(bank, "counted-water", 1, () => { drinks++; return true; }), Is.True);
            Assert.That(received, Is.EqualTo(2)); Assert.That(drinks, Is.EqualTo(1));
            Assert.That(liquids.UnitsAt(water), Is.EqualTo(3)); Assert.That(liquids.UnitsAt(oil), Is.EqualTo(6));
            Assert.That(liquids.PollutionMassAt(water), Is.EqualTo(6)); Assert.That(liquids.PollutionMassAt(oil), Is.EqualTo(18));
            Assert.That(liquids.TotalPollutionMass, Is.EqualTo(24));
            Assert.That(liquids.FluidAt(oil), Is.EqualTo("oil"));
            Assert.That(liquids.TryWithdraw(water, "water", 3, () => true), Is.True);
            Assert.That(intake.TryDrinkAt(bank, "counted-water", 1, () => { drinks++; return true; }), Is.False);
            Assert.That(drinks, Is.EqualTo(1)); Assert.That(liquids.UnitsAt(oil), Is.EqualTo(6));
        }
        [Test]
        public void EqualDepthMaterialChangeInvalidatesCachedBanksAndReservationWithoutCreatingItems()
        {
            var (liquids, intake) = MixedScene();
            var water = new CellCoord(1, 0); var bank = new CellCoord(2, 0);
            Assert.That(intake.Banks.Any(pair => pair.water == water), Is.True);
            Assert.That(intake.TryReserve(bank, water, 4, out var collection), Is.True);
            long revision = liquids.TraversalRevision;
            Assert.That(liquids.TryWithdraw(water, "water", 6, () => true), Is.True);
            Assert.That(liquids.TryDeposit(water, "oil", 6, 24), Is.True);
            Assert.That(liquids.UnitsAt(water), Is.EqualTo(6));
            Assert.That(liquids.TraversalRevision, Is.GreaterThan(revision));
            Assert.That(intake.Banks, Is.Empty); Assert.That(intake.AvailableAt(bank, water), Is.Zero);
            Assert.That(collection.IsUsable, Is.False);
            int created = 0;
            Assert.That(collection.TryCollect(() => { created += collection.Units; return true; }), Is.False);
            Assert.That(intake.TryDrinkAt(bank, "counted-water", 1, () => { created++; return true; }), Is.False);
            Assert.That(created, Is.Zero); Assert.That(liquids.PollutionMassAt(water), Is.EqualTo(24));
            collection.Release(); collection.Release();
            Assert.That(liquids.TryWithdraw(water, "oil", 6, () => true), Is.True);
            Assert.That(liquids.TryDeposit(water, "water", 6, 12), Is.True);
            Assert.That(intake.AvailableAt(bank, water), Is.EqualTo(6), "Releasing the stale reservation leaves no held units.");
            Assert.That(intake.Banks.Any(pair => pair.water == water), Is.True);
            Assert.That(intake.TryReserve(bank, water, 6, out var replacement), Is.True);
            replacement.Release();
        }
    }
}
