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
