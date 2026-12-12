using System;
using System.Linq;
using DungeonStory.World.WorldMap;
using NUnit.Framework;
using UnityEngine;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class MultipleMapObjectivesContractTests
    {
        private static HexWorldDefinition Definition(HexSiteRule[] sites) => new(5, 3, .75, "road", new[]
        {
            new HexTerrain("road", "길", 4, 1, true, 0xbda780),
            new HexTerrain("forest", "숲", 3, 2.5, true, 0x337744),
            new HexTerrain("rock", "암벽", 5, 4, false, 0x777777)
        }, sites);

        private static HexSiteRule[] Rules(int primaryCount, bool neutralOnly = false)
        {
            if (neutralOnly) return new[] { new HexSiteRule("village", "마을", 4, 5, false, attackTarget: false) };
            if (primaryCount == 0) return Array.Empty<HexSiteRule>();
            return Enumerable.Range(0, primaryCount)
                .Select(index => new HexSiteRule("capital:" + index, "수도 " + index, 1, 3, true))
                .Concat(new[] { new HexSiteRule("outpost", "전초기지", 1, 3, false) }).ToArray();
        }

        private static HexWorldCheckpoint JsonCapture(HexWorld world) => JsonUtility.FromJson<HexWorldCheckpoint>(JsonUtility.ToJson(world.Capture()));
        private static (string id, HexCoord cell, bool primary)[] Sites(HexWorld world) => world.Sites
            .Select(site => (site.Id, site.Cell, site.IsPrimary)).OrderBy(site => site.Id, StringComparer.Ordinal).ToArray();

        private static void CheckPaths(HexWorld world)
        {
            Assert.That(world.TryGetCell(world.Home, out var home), Is.True);
            Assert.That(home.Terrain.Passable, Is.True);
            foreach (var site in world.Sites)
            {
                if (site.IsAttackTarget) Assert.That(world.Home.DistanceTo(site.Cell), Is.LessThanOrEqualTo(world.GoalRadius));
                Assert.That(world.TryFindPath(world.Home, site.Cell, out var path), Is.True, site.Id);
                Assert.That(path[0], Is.EqualTo(world.Home));
                Assert.That(path[path.Count - 1], Is.EqualTo(site.Cell));
                foreach (var step in path)
                {
                    Assert.That(world.TryGetCell(step, out var cell), Is.True);
                    Assert.That(cell.Terrain.Passable, Is.True);
                }
            }
        }

        [TestCase(11, 0, false)]
        [TestCase(73911, 0, false)]
        [TestCase(11, 0, true)]
        [TestCase(73911, 0, true)]
        [TestCase(11, 2, false)]
        [TestCase(73911, 2, false)]
        [TestCase(11, 3, false)]
        [TestCase(73911, 3, false)]
        public void ZeroAndMultipleObjectivesGenerateAndRestoreActualSites(int seed, int primaryCount, bool neutralOnly)
        {
            var rules = Rules(primaryCount, neutralOnly);
            var world = HexWorld.Generate(Definition(rules), seed);
            Assert.That(world.Sites.Count, Is.EqualTo(rules.Length));
            Assert.That(world.Sites.Where(site => site.IsPrimary).Select(site => site.Id),
                Is.EquivalentTo(rules.Where(rule => rule.PrimaryObjective).Select(rule => rule.Id)));
            Assert.That(world.Sites.Count(site => site.IsPrimary), Is.EqualTo(primaryCount));
            if (neutralOnly)
            {
                Assert.That(world.Sites.Single().IsAttackTarget, Is.False);
                Assert.That(world.Home.DistanceTo(world.Sites.Single().Cell), Is.GreaterThan(world.GoalRadius));
            }
            CheckPaths(world);
            var restored = HexWorld.Restore(JsonCapture(world));
            Assert.That(restored.Home, Is.EqualTo(world.Home));
            Assert.That(restored.Seed, Is.EqualTo(seed));
            Assert.That(Sites(restored), Is.EqualTo(Sites(world)));
            Assert.That(restored.Sites.Select(site => (site.Id, site.IsAttackTarget)),
                Is.EqualTo(world.Sites.Select(site => (site.Id, site.IsAttackTarget))));
            Assert.That(restored.Cells.Select(cell => (cell.Cell, cell.Terrain.Id)),
                Is.EqualTo(world.Cells.Select(cell => (cell.Cell, cell.Terrain.Id))));
            CheckPaths(restored);
        }

        [TestCase(11)]
        [TestCase(73911)]
        public void DuplicateIdsAndInvalidSiteCoordinatesAreRejectedWithoutChangingOriginalMap(int seed)
        {
            var rules = Rules(3);
            var world = HexWorld.Generate(Definition(rules), seed);
            var originalSites = Sites(world);
            var originalHome = world.Home;
            var originalCells = world.Cells.Select(cell => (cell.Cell, cell.Terrain.Id)).ToArray();
            var duplicateRules = new[] { rules[0], new HexSiteRule(rules[0].Id, "중복 수도", 1, 3, true) };
            Assert.Throws<ArgumentException>(() => Definition(duplicateRules));
            foreach (string invalid in new[] { "duplicate-id", "outside-region", "occupied-cell" })
            {
                var saved = JsonCapture(world);
                var last = saved.Sites[saved.Sites.Length - 1];
                switch (invalid)
                {
                    case "duplicate-id": last.Id = saved.Sites[0].Id; break;
                    case "outside-region": last.Q = 99; last.R = 99; break;
                    case "occupied-cell": last.Q = saved.Sites[0].Q; last.R = saved.Sites[0].R; break;
                }
                Assert.Throws<ArgumentException>(() => HexWorld.Restore(saved), invalid);
                Assert.That(Sites(world), Is.EqualTo(originalSites), invalid);
                Assert.That(world.Home, Is.EqualTo(originalHome), invalid);
                Assert.That(world.Cells.Select(cell => (cell.Cell, cell.Terrain.Id)), Is.EqualTo(originalCells), invalid);
                CheckPaths(world);
            }
        }
    }
}
