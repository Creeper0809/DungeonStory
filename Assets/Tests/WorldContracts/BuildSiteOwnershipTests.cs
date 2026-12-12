using DungeonStory.World.Construction;
using DungeonStory.World.Inventory;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using System;
using System.Linq;
using DungeonStory.World.Environment;
using DungeonStory.World.Navigation;

namespace DungeonStory.Tests.WorldContracts
{
    public static class BuildSiteOwnershipTests
    {
        private sealed class Blueprint : IConstructionBlueprint
        {
            public string Id => "test-blueprint";
            public BuildSpecification Construction { get; } = new BuildSpecification(new[]
            {
                new ConstructionStage("assembly", 2, new[] { new ConstructionMaterial("wood", 2) }, new[] { "joinery" })
            });
            public Footprint ShapeAt(int rotation) =>
                new Footprint(new[] { new CellCoord(0, 0) }, OccupancyLayer.Structure);
        }

        [Test]
        public static void SingleCellSiteCanBeBuiltFromSupportedUpperBankButNotThroughWall()
        {
            var cells = Enumerable.Repeat(new CellData(TerrainKind.Ground, CellArea.Interior), 9).ToArray();
            cells[0] = new CellData(TerrainKind.Ground, CellArea.Blocked, isNaturalTerrain:true);
            var space = new WorldGridSimulation(3, 3, cells, Array.Empty<BoundaryEdit>(),
                Array.Empty<PlacementRequest>(), ContractFacilityContent.CompileGases());
            var site = new ConstructionSite<Blueprint>("torch", new CellCoord(1,0), new Blueprint(), 0);
            var bank = new CellCoord(0,1); var policy = new TraversalPolicy();
            Assert.That(site.Area.CanInteract(space.Navigation, policy, bank), Is.True);
            var wall = new BoundaryEdit(new BoundaryCoord(1,1,BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.Wall));
            Assert.That(space.TryChangeBoundaries(new[] { wall },out _,out _),Is.True);
            Assert.That(site.Area.CanInteract(space.Navigation, policy, bank), Is.False);
        }

        [Test]
        public static void OnlyAvailableMaterialAndQualifiedLabourCanCompleteAStage()
        {
            var site = new ConstructionSite<Blueprint>("bench", new CellCoord(0, 0), new Blueprint(), 0);
            var bag = new StockInventory(2);
            var carpenter = new BuilderQualifications(new[] { "joinery" });
            Assert.That(bag.TryAdd("wood", 2), Is.True);
            Assert.That(bag.TryReserve("other", "wood", 1, out var other), Is.True);
            Assert.That(site.TryDeliver(bag.Transfers, "wood", 2), Is.False);
            Assert.That(site.TryApplyLabour(carpenter, 2, out _), Is.False);
            Assert.That(bag.Total, Is.EqualTo(2));
            other.Release();
            Assert.That(site.TryDeliver(bag.Transfers, "wood", 2), Is.True);
            Assert.That(site.TryApplyLabour(BuilderQualifications.None, 2, out _), Is.False);
            Assert.That(site.Delivered.Total, Is.EqualTo(2));
            Assert.That(site.TryApplyLabour(carpenter, 2, out var complete), Is.True);
            Assert.That(complete, Is.True);
            Assert.That(site.Delivered.Total, Is.Zero);
            Assert.That(site.TryApplyLabour(carpenter, 1, out _), Is.False);
        }
    }
}
