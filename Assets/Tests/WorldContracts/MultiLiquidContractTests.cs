using System;
using System.Linq;
using DungeonStory.World.Liquids;
using DungeonStory.World.Spatial;
using NUnit.Framework;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class MultiLiquidContractTests
    {
        private static CellCoord At(int x, int y = 0) => new(x, y);
        private static LiquidSimulation Create(int width, int height = 1, params LiquidCellVolume[] initial)
        {
            var space = new WorldGridSimulation(width, height,
                Enumerable.Repeat(new CellData(TerrainKind.Ground, CellArea.Interior), width * height).ToArray(),
                Array.Empty<BoundaryEdit>(), Array.Empty<PlacementRequest>(), ContractFacilityContent.CompileGases());
            return new LiquidSimulation(space.Grid, Definition(), initial);
        }
        private static LiquidDefinition Definition() => new(new[] {
            new LiquidMaterialDefinition("water", 1), new LiquidMaterialDefinition("oil", .8),
            new LiquidMaterialDefinition("equal", 1), new LiquidMaterialDefinition("dense", 2) });
        private static long Units(LiquidSimulation liquid, string kind) => liquid.OccupiedCells.Where(cell => liquid.FluidAt(cell) == kind).Sum(cell => (long)liquid.UnitsAt(cell));
        private static double Mass(LiquidSimulation liquid, string kind) => liquid.OccupiedCells.Where(cell => liquid.FluidAt(cell) == kind).Sum(liquid.PollutionMassAt);

        [Test]
        public void PartialParcelsSettleByDensityWithTheirExactPollutionAndContinueAfterRestore()
        {
            var liquid = Create(1, 2);
            Assert.That(liquid.TryDeposit(At(0), "oil", 200, 3), Is.True);
            Assert.That(liquid.TryDeposit(At(0, 1), "water", 800, 12), Is.True);
            long traversal = liquid.TraversalRevision;
            // Density relaxation is intentionally independent of this one-unit flow allowance.
            liquid.Step(.001);
            Assert.That(liquid.FluidAt(At(0)), Is.EqualTo("water")); Assert.That(liquid.UnitsAt(At(0)), Is.EqualTo(800));
            Assert.That(liquid.FluidAt(At(0, 1)), Is.EqualTo("oil")); Assert.That(liquid.UnitsAt(At(0, 1)), Is.EqualTo(200));
            Assert.That(liquid.PollutionMassAt(At(0)), Is.EqualTo(12)); Assert.That(liquid.PollutionMassAt(At(0, 1)), Is.EqualTo(3));
            Assert.That(liquid.TraversalRevision, Is.GreaterThan(traversal));
            var restored = Create(1, 2); restored.RestoreCheckpoint(liquid.CaptureCheckpoint());
            for (int i = 0; i < 10; i++) restored.Step(.1);
            Assert.That(Units(restored, "water"), Is.EqualTo(800)); Assert.That(Units(restored, "oil"), Is.EqualTo(200));
            Assert.That(Mass(restored, "water"), Is.EqualTo(12)); Assert.That(Mass(restored, "oil"), Is.EqualTo(3));
            Assert.That(restored.FluidAt(At(0)), Is.EqualTo("water"));
            Assert.That(restored.TryWithdraw(At(0, 1), "oil", 100, mass => mass == 1.5), Is.True);
            Assert.That(restored.PollutionMassAt(At(0, 1)), Is.EqualTo(1.5));
        }

        [Test]
        public void FullParcelKindChangeInvalidatesTraversalEvenWhenDepthDoesNotChange()
        {
            var liquid = Create(1, 2, new LiquidCellVolume(At(0), "oil", 1000), new LiquidCellVolume(At(0, 1), "water", 1000));
            long traversal = liquid.TraversalRevision;
            liquid.Step(.1);
            Assert.That(liquid.DepthAt(At(0)), Is.EqualTo(1)); Assert.That(liquid.DepthAt(At(0, 1)), Is.EqualTo(1));
            Assert.That(liquid.FluidAt(At(0)), Is.EqualTo("water")); Assert.That(liquid.TraversalRevision, Is.GreaterThan(traversal));
            Assert.That(liquid.TryWithdraw(At(0, 1), "oil", 1000, () => true), Is.True);
            Assert.That(liquid.FluidAt(At(0, 1)), Is.Null);
        }

        [Test]
        public void EqualDensityKeepsItsOrderAndEachCellExchangesAtMostOncePerStep()
        {
            var equal = Create(1, 2, new LiquidCellVolume(At(0), "equal", 200), new LiquidCellVolume(At(0, 1), "water", 800));
            for (int i = 0; i < 10; i++) equal.Step(.1);
            Assert.That(equal.FluidAt(At(0)), Is.EqualTo("equal")); Assert.That(equal.UnitsAt(At(0)), Is.EqualTo(200));
            var three = Create(1, 3, new LiquidCellVolume(At(0), "oil", 1000),
                new LiquidCellVolume(At(0, 1), "water", 1000), new LiquidCellVolume(At(0, 2), "dense", 1000));
            three.Step(.1);
            Assert.That(three.FluidAt(At(0)), Is.EqualTo("water"));
            Assert.That(three.FluidAt(At(0, 1)), Is.EqualTo("oil"));
            Assert.That(three.FluidAt(At(0, 2)), Is.EqualTo("dense"));
            var restored = Create(1, 3); restored.RestoreCheckpoint(three.CaptureCheckpoint());
            for (int i = 0; i < 5; i++) restored.Step(.1);
            Assert.That(restored.FluidAt(At(0)), Is.EqualTo("dense"));
            Assert.That(restored.FluidAt(At(0, 1)), Is.EqualTo("water"));
            Assert.That(restored.FluidAt(At(0, 2)), Is.EqualTo("oil"));
        }

        [Test]
        public void ForeignFluidBlocksPressureDisplacementAndTypedInputWithoutCallingTheReceiver()
        {
            var liquid = Create(3, 1, new LiquidCellVolume(At(0), "water", 1000),
                new LiquidCellVolume(At(1), "oil", 1000), new LiquidCellVolume(At(2), "water", 100));
            Assert.That(liquid.TryAddPollution(At(0), 10), Is.True);
            string before = liquid.CaptureCheckpoint(); long revision = liquid.Revision;
            bool called = false;
            Assert.That(liquid.TryWithdraw(At(0), "oil", 100, () => { called = true; return true; }), Is.False);
            Assert.That(called, Is.False);
            Assert.That(liquid.DepositCapacity(At(1), "water"), Is.Zero);
            Assert.That(liquid.TryDeposit(At(1), "water", 1, 2), Is.False);
            Assert.That(liquid.TryMove(At(0), At(1), 1), Is.False);
            Assert.That(liquid.TryDisplace(At(0)), Is.False);
            Assert.That(liquid.Revision, Is.EqualTo(revision)); Assert.That(liquid.CaptureCheckpoint(), Is.EqualTo(before));
            liquid.Step(.1);
            Assert.That(liquid.UnitsAt(At(0)), Is.EqualTo(1000)); Assert.That(liquid.UnitsAt(At(2)), Is.EqualTo(100));
            Assert.That(liquid.TotalPollutionMass, Is.EqualTo(10));
            Assert.That(liquid.TryWithdraw(At(0), "water", 100, mass => false), Is.False);
            Assert.That(liquid.UnitsAt(At(0)), Is.EqualTo(1000)); Assert.That(liquid.PollutionMassAt(At(0)), Is.EqualTo(10));
        }

        [Test]
        public void MultiLiquidJsonRejectsUnknownKindsOldVersionsAndOverflowWithoutPartialPublication()
        {
            var liquid = Create(2, 1, new LiquidCellVolume(At(0), "water", 800), new LiquidCellVolume(At(1), "oil", 200));
            Assert.That(liquid.TryAddPollution(At(1), 4), Is.True);
            string saved = liquid.CaptureCheckpoint(); long revision = liquid.Revision;
            foreach (var invalid in new[] { saved.Replace("\"kind\":\"oil\"", "\"kind\":\"missing\""),
                saved.Replace("\"units\":200", "\"units\":1001"), saved.Replace("\"version\":3", "\"version\":2") })
            {
                Assert.Throws<ArgumentException>(() => liquid.RestoreCheckpoint(invalid));
                Assert.That(liquid.Revision, Is.EqualTo(revision)); Assert.That(liquid.CaptureCheckpoint(), Is.EqualTo(saved));
            }
            var restored = Create(2); restored.RestoreCheckpoint(saved); restored.Step(.1);
            Assert.That(Units(restored, "water"), Is.EqualTo(800)); Assert.That(Units(restored, "oil"), Is.EqualTo(200));
            Assert.That(restored.TotalPollutionMass, Is.EqualTo(4));
            Assert.That(restored.Query.TryReadMaterial("oil", out var oil), Is.True); Assert.That(oil.Density, Is.EqualTo(.8));
            Assert.That(restored.Query.Materials is LiquidMaterialDefinition[], Is.False);
            Assert.Throws<NotSupportedException>(() => ((System.Collections.Generic.IList<LiquidMaterialDefinition>)restored.Query.Materials)[0] = oil);
        }

        [Test]
        public void MaterialAndInitialCellDefinitionsRejectMissingDuplicateAndInvalidInputs()
        {
            Assert.Throws<ArgumentException>(() => new LiquidMaterialDefinition("water", double.NaN));
            Assert.Throws<ArgumentException>(() => new LiquidMaterialDefinition("water", 0));
            Assert.Throws<ArgumentException>(() => new LiquidDefinition(new[] { new LiquidMaterialDefinition("water", 1), new LiquidMaterialDefinition("water", 2) }));
            Assert.Throws<ArgumentException>(() => Create(1, 1, new LiquidCellVolume(At(0), "unregistered", 1)));
            Assert.Throws<ArgumentException>(() => Create(1, 1, new LiquidCellVolume(At(0), "water", 1), new LiquidCellVolume(At(0), "oil", 1)));
            var empty = Create(1); Assert.That(empty.FluidAt(At(0)), Is.Null);
            Assert.That(empty.DepositCapacity(At(0), "unregistered"), Is.Zero);
        }
    }
}
