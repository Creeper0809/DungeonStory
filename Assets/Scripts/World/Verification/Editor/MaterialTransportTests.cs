using DungeonStory.World.Environment;
using DungeonStory.World.Industry;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;

namespace DungeonStory.World.Editor
{
    public static class MaterialTransportTests
    {
        private static readonly EnvironmentStepInputs Ambient = new EnvironmentStepInputs(20, 70);

        private static FacilityNode Place(GridWorld world, string id, string def, int x, int y = 0, int rotation = 0)
        {
            Assert.That(world.Facilities.TryPlaceForSetup(id, def, new CellCoord(x, y), rotation, out var error), Is.True, error);
            Assert.That(world.Facilities.TryGet(id, out var node), Is.True);
            return node;
        }

        [Test]
        public static void TwoEjectorsShareOneMergeAndDeductExistingCargo()
        {
            var world = DungeonStory.Tests.WorldContracts.ContractFacilityContent.CreateWorld(4, 3, new CellData(TerrainKind.Ground, CellArea.Interior));
            GridEnvironmentTests.Edge(world, 2, 1, BoundaryAxis.Horizontal, BoundaryKind.Floor);
            GridEnvironmentTests.Edge(world, 2, 2, BoundaryAxis.Horizontal, BoundaryKind.Floor);
            var left = Place(world, "left-stock", "warehouse", 0);
            var top = Place(world, "upper-stock", "warehouse", 2, 2);
            var west = Place(world, "west", "ejector", 1);
            var north = Place(world, "north", "ejector", 2, 1, 3);
            var merge = Place(world, "merge", "belt", 2);
            var sink = Place(world, "sink", "warehouse", 3);
            Assert.That(world.Facilities.TryDepositItem(left.Id, "ore", 10) && world.Facilities.TryDepositItem(top.Id, "ore", 10), Is.True);
            Assert.That(world.Facilities.TryDepositItem(sink.Id, "ore", 3) && world.Facilities.TryDepositItem(merge.Id, "ore", 1), Is.True);
            Assert.That(world.Facilities.ConfigureEjector(west.Id, sink.Id, "ore", 10, 2), Is.True);
            Assert.That(world.Facilities.ConfigureEjector(north.Id, sink.Id, "ore", 10, 2), Is.True);
            for (int i = 0; i < 80; i++) world.Tick(.1, Ambient);
            Assert.That(sink.Inventory.Count("ore"), Is.EqualTo(10));
            Assert.That(merge.Inventory.Total, Is.Zero);
            Assert.That(left.Inventory.Count("ore"), Is.EqualTo(7));
            Assert.That(top.Inventory.Count("ore"), Is.EqualTo(7));
        }

        [Test]
        public static void FilterChangeReleasesPromiseAndRetainsTheDispatchedUnit()
        {
            var world = DungeonStory.Tests.WorldContracts.ContractFacilityContent.CreateWorld(4, 2, new CellData(TerrainKind.Ground, CellArea.Interior));
            GridEnvironmentTests.Edge(world, 2, 1, BoundaryAxis.Horizontal, BoundaryKind.Floor);
            var source = Place(world, "stock", "warehouse", 0);
            var ejector = Place(world, "out", "ejector", 1);
            var sorter = Place(world, "sort", "belt-sorter", 2);
            var straight = Place(world, "straight", "warehouse", 3);
            var branch = Place(world, "branch", "warehouse", 2, 1);
            Assert.That(world.Facilities.TryDepositItem(source.Id, "ore", 4), Is.True);
            Assert.That(world.Facilities.ConfigureFilter(sorter.Id, "#food"), Is.True);
            Assert.That(world.Facilities.ConfigureEjector(ejector.Id, straight.Id, "ore", 2, 2), Is.True);
            for (int i = 0; i < 10 && sorter.Inventory.Total == 0; i++) world.Tick(.1, Ambient);
            Assert.That(sorter.ClaimId, Is.EqualTo(straight.Id));
            Assert.That(world.Facilities.ConfigureFilter(sorter.Id, "#mineral"), Is.True);
            Assert.That(sorter.ClaimId, Is.Null);
            for (int i = 0; i < 20; i++) world.Tick(.1, Ambient);
            Assert.That(straight.Inventory.Total, Is.Zero);
            Assert.That(branch.Inventory.Count("ore"), Is.EqualTo(1));
            Assert.That(source.Inventory.Count("ore"), Is.EqualTo(3));
        }

        [Test]
        public static void EjectorLeavesReservedWarehouseStockUntilThePickupIsReleased()
        {
            var world = DungeonStory.Tests.WorldContracts.ContractFacilityContent.CreateWorld(4, 1,
                new CellData(TerrainKind.Ground, CellArea.Interior));
            var source = Place(world, "source", "warehouse", 0);
            var sender = Place(world, "sender", "ejector", 1);
            var belt = Place(world, "belt", "belt", 2);
            var sink = Place(world, "sink", "warehouse", 3);
            Assert.That(world.Facilities.TryDepositItem(source.Id, "ore", 2), Is.True);
            Assert.That(world.Facilities.ConfigureEjector(sender.Id, sink.Id, "ore", 2, 2), Is.True);
            Assert.That(source.Pickup.TryReserve("existing-carrier", "ore", 2, out var claim), Is.True);
            try
            {
                world.Tick(.5, Ambient);
                Assert.That(source.Inventory.Count("ore"), Is.EqualTo(2));
                Assert.That(belt.Inventory.Total + sink.Inventory.Total, Is.Zero);
                Assert.That(sender.UnitsDispatched, Is.Zero);
                claim.Release();
                world.Tick(.5, Ambient);
                Assert.That(source.Inventory.Count("ore"), Is.EqualTo(1));
                Assert.That(belt.Inventory.Count("ore"), Is.EqualTo(1));
                Assert.That(sender.UnitsDispatched, Is.EqualTo(1));
            }
            finally { claim.Release(); }
        }

        [Test]
        public static void FluidMovesOneSegmentPerTickAndRetainsTheRemainder()
        {
            var world = DungeonStory.Tests.WorldContracts.ContractFacilityContent.CreateWorld(3, 1, new CellData(TerrainKind.Ground, CellArea.Interior));
            var source = Place(world, "supply", "source-tank", 0);
            var pipe = Place(world, "pipe", "pipe", 1);
            var sink = Place(world, "sink", "tank", 2);
            int initial = sink.Definition.FluidCapacity - 1;
            Assert.That(world.Facilities.TryFillFluid(source.Id, "water", 10), Is.True);
            Assert.That(world.Facilities.TryFillFluid(sink.Id, "water", initial), Is.True);
            world.Tick(.1, Ambient);
            Assert.That(pipe.FluidUnits, Is.EqualTo(1));
            Assert.That(sink.FluidUnits, Is.EqualTo(initial));
            for (int i = 0; i < 20; i++) world.Tick(.1, Ambient);
            Assert.That(sink.FluidUnits, Is.EqualTo(initial + 1));
            Assert.That(source.FluidUnits + pipe.FluidUnits, Is.EqualTo(9));
        }
    }
}
