using System;
using DungeonStory.World.Environment;
using DungeonStory.World.Navigation;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class BoundedNavigationRoutesTests
    {
        private static CellCoord At(int x) => new CellCoord(x, 0);

        private static WorldGridSimulation Corridor(int width) => new WorldGridSimulation(width, 1,
            new CellData(TerrainKind.Ground, CellArea.Interior),
            new[] { new GasDefinition(EnvironmentChannels.Smoke, .1f, 1) });

        [Test]
        public void ExclusiveCostLimitIncludesAnchorAndCheaperRoutesOnly()
        {
            var world = Corridor(5);
            var policy = new TraversalPolicy(walkCost: 10);
            var full = world.Navigation.MapRoutes(At(0), policy, false);
            var bounded = world.Navigation.MapRoutes(At(0), policy, false, 20);
            Compare(full.PathToOrFrom(At(0)), bounded.PathToOrFrom(At(0)));
            Compare(full.PathToOrFrom(At(1)), bounded.PathToOrFrom(At(1)));
            Assert.That(full.PathToOrFrom(At(2)).Cost, Is.EqualTo(20));
            foreach (var excluded in new[] { At(2), At(4) })
            {
                Assert.That(bounded.TryGetCost(excluded, out long cost), Is.False);
                Assert.That(cost, Is.Zero);
                Assert.That(bounded.PathToOrFrom(excluded).Status, Is.EqualTo(PathStatus.Unreachable));
            }
            // A later, larger search must not alter an already returned snapshot.
            var wider = world.Navigation.MapRoutes(At(0), policy, false, 41);
            Compare(full.PathToOrFrom(At(4)), wider.PathToOrFrom(At(4)));
            Assert.That(bounded.TryGetCost(At(2), out _), Is.False);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void BoundedDirectedRoutesPreserveEnvironmentEntryCostsAndPathDirection(bool towardAnchor)
        {
            var world = Corridor(7);
            var wall = new CellBoundary(BoundaryKind.Wall);
            Assert.That(world.TryChangeBoundaries(new[] {
                new BoundaryEdit(new BoundaryCoord(2, 0, BoundaryAxis.Vertical), wall),
                new BoundaryEdit(new BoundaryCoord(5, 0, BoundaryAxis.Vertical), wall)
            }, out _, out _), Is.True);
            Assert.That(world.TryAddTraversalLink(new TraversalLink("arrival", At(0), At(2), TraversalKind.Portal, 3, false), out _), Is.True);
            Assert.That(world.TryAddTraversalLink(new TraversalLink("departure", At(4), At(6), TraversalKind.Portal, 7, false), out _), Is.True);
            Assert.That(world.Environment.TryAddDebugValue(EnvironmentChannels.Smoke, At(3), 20, out _, out var error), Is.True, error);
            var policy = new TraversalPolicy(walkCost: 10,
                environmentCosts: new[] { new TraversalCostBand(EnvironmentChannels.Smoke, 0, 5, 3) });
            var full = world.Navigation.MapRoutes(At(3), policy, towardAnchor);
            var edge = towardAnchor ? At(0) : At(6);
            Assert.That(full.TryGetCost(edge, out long edgeCost), Is.True);
            Assert.That(edgeCost, Is.GreaterThan(0));
            var bounded = world.Navigation.MapRoutes(At(3), policy, towardAnchor, edgeCost);
            var included = world.Navigation.MapRoutes(At(3), policy, towardAnchor, edgeCost + 1);
            Compare(full.PathToOrFrom(edge), included.PathToOrFrom(edge));
            Assert.That(bounded.TryGetCost(edge, out _), Is.False);
            var forbidden = towardAnchor ? At(6) : At(0);
            Assert.That(included.TryGetCost(forbidden, out _), Is.False, "The one-way portal cannot be traversed backward.");
            foreach (var near in new[] { At(2), At(3), At(4) })
            {
                Assert.That(full.TryGetCost(near, out long cost), Is.True);
                Assert.That(cost, Is.LessThan(edgeCost));
                Assert.That(bounded.TryGetCost(near, out long actual), Is.True);
                Assert.That(actual, Is.EqualTo(cost));
                Compare(full.PathToOrFrom(near), bounded.PathToOrFrom(near));
            }
            var entry = full.PathToOrFrom(At(2));
            if (towardAnchor) Assert.That(entry.Cost, Is.GreaterThan(10));
            else Assert.That(entry.Cost, Is.EqualTo(10));
        }

        [Test]
        public void InvalidLimitsLeavePublishedRoutesAndSubsequentSearchUnchanged()
        {
            var world = Corridor(4);
            var policy = new TraversalPolicy(walkCost: 10);
            var routes = world.Navigation.MapRoutes(At(0), policy, false);
            var expected = routes.PathToOrFrom(At(3));
            long revision = world.Navigation.Revision;
            foreach (long limit in new[] { 0L, -1L, long.MinValue })
                Assert.Throws<ArgumentOutOfRangeException>(() => world.Navigation.MapRoutes(At(0), policy, false, limit));
            Assert.That(world.Navigation.Revision, Is.EqualTo(revision));
            Compare(expected, routes.PathToOrFrom(At(3)));
            Compare(expected, world.Navigation.MapRoutes(At(0), policy, false, 31).PathToOrFrom(At(3)));
        }

        private static void Compare(PathResult expected, PathResult actual)
        {
            Assert.That(actual.Status, Is.EqualTo(expected.Status));
            Assert.That(actual.Start, Is.EqualTo(expected.Start));
            Assert.That(actual.Cost, Is.EqualTo(expected.Cost));
            Assert.That(actual.Steps.Count, Is.EqualTo(expected.Steps.Count));
            for (int i = 0; i < expected.Steps.Count; i++)
            {
                Assert.That(actual.Steps[i].From, Is.EqualTo(expected.Steps[i].From));
                Assert.That(actual.Steps[i].To, Is.EqualTo(expected.Steps[i].To));
                Assert.That(actual.Steps[i].Link?.Id, Is.EqualTo(expected.Steps[i].Link?.Id));
            }
        }
    }
}
