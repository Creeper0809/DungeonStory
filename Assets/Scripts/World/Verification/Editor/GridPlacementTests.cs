using System;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;

namespace DungeonStory.World.Editor
{
    public static class GridPlacementTests
    {
        private static Footprint One(OccupancyLayer layer = OccupancyLayer.Structure,
            SupportRequirement support = SupportRequirement.Floor, bool supports = true)
            => new Footprint(new[] { new CellCoord(0, 0) }, layer, support, supports);
        private static GridWorld World(int width = 7, int floors = 4)
            => new GridWorld(width, floors, new CellData(TerrainKind.Ground, CellArea.Interior));
        private static void Put(GridWorld world, string id, int x, int y, Footprint shape = null)
        {
            Assert.That(world.TryPlace(new PlacementRequest(id, new CellCoord(x, y), shape ?? One()), out _, out var failure), Is.True, failure.ToString());
        }
        private static void Edge(GridWorld world, int x, int y, BoundaryAxis axis, BoundaryKind kind)
        {
            Assert.That(world.TryChangeBoundary(new BoundaryCoord(x, y, axis), new CellBoundary(kind), out _, out var failure), Is.True, failure.ToString());
        }

        [Test] public static void MultiCellFailureLeavesNoPartialState()
        {
            var world = World(); Put(world, "existing", 3, 0);
            long revision = world.Grid.Revision;
            var wide = new Footprint(new[] { new CellCoord(0, 0), new CellCoord(1, 0), new CellCoord(2, 0) }, OccupancyLayer.Structure);
            Assert.That(world.TryPlace(new PlacementRequest("blocked", new CellCoord(1, 0), wide), out _, out var failure), Is.False);
            Assert.That(failure, Is.EqualTo(GridFailure.Occupied));
            Assert.That(world.Grid.GetPlacements(new CellCoord(1, 0)), Is.Empty);
            Assert.That(world.Grid.GetPlacements(new CellCoord(2, 0)), Is.Empty);
            Assert.That(world.Grid.Placements.Count, Is.EqualTo(1));
            Assert.That(world.Grid.Revision, Is.EqualTo(revision));
            Assert.That(world.TryPlace(new PlacementRequest("edge", new CellCoord(6, 0), wide), out _, out failure), Is.False);
            Assert.That(failure, Is.EqualTo(GridFailure.OutOfBounds));
            Assert.That(world.TryPlace(new PlacementRequest("overflow", new CellCoord(int.MaxValue, 0), wide), out _, out failure), Is.False);
            Assert.That(failure, Is.EqualTo(GridFailure.OutOfBounds));
        }

        [Test] public static void FootprintOwnershipAndLayers()
        {
            var offsets = new[] { new CellCoord(0, 0), new CellCoord(0, 1), new CellCoord(1, 0) };
            var shape = new Footprint(offsets, OccupancyLayer.Structure, providesSupport: true);
            offsets[0] = new CellCoord(99, 99);
            var world = World(3, 3); Put(world, "L", 1, 0, shape);
            Assert.That(world.Grid.GetPlacements(new CellCoord(1, 1)).Count, Is.EqualTo(1));
            Put(world, "floor", 1, 0, One(OccupancyLayer.FloorOverlay));
            Put(world, "utility-a", 1, 0, One(OccupancyLayer.Utility));
            Put(world, "utility-b", 1, 0, One(OccupancyLayer.Utility));
            Assert.That(world.Grid.GetPlacements(new CellCoord(1, 0)).Count, Is.EqualTo(4));
            Assert.That(world.TryPlace(new PlacementRequest("L", new CellCoord(0, 0), One()), out _, out var failure), Is.False);
            Assert.That(failure, Is.EqualTo(GridFailure.DuplicateId));
            Assert.Throws<ArgumentException>(() => new Footprint(new[] { new CellCoord(0, 0), new CellCoord(0, 0) }, OccupancyLayer.Structure));
        }

        [Test] public static void SupportAndRemovalProtectRemainingPlacements()
        {
            var world = World();
            Assert.That(world.TryPlace(new PlacementRequest("floating", new CellCoord(2, 1), One()), out _, out var failure), Is.False);
            Assert.That(failure, Is.EqualTo(GridFailure.Unsupported));
            Put(world, "base", 2, 0); Put(world, "top", 2, 1);
            long revision = world.Grid.Revision;
            Assert.That(world.TryRemove("base", out _, out failure), Is.False);
            Assert.That(failure, Is.EqualTo(GridFailure.WouldRemoveSupport));
            Assert.That(world.Grid.Revision, Is.EqualTo(revision));
            Assert.That(world.Grid.GetPlacements(new CellCoord(2, 0)).Count, Is.EqualTo(1));
            Edge(world, 2, 1, BoundaryAxis.Horizontal, BoundaryKind.Floor);
            Assert.That(world.TryRemove("base", out _, out failure), Is.True);
            Assert.That(world.TryChangeBoundary(new BoundaryCoord(2, 1, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Open), out _, out failure), Is.False);
            Assert.That(failure, Is.EqualTo(GridFailure.WouldRemoveSupport));
            Assert.That(world.TryRemove("top", out _, out failure), Is.True);
            Edge(world, 2, 1, BoundaryAxis.Horizontal, BoundaryKind.Open);
        }

        [Test] public static void AttachmentsAndBoundaryOrientation()
        {
            var world = World(5, 2);
            var fixture = One(OccupancyLayer.WallFixture, SupportRequirement.Wall, false);
            Assert.That(world.TryPlace(new PlacementRequest("wall-object", new CellCoord(4, 1), fixture), out _, out var failure), Is.False);
            Assert.That(failure, Is.EqualTo(GridFailure.Unsupported));
            Edge(world, 5, 1, BoundaryAxis.Vertical, BoundaryKind.Wall);
            Put(world, "wall-object", 4, 1, fixture);
            Edge(world, 4, 2, BoundaryAxis.Horizontal, BoundaryKind.Roof);
            Put(world, "ceiling-object", 4, 1, One(OccupancyLayer.CeilingFixture, SupportRequirement.Ceiling));
            Assert.That(world.TryChangeBoundary(new BoundaryCoord(5, 1, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.Open), out _, out failure), Is.False);
            Assert.That(failure, Is.EqualTo(GridFailure.WouldRemoveSupport));
            long revision = world.Grid.Revision;
            Edge(world, 4, 2, BoundaryAxis.Horizontal, BoundaryKind.Roof);
            Assert.That(world.Grid.Revision, Is.EqualTo(revision));
            Assert.That(world.TryChangeBoundary(new BoundaryCoord(1, 0, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.Floor), out _, out failure), Is.False);
            Assert.That(failure, Is.EqualTo(GridFailure.InvalidRequest));
            var blocked = new GridWorld(2, 1, new CellData(TerrainKind.DeepWater, CellArea.Interior));
            Assert.That(blocked.TryPlace(new PlacementRequest("water", new CellCoord(0, 0), One()), out _, out failure), Is.False);
            Assert.That(failure, Is.EqualTo(GridFailure.NotBuildable));
        }
    }
}
