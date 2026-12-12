using System;
using System.Collections.Generic;
using DungeonStory.World.WorldMap;
using NUnit.Framework;
using UnityEngine;

namespace DungeonStory.Tests.WorldContracts
{
    public static class SettlementSelectionContractTests
    {
        public static void Verify()
        {
            SelectionPreservesOriginalAndGeometryWithoutWritableCollections();
            SelectionRejectsOutsideOccupiedDistanceBlockedAndDisconnectedCells();
            SelectedHomeRoundTripsAndVersionOneRetainsOrigin();
            VersionTwoValidatesDistancesFromSelectedHomeAndRejectsInvalidHome();
            RectangularTerrainUsesActualCellsAndRoundTrips();
        }

        private static HexWorld Map()
        {
            var terrains = new[] { new HexTerrain("road", "Road", 1, 1, true, 1), new HexTerrain("wall", "Wall", 0, 1, false, 0) };
            var rules = new[] { new HexSiteRule("target", "Target", 1, 3, true), new HexSiteRule("neutral", "Neutral", 1, 4, false, false) };
            var checkpoint = HexWorld.Generate(new HexWorldDefinition(4, 3, 1, "road", terrains, rules), 17).Capture();
            checkpoint.Sites[0].Q = 2; checkpoint.Sites[0].R = 0;
            checkpoint.Sites[1].Q = -1; checkpoint.Sites[1].R = 0;
            return HexWorld.Restore(checkpoint);
        }

        [Test]
        public static void SelectionPreservesOriginalAndGeometryWithoutWritableCollections()
        {
            var original = Map();
            Assert.That(original.CanSettleAt(original.Home, out _), Is.True);
            foreach (var candidate in new[] { new HexCoord(1, 0), new HexCoord(-1, 1) })
            {
                Assert.That(original.TryWithHome(candidate, out var selected, out var reason), Is.True, reason);
                Assert.That(selected.Home, Is.EqualTo(candidate));
                Assert.That(original.Home, Is.EqualTo(new HexCoord(0, 0)));
                Assert.That(selected.Seed, Is.EqualTo(original.Seed));
                Assert.That(selected.Cells, Is.EqualTo(original.Cells));
                Assert.That(selected.Sites, Is.EqualTo(original.Sites));
                Assert.That(selected.Cells is HexCell[], Is.False);
                Assert.Throws<NotSupportedException>(() => ((IList<HexCell>)selected.Cells)[0] = default);
                foreach (var site in selected.Sites)
                    Assert.That(selected.TryFindPath(selected.Home, site.Cell, out _), Is.True);
            }
        }

        [Test]
        public static void SelectionRejectsOutsideOccupiedDistanceBlockedAndDisconnectedCells()
        {
            var map = Map();
            foreach (var candidate in new[] { new HexCoord(int.MaxValue, 0), map.Sites[0].Cell, new HexCoord(-4, 0) })
            {
                Assert.That(map.TryWithHome(candidate, out var selected, out var reason), Is.False);
                Assert.That(selected, Is.Null);
                Assert.That(reason, Is.Not.Empty);
            }
            var saved = map.Capture();
            var isolated = new HexCoord(0, 2);
            foreach (var cell in saved.Cells)
                for (int d = 0; d < 6; d++)
                    if (new HexCoord(cell.Q, cell.R) == isolated.Neighbor(d)) cell.TerrainId = "wall";
            map = HexWorld.Restore(saved);
            Assert.That(map.CanSettleAt(new HexCoord(0, 1), out var blockedReason), Is.False);
            Assert.That(blockedReason, Does.Contain("impassable"));
            Assert.That(map.CanSettleAt(isolated, out var disconnectedReason), Is.False);
            Assert.That(disconnectedReason, Does.Contain("cannot reach"));
        }

        [Test]
        public static void SelectedHomeRoundTripsAndVersionOneRetainsOrigin()
        {
            var map = Map();
            Assert.That(map.TryWithHome(new HexCoord(1, 0), out var selected, out _), Is.True);
            var saved = selected.Capture();
            Assert.That(saved.Version, Is.EqualTo(3));
            var restored = HexWorld.Restore(JsonUtility.FromJson<HexWorldCheckpoint>(JsonUtility.ToJson(saved)));
            Assert.That(restored.Home, Is.EqualTo(selected.Home));
            Assert.That(restored.Cells.Count, Is.EqualTo(selected.Cells.Count));
            for (int i = 0; i < selected.Cells.Count; i++)
            {
                Assert.That(restored.Cells[i].Cell, Is.EqualTo(selected.Cells[i].Cell));
                Assert.That(restored.Cells[i].Terrain.Id, Is.EqualTo(selected.Cells[i].Terrain.Id));
                Assert.That(restored.Cells[i].Terrain.MoveCost, Is.EqualTo(selected.Cells[i].Terrain.MoveCost));
            }
            Assert.That(restored.Sites, Is.EqualTo(selected.Sites));
            var legacy = map.Capture(); legacy.Version = 1;
            // Version one did not serialize a home; any extra coordinate fields are ignored.
            legacy.HomeQ = 4; legacy.HomeR = 4;
            Assert.That(HexWorld.Restore(legacy).Home, Is.EqualTo(new HexCoord(0, 0)));
        }

        [Test]
        public static void VersionTwoValidatesDistancesFromSelectedHomeAndRejectsInvalidHome()
        {
            var saved = Map().Capture();
            saved.Version = 2;
            saved.HomeQ = 1;
            saved.Sites[0].Q = 4;
            var restored = HexWorld.Restore(saved);
            Assert.That(restored.Home.DistanceTo(restored.Sites[0].Cell), Is.EqualTo(3));
            saved.HomeQ = 0;
            Assert.Throws<ArgumentException>(() => HexWorld.Restore(saved));
            saved.HomeQ = 99;
            Assert.Throws<ArgumentException>(() => HexWorld.Restore(saved));
            saved.HomeQ = 4;
            Assert.Throws<ArgumentException>(() => HexWorld.Restore(saved));
        }

        [Test]
        public static void RectangularTerrainUsesActualCellsAndRoundTrips()
        {
            foreach (var area in new[] { HexRegionArea.Rectangle(16, 10), HexRegionArea.Rectangle(4, 7) })
            {
                var definition = new HexWorldDefinition(area, 3, 1, "land",
                    new[] { new HexTerrain("land", "Land", 1, 1, true, 0x405b48), new HexTerrain("hills", "Hills", 1, 2, true, 0x657058) },
                    new[] { new HexSiteRule("target", "Target", 1, 3, true) });
                var map = HexWorld.Generate(definition, 61429);
                var repeated = HexWorld.Generate(definition, 61429);
                Assert.That(map.Cells.Count, Is.EqualTo((2 * area.HalfColumns + 1) * (2 * area.HalfRows + 1)));
                for (int i = 0; i < map.Cells.Count; i++)
                {
                    Assert.That(map.Cells[i].Cell, Is.EqualTo(repeated.Cells[i].Cell));
                    Assert.That(map.Cells[i].Terrain.Id, Is.EqualTo(repeated.Cells[i].Terrain.Id));
                }
                foreach (int row in new[] { -area.HalfRows, area.HalfRows })
                    foreach (int column in new[] { -area.HalfColumns, area.HalfColumns })
                    {
                        var corner = new HexCoord(column - (row - (row & 1)) / 2, row);
                        Assert.That(map.TryGetCell(corner, out _), Is.True);
                        Assert.That(map.TryFindPath(map.Home, corner, out _), Is.True);
                    }
                Assert.That(map.TryWithHome(new HexCoord(0, 0), out var selected, out _), Is.True);
                var saved = selected.Capture();
                var restored = HexWorld.Restore(JsonUtility.FromJson<HexWorldCheckpoint>(JsonUtility.ToJson(saved)));
                Assert.That(restored.Area.HalfColumns, Is.EqualTo(area.HalfColumns));
                Assert.That(restored.Area.HalfRows, Is.EqualTo(area.HalfRows));
                Assert.That(restored.Cells.Count, Is.EqualTo(map.Cells.Count));
                Assert.That(restored.Sites, Is.EqualTo(map.Sites));
                for (int i = 0; i < map.Cells.Count; i++)
                    Assert.That(restored.Cells[i].Terrain.Id, Is.EqualTo(map.Cells[i].Terrain.Id));
                saved.Cells[0].Q = int.MaxValue;
                Assert.Throws<ArgumentException>(() => HexWorld.Restore(saved));
                saved = map.Capture(); saved.HalfRows = 0;
                Assert.Throws<ArgumentOutOfRangeException>(() => HexWorld.Restore(saved));
                saved = map.Capture(); saved.Radius++;
                Assert.Throws<ArgumentException>(() => HexWorld.Restore(saved));
            }
            Assert.Throws<ArgumentOutOfRangeException>(() => HexRegionArea.Rectangle(int.MaxValue, int.MaxValue));
        }
    }
}
