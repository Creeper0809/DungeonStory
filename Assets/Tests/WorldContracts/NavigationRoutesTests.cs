using System;
using System.Linq;
using DungeonStory.World.Content;
using DungeonStory.World.Construction;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;
using System.Collections.Generic;
using DungeonStory.World.Industry;
using DungeonStory.World.Environment;
using DungeonStory.World.Navigation;
using DungeonStory.World.Spatial;
using NUnit.Framework;

namespace DungeonStory.Tests.WorldContracts
{
    public static class NavigationRoutesTests
    {
        [Test]
        public static void SingleDoorOpeningPreservesRoomsAccessAndActorHeight()
        {
            const int width = 4, height = 3;
            var cells = Enumerable.Repeat(new CellData(TerrainKind.Ground, CellArea.Interior), width * height).ToArray();
            var boundaries = new List<BoundaryEdit>();
            for (int x = 0; x < width; x++)
            {
                boundaries.Add(new BoundaryEdit(new BoundaryCoord(x, 0, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Floor)));
                boundaries.Add(new BoundaryEdit(new BoundaryCoord(x, height, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Roof)));
            }
            for (int y = 0; y < height; y++) foreach (int x in new[] { 0, 2, width })
                if (x != 2 || y != 0)
                    boundaries.Add(new BoundaryEdit(new BoundaryCoord(x, y, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.Wall)));
            var door = new BoundaryCoord(2, 0, BoundaryAxis.Vertical);
            boundaries.Add(new BoundaryEdit(door, new CellBoundary(BoundaryKind.OpenDoor, 1)));
            var world = new WorldGridSimulation(width, height, cells, boundaries,
                Array.Empty<PlacementRequest>(), new[] { new GasDefinition(EnvironmentChannels.Smoke, .1f, 1) });
            var from = new CellCoord(1, 0); var to = new CellCoord(2, 0);
            var authorized = new TraversalPolicy(access: 1);
            Assert.That(world.Rooms.TryGetRoom(from, out var left), Is.True);
            Assert.That(world.Rooms.TryGetRoom(to, out var right), Is.True);
            Assert.That(left.Id, Is.Not.EqualTo(right.Id));
            Assert.That(left.IsExterior || right.IsExterior, Is.False);
            Assert.That(world.Navigation.FindPath(from, to, authorized).Status, Is.EqualTo(PathStatus.Success));
            Assert.That(world.Navigation.FindPath(from, to, new TraversalPolicy()).Status, Is.EqualTo(PathStatus.Unreachable));
            Assert.That(world.Navigation.FindPath(from, to, new TraversalPolicy(access: 1, standingHeightCells: 3)).Status, Is.EqualTo(PathStatus.Unreachable));
            Assert.That(world.TryChangeBoundaries(new[] { new BoundaryEdit(door, new CellBoundary(BoundaryKind.ClosedDoor, 1)) }, out _, out _), Is.True);
            Assert.That(world.Navigation.FindPath(from, to, authorized).Status, Is.EqualTo(PathStatus.Success));
            Assert.That(world.Navigation.FindPath(from, to, new TraversalPolicy(access: 1, canOpenDoors: false)).Status, Is.EqualTo(PathStatus.Unreachable));
            Assert.That(world.Rooms.TryGetRoom(to, out var closedRoom), Is.True);
            Assert.That(closedRoom.Id, Is.EqualTo(right.Id));
            Assert.That(closedRoom.IsExterior, Is.False);
            Assert.That(world.TryChangeBoundaries(new[] { new BoundaryEdit(new BoundaryCoord(2, 1, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Floor)) }, out _, out _), Is.True);
            Assert.That(world.Navigation.FindPath(from, to, authorized).Status, Is.EqualTo(PathStatus.Blocked));
            Assert.That(world.Navigation.FindPath(from, to, new TraversalPolicy(access: 1, standingHeightCells: 1)).Status, Is.EqualTo(PathStatus.Success));
        }

        [Test]
        public static void ActorHeightRejectsLowCeilingsAndLiveUpperWalls()
        {
            var cells = Enumerable.Repeat(new CellData(TerrainKind.Ground, CellArea.Interior), 6).ToArray();
            var world = new WorldGridSimulation(3, 2, cells, Array.Empty<BoundaryEdit>(),
                Array.Empty<PlacementRequest>(), new[] { new GasDefinition(EnvironmentChannels.Smoke, .1f, 1) });
            var normal = new TraversalPolicy();
            var small = new TraversalPolicy(standingHeightCells: 1);
            var from = new CellCoord(0, 0); var to = new CellCoord(1, 0);
            var path = world.Navigation.FindPath(from, to, normal);
            Assert.That(path.Status, Is.EqualTo(PathStatus.Success));
            Assert.That(world.TryChangeBoundaries(new[] { new BoundaryEdit(new BoundaryCoord(1, 1, BoundaryAxis.Horizontal),
                new CellBoundary(BoundaryKind.Floor)) }, out _, out _), Is.True);
            Assert.That(world.Navigation.CanOccupy(to, normal), Is.False);
            Assert.That(world.Navigation.CanOccupy(to, small), Is.True);
            Assert.That(world.Navigation.IsPathCurrent(path, normal), Is.False);
            Assert.That(world.Navigation.IsStepCurrent(path.Steps[0], normal), Is.False);
            Assert.That(world.Navigation.FindPath(from, to, small).Status, Is.EqualTo(PathStatus.Success));
            Assert.That(world.TryChangeBoundaries(new[] {
                new BoundaryEdit(new BoundaryCoord(1, 1, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Open)),
                new BoundaryEdit(new BoundaryCoord(1, 1, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.Wall))
            }, out _, out _), Is.True);
            Assert.That(world.Navigation.CanOccupy(to, normal), Is.True);
            Assert.That(world.Navigation.FindPath(from, to, normal).Status, Is.EqualTo(PathStatus.Unreachable));
            Assert.That(world.Navigation.FindPath(from, to, small).Status, Is.EqualTo(PathStatus.Success));
            Assert.That(world.TryChangeBoundaries(new[] { new BoundaryEdit(new BoundaryCoord(1, 1, BoundaryAxis.Vertical),
                new CellBoundary(BoundaryKind.ClosedDoor)) }, out _, out _), Is.True);
            Assert.That(world.Navigation.FindPath(from, to, normal).Status, Is.EqualTo(PathStatus.Unreachable),
                "The movement executor opens only the foot-level door.");
            Assert.That(world.Navigation.FindPath(from, to, small).Status, Is.EqualTo(PathStatus.Success));
        }

        [Test]
        public static void StairShaftOpensOnlyItsFloorAndRejectsIntermediateObstructions()
        {
            var cells = Enumerable.Repeat(new CellData(TerrainKind.Ground, CellArea.Interior), 42).ToArray();
            var lower = new CellCoord(2, 0); var upper = new CellCoord(2, 3);
            var opening = new BoundaryCoord(2, 3, BoundaryAxis.Horizontal);
            var floors = Enumerable.Range(0, 6).Select(x => new BoundaryEdit(
                new BoundaryCoord(x, 3, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Floor))).ToArray();
            WorldGridSimulation Create() => new WorldGridSimulation(6, 7, cells, floors,
                Array.Empty<PlacementRequest>(), new[] { new GasDefinition(EnvironmentChannels.Smoke, .1f, 1) });
            var policy = new TraversalPolicy(allowedKinds: TraversalKind.Walk | TraversalKind.Stairs, canStepLedges: false);
            void Add(WorldGridSimulation world) => Assert.That(world.TryAddTraversalLink(
                new TraversalLink("shaft", lower, upper, TraversalKind.Stairs, 300), out _), Is.True);
            var clear = Create(); Add(clear);
            Assert.That(clear.Navigation.IsStairOpening(opening), Is.True);
            Assert.That(clear.Navigation.IsStairOpening(new BoundaryCoord(1, 3, BoundaryAxis.Horizontal)), Is.True);
            Assert.That(clear.Navigation.IsStairOpening(new BoundaryCoord(3, 3, BoundaryAxis.Horizontal)), Is.True);
            Assert.That(clear.Navigation.IsStairOpening(new BoundaryCoord(0, 3, BoundaryAxis.Horizontal)), Is.False);
            var upward = clear.Navigation.FindPath(lower, upper, policy);
            Assert.That(upward.Status, Is.EqualTo(PathStatus.Success));
            Assert.That(clear.Navigation.FindPath(upper, lower, policy).Status, Is.EqualTo(PathStatus.Success));
            Assert.That(clear.TryRemoveTraversalLink("shaft", out _), Is.True);
            Assert.That(clear.Navigation.IsStairOpening(opening), Is.False);
            Assert.That(clear.Navigation.IsStepCurrent(upward.Steps[0], policy), Is.False);
            Assert.That(clear.Navigation.FindPath(lower, upper, policy).Status, Is.EqualTo(PathStatus.Unreachable));

            var obstructed = Create(); Add(obstructed);
            var obstacle = new Footprint(new[] { new CellCoord(0, 0) }, OccupancyLayer.Structure,
                SupportRequirement.None, blocksMovement: true);
            Assert.That(obstructed.TryPlace(new PlacementRequest("shaft-obstacle", new CellCoord(2, 2), obstacle), out _, out _), Is.True);
            Assert.That(obstructed.Navigation.FindPath(lower, upper, policy).Status, Is.EqualTo(PathStatus.Unreachable));
            var roofed = Create(); Add(roofed);
            Assert.That(roofed.TryChangeBoundaries(new[] { new BoundaryEdit(opening,
                new CellBoundary(BoundaryKind.Roof)) }, out _, out _), Is.True);
            Assert.That(roofed.Navigation.FindPath(lower, upper, policy).Status, Is.EqualTo(PathStatus.Unreachable));
            var walled = Create(); Add(walled);
            Assert.That(walled.TryChangeBoundaries(new[] { new BoundaryEdit(new BoundaryCoord(2, 2, BoundaryAxis.Horizontal),
                new CellBoundary(BoundaryKind.Roof)) }, out _, out _), Is.True);
            Assert.That(walled.Navigation.FindPath(lower, upper, policy).Status, Is.EqualTo(PathStatus.Unreachable));
            var shortMover = new TraversalPolicy(allowedKinds: TraversalKind.Walk | TraversalKind.Stairs, canStepLedges: false, standingHeightCells: 1);
            Assert.That(walled.Navigation.FindPath(lower, upper, shortMover).Status, Is.EqualTo(PathStatus.Unreachable));
            Assert.That(roofed.Navigation.FindPath(lower, upper, shortMover).Status, Is.EqualTo(PathStatus.Unreachable));
            var diagonal = Create();
            Assert.That(diagonal.TryAddTraversalLink(new TraversalLink("diagonal", new CellCoord(0, 0), new CellCoord(4, 3), TraversalKind.Stairs, 400), out _), Is.True);
            Assert.That(diagonal.TryPlace(new PlacementRequest("diagonal-obstacle", new CellCoord(3, 2), obstacle), out _, out _), Is.True);
            Assert.That(diagonal.Navigation.FindPath(new CellCoord(0, 0), new CellCoord(4, 3), shortMover).Status, Is.EqualTo(PathStatus.Unreachable));
        }

        [Test]
        public static void ActorHeightSurvivesMobilityAndSaveRestore()
        {
            var policy = new TraversalPolicy(canSwim: true, standingHeightCells: 3);
            Assert.That(policy.ForMobility(0).StandingHeightCells, Is.EqualTo(3));
            var saved = DungeonStory.World.Persistence.SavedTraversalPolicy.Capture(policy);
            Assert.That(saved.CreatePolicy().StandingHeightCells, Is.EqualTo(3));
            saved.standingHeightVersion = 0; saved.standingHeightCells = 0;
            Assert.That(saved.CreatePolicy().StandingHeightCells, Is.EqualTo(2));
            saved.standingHeightVersion = 1;
            Assert.Throws<ArgumentOutOfRangeException>(() => saved.CreatePolicy());
            Assert.Throws<ArgumentOutOfRangeException>(() => new TraversalPolicy(standingHeightCells: 0));
        }

        public static void VerifyCostOnlyQueries()
        {
            CostOnlyQueriesPreserveDirectedLinksDoorsAndLiveInvalidation();
            DestinationOnlyQueriesPreserveTiesRestrictionsAndFailures();
        }

        [Test]
        public static void CostOnlyQueriesPreserveDirectedLinksDoorsAndLiveInvalidation()
        {
            var cells=Enumerable.Repeat(new CellData(TerrainKind.Ground,CellArea.Interior),5).ToArray();
            var world=new WorldGridSimulation(5,1,cells,new[]{
                new BoundaryEdit(new BoundaryCoord(2,0,BoundaryAxis.Vertical),new CellBoundary(BoundaryKind.ClosedDoor)),
                new BoundaryEdit(new BoundaryCoord(4,0,BoundaryAxis.Vertical),new CellBoundary(BoundaryKind.Wall))
            },Array.Empty<PlacementRequest>(),new[]{new GasDefinition(EnvironmentChannels.Smoke,.1f,1)});
            CellCoord At(int x)=>new(x,0);
            var nav=world.Navigation;
            var walker=new TraversalPolicy(walkCost:10);
            var noDoors=new TraversalPolicy(canOpenDoors:false,walkCost:10);
            void Check(CellCoord from,CellCoord to,TraversalPolicy policy)
            {
                bool success=nav.TryGetPathCost(from,to,policy,out long cost);
                var path=nav.FindPath(from,to,policy);
                Assert.That(success,Is.EqualTo(path.Status==PathStatus.Success));
                Assert.That(cost,Is.EqualTo(success?path.Cost:0));
                Assert.That(nav.TryGetPathCost(from,to,policy,out long cached),Is.EqualTo(success));
                Assert.That(cached,Is.EqualTo(cost),"A cached path must retain the same cost-only result.");
            }
            Check(At(0),At(3),walker); Check(At(0),At(3),noDoors);
            Check(At(-1),At(3),walker); Check(At(2),At(2),walker);
            Assert.That(world.TryAddTraversalLink(new TraversalLink("cost-only-one-way",At(0),At(4),TraversalKind.Portal,3,false),out _),Is.True);
            Check(At(0),At(4),walker); Check(At(4),At(0),walker);
            Assert.That(world.TryRemoveTraversalLink("cost-only-one-way",out _),Is.True);
            Check(At(0),At(4),walker);
            Assert.That(world.TryChangeBoundaries(new[]{new BoundaryEdit(new BoundaryCoord(2,0,BoundaryAxis.Vertical),new CellBoundary(BoundaryKind.Wall))},out _,out _),Is.True);
            Check(At(0),At(3),walker);
        }

        [Test]
        public static void DestinationOnlyQueriesPreserveTiesRestrictionsAndFailures()
        {
            var cells=Enumerable.Repeat(new CellData(TerrainKind.Ground,CellArea.Interior),5).ToArray();
            var world=new WorldGridSimulation(5,1,cells,Array.Empty<BoundaryEdit>(),Array.Empty<PlacementRequest>(),new[]{new GasDefinition(EnvironmentChannels.Smoke,.1f,1)});
            var nav=world.Navigation; var walker=new TraversalPolicy();
            CellCoord At(int x)=>new(x,0);
            void Check(CellCoord start,Predicate<CellCoord> matches,Predicate<CellCoord> allowed=null)
            {
                bool success=nav.TryFindNearestPosition(start,walker,matches,out var selected,allowed);
                CellCoord expected;
                var path=allowed==null?nav.FindNearest(start,walker,matches,out expected):nav.FindNearestAvoiding(start,walker,matches,allowed,out expected);
                Assert.That(success,Is.EqualTo(path.Status==PathStatus.Success));
                Assert.That(selected,Is.EqualTo(expected),"Destination ties and failed-query defaults must match the existing query.");
            }
            Check(At(2),c=>c.X==0 || c.X==4);
            Check(At(0),c=>c.X==4,c=>c.X!=2);
            Check(At(0),c=>c.X==1,c=>c.X!=0); // A forbidden origin can still be departed.
            Check(At(0),c=>false); Check(At(-1),c=>true);
            Assert.That(world.TryChangeBoundaries(new[]{new BoundaryEdit(new BoundaryCoord(0,0,BoundaryAxis.Horizontal),new CellBoundary(BoundaryKind.Open))},out _,out _),Is.True);
            Check(At(0),c=>true);
        }

        [Test]
        public static void SharedRoutesPreserveDirectedLinksAndTerrainEntryCost()
        {
            var ground = new CellData(TerrainKind.Ground, CellArea.Interior);
            var water = new CellData(TerrainKind.ShallowWater, CellArea.Interior);
            var cells = new[] { ground, ground, ground, water, ground, ground, ground };
            var wall = new CellBoundary(BoundaryKind.Wall);
            var world = new WorldGridSimulation(cells.Length, 1, cells, new[]
            {
                new BoundaryEdit(new BoundaryCoord(2, 0, BoundaryAxis.Vertical), wall),
                new BoundaryEdit(new BoundaryCoord(5, 0, BoundaryAxis.Vertical), wall)
            }, Array.Empty<PlacementRequest>(), new[] { new GasDefinition(EnvironmentChannels.Smoke, .1f, 1) });
            CellCoord At(int x) => new CellCoord(x, 0);
            Assert.That(world.TryAddTraversalLink(new TraversalLink("arrival", At(0), At(2), TraversalKind.Portal, 3, false), out _), Is.True);
            Assert.That(world.TryAddTraversalLink(new TraversalLink("departure", At(4), At(6), TraversalKind.Portal, 7, false), out _), Is.True);

            var anchor = At(3);
            var walker = new TraversalPolicy(walkCost: 10);
            var outgoing = world.Navigation.MapRoutes(anchor, walker, false);
            var incoming = world.Navigation.MapRoutes(anchor, walker, true);
            Assert.That(outgoing.PathToOrFrom(At(2)).Cost, Is.EqualTo(10));
            Assert.That(incoming.PathToOrFrom(At(2)).Cost, Is.EqualTo(20), "Entering shallow water costs twice as much.");
            Assert.That(outgoing.PathToOrFrom(At(1)).Status, Is.EqualTo(PathStatus.Unreachable));
            Assert.That(incoming.PathToOrFrom(At(1)).Cost, Is.EqualTo(33));
            Assert.That(outgoing.PathToOrFrom(At(5)).Cost, Is.EqualTo(27));
            Assert.That(incoming.PathToOrFrom(At(5)).Status, Is.EqualTo(PathStatus.Unreachable));
            for (int x = 0; x < cells.Length; x++)
            {
                var near = At(x);
                Compare(world.Navigation.FindPath(anchor, near, walker), outgoing.PathToOrFrom(near));
                Compare(world.Navigation.FindPath(near, anchor, walker), incoming.PathToOrFrom(near));
                Assert.That(outgoing.TryGetCost(near, out long forwardCost), Is.EqualTo(outgoing.PathToOrFrom(near).Status == PathStatus.Success));
                Assert.That(forwardCost, Is.EqualTo(outgoing.PathToOrFrom(near).Status == PathStatus.Success ? outgoing.PathToOrFrom(near).Cost : 0));
                Assert.That(incoming.TryGetCost(near, out long reverseCost), Is.EqualTo(incoming.PathToOrFrom(near).Status == PathStatus.Success));
                Assert.That(reverseCost, Is.EqualTo(incoming.PathToOrFrom(near).Status == PathStatus.Success ? incoming.PathToOrFrom(near).Cost : 0));
            }
            Assert.That(outgoing.TryGetCost(anchor, out long anchorCost), Is.True); Assert.That(anchorCost, Is.Zero);
            Assert.That(incoming.TryGetCost(anchor, out anchorCost), Is.True); Assert.That(anchorCost, Is.Zero);

            var nav = world.Navigation;
            Assert.That(nav.FindPath(At(0), At(2), walker).Status, Is.EqualTo(PathStatus.Success));
            Assert.That(world.TryRemoveTraversalLink("arrival", out _), Is.True);
            Assert.That(nav.FindPath(At(0), At(2), walker).Status, Is.EqualTo(PathStatus.Unreachable));
            Assert.That(world.TryChangeBoundaries(new[] { new BoundaryEdit(new BoundaryCoord(2, 0, BoundaryAxis.Vertical),
                new CellBoundary(BoundaryKind.Open)) }, out _, out _), Is.True);
            Assert.That(nav.FindPath(At(0), At(2), walker).Cost, Is.EqualTo(20));
            Assert.That(world.TryChangeBoundaries(new[] { new BoundaryEdit(new BoundaryCoord(2, 0, BoundaryAxis.Horizontal),
                new CellBoundary(BoundaryKind.Open)) }, out _, out _), Is.True);
            Assert.That(nav.FindPath(At(0), At(2), walker).Status, Is.EqualTo(PathStatus.Blocked));
            CheapestWaypointRespectsDirectionAndLiveEntryConditions();
        }

        [Test]
        public static void CheapestWaypointRespectsDirectionAndLiveEntryConditions()
        {
            const int width = 9;
            var ground = new CellData(TerrainKind.Ground, CellArea.Interior);
            var cells = new CellData[width];
            Array.Fill(cells, ground);
            var walls = new BoundaryEdit[width - 2];
            for (int x = 1; x <= walls.Length; x++)
                walls[x - 1] = new BoundaryEdit(new BoundaryCoord(x, 0, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.Wall));
            var world = new WorldGridSimulation(width, 1, cells, walls, Array.Empty<PlacementRequest>(),
                new[] { new GasDefinition(EnvironmentChannels.Smoke, .1f, 1) });
            var nav = world.Navigation;
            var walker = new TraversalPolicy(walkCost: 10);
            CellCoord At(int x) => new CellCoord(x, 0);
            void Link(int from, int to, int cost) =>
                Assert.That(world.TryAddTraversalLink(new TraversalLink($"portal-{from}-{to}", At(from), At(to),
                    TraversalKind.Portal, cost, false), out _), Is.True);

            var start = At(0);
            var goal = At(5);
            var shortWalk = nav.FindPath(At(7), At(8), walker);
            Assert.That(shortWalk.Status, Is.EqualTo(PathStatus.Success));
            Assert.That(nav.MinimumRouteCost(At(7), At(8), walker), Is.InRange(1L, shortWalk.Cost));
            Link(0, 1, 2); Link(1, 5, 20);   // Near pickup, expensive delivery.
            Link(0, 7, 1); Link(7, 5, 1);    // Distant pickup with two cheap one-way legs.
            Link(0, 4, 1); Link(4, 5, 1);    // A distinct, equally good pickup.
            Link(0, 2, 1);                    // Reachable from the worker, stranded after pickup.
            Link(3, 5, 1);                    // Can deliver but the worker cannot reach it.

            var stops = new[] { At(3), At(2), At(-1), At(1), At(7), At(4), At(7) };
            Check(start, goal, walker, stops, 4);
            Check(start, goal, walker, new[] { At(4), At(7) }, 0);
            Check(start, goal, walker, new[] { At(2), At(3), At(6) }, -1);
            Check(start, goal, walker, Array.Empty<CellCoord>(), -1);
            Check(At(-1), goal, walker, stops, -1);
            Check(start, At(width), walker, stops, -1);
            Check(start, start, walker, new[] { At(1), At(0), At(0) }, 1);

            var limit = new TraversalPolicy(environmentLimits: new[] { new TraversalLimit(EnvironmentChannels.Smoke, 0, 5) });
            var avoid = new TraversalPolicy(environmentCosts: new[] { new TraversalCostBand(EnvironmentChannels.Smoke, 0, 5, 3) });
            Check(start, goal, limit, stops, 4);
            Check(start, goal, avoid, stops, 4);
            Assert.That(world.Environment.TryAddDebugValue(EnvironmentChannels.Smoke, At(7), 20, out _, out var error), Is.True, error);
            Check(start, goal, limit, stops, 5);
            Check(start, goal, avoid, stops, 5);
            // A resident already in smoke can leave. Entering the same cell from outside is forbidden.
            Check(At(7), goal, limit, new[] { At(1), At(7), At(3) }, 1);
            Check(start, At(7), limit, new[] { start, At(7), At(4) }, -1);
            Assert.That(world.TryRemoveTraversalLink("portal-4-5", out _), Is.True);
            Check(start, goal, limit, stops, 3);

            void Check(CellCoord from, CellCoord to, TraversalPolicy policy, CellCoord[] candidates, int expected)
            {
                int first = -1;
                long best = long.MaxValue;
                for (int i = 0; i < candidates.Length; i++)
                {
                    var inbound = nav.FindPath(from, candidates[i], policy);
                    var outbound = nav.FindPath(candidates[i], to, policy);
                    if (inbound.Status != PathStatus.Success || outbound.Status != PathStatus.Success) continue;
                    Assert.That(nav.MinimumRouteCost(from, candidates[i], policy), Is.InRange(0L, inbound.Cost));
                    Assert.That(nav.MinimumRouteCost(candidates[i], to, policy), Is.InRange(0L, outbound.Cost));
                    long total = inbound.Cost + outbound.Cost;
                    if (total >= best) continue;
                    first = i;
                    best = total;
                }
                Assert.That(first, Is.EqualTo(expected), "Control routes in this layout must produce the intended winner.");
                Assert.That(nav.CheapestWaypoint(from, to, policy, candidates), Is.EqualTo(first));
            }
        }

        [Test]
        public static void SparseRouteSnapshotsPreserveRowsGapsAndSearchOwnership()
        {
            const int width = 67;
            var world = new WorldGridSimulation(width, 2, new CellData(TerrainKind.Ground, CellArea.Interior),
                new[] { new GasDefinition(EnvironmentChannels.Smoke, .1f, 1) });
            var floors = new BoundaryEdit[width + 2];
            for (int x = 0; x < width; x++)
                floors[x] = new BoundaryEdit(new BoundaryCoord(x, 1, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Floor));
            floors[width] = new BoundaryEdit(new BoundaryCoord(15, 0, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.Wall));
            floors[width + 1] = new BoundaryEdit(new BoundaryCoord(31, 0, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.Wall));
            Assert.That(world.TryChangeBoundaries(floors, out _, out _), Is.True);
            Assert.That(world.TryAddTraversalLink(new TraversalLink("gap", new CellCoord(14, 0), new CellCoord(31, 0),
                TraversalKind.Portal, 3, false), out _), Is.True);
            Assert.That(world.TryAddTraversalLink(new TraversalLink("upper", new CellCoord(66, 0), new CellCoord(0, 1),
                TraversalKind.Portal, 7, false), out _), Is.True);
            // This compact graph deliberately has one-cell-high storeys.
            var policy = new TraversalPolicy(standingHeightCells: 1);
            var start = new CellCoord(0, 0);
            var finish = new CellCoord(66, 1);
            var forward = world.Navigation.MapRoutes(start, policy, false);
            var reverse = world.Navigation.MapRoutes(finish, policy, true);
            var original = forward.PathToOrFrom(finish);
            Assert.That(original.Status, Is.EqualTo(PathStatus.Success));
            for (int y = 0; y < 2; y++)
                for (int x = 0; x < width; x++)
                {
                    var cell = new CellCoord(x, y);
                    Compare(world.Navigation.FindPath(start, cell, policy), forward.PathToOrFrom(cell));
                    Compare(world.Navigation.FindPath(cell, finish, policy), reverse.PathToOrFrom(cell));
                    var path = forward.PathToOrFrom(cell);
                    Assert.That(forward.TryGetCost(cell, out long cost), Is.EqualTo(path.Status == PathStatus.Success));
                    Assert.That(cost, Is.EqualTo(path.Cost));
                }
            foreach (var cell in new[] { new CellCoord(width, 0), new CellCoord(-1, 1), new CellCoord(0, 2), new CellCoord(0, -1) })
            {
                Assert.That(forward.TryGetCost(cell, out long cost), Is.False);
                Assert.That(cost, Is.Zero);
                Assert.That(reverse.PathToOrFrom(cell).Status, Is.EqualTo(PathStatus.Unreachable));
            }
            Assert.That(world.TryRemoveTraversalLink("upper", out _), Is.True);
            Assert.That(world.Navigation.MapRoutes(start, policy, false).TryGetCost(finish, out _), Is.False);
            // A disconnected upper floor starts after page zero and excludes the lower floor.
            var upper = world.Navigation.MapRoutes(finish, policy, false);
            Assert.That(upper.TryGetCost(start, out _), Is.False);
            for (int x = 0; x < width; x++)
                Compare(world.Navigation.FindPath(finish, new CellCoord(x, 1), policy), upper.PathToOrFrom(new CellCoord(x, 1)));
            Compare(original, forward.PathToOrFrom(finish));
            Assert.That(world.Navigation.IsPathCurrent(forward.PathToOrFrom(finish), policy), Is.False);
            // A rejected anchor must not accidentally copy the preceding successful search.
            var empty = world.Navigation.MapRoutes(new CellCoord(-1, 0), policy, false);
            Assert.That(empty.TryGetCost(start, out _), Is.False);
            Assert.That(world.TryChangeBoundaries(new[] { new BoundaryEdit(new BoundaryCoord(0, 1, BoundaryAxis.Horizontal),
                new CellBoundary(BoundaryKind.Open)) }, out _, out _), Is.True);
            var unsupported = world.Navigation.MapRoutes(new CellCoord(0, 1), policy, true);
            Assert.That(unsupported.TryGetCost(new CellCoord(0, 1), out _), Is.False);
        }

        [Test]
        public static void ActivityFacilitySelectionUsesTheActualRouteAndExcludesUnreachableCandidates()
        {
            var world = ActivitySelectionWorld();
            var work = world.Crew.ResidentWork;
            Assert.That(work.TryPlanActivityFacility("selector", "upper-detour", out long detour), Is.True);
            Assert.That(work.TryPlanActivityFacility("selector", "lower-near", out long near), Is.True);
            Assert.That(detour, Is.GreaterThan(near), "The vertically close facility requires the distant staircase.");
            Assert.That(work.TrySelectActivityFacility("selector", new[] { "upper-unreachable", "upper-detour", "lower-near" }, out int selected), Is.True);
            Assert.That(selected, Is.EqualTo(2));
            Assert.That(work.TrySelectActivityFacility("selector", new[] { "upper-unreachable" }, out selected), Is.False);
            Assert.That(selected, Is.EqualTo(-1));
            Assert.That(work.TrySelectActivityFacility("selector", new[] { "lower-near", "lower-near" }, out selected), Is.True);
            Assert.That(selected, Is.Zero, "Equal costs retain the caller's candidate order.");
        }

        [Test]
        public static void ActivityFacilityBatchReturnsEveryCostIncludingUnreachableAndMissingInputs()
        {
            var world = ActivitySelectionWorld();
            var work = world.Crew.ResidentWork;
            var candidates = new[] { "upper-unreachable", "lower-near", "upper-detour", "missing", "lower-near" };
            var expected = new List<long?>();
            foreach (var candidate in candidates)
                expected.Add(work.TryPlanActivityFacility("selector", candidate, out long cost) ? cost : (long?)null);
            var costs = new List<long?> { -1 };
            work.ReadActivityFacilityCosts("selector", candidates, costs);
            Assert.That(costs, Is.EqualTo(expected));
            Assert.That(costs[2], Is.GreaterThan(costs[1]), "Costs after the cheapest candidate must remain available.");
            work.ReadActivityFacilityCosts("unknown-worker", candidates, costs);
            Assert.That(costs, Is.EqualTo(new long?[] { null, null, null, null, null }));
            work.ReadActivityFacilityCosts("selector", Array.Empty<string>(), costs);
            Assert.That(costs, Is.Empty);
            work.ReadActivityFacilityCosts("selector", new[] { "upper-detour" }, costs);
            Assert.That(costs, Is.EqualTo(new[] { expected[2] }));
            expected.Clear();
            foreach (var candidate in candidates)
                expected.Add(work.TryPlanActivityFacility("selector", candidate, out long cost, requireSameRoom: true) ? cost : (long?)null);
            work.ReadActivityFacilityCosts("selector", candidates, costs, requireSameRoom: true);
            Assert.That(costs, Is.EqualTo(expected));
        }

        [Test]
        public static void ActivityFacilitySelectionDoesNotReplaceAnAssignedWorkRouteOrItsMaterialReservation()
        {
            var world = ActivitySelectionWorld();
            Assert.That(world.Construction.TryAddSupply("materials", new CellCoord(1, 0), 8, out var reason), Is.True, reason);
            Assert.That(world.Construction.TryDepositSupply("materials", "wood", 2), Is.True);
            Assert.That(world.Facilities.TryDefineTable("project-definition", 1, 4,
                new BuildSpecification(2, new[] { new ConstructionMaterial("wood", 2) })), Is.True);
            Assert.That(world.Construction.TryStart("wood-project", "project-definition", new CellCoord(13, 0), 0, out reason), Is.True, reason);
            var work = world.Crew.ResidentWork;
            Assert.That(work.TryAssignAvailableWork("selector", FieldWork.Construction | FieldWork.Hauling), Is.True);
            world.Crew.Advance(.1);
            Assert.That(world.Construction.Workforce.TryReadWorker("selector", out var before), Is.True);
            var material = world.Construction.SupplySnapshots.Single(stock => stock.Id == "materials");
            int available = material.Inventory.Available("wood");
            Assert.That(available, Is.Zero, "The assigned delivery must already own both material units.");
            Assert.That(before.NextCell.HasValue, Is.True, "The worker must be moving on the assigned work route.");
            Assert.That(work.TrySelectActivityFacility("selector", new[] { "upper-detour", "lower-near" }, out int selected), Is.True);
            Assert.That(selected, Is.EqualTo(1));
            var costs = new List<long?>();
            work.ReadActivityFacilityCosts("selector", new[] { "upper-detour", "lower-near", "missing" }, costs);
            Assert.That(costs.Count, Is.EqualTo(3));
            Assert.That(costs[2], Is.Null);
            Assert.That(world.Construction.Workforce.TryReadWorker("selector", out var after), Is.True);
            Assert.That(after.Stage, Is.EqualTo(before.Stage));
            Assert.That(after.SiteId, Is.EqualTo(before.SiteId));
            Assert.That(after.SourceId, Is.EqualTo(before.SourceId));
            Assert.That(after.Cell, Is.EqualTo(before.Cell));
            Assert.That(after.NextCell, Is.EqualTo(before.NextCell));
            Assert.That(after.TravelFraction, Is.EqualTo(before.TravelFraction));
            Assert.That(after.Bag.Count("wood"), Is.EqualTo(before.Bag.Count("wood")));
            material = world.Construction.SupplySnapshots.Single(stock => stock.Id == "materials");
            Assert.That(material.Inventory.Count("wood"), Is.EqualTo(2));
            Assert.That(material.Inventory.Available("wood"), Is.EqualTo(available));
            foreach (string facility in new[] { "upper-unreachable", "upper-detour", "lower-near" })
            {
                Assert.That(world.Facilities.TryGetSnapshot(facility, out var view), Is.True);
                Assert.That(view.OccupiedSeats, Is.Zero, "A route selection query cannot book a service seat.");
            }
        }

        [Test]
        public static void RejectedPartialWorkStepCanBeCancelledAndRedirectedWithoutMovingThroughTheBlockedEdge()
        {
            var world = ActivitySelectionWorld();
            var work = world.Crew.ResidentWork;
            Assert.That(world.Construction.TryAddSupply("blocked-step-materials", new CellCoord(1, 0), 8, out var reason), Is.True, reason);
            Assert.That(world.Construction.TryDepositSupply("blocked-step-materials", "wood", 2), Is.True);
            Assert.That(world.Facilities.TryDefineTable("blocked-step-project", 1, 4,
                new BuildSpecification(2, new[] { new ConstructionMaterial("wood", 2) })), Is.True);
            Assert.That(world.Construction.TryStart("blocked-step-site", "blocked-step-project", new CellCoord(13, 0), 0, out reason), Is.True, reason);
            Assert.That(work.TryAssignAvailableWork("selector", FieldWork.Construction | FieldWork.Hauling), Is.True);
            world.Crew.Advance(.1);
            Assert.That(world.Construction.Workforce.TryReadWorker("selector", out var partial), Is.True);
            Assert.That(partial.Cell, Is.EqualTo(new CellCoord(5, 0)));
            Assert.That(partial.NextCell, Is.EqualTo((CellCoord?)new CellCoord(4, 0)));
            Assert.That(partial.TravelFraction, Is.GreaterThan(0).And.LessThan(1));
            Assert.That(world.Construction.SupplySnapshots.Single(s => s.Id == "blocked-step-materials").Inventory.Available("wood"), Is.Zero);

            // Close the edge after movement has begun, before its authority cell commits.
            world.BlockBoundary(new BoundaryCoord(5, 0, BoundaryAxis.Vertical));
            world.Crew.Advance(.1);
            Assert.That(world.Construction.Workforce.TryReadWorker("selector", out var refused), Is.True);
            Assert.That(refused.Cell, Is.EqualTo(partial.Cell), "Rejected traversal cannot commit the blocked destination.");
            Assert.That(work.InterruptForRoutine("selector"), Is.True);
            var stock = world.Construction.SupplySnapshots.Single(s => s.Id == "blocked-step-materials").Inventory;
            Assert.That(stock.Count("wood"), Is.EqualTo(2));
            Assert.That(stock.Available("wood"), Is.EqualTo(2), "Cancelling the old delivery releases its material reservation.");

            var destination = new CellCoord(7, 0);
            var result = MovementResult.Moving;
            var previous = refused.Cell;
            for (int i = 0; i < 100 && result != MovementResult.Arrived; i++)
            {
                world.Crew.Advance(.1);
                result = work.TryMoveForActivity("selector", destination, .1);
                Assert.That(world.Construction.Workforce.TryReadWorker("selector", out var current), Is.True);
                Assert.That(current.Cell.Y, Is.Zero);
                Assert.That(current.Cell.X, Is.GreaterThanOrEqualTo(5), "The abandoned blocked edge must never be completed later.");
                Assert.That(Math.Abs(current.Cell.X - previous.X), Is.LessThanOrEqualTo(1), "Redirected movement still commits one real edge at a time.");
                previous = current.Cell;
            }
            Assert.That(result, Is.EqualTo(MovementResult.Arrived), "The rejected partial edge must not trap every later route in cancellation cleanup.");
            Assert.That(previous, Is.EqualTo(destination));
            stock = world.Construction.SupplySnapshots.Single(s => s.Id == "blocked-step-materials").Inventory;
            Assert.That(stock.Count("wood"), Is.EqualTo(2));
            Assert.That(stock.Available("wood"), Is.EqualTo(2));
            Assert.That(world.Construction.Workforce.TryReadWorker("selector", out var finished), Is.True);
            Assert.That(finished.Bag.Count("wood"), Is.Zero);
        }

        [Test]
        public static void WorkSelectionSkipsBlockedCandidatesAndRechecksAfterCancellationAndWallChange()
        {
            var world = ActivitySelectionWorld();
            var ground = world.Construction.Ground;
            Assert.That(ground.TryDefineHarvest("wood", "wood", 2, 1), Is.True);
            var nodes = new[] { new CellCoord(1, 3), new CellCoord(2, 3), new CellCoord(10, 0), new CellCoord(2, 0) };
            foreach (var cell in nodes)
            {
                Assert.That(ground.TryAddNode(cell, "wood", 2), Is.True);
                Assert.That(ground.TryOrderHarvest(cell, 2), Is.True);
            }
            var work = world.Crew.ResidentWork;
            Assert.That(work.TryAssignAvailableWork("selector", FieldWork.Harvesting), Is.True);
            Assert.That(world.Construction.Workforce.TryReadWorker("selector", out var first), Is.True);
            Assert.That(first.Stage, Is.EqualTo(ConstructionWorkerStage.Harvesting));
            Assert.That(first.Cell, Is.EqualTo(new CellCoord(5, 0)));
            Assert.That(first.NextCell, Is.EqualTo((CellCoord?)new CellCoord(6, 0)));
            Assert.That(work.InterruptForRoutine("selector"), Is.True);
            foreach (var cell in nodes)
            {
                Assert.That(ground.TryReadNode(cell, out var node), Is.True);
                Assert.That(node.Units, Is.EqualTo(2));
                Assert.That(node.OrderedUnits, Is.EqualTo(2));
            }
            world.BlockBoundary(new BoundaryCoord(9, 0, BoundaryAxis.Vertical));
            Assert.That(work.TryAssignAvailableWork("selector", FieldWork.Harvesting), Is.True);
            Assert.That(world.Construction.Workforce.TryReadWorker("selector", out var second), Is.True);
            Assert.That(second.Cell, Is.EqualTo(first.Cell));
            Assert.That(second.NextCell, Is.EqualTo((CellCoord?)new CellCoord(4, 0)), "The next selection must use the changed wall, not its previous route tree.");
            Assert.That(second.Bag.Count("wood"), Is.Zero);
            for (int i = 0; i < 300 && ground.TryReadNode(nodes[3], out _); i++) world.Crew.Advance(.1);
            Assert.That(ground.TryReadNode(nodes[3], out _), Is.False, "The reachable fallback must actually be harvested.");
            for (int i = 0; i < 3; i++)
            {
                Assert.That(ground.TryReadNode(nodes[i], out var node), Is.True);
                Assert.That(node.Units, Is.EqualTo(2));
            }
        }

        [Test]
        public static void MovementPathQueryCopiesOnlyRemainingStepsWithoutChangingMovement()
        {
            var fixture = ActivitySelectionWorld();
            var workforce = fixture.Construction.Workforce;
            var steps = new List<TraversalStep>();
            Assert.That(workforce.TryCopyMovementPath("selector", steps), Is.True);
            Assert.That(steps, Is.Empty);
            var goal = new CellCoord(9, 0);
            Assert.That(fixture.Crew.ResidentWork.TryMoveForActivity("selector", goal, .1), Is.EqualTo(MovementResult.Moving));
            Assert.That(workforce.TryCopyMovementPath("selector", steps), Is.True);
            Assert.That(steps.Count, Is.EqualTo(4));
            Assert.That(steps[0].From, Is.EqualTo(new CellCoord(5, 0)));
            Assert.That(steps[^1].To, Is.EqualTo(goal));
            workforce.TryReadWorker("selector", out var before);
            steps.Clear(); steps.Add(new TraversalStep(goal, new CellCoord(0, 0)));
            Assert.That(workforce.TryCopyMovementPath("selector", steps), Is.True);
            workforce.TryReadWorker("selector", out var after);
            Assert.That(steps.Count, Is.EqualTo(4));
            Assert.That(after.Cell, Is.EqualTo(before.Cell));
            Assert.That(after.TravelFraction, Is.EqualTo(before.TravelFraction));
            var result = MovementResult.Moving;
            for (int i=0;i<100 && result!=MovementResult.Arrived;i++)
            {
                fixture.Crew.Advance(.1);
                result=fixture.Crew.ResidentWork.TryMoveForActivity("selector",goal,.1);
            }
            Assert.That(result,Is.EqualTo(MovementResult.Arrived));
            Assert.That(workforce.TryCopyMovementPath("selector",steps),Is.True);
            Assert.That(steps,Is.Empty);
            steps.Add(new TraversalStep(goal,new CellCoord(0,0)));
            Assert.That(workforce.TryCopyMovementPath("absent",steps),Is.False);
            Assert.That(steps,Is.Empty);
        }

        private static ActivitySelectionFixture ActivitySelectionWorld() => new();

        private sealed class ActivitySelectionFixture : IConstructionSpace, IFacilityWorld, IActorTravelWorld
        {
            private readonly WorldGridSimulation space = new(20, 4, new CellData(TerrainKind.Ground, CellArea.Interior),
                ContractFacilityContent.CompileGases());
            private readonly FacilitySimulation simulation;
            internal readonly WorkforceSimulation Crew;
            internal ConstructionSystem Construction => Crew.Construction;
            internal FacilitySystem Facilities => simulation.Facilities;

            internal ActivitySelectionFixture()
            {
                simulation = new FacilitySimulation(this, _ => false, (_, _, _) => false);
                ContractFacilityContent.Register(simulation);
                Crew = new WorkforceSimulation(this, simulation, this, new ActorPopulation());
                var floors = Enumerable.Range(0, 20).Select(x => new BoundaryEdit(new BoundaryCoord(x, 3, BoundaryAxis.Horizontal),
                    new CellBoundary(BoundaryKind.Floor))).ToArray();
                Assert.That(space.TryChangeBoundaries(floors, out _, out _), Is.True);
                Assert.That(space.TryAddTraversalLink(new TraversalLink("far-stair", new CellCoord(18, 0), new CellCoord(18, 3), TraversalKind.Stairs, 300), out _), Is.True);
                Assert.That(space.TryChangeBoundaries(new[] { new BoundaryEdit(new BoundaryCoord(3, 3, BoundaryAxis.Vertical),
                    new CellBoundary(BoundaryKind.Wall)) }, out _, out _), Is.True);
                Place("upper-unreachable", new CellCoord(0, 3));
                Place("upper-detour", new CellCoord(5, 3));
                Place("lower-near", new CellCoord(8, 0));
                var policy = new TraversalPolicy(allowedKinds: TraversalKind.Walk | TraversalKind.Stairs, canStepLedges: false);
                Assert.That(Construction.Workforce.TryAdd("selector", new CellCoord(5, 0), 4, policy), Is.True);
                Assert.That(Crew.ResidentWork.ClaimForRoutine("selector", false, () => true, () => true), Is.True);
            }
            private void Place(string id, CellCoord cell) =>
                Assert.That(Facilities.TryPlaceForSetup(id, "table", cell, 0, out var reason), Is.True, reason);
            internal void BlockBoundary(BoundaryCoord edge) =>
                Assert.That(space.TryChangeBoundaries(new[] { new BoundaryEdit(edge, new CellBoundary(BoundaryKind.Wall)) }, out _, out _), Is.True);
            public int CellCount => space.Grid.CellCount;
            public long GridRevision => space.Grid.Revision;
            public long EnvironmentRevision => space.Environment.Revision;
            public NavigationService Navigation => space.Navigation;
            public double WorkStepRemainder => 0;
            public double SimulatedWorkSeconds => 0;
            public bool Contains(CellCoord cell) => space.Grid.Contains(cell);
            public CellBoundary GetBoundary(BoundaryCoord edge) => space.Grid.GetBoundary(edge);
            public IReadOnlyList<PlacementRecord> GetPlacements(CellCoord cell) => space.Grid.GetPlacements(cell);
            public bool SupportsTraversal(TraversalPolicy policy) => policy.CanBind(space.Environment, out _);
            public bool TryReadApproach(string id, out WorkplaceApproach target) => simulation.TryReadApproach(id, out target);
            public bool IsCurrent(WorkplaceApproach target) => simulation.IsCurrent(target);
            public bool IsInSameRoom(CellCoord station, CellCoord stand) => space.Rooms.AreInSameRoom(station, stand);
            public bool TryOpenDoor(BoundaryCoord edge) => false;
            public bool IsInterior(CellCoord cell) => Contains(cell);
            public bool HasBuildConnection(FacilityNetworkLayout definition, CellCoord cell, int rotation, PortMedium medium) => false;
            public bool CanIntroduceItem(string item, bool individual) => true;
            public bool HasEnvironmentChannel(string channel) => space.Environment.TryGetChannel(channel, out _);
            public bool CanPlace(PlacementRequest request, out GridFailure failure, bool allowResourceClearance = false) => space.Grid.CanPlace(request, out failure);
            public bool TryPlaceFootprint(PlacementRequest request, out GridChange change, out GridFailure failure, bool allowResourceClearance = false) => space.TryPlace(request, out change, out failure);
            public bool TryPlaceStockpile(string id, CellCoord cell, out GridChange change, out GridFailure failure) =>
                space.TryPlace(new PlacementRequest(id, cell, ConstructionSystem.StockpileShape), out change, out failure);
            public bool RemoveRegisteredPlacement(string id, out GridChange change, out GridFailure failure) => space.TryRemove(id, out change, out failure);
            public void Publish(GridChange change) { }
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
