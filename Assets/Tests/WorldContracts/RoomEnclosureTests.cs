using System.Collections.Generic;
using DungeonStory.World.Spatial;
using NUnit.Framework;

namespace DungeonStory.Tests.WorldContracts
{
    public static class RoomEnclosureTests
    {
        [Test]
        public static void Verify()
        {
            var world = new WorldGridSimulation(5, 5, new CellData(TerrainKind.Ground, CellArea.Exterior),
                ContractFacilityContent.CompileGases());
            var inside = new CellCoord(2, 2);
            Assert.That(world.Rooms.TryGetRoom(inside, out var open), Is.True);
            Assert.That(open.IsEnclosed, Is.False);
            var edges = new List<BoundaryEdit>();
            for (int i = 1; i < 4; i++)
            {
                edges.Add(Edit(1, i, BoundaryAxis.Vertical, BoundaryKind.Wall));
                edges.Add(Edit(4, i, BoundaryAxis.Vertical, BoundaryKind.Wall));
                edges.Add(Edit(i, 1, BoundaryAxis.Horizontal, BoundaryKind.Floor));
                edges.Add(Edit(i, 4, BoundaryAxis.Horizontal, BoundaryKind.Roof));
            }
            Assert.That(world.TryChangeBoundaries(edges, out _, out var failure), Is.True, failure.ToString());
            Assert.That(world.Rooms.TryGetRoom(inside, out var closed), Is.True);
            Assert.That(closed.IsEnclosed, Is.True, "Authored outdoor cells can be enclosed by actual construction.");
            Assert.That(closed.IsExterior, Is.True, "Ambient classification must remain unchanged.");
            Assert.That(world.Rooms.TryGetRoom(new CellCoord(0, 2), out var outside), Is.True);
            Assert.That(outside.IsEnclosed, Is.False);
            Assert.That(world.TryChangeBoundaries(new[] { Edit(2, 4, BoundaryAxis.Horizontal, BoundaryKind.Open) }, out _, out failure), Is.True, failure.ToString());
            Assert.That(world.Rooms.TryGetRoom(inside, out var demolished), Is.True);
            Assert.That(demolished.IsEnclosed, Is.False, "Removing the roof reconnects the shelter to the sky.");
        }
        private static BoundaryEdit Edit(int x, int y, BoundaryAxis axis, BoundaryKind kind) =>
            new(new BoundaryCoord(x, y, axis), new CellBoundary(kind));
    }
}
