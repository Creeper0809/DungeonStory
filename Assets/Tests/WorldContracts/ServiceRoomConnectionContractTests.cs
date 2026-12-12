using System;
using System.Collections.Generic;
using DungeonStory.World.Environment;
using DungeonStory.World.Spatial;
using NUnit.Framework;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class ServiceRoomConnectionContractTests
    {
        private const string Gas = "gas.service-contract";
        private static CellCoord At(int x) => new(x, 0);
        private static BoundaryCoord Edge(int x) => new(x, 0, BoundaryAxis.Vertical);

        private static WorldGridSimulation World(bool services = false, bool open = false)
        {
            var cells = new CellData[7];
            for (int x = 0; x < cells.Length; x++)
                cells[x] = new CellData(TerrainKind.Ground, x == 6 ? CellArea.Blocked : CellArea.Interior);
            var edges = new List<BoundaryEdit>();
            foreach (int x in new[] { 0, 6, 7 })
                edges.Add(new BoundaryEdit(Edge(x), new CellBoundary(BoundaryKind.Wall)));
            foreach (int x in new[] { 2, 4 })
                edges.Add(new BoundaryEdit(Edge(x), new CellBoundary(open ? BoundaryKind.OpenDoor : BoundaryKind.ClosedDoor,
                    connectsServices: services)));
            for (int x = 0; x < cells.Length; x++)
            {
                edges.Add(new BoundaryEdit(new BoundaryCoord(x, 0, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Floor)));
                edges.Add(new BoundaryEdit(new BoundaryCoord(x, 1, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Roof)));
            }
            return new WorldGridSimulation(7, 1, cells, edges, Array.Empty<PlacementRequest>(),
                new[] { new GasDefinition(Gas, .5f, 1, halfLifeSeconds: 0) });
        }

        private static void Change(WorldGridSimulation world, int x, CellBoundary value)
        {
            Assert.That(world.TryChangeBoundaries(new[] { new BoundaryEdit(Edge(x), value) }, out _, out var reason),
                Is.True, reason.ToString());
        }

        private static float Read(WorldGridSimulation world, string channel, int x)
        {
            Assert.That(world.Environment.Query.TryGetValue(channel, At(x), out var value), Is.True);
            return value;
        }

        [TestCase(false)]
        [TestCase(true)]
        public void OrdinaryDoorsKeepSeparateServiceAreas_AndInvalidCellsAreRejected(bool open)
        {
            var world = World(open: open);
            Assert.That(world.Rooms.AreServiceConnected(At(0), At(1)), Is.True);
            Assert.That(world.Rooms.AreServiceConnected(At(0), At(2)), Is.False);
            Assert.That(world.Rooms.AreServiceConnected(At(0), At(4)), Is.False);
            Assert.That(world.Rooms.AreServiceConnected(At(-1), At(0)), Is.False);
            Assert.That(world.Rooms.AreServiceConnected(At(0), At(7)), Is.False);
            Assert.That(world.Rooms.AreServiceConnected(At(6), At(6)), Is.False);
            Assert.That(world.Rooms.AreServiceConnected(At(0), At(6)), Is.False);
        }

        [Test]
        public void ServiceDoorsConnectTransitively_AndDefinitionChangesInvalidateWithoutMergingRooms()
        {
            var world = World(services: true);
            Assert.That(world.Rooms.TryGetRoom(At(0), out var first), Is.True);
            Assert.That(world.Rooms.TryGetRoom(At(2), out var second), Is.True);
            Assert.That(world.Rooms.TryGetRoom(At(4), out var third), Is.True);
            Assert.That(first.Id, Is.Not.EqualTo(second.Id));
            Assert.That(second.Id, Is.Not.EqualTo(third.Id));
            Assert.That(first.Id, Is.Not.EqualTo(third.Id));
            Assert.That(world.Rooms.Count, Is.EqualTo(3));
            Assert.That(world.Rooms.AreServiceConnected(At(0), At(5)), Is.True);
            Assert.That(world.Rooms.AreServiceConnected(At(5), At(0)), Is.True);
            Assert.That(world.Rooms.AreInSameRoom(At(0), At(4)), Is.False);
            Assert.That(world.Rooms.Count, Is.EqualTo(3));

            long roomRevision = world.Rooms.Revision;
            Change(world, 4, new CellBoundary(BoundaryKind.ClosedDoor));
            Assert.That(world.Rooms.Revision, Is.EqualTo(roomRevision));
            Assert.That(world.Rooms.AreServiceConnected(At(0), At(2)), Is.True);
            Assert.That(world.Rooms.AreServiceConnected(At(0), At(4)), Is.False);
            Change(world, 2, new CellBoundary(BoundaryKind.ClosedDoor));
            Assert.That(world.Rooms.AreServiceConnected(At(0), At(2)), Is.False);

            Change(world, 2, new CellBoundary(BoundaryKind.Open));
            Assert.That(world.Rooms.AreInSameRoom(At(0), At(2)), Is.True);
            Assert.That(world.Rooms.AreServiceConnected(At(0), At(4)), Is.False);
            Change(world, 2, new CellBoundary(BoundaryKind.ClosedDoor, connectsServices: true));
            Assert.That(world.Rooms.AreInSameRoom(At(0), At(2)), Is.False);
            Assert.That(world.Rooms.AreServiceConnected(At(0), At(2)), Is.True);
            Assert.That(world.Rooms.AreServiceConnected(At(0), At(4)), Is.False);
        }

        [Test]
        public void DoorStateAndAdmissionChangesPreserveServiceConnection_AndWarmQueriesAllocateNothing()
        {
            var world = World(services: true);
            var door = world.Grid.GetBoundary(Edge(2));
            var admission = new DoorAdmission(DoorAdmissionMode.SelectedResidents, new[] { "resident.cook" });
            door = door.WithAdmission(admission).WithDoorOpen(true);
            Assert.That(door.ConnectsServices, Is.True);
            Assert.That(door.Admission, Is.EqualTo(admission));
            Change(world, 2, door);
            Assert.That(world.Rooms.AreServiceConnected(At(0), At(4)), Is.True);
            Change(world, 2, door.WithDoorOpen(false));
            Assert.That(world.Grid.GetBoundary(Edge(2)).ConnectsServices, Is.True);
            Assert.That(world.Rooms.AreServiceConnected(At(0), At(4)), Is.True);

            bool connected = true;
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 1000; i++) connected &= world.Rooms.AreServiceConnected(At(0), At(4));
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.That(connected, Is.True);
            Assert.That(allocated, Is.Zero);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ServiceConnectionPreservesDistinctRoomTemperatureGasAndLightBehavior(bool open)
        {
            var ordinary = World(open: open);
            var service = World(services: true, open: open);
            var emissions = new[]
            {
                new EnvironmentEmission(EnvironmentChannels.Temperature, At(0), 20),
                new EnvironmentEmission(Gas, At(0), 16)
            };
            ordinary.Environment.Emissions.Deposit(emissions);
            service.Environment.Emissions.Deposit(emissions);
            var ambient = new EnvironmentStepInputs(20, 70);
            for (int i = 0; i < 3; i++)
            {
                ordinary.AdvanceEnvironment(1, ambient);
                service.AdvanceEnvironment(1, ambient);
            }
            Assert.That(service.Rooms.AreServiceConnected(At(0), At(4)), Is.True);
            Assert.That(service.Rooms.AreInSameRoom(At(0), At(2)), Is.False);
            Assert.That(Read(service, EnvironmentChannels.Temperature, 0),
                Is.GreaterThan(Read(service, EnvironmentChannels.Temperature, 2)));
            if (open) Assert.That(Read(service, Gas, 2), Is.GreaterThan(0));
            else Assert.That(Read(service, Gas, 2), Is.EqualTo(0));
            foreach (string channel in new[] { EnvironmentChannels.Temperature, Gas, EnvironmentChannels.Light })
                for (int x = 0; x < 6; x++)
                    Assert.That(Read(service, channel, x), Is.EqualTo(Read(ordinary, channel, x)).Within(1e-6),
                        $"Service connectivity changed {channel} at {x}.");
        }

        [Test]
        public void ServiceConnectionOnWallIsRejected()
        {
            Assert.Throws<ArgumentException>(() => new CellBoundary(BoundaryKind.Wall, connectsServices: true));
        }
    }
}
