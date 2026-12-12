using System;
using DungeonStory.World.Authoring;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Navigation;
using DungeonStory.World.Persistence;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace DungeonStory.Tests.WorldContracts
{
    public static class WorldEntranceContractTests
    {
        public static void Verify()
        {
            InteriorHintsResolveToNearestReachableSide();
            ExteriorWallChangesAreObservedWithoutAnInteriorFallback();
            ExteriorDoorsRespectAccessAndOpeningCapability();
            ExteriorApproachChecksTheWholeStandingHeight();
            ArrivalConsumesOnlyTravelTimeAtTheGivenSpeed();
            InvalidSavedArrivalOffsetsAreRejected();
            ScheduledRaidEntersBeforeBlockedInteriorTargetAndResumesAfterReload(BoundaryKind.Wall);
            ScheduledRaidEntersBeforeBlockedInteriorTargetAndResumesAfterReload(BoundaryKind.ClosedDoor);
            ClosedExteriorRaidEntryPreservesRemainingUntilOpened();
        }

        [Test]
        public static void InteriorHintsResolveToNearestReachableSide()
        {
            var world = World();
            var entrances = new WorldEntrance(world.Grid, world.Navigation);
            var policy = new TraversalPolicy(standingHeightCells: 1);
            Assert.That(entrances.TryResolve(new CellCoord(2, 0), policy, out var left), Is.True);
            Assert.That(left, Is.EqualTo(new CellCoord(0, 0)));
            Assert.That(entrances.TryResolve(new CellCoord(6, 0), policy, out var right), Is.True);
            Assert.That(right, Is.EqualTo(new CellCoord(8, 0)));
            Assert.That(entrances.TryResolve(new CellCoord(-1, 0), policy, out _), Is.False);
            Assert.That(entrances.TryResolve(new CellCoord(9, 0), policy, out _), Is.False);
            Assert.That(entrances.CanEnter(new CellCoord(2, 0), policy), Is.False);
        }

        [Test]
        public static void ExteriorWallChangesAreObservedWithoutAnInteriorFallback()
        {
            var world = World();
            var entrances = new WorldEntrance(world.Grid, world.Navigation);
            var policy = new TraversalPolicy(standingHeightCells: 1);
            Edge(world, 0, 0, BoundaryKind.Wall);
            Assert.That(entrances.TryResolve(new CellCoord(2, 0), policy, out var entry), Is.True);
            Assert.That(entry, Is.EqualTo(new CellCoord(8, 0)));
            Edge(world, 9, 0, BoundaryKind.Wall);
            Assert.That(entrances.TryResolve(new CellCoord(2, 0), policy, out _), Is.False);
            Edge(world, 0, 0, BoundaryKind.Open);
            Assert.That(entrances.TryResolve(new CellCoord(2, 0), policy, out entry), Is.True);
            Assert.That(entry, Is.EqualTo(new CellCoord(0, 0)));
        }

        [Test]
        public static void ExteriorDoorsRespectAccessAndOpeningCapability()
        {
            var world = World();
            var entrances = new WorldEntrance(world.Grid, world.Navigation);
            var left = new CellCoord(0, 0);
            Edge(world, 0, 0, BoundaryKind.ClosedDoor, 1);
            Assert.That(entrances.CanEnter(left, new TraversalPolicy(access: 0, standingHeightCells: 1)), Is.False);
            Assert.That(entrances.CanEnter(left, new TraversalPolicy(canOpenDoors: false, access: 1, standingHeightCells: 1)), Is.False);
            var permitted=new TraversalPolicy(access:1,standingHeightCells:1);
            Assert.That(entrances.CanEnter(left,permitted),Is.True,"Eligibility includes an authorized door opening.");
            Assert.That(world.Grid.GetBoundary(new BoundaryCoord(0,0,BoundaryAxis.Vertical)).Kind,Is.EqualTo(BoundaryKind.ClosedDoor));
            Assert.That(entrances.TryEnter(left,permitted),Is.False,"No actual opener is bound to this query-only entrance.");
            int opened=0;
            var physical=new WorldEntrance(world.Grid,world.Navigation,edge=>
            {
                opened++;
                return world.TryChangeBoundaries(new[]{new BoundaryEdit(edge,world.Grid.GetBoundary(edge).WithDoorOpen(true))},out _,out _);
            });
            Assert.That(physical.CanEnter(left,permitted),Is.True);
            Assert.That(opened,Is.Zero,"The query must not issue an open command.");
            Assert.That(physical.TryEnter(left,permitted),Is.True);
            Assert.That(opened,Is.EqualTo(1));
            Edge(world, 0, 0, BoundaryKind.OpenDoor, 1);
            Assert.That(entrances.CanEnter(left, new TraversalPolicy(access: 0, standingHeightCells: 1)), Is.False);
            Assert.That(entrances.CanEnter(left, new TraversalPolicy(access: 1, standingHeightCells: 1)), Is.True);
        }

        [Test]
        public static void ExteriorApproachChecksTheWholeStandingHeight()
        {
            var world = World(3);
            var entrances = new WorldEntrance(world.Grid, world.Navigation);
            var left = new CellCoord(0, 0);
            Edge(world, 0, 1, BoundaryKind.Wall);
            Assert.That(entrances.CanEnter(left, new TraversalPolicy(standingHeightCells: 1)), Is.True);
            Assert.That(entrances.CanEnter(left, new TraversalPolicy(standingHeightCells: 2)), Is.False);
            Edge(world, 0, 1, BoundaryKind.Open);
            Assert.That(entrances.CanEnter(left, new TraversalPolicy(standingHeightCells: 2)), Is.True);
            Edge(world, 0, 0, BoundaryKind.OpenDoor);
            Edge(world, 0, 1, BoundaryKind.Wall);
            Assert.That(entrances.CanEnter(left, new TraversalPolicy(standingHeightCells: 2)), Is.True,
                "An open door shares the navigation-owned two-cell opening.");
            var shallowWorld = World(1);
            Assert.That(new WorldEntrance(shallowWorld.Grid, shallowWorld.Navigation).CanEnter(left,
                new TraversalPolicy(standingHeightCells: 2)), Is.True, "Open sky above the grid is not an out-of-bounds wall.");
        }

        [Test]
        public static void ArrivalConsumesOnlyTravelTimeAtTheGivenSpeed()
        {
            double left = WorldEntrance.StartOffset(new CellCoord(0, 0));
            double right = WorldEntrance.StartOffset(new CellCoord(8, 0));
            Assert.That(left, Is.EqualTo(-2));
            Assert.That(right, Is.EqualTo(2));
            double seconds = .5;
            Assert.That(WorldEntrance.Advance(ref left, 2, ref seconds), Is.False);
            Assert.That(left, Is.EqualTo(-1));
            Assert.That(seconds, Is.Zero);
            seconds = 1;
            Assert.That(WorldEntrance.Advance(ref left, 2, ref seconds), Is.True);
            Assert.That(left, Is.Zero);
            Assert.That(seconds, Is.EqualTo(.5));
            seconds = 1;
            Assert.That(WorldEntrance.Advance(ref right, 0, ref seconds), Is.False);
            Assert.That(right, Is.EqualTo(2));
            Assert.That(seconds, Is.EqualTo(1));
            Assert.That(WorldEntrance.Advance(ref right, 4, ref seconds), Is.True);
            Assert.That(seconds, Is.EqualTo(.5));
        }

        [Test]
        public static void InvalidSavedArrivalOffsetsAreRejected()
        {
            var left = new CellCoord(0, 0);
            var right = new CellCoord(8, 0);
            Assert.DoesNotThrow(() => WorldEntrance.ValidateOffset(-1, left, left, 9));
            Assert.DoesNotThrow(() => WorldEntrance.ValidateOffset(1, right, right, 9));
            Assert.DoesNotThrow(() => WorldEntrance.ValidateOffset(0, new CellCoord(4, 0), left, 9));
            foreach (double offset in new[] { double.NaN, double.PositiveInfinity, -2.01, 2.01 })
                Assert.Throws<ArgumentException>(() => WorldEntrance.ValidateOffset(offset, left, left, 9));
            Assert.Throws<ArgumentException>(() => WorldEntrance.ValidateOffset(1, left, left, 9));
            Assert.Throws<ArgumentException>(() => WorldEntrance.ValidateOffset(-1, right, right, 9));
            Assert.Throws<ArgumentException>(() => WorldEntrance.ValidateOffset(-1, new CellCoord(1, 0), left, 9));
        }

        [TestCase(BoundaryKind.Wall)]
        [TestCase(BoundaryKind.ClosedDoor)]
        public static void ScheduledRaidEntersBeforeBlockedInteriorTargetAndResumesAfterReload(BoundaryKind obstruction)
        {
            var world = RaidWorld();
            RaidEdge(world, 4, obstruction);
            Assert.That(world.Defense.TryScheduleRaid("core-siege", "core", "invader:scout",
                new CellCoord(0, 0), 1, .3, out var reason), Is.True, reason);
            UntilRaid(world, () => world.Defense.Entered == 1);
            Assert.That(world.Defense.ActiveCount, Is.EqualTo(1));
            Assert.That(world.Defense.TryReadRaid(out var admitted), Is.True);
            Assert.That(admitted.Remaining, Is.Zero);
            Assert.That(admitted.EntryBlocked, Is.False);
            string character = world.Defense.ReadInvader(0).CharacterId;
            world.Tick(10, new EnvironmentStepInputs(20, 70));
            Assert.That(world.Defense.ReadInvader(0).X, Is.LessThan(4), "Blocked raiders must stay outside the sealed target area.");
            Assert.That(world.Defense.CoreStrikes, Is.Zero);
            Assert.That(world.Shops.TryReopen(), Is.False);

            world = ReloadRaid(world);
            world.Tick(2, new EnvironmentStepInputs(20, 70));
            world = ReloadRaid(world);
            Assert.That(world.Defense.Entered, Is.EqualTo(1));
            Assert.That(world.Defense.ActiveCount, Is.EqualTo(1));
            Assert.That(world.Defense.ReadInvader(0).CharacterId, Is.EqualTo(character));
            Assert.That(world.Defense.CoreStrikes, Is.Zero);
            Assert.That(world.Defense.TryReadRaid(out var restored), Is.True);
            Assert.That(restored.Remaining, Is.Zero);

            // Remove the barrier so the passage stays open beyond the normal one-second door auto-close delay.
            RaidEdge(world, 4, BoundaryKind.Open);
            UntilRaid(world, () => world.Defense.CoreStrikes > 0);
            Assert.That(world.Facilities.TryGetSnapshot("core", out var core), Is.True);
            Assert.That(core.CoreHealth, Is.LessThan(30));
            Assert.That(world.Defense.Entered, Is.EqualTo(1), "Opening the route must resume the existing raider.");
        }

        [Test]
        public static void ClosedExteriorRaidEntryPreservesRemainingUntilOpened()
        {
            var world = RaidWorld();
            Assert.That(world.Defense.TryScheduleRaid("core-siege", "core", "invader:scout",
                new CellCoord(0, 0), 1, .3, out var reason), Is.True, reason);
            RaidEdge(world, 0, BoundaryKind.ClosedDoor);
            UntilRaid(world, () => world.Defense.TryReadRaid(out var raid) && raid.EntryBlocked);
            world = ReloadRaid(world);
            Assert.That(world.Defense.Entered, Is.Zero);
            Assert.That(world.Defense.ActiveCount, Is.Zero);
            Assert.That(world.Defense.TryReadRaid(out var blocked), Is.True);
            Assert.That(blocked.Remaining, Is.EqualTo(1));
            Assert.That(blocked.EntryBlocked, Is.True);
            RaidEdge(world, 0, BoundaryKind.OpenDoor);
            UntilRaid(world, () => world.Defense.Entered == 1);
            Assert.That(world.Defense.ActiveCount, Is.EqualTo(1));
        }

        private static GridWorld RaidWorld()
        {
            var world = AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>(
                "Assets/Settings/World/SandboxContent/WorldCatalog.asset").CreateWorld(20, 3,
                new CellData(TerrainKind.Ground, CellArea.Interior));
            Assert.That(world.Facilities.TryPlaceForSetup("core", "dungeon-core", new CellCoord(6, 0), 0, out var error), Is.True, error);
            return world;
        }

        private static void RaidEdge(GridWorld world, int x, BoundaryKind kind) =>
            Assert.That(world.TryChangeBoundary(new BoundaryCoord(x, 0, BoundaryAxis.Vertical),
                new CellBoundary(kind), out _, out _), Is.True);

        private static GridWorld ReloadRaid(GridWorld world)
        {
            var saved = GridWorldPersistence.CaptureForSceneReload(world);
            var data = JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(saved));
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(data, world, out var restored, out var error), Is.True, error);
            return restored;
        }

        private static void UntilRaid(GridWorld world, Func<bool> condition)
        {
            for (int step = 0; step < 1800 && !condition(); step++) world.Tick(.1, new EnvironmentStepInputs(20, 70));
            if (condition()) return;
            string details = $"Entered={world.Defense.Entered}, active={world.Defense.ActiveCount}, strikes={world.Defense.CoreStrikes}";
            if (world.Defense.TryReadRaid(out var raid))
                details += $", remaining={raid.Remaining}, entryBlocked={raid.EntryBlocked}";
            for (int index = 0; index < world.Defense.ActiveCount; index++)
            {
                var actor = world.Defense.ReadInvader(index);
                details += $"; invader={actor.CharacterId}, position=({actor.X},{actor.Y}), arrivalOffset={actor.ArrivalOffsetX}, " +
                    $"activity={actor.Activity}, readiness={actor.Readiness}, downed={actor.IsDowned}, speed={actor.WalkingCellsPerSecond}, " +
                    $"objective={actor.ObjectiveId}, target={actor.TargetId}";
            }
            Assert.Fail("Expected raid transition did not occur. " + details);
        }

        private static WorldGridSimulation World(int height = 1) => new(9, height,
            new CellData(TerrainKind.Ground, CellArea.Interior),
            Array.AsReadOnly(new[] { new GasDefinition(EnvironmentChannels.Smoke, .1f, 1) }));

        private static void Edge(WorldGridSimulation world, int x, int y, BoundaryKind kind, uint access = 0)
        {
            Assert.That(world.TryChangeBoundaries(new[] { new BoundaryEdit(
                new BoundaryCoord(x, y, BoundaryAxis.Vertical), new CellBoundary(kind, access)) }, out _, out var failure),
                Is.True, failure.ToString());
        }
    }
}
