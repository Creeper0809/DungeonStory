using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Environment;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using DungeonStory.World.TerrainGeneration;
using NUnit.Framework;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class UndergroundHarvestContractTests
    {
        [Test]
        public void SparseClustersAreDeterministicUniqueAndRemainWithinValidatedCandidates()
        {
            var candidates = new List<CellCoord>();
            for (int x = 0; x < 30; x++) candidates.Add(new CellCoord(x, 3));
            var first = UndergroundHarvestDistribution.Select(723, candidates, 3, 2, 2);
            candidates.Reverse();
            Assert.That(UndergroundHarvestDistribution.Select(723, candidates, 3, 2, 2), Is.EqualTo(first));
            Assert.That(first.Count, Is.InRange(1, 6));
            Assert.That(new HashSet<CellCoord>(first).Count, Is.EqualTo(first.Count));
            foreach (var cell in first) Assert.That(candidates, Does.Contain(cell));
            Assert.That(UndergroundHarvestDistribution.Select(1, Array.Empty<CellCoord>(), 3, 2, 2), Is.Empty);
            Assert.Throws<ArgumentException>(() => UndergroundHarvestDistribution.Select(1,
                new[] { new CellCoord(0, 0), new CellCoord(0, 0) }, 1, 1, 1));
        }

        [Test]
        public void VeinGrowthIsRepeatableConnectedAndConfinedToNaturalRockWithinManhattanRadius()
        {
            const int width = 9, radius = 3;
            var cells = Enumerable.Repeat(new CellData(TerrainKind.Ground, CellArea.Blocked, isNaturalTerrain: true), width * width).ToArray();
            cells[4 * width + 5] = new CellData(TerrainKind.Ground, CellArea.Interior, isNaturalTerrain: true);
            cells[3 * width + 4] = new CellData(TerrainKind.Ground, CellArea.Exterior);
            cells[4 * width + 2] = new CellData(TerrainKind.Ground, CellArea.Interior, isExcavated: true, isNaturalTerrain: true);
            var grid = WorldGridSimulation.CreateGeometryQueries(width, width, cells, Array.Empty<BoundaryEdit>(),
                Array.Empty<DungeonStory.World.Navigation.TraversalLink>()).Grid;
            var origin = new CellCoord(4, 4);
            bool Rock(CellCoord at) => grid.TryGetCell(at, out var cell) && cell.Area == CellArea.Blocked && cell.IsNaturalTerrain;
            bool Exposed(CellCoord at) => grid.TryGetCell(new CellCoord(at.X + 1, at.Y), out var neighbour) && neighbour.Area != CellArea.Blocked;
            var first = UndergroundHarvestDistribution.GrowVein(723, origin, 7, 12, radius, Rock, Exposed);
            CollectionAssert.AreEqual(first, UndergroundHarvestDistribution.GrowVein(723, origin, 7, 12, radius, Rock, Exposed));
            Assert.That(first.Count, Is.InRange(7, 12));
            AssertVeinShape(first, origin, radius, Rock);
            var fixedCount = UndergroundHarvestDistribution.GrowVein(51, origin, 12, 12, radius, Rock, _ => false);
            Assert.That(fixedCount.Count, Is.EqualTo(12));
            AssertVeinShape(fixedCount, origin, radius, Rock);
        }

        [Test]
        public void VeinGrowthUsesOnlyReachableCandidatesAndReturnsAvailableRockWhenBelowMinimum()
        {
            var origin = new CellCoord(-3, 2);
            var rock = new HashSet<CellCoord> { origin, new(-3, 3), new(-2, 3), new(-1, 3), new(1, 2) };
            var vein = UndergroundHarvestDistribution.GrowVein(19, origin, 8, 10, 5, rock.Contains, _ => false);
            Assert.That(vein.Count, Is.EqualTo(4), "The disconnected rock island must not be added across empty space.");
            Assert.That(vein.Contains(new CellCoord(1, 2)), Is.False);
            AssertVeinShape(vein, origin, 5, rock.Contains);
            var isolated = UndergroundHarvestDistribution.GrowVein(19, origin, 2, 4, 1, at => at == origin, _ => true);
            CollectionAssert.AreEqual(new[] { origin }, isolated);
            var bounded = UndergroundHarvestDistribution.GrowVein(19, origin, 9, 9, 1, _ => true, _ => false);
            Assert.That(bounded.Count, Is.EqualTo(5), "Radius one contains the origin and all four cardinal neighbours, without diagonals.");
            AssertVeinShape(bounded, origin, 1, _ => true);
        }

        [Test]
        public void VeinGrowthWeightsExposedRockWithoutRequiringAChosenRandomSequence()
        {
            var origin = new CellCoord(0, 0);
            bool Rock(CellCoord at) => Math.Abs(at.X) + Math.Abs(at.Y) <= 1;
            bool Exposed(CellCoord at) => at.X == 1 || at.Y == 1;
            int plainExposed = 0, weightedExposed = 0;
            for (int i = 0; i < 128; i++)
            {
                int seed = unchecked(17 + i * 104729);
                var plain = UndergroundHarvestDistribution.GrowVein(seed, origin, 2, 2, 1, Rock, _ => false);
                var weighted = UndergroundHarvestDistribution.GrowVein(seed, origin, 2, 2, 1, Rock, Exposed);
                Assert.That(plain.Count, Is.EqualTo(2)); Assert.That(weighted.Count, Is.EqualTo(2));
                AssertVeinShape(weighted, origin, 1, Rock);
                if (Exposed(plain.Single(at => at != origin))) plainExposed++;
                if (Exposed(weighted.Single(at => at != origin))) weightedExposed++;
            }
            Assert.That(weightedExposed, Is.GreaterThan(plainExposed), "Exposed rock must receive additional selection weight over the same unweighted candidates.");
        }

        [TestCase(0, 4, 2)]
        [TestCase(3, 2, 2)]
        [TestCase(1, 4, 0)]
        [TestCase(1, 4, -1)]
        public void VeinGrowthRejectsInvalidBounds(int minimum, int maximum, int radius)
        {
            Assert.Catch<ArgumentException>(() => UndergroundHarvestDistribution.GrowVein(1, new CellCoord(0, 0),
                minimum, maximum, radius, _ => true, _ => false));
        }

        [Test]
        public void VeinGrowthRejectsAnOriginOutsideItsRockCandidates()
        {
            var origin = new CellCoord(0, 0);
            Assert.Catch<ArgumentException>(() => UndergroundHarvestDistribution.GrowVein(1, origin, 1, 4, 2,
                at => at != origin, _ => true));
        }

        private static void AssertVeinShape(IReadOnlyList<CellCoord> vein, CellCoord origin, int radius, Func<CellCoord, bool> rock)
        {
            Assert.That(vein, Does.Contain(origin));
            var remaining = new HashSet<CellCoord>(vein);
            Assert.That(remaining.Count, Is.EqualTo(vein.Count), "A vein may not contain duplicate blocks.");
            foreach (var at in vein)
            {
                Assert.That(rock(at), Is.True, "The vein left its validated rock candidates: " + at);
                Assert.That(Math.Abs((long)at.X - origin.X) + Math.Abs((long)at.Y - origin.Y), Is.LessThanOrEqualTo((long)radius));
            }
            var pending = new Queue<CellCoord>(); pending.Enqueue(origin); remaining.Remove(origin);
            while (pending.Count > 0)
            {
                var at = pending.Dequeue();
                foreach (var delta in new[] { new CellCoord(-1, 0), new CellCoord(1, 0), new CellCoord(0, -1), new CellCoord(0, 1) })
                {
                    var next = new CellCoord(at.X + delta.X, at.Y + delta.Y);
                    if (remaining.Remove(next)) pending.Enqueue(next);
                }
            }
            Assert.That(remaining, Is.Empty, "Every vein block must be connected to the origin by four-neighbour rock blocks.");
        }

        [Test]
        public void UndergroundFoodUsesOrdinaryHarvestAndProducesRealCountedItems()
        {
            var world = ContractFacilityContent.CreateWorld(8);
            var ground = world.Construction.Ground;
            Assert.That(ground.TryDefineHarvest("source:test-wild-food", "food:cave-mushroom", 1, 2), Is.True);
            Assert.That(ground.TryAddNode(new CellCoord(3, 0), "source:test-wild-food", 2), Is.True);
            Assert.That(ground.TryOrderHarvest(new CellCoord(3, 0), 2), Is.True);
            Assert.That(world.Construction.Workforce.TryAdd("gatherer", new CellCoord(2, 0), 8), Is.True);
            var ambient = new EnvironmentStepInputs(20, 70);
            for (int i = 0; i < 100; i++) world.Tick(.1, ambient);
            Assert.That(ground.TryReadNode(new CellCoord(3, 0), out _), Is.False);
            Assert.That(ground.PileSnapshots.Sum(p => p.Inventory.Count("food:cave-mushroom")), Is.EqualTo(2));
        }
    }
}
