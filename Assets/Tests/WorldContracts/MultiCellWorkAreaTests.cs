using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Construction;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Navigation;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;

namespace DungeonStory.Tests.WorldContracts
{
    public static class MultiCellWorkAreaTests
    {
        public static void Verify()
        {
            ThreeCellAreaSupportsFlatAndLowerBodySides(0);
            ThreeCellAreaSupportsFlatAndLowerBodySides(1);
            IrregularRowsUseEachExposedFaceAndRejectHandWallAndShortBody();
            RaisedThreeCellConstructionDeliversAndBuildsThroughPublicCommands();
        }
        private static readonly CellCoord[] Line = { new(0, 0), new(1, 0), new(2, 0) };
        private static CellData[] Cells()
        {
            var cells = Enumerable.Repeat(new CellData(TerrainKind.Ground, CellArea.Interior), 45).ToArray();
            for (int x = 3; x <= 5; x++) cells[x] = new CellData(TerrainKind.Ground, CellArea.Blocked);
            return cells;
        }
        private static GridWorld Space(bool raised)
        {
            var air = new CellData(TerrainKind.Ground, CellArea.Interior);
            return new GridWorld(9, 5, air, initialCells: raised ? Cells() : null);
        }
        private static void CheckCandidates(WorkArea area, GridWorld world, TraversalPolicy policy)
        {
            var seen = new HashSet<CellCoord>();
            for (int i = 0; i < area.GetStandCount(policy); i++)
            {
                var stand = area.Stand(i, policy);
                Assert.That(seen.Add(stand), Is.True, "An exposed face shared by rows must not duplicate a standing candidate.");
                Assert.That(area.AccessibleFrom(world.Navigation, policy, i, stand), Is.EqualTo(area.CanInteract(world.Navigation, policy, stand)));
            }
        }
        [TestCase(0)]
        [TestCase(1)]
        public static void ThreeCellAreaSupportsFlatAndLowerBodySides(int raised)
        {
            var world = Space(raised != 0);
            var area = new WorkArea(new CellCoord(3, raised), new Footprint(Line, OccupancyLayer.Structure)).WithBodyHeightSideApproaches();
            var stand = new CellCoord(2, 0);
            var policy = new TraversalPolicy(standingHeightCells: 2);
            CheckCandidates(area, world, policy);
            Assert.That(area.CanInteract(world.Navigation, policy, stand), Is.True);
            Assert.That(area.AtStandingCell(stand).CanInteract(world.Navigation, policy, stand), Is.True);
            Assert.That(area.ExcludingStand(stand).CanInteract(world.Navigation, policy, stand), Is.False);
            if (raised != 0) Assert.That(area.CanInteract(world.Navigation, new TraversalPolicy(standingHeightCells: 1), stand), Is.False);
        }
        [Test]
        public static void IrregularRowsUseEachExposedFaceAndRejectHandWallAndShortBody()
        {
            var world = Space(true);
            var shape = new Footprint(new[] { new CellCoord(0, 0), new CellCoord(0, 1), new CellCoord(1, 1) }, OccupancyLayer.Structure);
            var area = new WorkArea(new CellCoord(3, 1), shape).WithBodyHeightSideApproaches();
            var stand = new CellCoord(2, 0);
            Assert.That(world.TryChangeBoundary(new BoundaryCoord(3, 1, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.Wall), out _, out _), Is.True);
            var tall = new TraversalPolicy(standingHeightCells: 3);
            CheckCandidates(area, world, tall);
            Assert.That(area.CanInteract(world.Navigation, tall, stand), Is.True, "The upper exposed face remains reachable above the lower hand wall.");
            Assert.That(area.CanInteract(world.Navigation, new TraversalPolicy(standingHeightCells: 2), stand), Is.False);
            Assert.That(world.TryChangeBoundary(new BoundaryCoord(3, 2, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.Wall), out _, out _), Is.True);
            Assert.That(area.CanInteract(world.Navigation, tall, stand), Is.False);
        }
        [Test]
        public static void RaisedThreeCellConstructionDeliversAndBuildsThroughPublicCommands()
        {
            var catalog = AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/SandboxContent/WorldCatalog.asset");
            Assert.That(catalog, Is.Not.Null);
            var world = catalog.CreateWorld(9, 5, new CellData(TerrainKind.Ground, CellArea.Interior), null,
                Array.Empty<BuilderProfileSO>(), Cells());
            Assert.That(world.Construction.TryAddSupply("store", new CellCoord(1, 0), 16, out var reason), Is.True, reason);
            Assert.That(world.Construction.TryDepositSupply("store", "wood", 3), Is.True);
            Assert.That(world.Construction.Workforce.TryAdd("builder", new CellCoord(2, 0), 4), Is.True);
            Assert.That(world.Construction.TryStart("raised-farm", "soil-planter", new CellCoord(3, 1), 0, out reason), Is.True, reason);
            Assert.That(world.Construction.SiteSnapshots.Single().Definition.ShapeAt(0).Count, Is.EqualTo(3));
            var ambient = new EnvironmentStepInputs(20, 70);
            bool delivered = false;
            for (int i = 0; i < 500 && world.Construction.SiteSnapshots.Count > 0; i++)
            {
                world.Tick(.1, ambient);
                delivered |= world.Construction.SiteSnapshots.Any(s => s.Delivered.Count("wood") > 0 || s.Consumed("wood") > 0);
            }
            Assert.That(delivered, Is.True);
            Assert.That(world.Construction.SiteSnapshots, Is.Empty);
            Assert.That(world.Facilities.TryGetSnapshot("raised-farm", out _), Is.True);
            Assert.That(world.Construction.SupplySnapshots.Single(s => s.Id == "store").Inventory.Count("wood"), Is.Zero);
            Assert.That(world.Construction.Workforce.WorkerSnapshots.Single().Bag.CountedTotal, Is.Zero);
            // Use actual worker deliveries into the completed farm and an outbound pickup afterward.
            Assert.That(world.Construction.TryDepositSupply("store", "raw-water", 2), Is.True);
            Assert.That(world.Facilities.TryRequestStock("raised-farm", "raw-water", 2), Is.True);
            for (int i = 0; i < 500; i++)
            {
                world.Tick(.1, ambient);
                Assert.That(world.Facilities.TryGetSnapshot("raised-farm", out var farm), Is.True);
                if (farm.Inventory.Count("raw-water") == 2) break;
            }
            Assert.That(world.Facilities.TryGetSnapshot("raised-farm", out var stocked) && stocked.Inventory.Count("raw-water") == 2, Is.True);
            Assert.That(world.Construction.SupplySnapshots.Single(s => s.Id == "store").Inventory.Count("raw-water"), Is.Zero);
            Assert.That(world.Facilities.TryDefineTable("raised-receiver", 1, 16, new BuildSpecification(1, new[] { new ConstructionMaterial("wood", 2) })), Is.True);
            Assert.That(world.Facilities.TryPlaceForSetup("receiver", "raised-receiver", new CellCoord(0, 0), 0, out reason), Is.True, reason);
            Assert.That(world.Facilities.TryRequestStock("raised-farm", "raw-water", 0), Is.True);
            Assert.That(world.Facilities.TryRequestStock("receiver", "raw-water", 2), Is.True);
            for (int i = 0; i < 500; i++)
            {
                world.Tick(.1, ambient);
                Assert.That(world.Facilities.TryGetSnapshot("receiver", out var receiver), Is.True);
                if (receiver.Inventory.Count("raw-water") == 2) break;
            }
            Assert.That(world.Facilities.TryGetSnapshot("receiver", out var received) && received.Inventory.Count("raw-water") == 2, Is.True);
            Assert.That(world.Facilities.TryGetSnapshot("raised-farm", out var emptied) && emptied.Inventory.Count("raw-water") == 0, Is.True);
            Assert.That(world.Construction.Workforce.WorkerSnapshots.Single().Bag.CountedTotal, Is.Zero);
        }
    }
}
