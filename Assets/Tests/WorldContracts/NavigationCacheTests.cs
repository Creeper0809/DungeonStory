using System;
using System.Collections.Generic;
using DungeonStory.World.Environment;
using DungeonStory.World.Navigation;
using DungeonStory.World.Spatial;
using NUnit.Framework;

namespace DungeonStory.Tests.WorldContracts
{
    public static class NavigationCacheTests
    {
        private const string LimitChannel = "contract.navigation.limit";
        private const string CostChannel = "contract.navigation.cost";
        private const string ExtraChannel = "contract.navigation.extra";
        private const string UnrelatedChannel = "contract.navigation.unrelated";

        [TestCase(1)]
        [TestCase(3)]
        public static void UnchangedAndUnrelatedChannelsReuseTheExactPath(int constraints)
        {
            var world = CreateWorld(out var environment);
            var nav = world.Navigation;
            var policy = Policy(constraints);
            var path = nav.FindPath(At(0), At(4), policy);
            AssertSuccess(path, 40, 4);
            Assert.That(nav.IsPathCurrent(path, policy), Is.True);
            long revision = nav.GetTraversalRevision(policy);
            long expanded = nav.ExpandedNodes;
            Assert.That(nav.FindPath(At(0), At(4), policy), Is.SameAs(path));
            Assert.That(nav.ExpandedNodes, Is.EqualTo(expanded));

            environment.ChangeValue(UnrelatedChannel, At(2), 20);
            Assert.That(nav.GetTraversalRevision(policy), Is.EqualTo(revision));
            Assert.That(nav.IsPathCurrent(path, policy), Is.True);
            Assert.That(nav.FindPath(At(0), At(4), policy), Is.SameAs(path));
            Assert.That(nav.ExpandedNodes, Is.EqualTo(expanded));
        }

        [TestCase(1, LimitChannel, 40)]
        [TestCase(3, LimitChannel, 40)]
        [TestCase(3, CostChannel, 42)]
        [TestCase(3, ExtraChannel, 40)]
        public static void EachRelevantChannelInvalidatesEvenWhenTheRouteRemainsUsable(int constraints, string channel, int expectedCost)
        {
            var world = CreateWorld(out var environment);
            var nav = world.Navigation;
            var policy = Policy(constraints);
            var before = nav.FindPath(At(0), At(4), policy);
            AssertSuccess(before, 40, 4);
            long revision = nav.GetTraversalRevision(policy);
            long expanded = nav.ExpandedNodes;

            environment.ChangeValue(channel, At(2), 1);
            Assert.That(nav.GetTraversalRevision(policy), Is.Not.EqualTo(revision));
            Assert.That(nav.IsPathCurrent(before, policy), Is.False);
            var after = nav.FindPath(At(0), At(4), policy);
            Assert.That(after, Is.Not.SameAs(before));
            AssertSuccess(after, expectedCost, 4);
            Assert.That(nav.ExpandedNodes, Is.GreaterThan(expanded));
            Assert.That(nav.IsPathCurrent(after, policy), Is.True);
        }

        [TestCase(1)]
        [TestCase(3)]
        public static void LowerCostOutsideTheCachedPathRestoresTheOptimalRoute(int constraints)
        {
            var world = CreateWorld(out var environment);
            var nav = world.Navigation;
            var policy = CostPolicy(constraints);
            Assert.That(world.TryAddTraversalLink(new TraversalLink("costly-bypass", At(0), At(4), TraversalKind.Portal, 55, false), out _), Is.True);
            environment.ChangeValue(CostChannel, At(2), 10);
            var before = nav.FindPath(At(0), At(4), policy);
            AssertSuccess(before, 55, 1);
            Assert.That(before.Steps[0].Link.Id, Is.EqualTo("costly-bypass"));

            // The changed cell is absent from the retained portal path.
            environment.ChangeValue(CostChannel, At(2), 0);
            Assert.That(nav.IsPathCurrent(before, policy), Is.False);
            var after = nav.FindPath(At(0), At(4), policy);
            AssertSuccess(after, 40, 4);
            foreach (var step in after.Steps) Assert.That(step.Kind, Is.EqualTo(TraversalKind.Walk));
            Assert.That(nav.FindPath(At(0), At(4), policy), Is.SameAs(after));
        }

        [TestCase(1)]
        [TestCase(3)]
        public static void UnreachableEnvironmentalRoutesRecoverWhenTheHazardIsRemoved(int constraints)
        {
            var world = CreateWorld(out var environment);
            var nav = world.Navigation;
            var policy = Policy(constraints);
            environment.ChangeValue(LimitChannel, At(2), 10);
            var unreachable = nav.FindPath(At(0), At(4), policy);
            Assert.That(unreachable.Status, Is.EqualTo(PathStatus.Unreachable));
            Assert.That(unreachable.Steps, Is.Empty);
            Assert.That(nav.IsPathCurrent(unreachable, policy), Is.True);
            long expanded = nav.ExpandedNodes;
            Assert.That(nav.FindPath(At(0), At(4), policy), Is.SameAs(unreachable));
            Assert.That(nav.ExpandedNodes, Is.EqualTo(expanded));

            environment.ChangeValue(LimitChannel, At(2), 0);
            Assert.That(nav.IsPathCurrent(unreachable, policy), Is.False);
            var recovered = nav.FindPath(At(0), At(4), policy);
            AssertSuccess(recovered, 40, 4);
            Assert.That(nav.IsPathCurrent(recovered, policy), Is.True);
        }

        [Test]
        public static void ForwardAndReverseRouteSnapshotsKeepTheirOriginalValidity()
        {
            var world = CreateWorld(out var environment);
            var nav = world.Navigation;
            var policy = Policy(3);
            environment.ChangeValue(CostChannel, At(0), 4);
            var outgoing = nav.MapRoutes(At(2), policy, false);
            var incoming = nav.MapRoutes(At(2), policy, true);
            var forward = outgoing.PathToOrFrom(At(0));
            var reverse = incoming.PathToOrFrom(At(0));
            AssertSuccess(forward, 28, 2);
            AssertSuccess(reverse, 20, 2);
            Assert.That(forward.Start, Is.EqualTo(At(2)));
            Assert.That(reverse.Start, Is.EqualTo(At(0)));
            Assert.That(nav.IsPathCurrent(forward, policy), Is.True);
            Assert.That(nav.IsPathCurrent(reverse, policy), Is.True);

            environment.ChangeValue(UnrelatedChannel, At(1), 3);
            Assert.That(nav.IsPathCurrent(forward, policy), Is.True);
            Assert.That(nav.IsPathCurrent(reverse, policy), Is.True);
            environment.ChangeValue(ExtraChannel, At(1), 1);
            Assert.That(nav.IsPathCurrent(forward, policy), Is.False);
            Assert.That(nav.IsPathCurrent(reverse, policy), Is.False);
            Assert.That(nav.IsPathCurrent(outgoing.PathToOrFrom(At(0)), policy), Is.False,
                "Materializing a path later must retain the route snapshot's original revision.");
            Assert.That(nav.IsPathCurrent(incoming.PathToOrFrom(At(0)), policy), Is.False);
            var refreshed = nav.MapRoutes(At(2), policy, false).PathToOrFrom(At(0));
            AssertSuccess(refreshed, 28, 2);
            Assert.That(nav.IsPathCurrent(refreshed, policy), Is.True);
        }

        [Test]
        public static void PathsBelongToOneWorldAndOnePolicyInstance()
        {
            var world = CreateWorld(out _);
            var otherWorld = CreateWorld(out _);
            var nav = world.Navigation;
            var policy = Policy(3);
            var equivalentPolicy = Policy(3);
            var paths = new[]
            {
                nav.FindPath(At(0), At(4), policy),
                nav.MapRoutes(At(0), policy, false).PathToOrFrom(At(4)),
                nav.MapRoutes(At(4), policy, true).PathToOrFrom(At(0))
            };
            foreach (var path in paths)
            {
                AssertSuccess(path, 40, 4);
                Assert.That(nav.IsPathCurrent(path, policy), Is.True);
                Assert.That(nav.IsPathCurrent(path, equivalentPolicy), Is.False);
                Assert.That(otherWorld.Navigation.IsPathCurrent(path, policy), Is.False);
            }
            var differentPolicyPath = nav.FindPath(At(0), At(4), equivalentPolicy);
            Assert.That(differentPolicyPath, Is.Not.SameAs(paths[0]));
            AssertSuccess(differentPolicyPath, 40, 4);
            Assert.That(nav.IsPathCurrent(differentPolicyPath, equivalentPolicy), Is.True);
        }

        [Test]
        public static void DoorWallLinkAndSupportChangesInvalidateAndRecoverRoutes()
        {
            var world = CreateWorld(out _);
            var nav = world.Navigation;
            var policy = Policy(3);
            var path = nav.FindPath(At(0), At(4), policy);
            AssertSuccess(path, 40, 4);

            ChangeBoundary(world, new BoundaryCoord(2, 0, BoundaryAxis.Vertical), BoundaryKind.ClosedDoor);
            Assert.That(nav.IsPathCurrent(path, policy), Is.False);
            path = nav.FindPath(At(0), At(4), policy);
            AssertSuccess(path, 240, 4);
            ChangeBoundary(world, new BoundaryCoord(2, 0, BoundaryAxis.Vertical), BoundaryKind.OpenDoor);
            Assert.That(nav.IsPathCurrent(path, policy), Is.False);
            path = nav.FindPath(At(0), At(4), policy);
            AssertSuccess(path, 40, 4);
            ChangeBoundary(world, new BoundaryCoord(2, 0, BoundaryAxis.Vertical), BoundaryKind.Wall);
            Assert.That(nav.IsPathCurrent(path, policy), Is.False);
            path = nav.FindPath(At(0), At(4), policy);
            Assert.That(path.Status, Is.EqualTo(PathStatus.Unreachable));

            Assert.That(world.TryAddTraversalLink(new TraversalLink("bridge", At(0), At(4), TraversalKind.Portal, 5), out _), Is.True);
            Assert.That(nav.IsPathCurrent(path, policy), Is.False);
            path = nav.FindPath(At(0), At(4), policy);
            AssertSuccess(path, 5, 1);
            Assert.That(world.TryRemoveTraversalLink("bridge", out _), Is.True);
            Assert.That(nav.IsPathCurrent(path, policy), Is.False);
            Assert.That(nav.FindPath(At(0), At(4), policy).Status, Is.EqualTo(PathStatus.Unreachable));

            ChangeBoundary(world, new BoundaryCoord(2, 0, BoundaryAxis.Vertical), BoundaryKind.Open);
            AssertSuccess(nav.FindPath(At(0), At(2), policy), 20, 2);
            ChangeBoundary(world, new BoundaryCoord(2, 0, BoundaryAxis.Horizontal), BoundaryKind.Open);
            var blocked = nav.FindPath(At(0), At(2), policy);
            Assert.That(blocked.Status, Is.EqualTo(PathStatus.Blocked));
            Assert.That(nav.IsPathCurrent(blocked, policy), Is.True);
            ChangeBoundary(world, new BoundaryCoord(2, 0, BoundaryAxis.Horizontal), BoundaryKind.Floor);
            Assert.That(nav.IsPathCurrent(blocked, policy), Is.False);
            AssertSuccess(nav.FindPath(At(0), At(2), policy), 20, 2);
        }

        private static CellCoord At(int x) => new CellCoord(x, 0);

        private static TraversalPolicy Policy(int constraints) => new TraversalPolicy(walkCost: 10,
            environmentLimits: constraints == 1
                ? new[] { new TraversalLimit(LimitChannel, 0, 5) }
                : new[] { new TraversalLimit(LimitChannel, 0, 5), new TraversalLimit(ExtraChannel, 0, 5) },
            environmentCosts: constraints == 1 ? null : new[] { new TraversalCostBand(CostChannel, 0, 0, 2) });

        private static TraversalPolicy CostPolicy(int constraints) => new TraversalPolicy(walkCost: 10,
            environmentCosts: constraints == 1
                ? new[] { new TraversalCostBand(CostChannel, 0, 0, 10) }
                : new[] { new TraversalCostBand(CostChannel, 0, 0, 10), new TraversalCostBand(ExtraChannel, 0, 0, 2) },
            environmentLimits: constraints == 1 ? null : new[] { new TraversalLimit(LimitChannel, 0, 5) });

        private static WorldGridSimulation CreateWorld(out MutableEnvironment environment)
        {
            var world = new WorldGridSimulation(5, 1, new CellData(TerrainKind.Ground, CellArea.Interior),
                Array.AsReadOnly(new[] { new GasDefinition(EnvironmentChannels.Smoke, .1f, 1) }));
            environment = new MutableEnvironment();
            world.RegisterEnvironmentModule(environment);
            return world;
        }

        private static void AssertSuccess(PathResult path, long cost, int steps)
        {
            Assert.That(path.Status, Is.EqualTo(PathStatus.Success));
            Assert.That(path.Cost, Is.EqualTo(cost));
            Assert.That(path.Steps.Count, Is.EqualTo(steps));
        }

        private static void ChangeBoundary(WorldGridSimulation world, BoundaryCoord boundary, BoundaryKind kind) =>
            Assert.That(world.TryChangeBoundaries(new[] { new BoundaryEdit(boundary, new CellBoundary(kind)) }, out _, out _), Is.True);

        // The fixture module owns its values and revision counters, just as an environmental producer does.
        private sealed class MutableEnvironment : IEnvironmentModule
        {
            private readonly Dictionary<string, long> revisions = new Dictionary<string, long>(StringComparer.Ordinal);
            private readonly Dictionary<(string channel, CellCoord cell), float> values = new Dictionary<(string, CellCoord), float>();
            public string Id => "contract.navigation.environment";
            public IReadOnlyList<EnvironmentChannelDefinition> Channels { get; }
            public BoundaryImpact TopologyDependencies => BoundaryImpact.None;
            public double StepSeconds => .25;

            internal MutableEnvironment()
            {
                var definitions = new List<EnvironmentChannelDefinition>();
                foreach (string channel in new[] { LimitChannel, CostChannel, ExtraChannel, UnrelatedChannel })
                {
                    definitions.Add(new EnvironmentChannelDefinition(channel, channel, "", 0, 100));
                    revisions.Add(channel, 0);
                }
                Channels = definitions.AsReadOnly();
            }

            internal void ChangeValue(string channel, CellCoord cell, float value)
            {
                if (!revisions.ContainsKey(channel) || cell.Y != 0 || cell.X < 0 || cell.X >= 5
                    || float.IsNaN(value) || value < 0 || value > 100) throw new ArgumentException("Invalid fixture environment value.");
                values.TryGetValue((channel, cell), out float previous);
                if (previous == value) return;
                values[(channel, cell)] = value;
                revisions[channel]++;
            }

            public long GetChannelRevision(string channel) => revisions[channel];
            public bool TrySample(string channel, CellCoord cell, out float value)
            {
                value = 0;
                if (!revisions.ContainsKey(channel) || cell.Y != 0 || cell.X < 0 || cell.X >= 5) return false;
                values.TryGetValue((channel, cell), out value);
                return true;
            }
            public void ValidateSource(EnvironmentSource source) { }
            public void Accumulate(double seconds, EnvironmentStepInputs inputs) { }
            public void Step(double seconds) { }
            public void TopologyChanged(GridChange change, RoomChange roomChange) { }
        }
    }
}
