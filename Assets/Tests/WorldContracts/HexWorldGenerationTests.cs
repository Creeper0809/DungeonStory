using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.WorldMap;
using NUnit.Framework;
using UnityEngine;

namespace DungeonStory.Tests.WorldContracts
{
    public static class HexWorldGenerationTests
    {
        public static void Verify()
        {
            SameSeedPreservesGeneratedCellsAndSitesWithoutMutableAliases();
            DifferentSeedsChangeTheGeneratedRegion();
            RequiredSitesRemainDistinctInsideTheirAnnuliAndReachable();
            OverlappingAnnuliUseACompleteMatchingAndRejectOvercapacity();
            BlockedTerrainGetsPassableGoalCorridors();
            WeightedRoutesPreferCheaperTravelOverFewerSteps();
            CheckpointPreservesActualGeometryAndTerrainValues();
            InvalidCheckpointRowsAreRejected();
        }

        private static HexTerrain[] Terrains() => new[]
        {
            new HexTerrain("road", "길", 4, 1, true, 0xbda780),
            new HexTerrain("forest", "숲", 3, 2.5, true, 0x337744),
            new HexTerrain("rock", "암벽", 5, 4, false, 0x777777)
        };

        private static HexWorldDefinition Definition(int radius, int goalRadius, int count)
        {
            var sites = new HexSiteRule[count];
            for (int i = 0; i < count; i++) sites[i] = new HexSiteRule("site:" + i, "거점 " + i, 1, goalRadius, i == 0);
            return new HexWorldDefinition(radius, goalRadius, .75, "road", Terrains(), sites);
        }

        [Test]
        public static void SameSeedPreservesGeneratedCellsAndSitesWithoutMutableAliases()
        {
            var inputTerrains = Terrains();
            var inputSites = new[] { new HexSiteRule("target", "목표", 2, 3, true) };
            var definition = new HexWorldDefinition(4, 3, .75, "road", inputTerrains, inputSites);
            var original = HexWorld.Generate(definition, 273);
            inputTerrains[0] = new HexTerrain("other", "교체", 1, 9, true, 1);
            inputSites[0] = new HexSiteRule("other", "교체", 1, 1, true);
            Assert.That(definition.Terrains[0].Id, Is.EqualTo("road"));
            Assert.That(definition.Sites[0].Id, Is.EqualTo("target"));
            AssertSameRegion(original, HexWorld.Generate(definition, 273));
            Assert.That(original.Cells is HexCell[], Is.False);
            Assert.That(original.Sites is HexSite[], Is.False);
            Assert.That(((IList<HexCell>)original.Cells).IsReadOnly, Is.True);
            Assert.Throws<NotSupportedException>(() => ((IList<HexCell>)original.Cells)[0] = default);
            Assert.Throws<NotSupportedException>(() => ((IList<HexSite>)original.Sites)[0] = default);
            var captured = original.Capture();
            string terrainId = original.Cells[0].Terrain.Id;
            captured.Cells[0].TerrainId = "missing";
            captured.Terrains[0].Label = "changed";
            Assert.That(original.Cells[0].Terrain.Id, Is.EqualTo(terrainId));
            AssertSameRegion(original, HexWorld.Generate(definition, 273));
            Assert.That(original.TryFindPath(original.Home, original.Sites[0].Cell, out var path), Is.True);
            Assert.That(path is HexCoord[], Is.False);
            Assert.Throws<NotSupportedException>(() => ((IList<HexCoord>)path)[0] = new HexCoord(99, 99));
        }

        [Test]
        public static void DifferentSeedsChangeTheGeneratedRegion()
        {
            var definition = Definition(8, 5, 6);
            var first = HexWorld.Generate(definition, 11);
            var second = HexWorld.Generate(definition, 12);
            bool changed = false;
            foreach (var cell in first.Cells)
            {
                Assert.That(second.TryGetCell(cell.Cell, out var other), Is.True);
                changed |= cell.Terrain.Id != other.Terrain.Id;
            }
            for (int i = 0; i < first.Sites.Count; i++) changed |= first.Sites[i].Cell != second.Sites[i].Cell;
            Assert.That(changed, Is.True, "Representative different seeds must vary terrain or site placement.");
        }

        [Test]
        public static void RequiredSitesRemainDistinctInsideTheirAnnuliAndReachable()
        {
            foreach (int radius in new[] { 1, 3, 8 })
                foreach (int count in new[] { 1, 2, 6 })
                    for (int seed = -4; seed < 4; seed++)
                    {
                        var definition = Definition(radius, Math.Min(radius, 3), count);
                        var world = HexWorld.Generate(definition, seed);
                        Assert.That(world.Cells.Count, Is.EqualTo(1 + 3 * radius * (radius + 1)));
                        Assert.That(world.Sites.Count, Is.EqualTo(count));
                        var occupied = new HashSet<HexCoord>(); int primary = 0;
                        foreach (var site in world.Sites)
                        {
                            Assert.That(occupied.Add(site.Cell), Is.True);
                            Assert.That(world.TryGetSite(site.Id, out var found), Is.True);
                            Assert.That(found.Cell, Is.EqualTo(site.Cell));
                            int distance = world.Home.DistanceTo(site.Cell);
                            Assert.That(distance, Is.InRange(1, definition.GoalRadius));
                            Assert.That(world.TryGetCell(site.Cell, out var cell), Is.True);
                            Assert.That(cell.Terrain.Passable, Is.True);
                            Assert.That(world.TryFindPath(world.Home, site.Cell, out var path), Is.True);
                            Assert.That(path[0], Is.EqualTo(world.Home));
                            Assert.That(path[path.Count - 1], Is.EqualTo(site.Cell));
                            for (int i = 1; i < path.Count; i++)
                            {
                                Assert.That(path[i - 1].DistanceTo(path[i]), Is.EqualTo(1));
                                Assert.That(world.TryGetCell(path[i], out var step), Is.True);
                                Assert.That(step.Terrain.Passable, Is.True);
                                Assert.That(world.StepSeconds(path[i - 1], path[i]), Is.EqualTo(.75 * step.Terrain.MoveCost));
                            }
                            if (site.IsPrimary) { primary++; Assert.That(site.Id, Is.EqualTo(world.Sites.Single(target => target.IsPrimary).Id)); }
                        }
                        Assert.That(primary, Is.EqualTo(1));
                        Assert.That(world.TryGetCell(new HexCoord(radius + 1, 0), out _), Is.False);
                        Assert.That(world.TryGetSite("missing", out _), Is.False);
                        Assert.That(world.TryFindPath(world.Home, new HexCoord(radius + 1, 0), out _), Is.False);
                    }
        }

        [Test]
        public static void OverlappingAnnuliUseACompleteMatchingAndRejectOvercapacity()
        {
            var rules = new List<HexSiteRule>();
            // Broad rules come first so a placement that never rematches can consume the narrow ring.
            for (int i = 0; i < 6; i++) rules.Add(new HexSiteRule("broad:" + i, "넓은 범위", 1, 2, i == 0));
            for (int i = 0; i < 6; i++) rules.Add(new HexSiteRule("narrow:" + i, "안쪽 고리", 1, 1, false));
            var definition = new HexWorldDefinition(3, 2, 1, "road", Terrains(), rules);
            for (int seed = 0; seed < 12; seed++)
            {
                var world = HexWorld.Generate(definition, seed); var occupied = new HashSet<HexCoord>();
                foreach (var site in world.Sites)
                {
                    Assert.That(occupied.Add(site.Cell), Is.True);
                    Assert.That(world.Home.DistanceTo(site.Cell), Is.EqualTo(site.Id.StartsWith("narrow:", StringComparison.Ordinal) ? 1 : 2));
                }
            }
            rules.Clear();
            for (int i = 0; i < 7; i++) rules.Add(new HexSiteRule("crowded:" + i, "초과", 1, 1, i == 0));
            var impossible = new HexWorldDefinition(3, 2, 1, "road", Terrains(), rules);
            Assert.Catch<ArgumentException>(() => HexWorld.Generate(impossible, 2));
        }

        [Test]
        public static void BlockedTerrainGetsPassableGoalCorridors()
        {
            var terrains = new[] { new HexTerrain("road", "길", 0, 1, true, 0xffffff), new HexTerrain("wall", "벽", 1, 2, false, 0) };
            var rules = new[] { new HexSiteRule("outer", "바깥 목표", 3, 3, true), new HexSiteRule("inner", "안쪽 목표", 1, 1, false) };
            var world = HexWorld.Generate(new HexWorldDefinition(4, 3, 2, "road", terrains, rules), 9);
            Assert.That(world.TryGetCell(world.Home, out var home), Is.True);
            Assert.That(home.Terrain.Id, Is.EqualTo("road"));
            foreach (var site in world.Sites)
            {
                Assert.That(world.TryFindPath(world.Home, site.Cell, out var path), Is.True);
                foreach (var coord in path)
                {
                    Assert.That(world.TryGetCell(coord, out var cell), Is.True);
                    Assert.That(cell.Terrain.Id, Is.EqualTo("road"));
                }
            }
            bool blockedRemains = false;
            foreach (var cell in world.Cells) blockedRemains |= !cell.Terrain.Passable;
            Assert.That(blockedRemains, Is.True, "Connections must preserve terrain outside required corridors.");
        }

        [Test]
        public static void WeightedRoutesPreferCheaperTravelOverFewerSteps()
        {
            var checkpoint = HexWorld.Generate(Definition(2, 2, 1), 7).Capture();
            foreach (var terrain in checkpoint.Terrains)
                if (terrain.Id == "forest") terrain.MoveCost = 10;
            foreach (var cell in checkpoint.Cells)
                cell.TerrainId = cell.Q == 1 && cell.R == 0 ? "forest" : "road";
            var world = HexWorld.Restore(checkpoint);
            Assert.That(world.TryFindPath(world.Home, new HexCoord(2, 0), out var path), Is.True);
            Assert.That(path.Count, Is.EqualTo(4));
            double seconds = 0;
            for (int i = 1; i < path.Count; i++)
            {
                Assert.That(path[i], Is.Not.EqualTo(new HexCoord(1, 0)));
                seconds += world.StepSeconds(path[i - 1], path[i]);
            }
            Assert.That(seconds, Is.EqualTo(2.25));
            Assert.Catch<ArgumentException>(() => world.StepSeconds(world.Home, new HexCoord(2, 0)));
        }
        [Test]
        public static void CheckpointPreservesActualGeometryAndTerrainValues()
        {
            var generated = HexWorld.Generate(Definition(3, 2, 6), 123);
            var serialized = JsonUtility.ToJson(generated.Capture());
            var restored = HexWorld.Restore(JsonUtility.FromJson<HexWorldCheckpoint>(serialized));
            AssertSameRegion(generated, restored);
            var edited = generated.Capture();
            edited.Seed = 98765;
            foreach (var cell in edited.Cells) cell.TerrainId = "forest";
            foreach (var terrain in edited.Terrains)
                if (terrain.Id == "forest") { terrain.Label = "저장된 숲"; terrain.MoveCost = 7.25; terrain.TintRGB = 0x123456; }
            var actual = HexWorld.Restore(edited);
            foreach (var cell in actual.Cells)
            {
                Assert.That(cell.Terrain.Id, Is.EqualTo("forest"));
                Assert.That(cell.Terrain.Label, Is.EqualTo("저장된 숲"));
                Assert.That(cell.Terrain.MoveCost, Is.EqualTo(7.25));
                Assert.That(cell.Terrain.TintRGB, Is.EqualTo(0x123456u));
            }
            edited.Cells[0].TerrainId = "missing";
            edited.Terrains[1].Label = "changed after restore";
            AssertSameRegion(actual, HexWorld.Restore(JsonUtility.FromJson<HexWorldCheckpoint>(JsonUtility.ToJson(actual.Capture()))));
            Assert.That(actual.Cells[0].Terrain.Label, Is.EqualTo("저장된 숲"));
            Assert.That(actual.Seed, Is.EqualTo(98765));
        }

        [Test]
        public static void InvalidCheckpointRowsAreRejected()
        {
            var world = HexWorld.Generate(Definition(3, 2, 2), 42);
            var duplicate = world.Capture();
            duplicate.Cells[1].Q = duplicate.Cells[0].Q; duplicate.Cells[1].R = duplicate.Cells[0].R;
            Assert.Catch<ArgumentException>(() => HexWorld.Restore(duplicate));
            var missing = world.Capture(); Array.Resize(ref missing.Cells, missing.Cells.Length - 1);
            Assert.Catch<ArgumentException>(() => HexWorld.Restore(missing));
            var outside = world.Capture(); outside.Sites[0].Q = 3; outside.Sites[0].R = 0;
            Assert.Catch<ArgumentException>(() => HexWorld.Restore(outside));
            var nan = world.Capture(); nan.SecondsPerStep = double.NaN;
            Assert.Catch<ArgumentException>(() => HexWorld.Restore(nan));
            var infinite = world.Capture(); infinite.Terrains[0].MoveCost = double.PositiveInfinity;
            Assert.Catch<ArgumentException>(() => HexWorld.Restore(infinite));
            var unknown = world.Capture(); unknown.Cells[0].TerrainId = "missing";
            Assert.Catch<ArgumentException>(() => HexWorld.Restore(unknown));
            var primary = world.Capture(); foreach (var site in primary.Sites) site.IsPrimary = false;
            Assert.That(HexWorld.Restore(primary).Sites.Any(site => site.IsPrimary), Is.False);
            var unreachable = world.Capture(); foreach (var cell in unreachable.Cells) cell.TerrainId = "rock";
            foreach (var cell in unreachable.Cells)
                if (cell.Q == 0 && cell.R == 0) cell.TerrainId = "road";
            Assert.Catch<ArgumentException>(() => HexWorld.Restore(unreachable));
            Assert.Catch<ArgumentException>(() => new HexWorldDefinition(0, 1, 1, "road", Terrains(), new[] { new HexSiteRule("x", "목표", 1, 1, true) }));
        }

        private static void AssertSameRegion(HexWorld expected, HexWorld actual)
        {
            Assert.That(actual.Radius, Is.EqualTo(expected.Radius));
            Assert.That(actual.GoalRadius, Is.EqualTo(expected.GoalRadius));
            Assert.That(actual.Seed, Is.EqualTo(expected.Seed));
            Assert.That(actual.SecondsPerStep, Is.EqualTo(expected.SecondsPerStep));
            CollectionAssert.AreEqual(expected.Sites.Where(site => site.IsPrimary).Select(site => site.Id),
                actual.Sites.Where(site => site.IsPrimary).Select(site => site.Id));
            Assert.That(actual.Cells.Count, Is.EqualTo(expected.Cells.Count));
            Assert.That(actual.Sites.Count, Is.EqualTo(expected.Sites.Count));
            foreach (var cell in expected.Cells)
            {
                Assert.That(actual.TryGetCell(cell.Cell, out var found), Is.True);
                Assert.That(found.Terrain.Id, Is.EqualTo(cell.Terrain.Id));
                Assert.That(found.Terrain.Label, Is.EqualTo(cell.Terrain.Label));
                Assert.That(found.Terrain.Weight, Is.EqualTo(cell.Terrain.Weight));
                Assert.That(found.Terrain.MoveCost, Is.EqualTo(cell.Terrain.MoveCost));
                Assert.That(found.Terrain.Passable, Is.EqualTo(cell.Terrain.Passable));
                Assert.That(found.Terrain.TintRGB, Is.EqualTo(cell.Terrain.TintRGB));
            }
            foreach (var site in expected.Sites)
            {
                Assert.That(actual.TryGetSite(site.Id, out var found), Is.True);
                Assert.That(found.Cell, Is.EqualTo(site.Cell));
                Assert.That(found.Label, Is.EqualTo(site.Label));
                Assert.That(found.IsPrimary, Is.EqualTo(site.IsPrimary));
            }
        }
    }
}
