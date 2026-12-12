using DungeonStory.World.Authoring;
using DungeonStory.World.Environment;
using DungeonStory.World.Navigation;
using DungeonStory.World.Persistence;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;

namespace DungeonStory.Tests.WorldContracts
{
    public static class DefenseAreaContractTests
    {
        private static readonly EnvironmentStepInputs Air = new(20, 70);
        private static readonly Footprint Obstacle = new(new[] { new CellCoord(0, 0) }, OccupancyLayer.Structure,
            blocksMovement: true);

        public static void Verify()
        {
            RoomGuardTargetsOnlyItsEnclosedRoom();
            EntryTrapTriggersPerCrossingThroughReloadAndReentry();
            RoomChangesAndSpawningInsideDoNotTriggerEntry();
            EntryDischargesAgainstCurrentRoomOccupants();
            PulseRespectsRotation(0, 2, 1);
            PulseRespectsRotation(1, 1, 2);
        }

        [Test]
        public static void RoomGuardTargetsOnlyItsEnclosedRoom()
        {
            var world = Sandbox();
            Enclose(world, 2, 10);
            SetEdge(world, 7, 0, BoundaryAxis.Vertical, BoundaryKind.OpenDoor);
            Place(world, "room-guard", 6, 0);
            int nearer = Enter(world, 7, 0, 10);
            int farther = Enter(world, 2, 0, 6);

            world.Tick(.1, Air);
            Assert.That(Wounds(world, nearer), Is.Zero, "The open doorway separates the two enclosed rooms.");
            double firstWounds = Wounds(world, farther);
            Assert.That(firstWounds, Is.Positive);
            world = Reload(world);
            world.Tick(.5, Air);
            Assert.That(Wounds(world, farther), Is.EqualTo(firstWounds), "Reload must preserve the guard's remaining interval.");
            world.Tick(.5, Air);
            double secondWounds = Wounds(world, farther);
            Assert.That(secondWounds, Is.GreaterThan(firstWounds), "Guard should fire again after one second.");
            SetEdge(world, 4, 1, BoundaryAxis.Horizontal, BoundaryKind.Open);
            Assert.That(world.Rooms.IsExterior(new CellCoord(6, 0)), Is.True);
            world.Tick(1, Air);
            Assert.That(Wounds(world, farther), Is.EqualTo(secondWounds), "An unroofed room no longer qualifies.");
            Assert.That(Wounds(world, nearer), Is.Zero);
        }

        [Test]
        public static void EntryTrapTriggersPerCrossingThroughReloadAndReentry()
        {
            var world = Sandbox();
            Enclose(world, 2, 7);
            Place(world, "entry-trap", 2, 0);
            // Cell 4 blocks walking without dividing the room. Stairs force both actors
            // to leave the room at cell 3 and re-enter it at cell 6.
            Block(world, "detour", 4, 0);
            Stairs(world, "up", 3, 0, 1);
            Stairs(world, "down", 6, 1, 0);
            int first = Enter(world, 1, 0, 8);
            int second = Enter(world, 1, 0, 8);
            world.Tick(1.2, Air);
            double firstWounds = Wounds(world, first), secondWounds = Wounds(world, second);
            Assert.That(firstWounds, Is.Positive);
            Assert.That(secondWounds, Is.Positive, "Both arrivals in the same work step take damage.");
            Block(world, "stop", 3, 0);
            world.Tick(2, Air);
            Assert.That(world.Defense.Hits, Is.EqualTo(2), "Remaining inside must not repeat the entry damage.");

            var loaded = Reload(world);
            loaded.Tick(1, Air);
            Assert.That(loaded.Defense.Hits, Is.EqualTo(2), "Loading an invader inside the room must not trigger the trap.");
            Assert.That(loaded.TryRemove("stop", out _, out var failure), Is.True, failure.ToString());
            loaded.Tick(6.5, Air);
            Assert.That(Wounds(loaded, first), Is.GreaterThan(firstWounds));
            Assert.That(Wounds(loaded, second), Is.GreaterThan(secondWounds));
            loaded.Tick(3, Air);
            Assert.That(loaded.Defense.Escaped, Is.EqualTo(2));

            Enter(loaded, 1, 0, 2);
            loaded.Tick(1.2, Air);
            Assert.That(loaded.Defense.Hits, Is.EqualTo(5), "The final cell can trigger a trap before the actor escapes.");
            Assert.That(loaded.Defense.Escaped, Is.EqualTo(3));
        }

        [Test]
        public static void RoomChangesAndSpawningInsideDoNotTriggerEntry()
        {
            var world = Sandbox();
            Enclose(world, 2, 8);
            SetEdge(world, 5, 0, BoundaryAxis.Vertical, BoundaryKind.ClosedDoor);
            Place(world, "entry-trap", 3, 0);
            int inside = Enter(world, 3, 0, 2);
            int neighbor = Enter(world, 6, 0, 7);
            Block(world, "west-stop", 2, 0);
            Block(world, "east-stop", 7, 0);
            world.Tick(1, Air);
            SetEdge(world, 5, 0, BoundaryAxis.Vertical, BoundaryKind.OpenDoor);
            world.Tick(1, Air);
            SetEdge(world, 5, 0, BoundaryAxis.Vertical, BoundaryKind.Open);
            world.Tick(1, Air);
            Assert.That(world.Rooms.TryGetRoom(new CellCoord(3, 0), out var room), Is.True);
            Assert.That(world.Rooms.TryGetRoom(new CellCoord(6, 0), out var merged), Is.True);
            Assert.That(merged.Id, Is.EqualTo(room.Id));
            Assert.That(Wounds(world, inside), Is.Zero);
            Assert.That(Wounds(world, neighbor), Is.Zero, "A room merge under a stationary actor cannot trigger an entry trap.");
        }

        [Test]
        public static void EntryDischargesAgainstCurrentRoomOccupants()
        {
            var world = Sandbox();
            Enclose(world, 3, 9);
            Place(world, "room-discharge-trap", 4, 0);
            int occupant = Enter(world, 7, 0, 9);
            int outside = Enter(world, 10, 0, 11);
            int arriving = Enter(world, 2, 0, 6);
            Block(world, "hold-occupant", 8, 0);
            Block(world, "hold-outsider", 11, 0);
            world.Tick(1.1, Air);
            Assert.That(world.Defense.Shots, Is.EqualTo(1));
            double occupantWounds = Wounds(world, occupant), arrivingWounds = Wounds(world, arriving);
            Assert.That(occupantWounds, Is.Positive);
            Assert.That(arrivingWounds, Is.Positive);
            Assert.That(Wounds(world, outside), Is.Zero);

            world = Reload(world);
            world.Tick(.1, Air);
            Assert.That(world.Defense.Hits, Is.EqualTo(2), "Restoring occupants does not discharge the room.");
            int newcomer = Enter(world, 2, 0, 6);
            world.Tick(1.1, Air);
            Assert.That(world.Defense.Shots, Is.EqualTo(2));
            Assert.That(world.Defense.Hits, Is.EqualTo(5));
            Assert.That(Wounds(world, occupant), Is.GreaterThan(occupantWounds));
            Assert.That(Wounds(world, arriving), Is.GreaterThan(arrivingWounds));
            Assert.That(Wounds(world, newcomer), Is.Positive);
            Assert.That(Wounds(world, outside), Is.Zero);
        }

        [TestCase(0, 2, 1)]
        [TestCase(1, 1, 2)]
        public static void PulseRespectsRotation(int rotation, int halfWidth, int halfHeight)
        {
            var world = Sandbox();
            for (int y = 1; y <= 6; y++)
                for (int x = 1; x <= 10; x++)
                    SetEdge(world, x, y, BoundaryAxis.Horizontal, BoundaryKind.Floor);
            const int cx = 5, cy = 3;
            Place(world, "shock-plate", cx, cy, rotation);
            var cells = new[] { new CellCoord(cx - halfWidth, cy - halfHeight), new CellCoord(cx + halfWidth, cy + halfHeight),
                new CellCoord(cx - halfWidth - 1, cy), new CellCoord(cx + halfWidth + 1, cy),
                new CellCoord(cx, cy - halfHeight - 1), new CellCoord(cx, cy + halfHeight + 1) };
            var actors = new int[cells.Length];
            for (int i = 0; i < cells.Length; i++)
                actors[i] = Enter(world, cells[i].X, cells[i].Y, 10);
            foreach (var cell in cells)
                SetEdge(world, cell.X + 1, cell.Y, BoundaryAxis.Vertical, BoundaryKind.ClosedDoor);
            world.Tick(.1, Air);
            var firstPulse = new double[actors.Length];
            for (int i = 0; i < actors.Length; i++)
            {
                firstPulse[i] = Wounds(world, actors[i]);
                Assert.That(firstPulse[i], i < 2 ? Is.Positive : Is.Zero, $"rotation {rotation}, cell {cells[i]}");
            }
            world = Reload(world);
            world.Tick(1.9, Air);
            for (int i = 0; i < actors.Length; i++)
                Assert.That(Wounds(world, actors[i]), Is.EqualTo(firstPulse[i]), "Reload must preserve the pulse interval.");
            world.Tick(.1, Air);
            for (int i = 0; i < actors.Length; i++)
                Assert.That(Wounds(world, actors[i]), i < 2 ? Is.GreaterThan(firstPulse[i]) : Is.Zero,
                    $"rotation {rotation}, cell {cells[i]}");
        }

        private static GridWorld Reload(GridWorld world)
        {
            var save = GridWorldPersistence.CaptureForSceneReload(world);
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(save, world, out var loaded, out var error), Is.True, error);
            return loaded;
        }

        private static GridWorld Sandbox() => AssetDatabase.LoadAssetAtPath<GridDefinitionSO>(
            "Assets/Settings/World/GridSandbox.asset").CreateWorld();

        private static void Enclose(GridWorld world, int first, int last)
        {
            SetEdge(world, first, 0, BoundaryAxis.Vertical, BoundaryKind.OpenDoor);
            SetEdge(world, last + 1, 0, BoundaryAxis.Vertical, BoundaryKind.OpenDoor);
            for (int x = first; x <= last; x++)
                SetEdge(world, x, 1, BoundaryAxis.Horizontal, BoundaryKind.Floor);
            Assert.That(world.Rooms.IsExterior(new CellCoord(first, 0)), Is.False);
        }

        private static void SetEdge(GridWorld world, int x, int y, BoundaryAxis axis, BoundaryKind kind) =>
            Assert.That(world.TryChangeBoundary(new BoundaryCoord(x, y, axis), new CellBoundary(kind), out _, out var why),
                Is.True, why.ToString());

        private static void Place(GridWorld world, string kind, int x, int y, int rotation = 0) =>
            Assert.That(world.Facilities.TryPlaceForSetup(kind, kind, new CellCoord(x, y), rotation, out var error), Is.True, error);

        private static int Enter(GridWorld world, int x, int y, int goalX)
        {
            Assert.That(world.Defense.TryEnter("invader:brute", new CellCoord(x, y), new CellCoord(goalX, y)), Is.True);
            return world.Defense.Entered;
        }

        private static void Block(GridWorld world, string id, int x, int y) =>
            Assert.That(world.TryPlace(new PlacementRequest(id, new CellCoord(x, y), Obstacle), out _, out var why), Is.True, why.ToString());

        private static void Stairs(GridWorld world, string id, int x, int fromY, int toY) =>
            Assert.That(world.TryAddTraversalLink(new TraversalLink(id, new CellCoord(x, fromY), new CellCoord(x, toY),
                TraversalKind.Stairs, 100, false), out var why), Is.True, why.ToString());

        private static double Wounds(GridWorld world, int id)
        {
            for (int i = 0; i < world.Defense.ActiveCount; i++)
            {
                var actor = world.Defense.ReadInvader(i);
                if (actor.Id == id) return DefenseContractTests.Wounds(world, id);
            }
            throw new AssertionException($"Missing active invader {id}.");
        }
    }
}
