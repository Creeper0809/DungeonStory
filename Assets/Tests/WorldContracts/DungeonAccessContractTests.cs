using System;
using System.Linq;
using DungeonStory.World.Environment;
using DungeonStory.World.Industry;
using DungeonStory.World.Persistence;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;

namespace DungeonStory.Tests.WorldContracts
{
    public static class DungeonAccessContractTests
    {
        private const string Water = "drinking-water";
        private static readonly CellCoord Entry = new(0, 0);
        private static readonly EnvironmentStepInputs Ambient = new(20, 70);

        [Test]
        public static void NoCoreAllowsCommerceAndAnyConnectedCoreKeepsTheDungeonAccessible()
        {
            var commerce = Commerce();
            AssertAccess(commerce, 0, 0, false);
            Assert.That(commerce.Shops.CanAdmitNewCustomers, Is.True);
            Assert.That(commerce.Shops.TryAdmit(Entry, 10, 1), Is.True);

            var world = World();
            var first = PlaceCore(world, "first-core", 8);
            var second = PlaceCore(world, "second-core", 16);
            AssertAccess(world, 2, 2, false);
            Enclose(world, second);
            AssertAccess(world, 2, 1, false);
            Assert.That(world.Shops.CanAdmitNewCustomers, Is.True);
            Enclose(world, first);
            AssertAccess(world, 2, 0, true);
            Assert.That(world.Shops.CanAdmitNewCustomers, Is.False);
            long revision = world.DungeonAccess.Revision;
            Assert.That(world.DungeonAccess.Revision, Is.EqualTo(revision));
        }

        [Test]
        public static void SealingOnlyTheCoreStopsNewArrivalsButPreservesTheCurrentSaleDepartureAndJsonEntrance()
        {
            var world = Commerce();
            var core = PlaceCore(world, "core", 16);
            AssertAccess(world, 1, 1, false);
            Assert.That(world.TryOpenPatronEntrance(Entry, 10, out var reason), Is.True, reason);
            Assert.That(world.Shops.TryAdmit(Entry, 10, 1), Is.True);
            string customer = world.Shops.Customers.Single().CharacterId;
            Enclose(world, core);
            AssertAccess(world, 1, 0, true);
            Assert.That(world.Shops.CanAdmitNewCustomers, Is.False);

            var before = ResidentNeedTests.Save(world);
            var stock = Shelf(world);
            Assert.That(world.Shops.TryAdmit(Entry, 10, 1), Is.False);
            Assert.That(world.Shops.TotalAdmitted, Is.EqualTo(1));
            Assert.That(world.Shops.Customers.Single().CharacterId, Is.EqualTo(customer));
            Assert.That(Shelf(world).Count(Water), Is.EqualTo(stock.Count(Water)));
            Assert.That(Shelf(world).Available(Water), Is.EqualTo(stock.Available(Water)));
            Assert.That(ResidentNeedTests.Save(world).shops.nextTicket, Is.EqualTo(before.shops.nextTicket));

            Until(world, () => world.Shops.TotalExited == 1, "The customer admitted before closure must finish shopping and leave.");
            Assert.That(world.Shops.CompletedSales, Is.EqualTo(1));
            Assert.That(world.Shops.Revenue, Is.GreaterThan(0));
            Assert.That(world.Shops.TotalAdmitted, Is.EqualTo(1));
            Assert.That(world.Shops.ReturnedUnits, Is.Zero);
            Assert.That(Shelf(world).Count(Water), Is.EqualTo(stock.Count(Water) - 1));
            Assert.That(world.Patrons.TryRead(customer, out var patron), Is.True);
            Assert.That(patron.IsVisiting, Is.False);

            world = Reload(world);
            AssertAccess(world, 1, 0, true);
            Assert.That(world.PatronEntrance, Is.EqualTo(Entry));
            Assert.That(world.Shops.CanAdmitNewCustomers, Is.False);
            Assert.That(world.Shops.CompletedSales, Is.EqualTo(1));
            Assert.That(world.Shops.TotalExited, Is.EqualTo(1));
            Assert.That(Shelf(world).Count(Water), Is.EqualTo(stock.Count(Water) - 1));

            var door = new BoundaryCoord(core.Cell.X - 1, 0, BoundaryAxis.Vertical);
            Edge(world, door, new CellBoundary(BoundaryKind.ClosedDoor, admission: new DoorAdmission(DoorAdmissionMode.Residents)));
            long topology = world.Grid.Revision;
            long integrity = world.Construction.BoundaryIntegrityRevision;
            AssertAccess(world, 1, 1, false);
            Assert.That(world.Shops.CanAdmitNewCustomers, Is.True);
            Assert.That(world.Grid.Revision, Is.EqualTo(topology), "Structural eligibility must not open or damage a boundary.");
            Assert.That(world.Grid.GetBoundary(door).Kind, Is.EqualTo(BoundaryKind.ClosedDoor));
            Assert.That(world.Construction.BoundaryIntegrityRevision, Is.EqualTo(integrity));
            AssertIntactDoor(world, door);
            Assert.That(world.Shops.TryAdmit(Entry, 10, 1), Is.True);
            Assert.That(world.Shops.TotalAdmitted, Is.EqualTo(2));
            Assert.That(world.Grid.GetBoundary(door).Kind, Is.EqualTo(BoundaryKind.ClosedDoor));
        }

        [TestCase(DoorAdmissionMode.Everyone, true)]
        [TestCase(DoorAdmissionMode.Residents, false)]
        public static void ExteriorDoorQueriesAreReadOnlyAndActualCustomerArrivalHonorsAdmission(DoorAdmissionMode admission, bool allowed)
        {
            var world = Commerce();
            Wall(world, 0);
            Wall(world, world.Grid.Width);
            var door = new BoundaryCoord(0, 0, BoundaryAxis.Vertical);
            Edge(world, door, new CellBoundary(BoundaryKind.ClosedDoor, admission: new DoorAdmission(admission)));
            long topology = world.Grid.Revision;
            long integrity = world.Construction.BoundaryIntegrityRevision;
            Assert.That(world.Shops.TryResolveEntrance(new CellCoord(3, 0), out var entrance), Is.EqualTo(allowed));
            if (allowed) Assert.That(entrance, Is.EqualTo(Entry));
            Assert.That(world.Grid.GetBoundary(door).Kind, Is.EqualTo(BoundaryKind.ClosedDoor));
            Assert.That(world.Grid.Revision, Is.EqualTo(topology));
            Assert.That(world.Shops.TryAdmit(new CellCoord(3, 0), 10, 1), Is.EqualTo(allowed));
            Assert.That(world.Grid.GetBoundary(door).Kind, Is.EqualTo(BoundaryKind.ClosedDoor));
            Assert.That(world.Construction.BoundaryIntegrityRevision, Is.EqualTo(integrity));
            AssertIntactDoor(world, door);
            if (!allowed)
            {
                Assert.That(world.Shops.TotalAdmitted, Is.Zero);
                Assert.That(Shelf(world).Count(Water), Is.EqualTo(2));
                return;
            }
            Assert.That(world.Shops.Customers.Single().ArrivalOffsetX, Is.LessThan(0));
            Until(world, () => world.Grid.GetBoundary(door).Kind == BoundaryKind.OpenDoor,
                "Actual exterior arrival must open its permitted door through the shared passage command.");
            Until(world, () => world.Shops.Customers.Single().ArrivalOffsetX == 0,
                "The admitted visitor must finish the outside approach.");
            Assert.That(world.Shops.TotalAdmitted, Is.EqualTo(1));
        }

        private static GridWorld World() => PatronageTests.World(routine => ResidentNeedTests.HoldNeedsAtFraction(routine), height: 3);

        private static GridWorld Commerce()
        {
            var world = World();
            Assert.That(world.Facilities.TryPlaceForSetup("shelf", "shop-shelf", new CellCoord(3, 0), 0, out var reason), Is.True, reason);
            Assert.That(world.Facilities.TryPlaceForSetup("checkout", "shop-checkout", new CellCoord(9, 0), 0, out reason), Is.True, reason);
            Assert.That(world.Facilities.TryDepositItem("shelf", Water, 2), Is.True);
            Assert.That(world.Shops.TryAssignCashier("checkout", ResidentNeedTests.Person), Is.True);
            return world;
        }

        private static FacilitySnapshot PlaceCore(GridWorld world, string id, int x)
        {
            var definition = world.Facilities.Definitions.First(value => value.CoreCapacity > 0);
            var shape = definition.ShapeAt(0);
            Assert.That(x + shape.MaxX + 2, Is.LessThanOrEqualTo(world.Grid.Width));
            Assert.That(shape.MaxY, Is.LessThan(world.Grid.Height));
            Assert.That(world.Facilities.TryPlaceForSetup(id, definition.Id, new CellCoord(x, 0), 0, out var reason), Is.True, reason);
            Assert.That(world.Facilities.TryGetSnapshot(id, out var core), Is.True);
            return core;
        }

        private static void Enclose(GridWorld world, FacilitySnapshot core)
        {
            var shape = core.Definition.ShapeAt(core.Rotation);
            Wall(world, core.Cell.X - 1);
            Wall(world, core.Cell.X + shape.MaxX + 2);
        }

        private static void Wall(GridWorld world, int x)
        {
            var definition = world.Construction.BoundaryDefinitions.First(value => value.Kind == BoundaryKind.Wall);
            var walls = Enumerable.Range(0, world.Grid.Height).Select(y =>
                new BoundaryEdit(new BoundaryCoord(x, y, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.Wall, profile: definition.Profile))).ToArray();
            Assert.That(world.TryChangeBoundaries(walls, out _, out var failure), Is.True, failure.ToString());
        }

        private static void Edge(GridWorld world, BoundaryCoord edge, CellBoundary boundary)
        {
            var definition = world.Construction.BoundaryDefinitions.First(value => value.Kind == boundary.Kind && value.ConnectsServices == boundary.ConnectsServices);
            boundary = boundary.WithProfile(definition.Profile);
            Assert.That(world.TryChangeBoundary(edge, boundary, out _, out var failure), Is.True, failure.ToString());
        }

        private static void AssertIntactDoor(GridWorld world, BoundaryCoord door)
        {
            Assert.That(world.Construction.TryReadBoundaryIntegrity(door, out var state), Is.True);
            Assert.That(state.Health, Is.EqualTo(state.MaximumHealth));
            Assert.That(state.Broken, Is.False);
        }

        private static void AssertAccess(GridWorld world, int cores, int connected, bool blocked)
        {
            var access = world.DungeonAccess;
            Assert.That(access.CoreCount, Is.EqualTo(cores));
            Assert.That(access.ConnectedCoreCount, Is.EqualTo(connected));
            Assert.That(access.IsBlocked, Is.EqualTo(blocked));
        }

        private static DungeonStory.World.Inventory.InventorySnapshot Shelf(GridWorld world)
        {
            Assert.That(world.Facilities.TryGetSnapshot("shelf", out var shelf), Is.True);
            return shelf.Inventory;
        }

        private static GridWorld Reload(GridWorld world)
        {
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(ResidentNeedTests.Save(world), world, out var restored, out var reason), Is.True, reason);
            return restored;
        }

        private static void Until(GridWorld world, Func<bool> complete, string message)
        {
            for (int i = 0; i < 1200 && !complete(); i++) world.Tick(.1, Ambient);
            Assert.That(complete(), Is.True, message);
        }
    }
}
