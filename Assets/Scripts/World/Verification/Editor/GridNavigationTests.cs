using DungeonStory.World.Navigation;
using DungeonStory.World.Environment;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;

namespace DungeonStory.World.Editor
{
    public static class GridNavigationTests
    {
        private static GridWorld World(int width = 7, int floors = 2) => new GridWorld(width, floors, new CellData(TerrainKind.Ground, CellArea.Interior));
        private static void Edge(GridWorld w, int x, int y, BoundaryAxis axis, BoundaryKind kind)
            => Assert.That(w.TryChangeBoundary(new BoundaryCoord(x, y, axis), new CellBoundary(kind), out _, out var failure), Is.True, failure.ToString());
        private static void Link(GridWorld w, string id, CellCoord from, CellCoord to, TraversalKind kind, int cost, bool bidirectional = true, uint access = 0)
            => Assert.That(w.TryAddTraversalLink(new TraversalLink(id, from, to, kind, cost, bidirectional, access), out var failure), Is.True, failure.ToString());

        [Test] public static void HorizontalDoorsAndBlockedCells()
        {
            var w = World(); var start = new CellCoord(0, 0); var end = new CellCoord(6, 0);
            var policy = new TraversalPolicy();
            Assert.That(w.Navigation.FindPath(start, end, policy).Cost, Is.EqualTo(600));
            Edge(w, 3, 0, BoundaryAxis.Vertical, BoundaryKind.ClosedDoor);
            Assert.That(w.Navigation.FindPath(start, end, policy).Cost, Is.EqualTo(800));
            Assert.That(w.Grid.GetBoundary(new BoundaryCoord(3, 0, BoundaryAxis.Vertical)).Kind, Is.EqualTo(BoundaryKind.ClosedDoor), "Searching must not open a door.");
            Assert.That(w.Navigation.FindPath(start, end, new TraversalPolicy(canOpenDoors: false)).Status, Is.EqualTo(PathStatus.Unreachable));
            Edge(w, 3, 0, BoundaryAxis.Vertical, BoundaryKind.Wall);
            Assert.That(w.Navigation.FindPath(start, end, policy).Status, Is.EqualTo(PathStatus.Unreachable));
            Assert.That(w.Navigation.FindPath(new CellCoord(-1, 0), end, policy).Status, Is.EqualTo(PathStatus.OutOfBounds));
            Assert.That(w.Navigation.FindPath(start, new CellCoord(0, 1), policy).Status, Is.EqualTo(PathStatus.Blocked), "No walking in unsupported air.");
            Assert.That(w.TryPlace(new PlacementRequest("obstacle", new CellCoord(1, 0), new Footprint(new[] { new CellCoord(0, 0) }, OccupancyLayer.Structure, blocksMovement: true)), out _, out _), Is.True);
            Assert.That(w.Navigation.FindPath(start, new CellCoord(1, 0), policy).Status, Is.EqualTo(PathStatus.Blocked));
            var water = new GridWorld(3, 1, new CellData(TerrainKind.DeepWater, CellArea.Interior));
            Assert.That(water.Navigation.FindPath(start, new CellCoord(2, 0), policy).Status, Is.EqualTo(PathStatus.Blocked));
            Assert.That(water.Navigation.FindPath(start, new CellCoord(2, 0), new TraversalPolicy(canSwim: true)).Cost, Is.EqualTo(600));
        }

        [Test] public static void SearchAndExecutionUseTheRequestingMoversPolicy()
        {
            var w = World(2, 1);
            var start = new CellCoord(0, 0);
            var end = new CellCoord(1, 0);
            var restricted = new TraversalPolicy(canOpenDoors: false);
            var opener = new TraversalPolicy(walkCost: 80, doorCost: 40);
            Edge(w, 1, 0, BoundaryAxis.Vertical, BoundaryKind.ClosedDoor);
            var route = w.Navigation.FindPath(start, end, opener);
            Assert.That(route.Cost, Is.EqualTo(120));
            var step = route.Steps[0];
            Assert.That(w.Navigation.CanOccupy(end, restricted), Is.True);
            Assert.That(w.Navigation.TryGetStepCost(step, restricted, out _), Is.False);
            Assert.That(w.Navigation.FindReachableCosts(start, restricted).Costs.ContainsKey(end), Is.False);
            Assert.That(w.Navigation.TryGetStepCost(step, opener, out var cost), Is.True);
            Assert.That(cost, Is.EqualTo(route.Cost));
            Assert.That(w.Navigation.TryGetStepDuration(step, opener, out var seconds), Is.True);
            Assert.That(seconds, Is.EqualTo(1.2));

            Edge(w, 1, 0, BoundaryAxis.Vertical, BoundaryKind.OpenDoor);
            Assert.That(w.Navigation.TryGetStepCost(step, restricted, out cost), Is.True);
            Assert.That(cost, Is.EqualTo(w.Navigation.FindPath(start, end, restricted).Cost));
            Assert.That(w.Navigation.TryGetStepCost(step, opener, out cost), Is.True);
            Assert.That(cost, Is.EqualTo(80));
            Assert.That(w.Navigation.TryGetStepDuration(step, opener, out seconds), Is.True);
            Assert.That(seconds, Is.EqualTo(.8));
        }

        [Test] public static void WeightedLinksReachabilityAndPermissions()
        {
            var w = World(9); var policy = new TraversalPolicy();
            for (int x = 0; x < 9; x++) Edge(w, x, 1, BoundaryAxis.Horizontal, BoundaryKind.Floor);
            var start = new CellCoord(0, 0); var goal = new CellCoord(8, 1);
            Assert.That(w.Navigation.FindPath(start, goal, policy).Status, Is.EqualTo(PathStatus.Unreachable));
            Link(w, "stairs", start, new CellCoord(0, 1), TraversalKind.Stairs, 800);
            Link(w, "lift", new CellCoord(4, 0), new CellCoord(4, 1), TraversalKind.Elevator, 500);
            Assert.That(w.Navigation.FindPath(start, goal, policy).Cost, Is.EqualTo(1300));
            Link(w, "portal", new CellCoord(1, 0), goal, TraversalKind.Portal, 50, false, 2);
            Assert.That(w.Navigation.FindPath(start, goal, policy).Cost, Is.EqualTo(1300));
            var authorized = new TraversalPolicy(access: 2);
            var route = w.Navigation.FindPath(start, goal, authorized);
            Assert.That(route.Cost, Is.EqualTo(150), "Cheap remote links must not be pruned by an overestimating heuristic.");
            Assert.That(route.Steps[1].Kind, Is.EqualTo(TraversalKind.Portal));
            Assert.That(w.Navigation.FindReachableCosts(start, authorized).Costs[goal], Is.EqualTo(route.Cost));
            Assert.That(w.Navigation.FindPath(goal, start, authorized).Cost, Is.EqualTo(1300), "One-way portal cannot be used backwards.");
            Assert.That(w.Navigation.FindPath(start, goal, new TraversalPolicy(allowedKinds: TraversalKind.Walk)).Status, Is.EqualTo(PathStatus.Unreachable));
            Assert.That(w.TryRemoveTraversalLink("portal", out _), Is.True);
            Assert.That(w.Navigation.IsStepCurrent(route.Steps[1], authorized), Is.False);
            Assert.That(w.Navigation.TryGetStepCost(route.Steps[1], authorized, out _), Is.False);
            Assert.That(w.Navigation.TryGetStepDuration(route.Steps[1], authorized, out _), Is.False);
            Assert.That(w.Navigation.FindPath(start, goal, authorized).Cost, Is.EqualTo(1300));
        }

        [Test] public static void OptionalChannelCostsCombineAndChangeTheChosenRoute()
        {
            var mist = new GasDefinition("mist", .2f, .5f);
            var w = new GridWorld(3, 1, new CellData(TerrainKind.Ground, CellArea.Interior), new[] { mist });
            var start = new CellCoord(0, 0); var middle = new CellCoord(1, 0); var goal = new CellCoord(2, 0);
            Link(w, "bypass", start, goal, TraversalKind.Portal, 235);
            var policy = new TraversalPolicy(environmentCosts: new[] {
                new TraversalCostBand(mist.Channel, 0, 10, 3),
                new TraversalCostBand(EnvironmentChannels.AirQuality, 95, 100, 2)
            });
            Assert.That(w.Navigation.FindPath(start, goal, policy).Cost, Is.EqualTo(200));
            w.Tick(.25, new EnvironmentStepInputs(20, 70, new[] { new EnvironmentSource(middle, mist.Channel, 80) }));
            Assert.That(w.Navigation.TryGetStepCost(new TraversalStep(start, middle), policy, out var cost), Is.True);
            Assert.That(cost, Is.EqualTo(140), "Mist 20 adds 30; air quality 90 adds 10.");
            Assert.That(w.Navigation.TryGetStepDuration(new TraversalStep(start, middle), policy, out var seconds), Is.True);
            Assert.That(seconds, Is.EqualTo(1), "Route aversion must not slow walking.");
            var path = w.Navigation.FindPath(start, goal, policy);
            Assert.That(path.Steps[0].Kind, Is.EqualTo(TraversalKind.Portal));
            Assert.That(w.Navigation.FindReachableCosts(start, policy).Costs[goal], Is.EqualTo(235));
            var missing = new TraversalPolicy(environmentCosts: new[] { new TraversalCostBand("missing", 0, 10, 1) });
            Assert.Throws<System.InvalidOperationException>(() => w.Navigation.FindPath(start, goal, missing));
            Assert.That(w.Navigation.FindPath(start, goal, new TraversalPolicy()).Cost, Is.EqualTo(200));
        }

        [Test] public static void EnvironmentCostsAndNoThermalPortals()
        {
            var w = World(4, 1); var start = new CellCoord(0, 0); var goal = new CellCoord(3, 0);
            Edge(w, 2, 0, BoundaryAxis.Vertical, BoundaryKind.Wall);
            GridEnvironmentTests.Enclose(w);
            long rooms = w.Rooms.Revision;
            Link(w, "jump", start, goal, TraversalKind.Portal, 100);
            Assert.That(w.Rooms.Revision, Is.EqualTo(rooms));
            w.Tick(1, new EnvironmentStepInputs(20, 70, new[] { new EnvironmentSource(goal, EnvironmentChannels.Temperature, 40) }));
            var basePolicy = new TraversalPolicy(); var cautious = new TraversalPolicy(heatPenaltyPerDegree: 10, safeTemperature: 30);
            Assert.That(w.Navigation.FindPath(start, goal, basePolicy).Cost, Is.EqualTo(100));
            Assert.That(w.Navigation.FindPath(start, goal, cautious).Cost, Is.EqualTo(200));
            w.Tick(1, new EnvironmentStepInputs(20, 70));
            w.Environment.TrySample(start, out var sample);
            Assert.That(sample.Temperature, Is.LessThan(20.2f), "Only wall conduction, not portal mixing, reaches the other room.");
            var step = new TraversalStep(new CellCoord(0, 0), new CellCoord(1, 0));
            Assert.That(w.Navigation.IsStepCurrent(step, basePolicy), Is.True);
            Edge(w, 1, 0, BoundaryAxis.Vertical, BoundaryKind.Wall);
            Assert.That(w.Navigation.IsStepCurrent(step, basePolicy), Is.False);
        }
    }
}
