using System;
using System.Linq;
using DungeonStory.World.Liquids;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class LiquidDisplacementContractTests
    {
        private static CellCoord At(int x, int y = 0) => new CellCoord(x, y);
        private static WorldGridSimulation Space(int width, int height = 1, CellData[] cells = null) =>
            new WorldGridSimulation(width, height,
                cells ?? Enumerable.Repeat(new CellData(TerrainKind.Ground, CellArea.Interior), width * height).ToArray(),
                Array.Empty<BoundaryEdit>(), Array.Empty<PlacementRequest>(), ContractFacilityContent.CompileGases());
        private static LiquidSimulation Water(WorldGridSimulation space) => new LiquidSimulation(space.Grid, new LiquidDefinition("water"));

        [Test] public void OpenShoreDisplacementPreservesWaterPollutionAndAccounting()
        {
            var space = Space(2);
            var water = Water(space);
            Assert.That(water.TryDeposit(At(0), "water", 600, 12), Is.True);
            long gridRevision = space.Grid.Revision;
            Assert.That(water.TryDisplace(At(0)), Is.True);
            Assert.That(water.UnitsAt(At(0)), Is.Zero);
            Assert.That(water.PollutionMassAt(At(0)), Is.Zero);
            Assert.That(water.UnitsAt(At(1)), Is.EqualTo(600));
            Assert.That(water.PollutionMassAt(At(1)), Is.EqualTo(12));
            AssertAccounting(water, 600, 12);
            Assert.That(space.Grid.Revision, Is.EqualTo(gridRevision));
        }

        [Test] public void FullConnectedCellsTransmitPressureAndSplitAcrossDestinations()
        {
            var water = Water(Space(4));
            Assert.That(water.TryDeposit(At(0), "water", 900, 9), Is.True);
            Assert.That(water.TryDeposit(At(1), "water", 1000, 10), Is.True);
            Assert.That(water.TryDeposit(At(2), "water", 600, 6), Is.True);
            Assert.That(water.TryDisplace(At(0)), Is.True);
            Assert.That(water.UnitsAt(At(0)), Is.Zero);
            Assert.That(water.UnitsAt(At(1)), Is.EqualTo(1000));
            Assert.That(water.UnitsAt(At(2)), Is.EqualTo(1000));
            Assert.That(water.UnitsAt(At(3)), Is.EqualTo(500));
            Assert.That(water.PollutionMassAt(At(2)), Is.EqualTo(10).Within(1e-10));
            Assert.That(water.PollutionMassAt(At(3)), Is.EqualTo(5).Within(1e-10));
            AssertAccounting(water, 2500, 25);
            var restored = Water(Space(4));
            restored.RestoreCheckpoint(water.CaptureCheckpoint());
            for (int x = 0; x < 4; x++)
            {
                Assert.That(restored.UnitsAt(At(x)), Is.EqualTo(water.UnitsAt(At(x))));
                Assert.That(restored.PollutionMassAt(At(x)), Is.EqualTo(water.PollutionMassAt(At(x))));
            }
            Assert.That(restored.TotalUnits, Is.EqualTo(2500));
            Assert.That(restored.TotalPollutionMass, Is.EqualTo(25));
        }

        [Test] public void InsufficientCapacityAndInvalidSourceLeaveEveryObservableStateUnchanged()
        {
            var water = Water(Space(2));
            Assert.That(water.TryDeposit(At(0), "water", 1000, 10), Is.True);
            Assert.That(water.TryDeposit(At(1), "water", 1000, 20), Is.True);
            AssertRejectedUnchanged(water, At(0));
            AssertRejectedUnchanged(water, At(-1));
            AssertAccounting(water, 2000, 30);
        }

        [Test] public void PartialCapacityDoesNotCommitAnyOfThePlannedTransfer()
        {
            var water = Water(Space(3));
            Assert.That(water.TryDeposit(At(0), "water", 900, 9), Is.True);
            Assert.That(water.TryDeposit(At(1), "water", 800, 8), Is.True);
            Assert.That(water.TryDeposit(At(2), "water", 900, 9), Is.True);
            AssertRejectedUnchanged(water, At(0));
            AssertAccounting(water, 2600, 26);
        }

        [TestCase(BoundaryAxis.Vertical, BoundaryKind.Wall)]
        [TestCase(BoundaryAxis.Horizontal, BoundaryKind.Floor)]
        public void ClosedBoundaryCannotBeCrossed(BoundaryAxis axis, BoundaryKind kind)
        {
            bool vertical = axis == BoundaryAxis.Vertical;
            var space = Space(vertical ? 2 : 1, vertical ? 1 : 2);
            Assert.That(space.TryChangeBoundaries(new[] {
                new BoundaryEdit(new BoundaryCoord(vertical ? 1 : 0, vertical ? 0 : 1, axis), new CellBoundary(kind))
            }, out _, out _), Is.True);
            var water = Water(space);
            Assert.That(water.TryDeposit(At(0), "water", 100, 3), Is.True);
            AssertRejectedUnchanged(water, At(0));
        }

        [Test] public void BlockedCellsRejectAndDryValidSourceSucceedsWithoutChanges()
        {
            var cells = new[] { new CellData(TerrainKind.Ground, CellArea.Interior), new CellData(TerrainKind.Ground, CellArea.Blocked) };
            var water = Water(Space(2, cells: cells));
            string saved = water.CaptureCheckpoint();
            long revision = water.Revision;
            Assert.That(water.TryDisplace(At(0)), Is.True);
            Assert.That(water.CaptureCheckpoint(), Is.EqualTo(saved));
            Assert.That(water.Revision, Is.EqualTo(revision));
            AssertRejectedUnchanged(water, At(1));
            Assert.That(water.TryDeposit(At(0), "water", 100), Is.True);
            AssertRejectedUnchanged(water, At(0));
        }

        [Test] public void DestinationPriorityStartsAboveSource()
        {
            var water = Water(Space(3, 2));
            Assert.That(water.TryDeposit(At(1), "water", 100, 2), Is.True);
            Assert.That(water.TryDisplace(At(1)), Is.True);
            Assert.That(water.UnitsAt(At(1, 1)), Is.EqualTo(100));
            Assert.That(water.UnitsAt(At(0)), Is.Zero);
            Assert.That(water.UnitsAt(At(2)), Is.Zero);
        }

        private static void AssertRejectedUnchanged(LiquidSimulation water, CellCoord source)
        {
            string saved = water.CaptureCheckpoint();
            long revision = water.Revision, traversal = water.TraversalRevision;
            long imported = water.ImportedUnits, exported = water.ExportedUnits, total = water.TotalUnits;
            double pollution = water.TotalPollutionMass, pollutionIn = water.ImportedPollutionMass, pollutionOut = water.ExportedPollutionMass;
            Assert.That(water.TryDisplace(source), Is.False);
            Assert.That(water.CaptureCheckpoint(), Is.EqualTo(saved));
            Assert.That(water.Revision, Is.EqualTo(revision));
            Assert.That(water.TraversalRevision, Is.EqualTo(traversal));
            Assert.That(water.TotalUnits, Is.EqualTo(total));
            Assert.That(water.ImportedUnits, Is.EqualTo(imported));
            Assert.That(water.ExportedUnits, Is.EqualTo(exported));
            Assert.That(water.TotalPollutionMass, Is.EqualTo(pollution));
            Assert.That(water.ImportedPollutionMass, Is.EqualTo(pollutionIn));
            Assert.That(water.ExportedPollutionMass, Is.EqualTo(pollutionOut));
        }
        private static void AssertAccounting(LiquidSimulation water, long units, double mass)
        {
            Assert.That(water.TotalUnits, Is.EqualTo(units));
            Assert.That(water.ImportedUnits, Is.EqualTo(units));
            Assert.That(water.ExportedUnits, Is.Zero);
            Assert.That(water.TotalPollutionMass, Is.EqualTo(mass));
            Assert.That(water.ImportedPollutionMass, Is.EqualTo(mass));
            Assert.That(water.ExportedPollutionMass, Is.Zero);
        }
    }
}
