using System;
using System.Collections.Generic;
using System.IO;
using DungeonStory.World.Environment;
using DungeonStory.World.Navigation;
using DungeonStory.World.Persistence;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEngine;

namespace DungeonStory.Tests.WorldContracts
{
    [TestFixture]
    public sealed class SpatialAuditTests
    {
        private static readonly CellData Ground = new CellData(TerrainKind.Ground, CellArea.Interior);
        private static readonly GasDefinition[] Gases = { new GasDefinition(EnvironmentChannels.Smoke, 0, 1) };

        [Test]
        public static void Verify()
        {
            RestoreUsesFreshModules();
            ExtensionFailuresAndReentry();
            ReusedEnvironmentSourcesFollowRoomChanges();
            FieldAndRouteQueries();
            SightThroughCellsAndBoundaries();
            CoordinatesAndFaultedBoundaries();
        }

        private static void SightThroughCellsAndBoundaries()
        {
            var core = new WorldGridSimulation(3, 2, Ground, Gases);
            var origin = new CellCoord(0, 0);
            var neighbour = new CellCoord(1, 0);
            var diagonal = new CellCoord(1, 1);
            var distant = new CellCoord(2, 1);
            var door = new BoundaryCoord(1, 0, BoundaryAxis.Vertical);
            SetEdge(door, BoundaryKind.ClosedDoor);
            BothWays(core.Grid, origin, neighbour, false);
            SetEdge(door, BoundaryKind.OpenDoor);
            BothWays(core.Grid, origin, neighbour, true);
            BothWays(core.Grid, origin, diagonal, true);
            SetEdge(new BoundaryCoord(1, 1, BoundaryAxis.Vertical), BoundaryKind.Wall);
            BothWays(core.Grid, origin, diagonal, false); // The ray touches the wall endpoint.
            BothWays(core.Grid, origin, distant, true); // The shallower ray misses that wall.
            SetEdge(new BoundaryCoord(1, 1, BoundaryAxis.Horizontal), BoundaryKind.Floor);
            BothWays(core.Grid, origin, distant, false);

            var blocked = new CellData(TerrainKind.Ground, CellArea.Blocked);
            var map = new WorldGridSimulation(2, 2, new[] { Ground, blocked, Ground, Ground },
                Array.Empty<BoundaryEdit>(), Array.Empty<PlacementRequest>(), Gases);
            BothWays(map.Grid, origin, diagonal, false);
            BothWays(map.Grid, origin, neighbour, false);
            BothWays(map.Grid, origin, new CellCoord(0, 1), true);
            Assert.That(map.Grid.HasLineOfSight(origin, origin), Is.True);
            Assert.That(map.Grid.HasLineOfSight(neighbour, neighbour), Is.False);
            BothWays(map.Grid, origin, new CellCoord(-1, 0), false);

            void SetEdge(BoundaryCoord edge, BoundaryKind kind) =>
                Assert.That(core.TryChangeBoundaries(new[] { new BoundaryEdit(edge, new CellBoundary(kind)) }, out _, out _), Is.True);

            static void BothWays(DungeonStory.World.Spatial.Grid grid, CellCoord a, CellCoord b, bool visible)
            {
                Assert.That(grid.HasLineOfSight(a, b), Is.EqualTo(visible));
                Assert.That(grid.HasLineOfSight(b, a), Is.EqualTo(visible));
            }
        }

        private static void RestoreUsesFreshModules()
        {
            var live = new WorldGridSimulation(2, 1, Ground, Gases);
            live.RegisterEnvironmentModule(new Probe());
            live.AdvanceEnvironment(.25, new EnvironmentStepInputs(20, 70,
                new[] { new EnvironmentSource(default, EnvironmentChannels.Smoke, 40) }));
            var records = live.CaptureEnvironment();
            var restored = Restore(records, new Probe());
            Assert.That(restored.Environment.Query.TryGetValue(EnvironmentChannels.Smoke, default, out float smoke), Is.True);
            Assert.That(smoke, Is.EqualTo(10));

            // An invalid built-in record must not run a custom restore, even if its
            // record appears first in the input. The running world's clock stays live.
            Array.Reverse(records);
            Array.Find(records, r => r.id == "lighting").payload = "invalid";
            var receiver = new Probe();
            Assert.Throws<ArgumentException>(() => Restore(records, receiver));
            Assert.That(receiver.Restores, Is.Zero);
            Assert.That(live.Environment.GetPendingSeconds("room-temperature"), Is.EqualTo(.25));
            Assert.That(live.Environment.Query.TryGetValue(EnvironmentChannels.Smoke, default, out smoke), Is.True);
            Assert.That(smoke, Is.EqualTo(10));
        }

        private static WorldGridSimulation Restore(EnvironmentCheckpoint[] records, Probe receiver) =>
            WorldGridSimulation.FromCheckpoint(2, 1, new[] { Ground, Ground }, Array.Empty<BoundaryEdit>(),
                Array.Empty<PlacementRequest>(), Gases, records, new EnvironmentModuleFactory[] { _ => receiver });

        private static void ExtensionFailuresAndReentry()
        {
            var live = new GridWorld(2, 1, Ground);
            live.RegisterEnvironmentModule(new Probe());
            var save = GridWorldPersistence.Capture(live);
            var record = Array.Find(save.environment, r => r.id == "spatial.audit");
            foreach (var payload in new[] { "bad-format", "bad-data" })
            {
                record.payload = payload;
                Assert.That(GridWorldPersistence.TryCreateWorld(save, out var candidate, out var error,
                    _ => new Probe()), Is.False);
                Assert.That(candidate, Is.Null);
                Assert.That(error, Does.Contain(record.id));
            }

            var core = new WorldGridSimulation(2, 1, Ground, Gases);
            var probe = new Probe();
            core.RegisterEnvironmentModule(probe);
            var empty = new EnvironmentStepInputs(20, 70);
            var sourced = new EnvironmentStepInputs(20, 70, new[] { new EnvironmentSource(default, probe.Id, 1) });
            var edits = new[] { new BoundaryEdit(new BoundaryCoord(1, 0, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.Wall)) };
            int calls = 0;
            probe.Callback = () =>
            {
                calls++;
                Assert.Throws<InvalidOperationException>(() => core.RegisterEnvironmentModule(new Probe("another")));
                Assert.Throws<InvalidOperationException>(() => core.AdvanceEnvironment(.25, empty));
                Assert.Throws<InvalidOperationException>(() => core.TryChangeBoundaries(edits, out _, out _));
            };
            long before = core.Grid.Revision;
            core.AdvanceEnvironment(1, sourced);
            Assert.That(calls, Is.EqualTo(3));  // validation, accumulation, step
            Assert.That(core.Environment.IsFaulted, Is.False);
            Assert.That(core.Grid.Revision, Is.EqualTo(before));
            Assert.That(core.Environment.TryGetChannel("another", out _), Is.False);
            Assert.That(core.TryChangeBoundaries(edits, out _, out _), Is.True);
            Assert.That(calls, Is.EqualTo(4));
            core.Environment.ValidateStep(0, sourced);
            probe.Callback = () => throw new ArgumentException("Source is no longer accepted.");
            Assert.Throws<ArgumentException>(() => core.Environment.ValidateStep(0, sourced));
            Assert.Throws<ArgumentException>(() => core.AdvanceEnvironment(.25, sourced));
            Assert.That(core.Environment.IsFaulted, Is.False);
        }

        private static void ReusedEnvironmentSourcesFollowRoomChanges()
        {
            var core = new WorldGridSimulation(2, 1, Ground, Gases);
            var sources = new[] { new EnvironmentSource(default, EnvironmentChannels.Temperature, 8) };
            var inputs = new EnvironmentStepInputs(20, 70, sources);
            core.AdvanceEnvironment(1, inputs);
            sources[0] = default;
            var edits = new[] {
                new BoundaryEdit(new BoundaryCoord(0, 0, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.Wall)),
                new BoundaryEdit(new BoundaryCoord(2, 0, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.Wall)),
                new BoundaryEdit(new BoundaryCoord(0, 1, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Roof)),
                new BoundaryEdit(new BoundaryCoord(1, 1, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Roof))
            };
            Assert.That(core.TryChangeBoundaries(edits, out _, out _), Is.True);
            core.AdvanceEnvironment(1, inputs);
            Assert.That(core.Environment.Query.TryGetValue(EnvironmentChannels.Temperature, new CellCoord(1, 0), out float heat), Is.True);
            Assert.That(heat, Is.EqualTo(24));
        }

        private static void FieldAndRouteQueries()
        {
            var core = new WorldGridSimulation(2, 1, Ground, Gases);
            var probe = new Probe();
            core.RegisterEnvironmentModule(probe);
            Assert.Throws<InvalidOperationException>(() => core.Environment.Query.TryGetCellValues(probe.Id, out _));
            probe.Sample = float.NaN;
            Assert.Throws<InvalidOperationException>(() => core.Environment.Query.TryGetValue(probe.Id, default, out _));
            probe.Sample = (float)(1L << 62);
            var bands = new[] { new TraversalCostBand(probe.Id, 0, 0, 1), new TraversalCostBand(probe.Id, 0, 1024, 1) };
            var policy = SavedTraversalPolicy.Capture(new TraversalPolicy(walkCost: 1023, environmentCosts: bands)).CreatePolicy();
            var goal = new CellCoord(1, 0);
            probe.OnSample = () => core.Navigation.FindReachableCosts(default, new TraversalPolicy());
            Assert.Throws<InvalidOperationException>(() => core.Navigation.FindPath(default, goal, policy));
            var link = new TraversalLink("nested", default, goal, TraversalKind.Portal, 1);
            probe.OnSample = () => core.TryAddTraversalLink(link, out _);
            Assert.Throws<InvalidOperationException>(() => core.Navigation.FindPath(default, goal, policy));
            Assert.That(core.Navigation.Links, Is.Empty);
            probe.OnSample = null;
            var path = core.Navigation.FindPath(default, goal, policy);
            Assert.That(path.Status, Is.EqualTo(PathStatus.Success));
            Assert.That(path.Cost, Is.EqualTo(long.MaxValue));
            Assert.That(core.Navigation.FindReachableCosts(default, policy).Costs[goal], Is.EqualTo(path.Cost));

            var fork = new WorldGridSimulation(3, 1, Ground, Gases);
            fork.RegisterEnvironmentModule(new Probe { Sample = float.MaxValue, SampleAt = new CellCoord(0, 0) });
            var right = new CellCoord(2, 0);
            var cheap = fork.Navigation.FindPath(goal, right, policy);
            Assert.That(cheap.Status, Is.EqualTo(PathStatus.Success));
            Assert.That(cheap.Cost, Is.EqualTo(policy.WalkCost));
            Assert.Throws<OverflowException>(() => fork.Navigation.FindReachableCosts(goal, policy));
        }

        private static void CoordinatesAndFaultedBoundaries()
        {
            var map = new GridCoordinates(float.MaxValue, 1, Matrix4x4.identity);
            Assert.Throws<ArgumentOutOfRangeException>(() => map.GetCellOriginWorld(new CellCoord(2, 0)));
            var world = new GridWorld(2, 1, Ground);
            var probe = new Probe();
            world.RegisterEnvironmentModule(probe);
            var fixture = new PlacementRequest("marker", default,
                new Footprint(new[] { default(CellCoord) }, OccupancyLayer.FloorOverlay));
            Assert.That(world.TryPlace(fixture, out _, out _), Is.True);
            var edge = new BoundaryCoord(1, 0, BoundaryAxis.Vertical);
            var edits = new[] { new BoundaryEdit(edge, new CellBoundary(BoundaryKind.Wall)) };
            var notifications = new List<GridChange>();
            bool faultedWhenNotified = false;
            world.Changed += change =>
            {
                notifications.Add(change);
                faultedWhenNotified = world.Environment.IsFaulted;
            };
            Assert.That(world.TryChangeBoundaries(new[] { edits[0], edits[0] }, out _, out var rejected), Is.False);
            Assert.That(rejected, Is.EqualTo(GridFailure.InvalidRequest));
            Assert.That(world.TryChangeBoundary(edge, new CellBoundary(BoundaryKind.Open), out _, out _), Is.True);
            Assert.That(notifications, Is.Empty);

            probe.Callback = () =>
            {
                // A nested grid revision would reach subscribers before this wall's notification.
                Assert.Throws<InvalidOperationException>(() => world.TryRemove(fixture.Id, out _, out _));
                Assert.Throws<InvalidOperationException>(() => world.TryPlace(
                    new PlacementRequest("nested", new CellCoord(1, 0), fixture.Footprint), out _, out _));
                throw new InvalidDataException("test topology failure");
            };
            long revision = world.Grid.Revision + 1;
            var error = Assert.Throws<InvalidOperationException>(() => world.TryChangeBoundaries(edits, out _, out _));
            Assert.That(error.Message, Does.Contain(probe.Id));
            Assert.That(error.InnerException, Is.TypeOf<InvalidDataException>());
            Assert.That(faultedWhenNotified, Is.True);
            Assert.That(notifications.Count, Is.EqualTo(1));
            Assert.That(notifications[0].Revision, Is.EqualTo(revision));
            var delta = notifications[0].Boundaries[0];
            Assert.That(delta.Edge, Is.EqualTo(edge));
            Assert.That(delta.Before.Kind, Is.EqualTo(BoundaryKind.Open));
            Assert.That(delta.After.Kind, Is.EqualTo(world.Grid.GetBoundary(edge).Kind));
            Assert.That(world.Rooms.Count, Is.EqualTo(2));
            Assert.Throws<InvalidOperationException>(() => world.TryChangeBoundary(edge, new CellBoundary(BoundaryKind.Open), out _, out _));
            Assert.That(world.Grid.Revision, Is.EqualTo(revision));
            Assert.That(world.Grid.GetBoundary(edge).Kind, Is.EqualTo(BoundaryKind.Wall));
            Assert.That(notifications.Count, Is.EqualTo(1));
        }

        private sealed class Probe : IEnvironmentModule, IEnvironmentCheckpoint, ICellFieldReader
        {
            public string Id { get; }
            public IReadOnlyList<EnvironmentChannelDefinition> Channels { get; }
            public Probe(string id = "spatial.audit")
            {
                Id = id;
                Channels = new[] { new EnvironmentChannelDefinition(id, "Audit", "", 0, float.MaxValue) };
            }
            public BoundaryImpact TopologyDependencies => BoundaryImpact.Rooms;
            public long GetChannelRevision(string channel) => 0;
            public double StepSeconds => 1;
            public int Restores { get; private set; }
            public float Sample { get; set; }
            public CellCoord? SampleAt { get; set; }
            public Action Callback { get; set; }
            public Action OnSample { get; set; }
            public void ValidateSource(EnvironmentSource source) => Callback?.Invoke();
            public void Accumulate(double seconds, EnvironmentStepInputs inputs) => Callback?.Invoke();
            public void Step(double seconds) => Callback?.Invoke();
            public bool TrySample(string channel, CellCoord cell, out float value)
            {
                OnSample?.Invoke();
                value = !SampleAt.HasValue || SampleAt.Value == cell ? Sample : 0;
                return true;
            }
            public bool TryGetCellValues(string channel, out ReadOnlySpan<float> values) { values = default; return true; }
            public void TopologyChanged(GridChange change, RoomChange roomChange)
            {
                Callback?.Invoke();
            }
            public string CaptureCheckpoint() => "probe";
            public void RestoreCheckpoint(string payload)
            {
                if (payload == "bad-format") throw new FormatException();
                if (payload == "bad-data") throw new InvalidDataException();
                Restores++;
            }
        }
    }
}
