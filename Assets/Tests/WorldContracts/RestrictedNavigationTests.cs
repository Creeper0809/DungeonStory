using System;
using System.Collections.Generic;
using DungeonStory.World.Environment;
using DungeonStory.World.Navigation;
using DungeonStory.World.Spatial;
using NUnit.Framework;

namespace DungeonStory.Tests.WorldContracts
{
    public static class RestrictedNavigationTests
    {
        [Test]
        public static void KnownRestrictedDestinationUsesTargetedSearchAndPreservesPollutionRejection()
        {
            var cells=new CellData[128];Array.Fill(cells,new CellData(TerrainKind.Ground,CellArea.Interior));
            var world=new WorldGridSimulation(128,1,cells,Array.Empty<BoundaryEdit>(),Array.Empty<PlacementRequest>(),
                new[]{new GasDefinition(EnvironmentChannels.Smoke,.1f,1)});
            var nav=world.Navigation;var policy=new TraversalPolicy();
            var start=new CellCoord(2,0);var seat=new CellCoord(5,0);
            Predicate<CellCoord> allowed=_=>true;
            long before=nav.ExpandedNodes;
            var targeted=nav.FindPathAvoiding(start,seat,policy,allowed);
            long targetedNodes=nav.ExpandedNodes-before;before=nav.ExpandedNodes;
            var general=nav.FindNearestAvoiding(start,policy,at=>at==seat,allowed,out var found);
            long generalNodes=nav.ExpandedNodes-before;
            Assert.That(targeted.Status,Is.EqualTo(PathStatus.Success));Assert.That(found,Is.EqualTo(seat));
            Assert.That(targeted.Cost,Is.EqualTo(general.Cost));Assert.That(targetedNodes,Is.LessThan(generalNodes));
            Assert.That(nav.FindPathAvoiding(start,seat,policy,at=>at!=new CellCoord(3,0)).Status,Is.EqualTo(PathStatus.Unreachable));
        }

        [Test]
        public static void RestrictedRoutesLeaveDirtyOriginAndRejectDirtyIntermediateCells()
        {
            var ground = new CellData(TerrainKind.Ground, CellArea.Interior);
            var world = new WorldGridSimulation(5, 1, new[] { ground, ground, ground, ground, ground },
                Array.Empty<BoundaryEdit>(), Array.Empty<PlacementRequest>(),
                new[] { new GasDefinition(EnvironmentChannels.Smoke, .1f, 1) });
            CellCoord At(int x) => new CellCoord(x, 0);
            var nav = world.Navigation;
            var policy = new TraversalPolicy();
            var dirty = new HashSet<CellCoord> { At(0), At(2) };
            Predicate<CellCoord> allowed = cell => !dirty.Contains(cell);
            Assert.That(nav.FindPath(At(0), At(4), policy).Status, Is.EqualTo(PathStatus.Success));
            Assert.That(nav.FindPathAvoiding(At(0), At(4), policy, allowed).Status, Is.EqualTo(PathStatus.Unreachable),
                "A clean destination does not permit crossing a polluted intermediate cell.");
            Assert.That(world.TryAddTraversalLink(new TraversalLink("clean-bypass", At(1), At(3), TraversalKind.Portal, 300, false), out _), Is.True);
            var route = nav.FindPathAvoiding(At(0), At(4), policy, allowed);
            Assert.That(route.Status, Is.EqualTo(PathStatus.Success));
            Assert.That(route.Steps.Count, Is.EqualTo(3));
            foreach (var step in route.Steps) Assert.That(allowed(step.To), Is.True);
            var nearest = nav.FindNearestAvoiding(At(0), policy, cell => cell == At(4), allowed, out var destination);
            Assert.That(nearest.Status, Is.EqualTo(PathStatus.Success));
            Assert.That(destination, Is.EqualTo(At(4)));
            Assert.That(nav.FindPathAvoiding(At(4), At(0), policy, allowed).Status, Is.EqualTo(PathStatus.Blocked));
            var noPortal = new TraversalPolicy(allowedKinds: TraversalKind.Walk);
            Assert.That(nav.FindPathAvoiding(At(0), At(4), noPortal, allowed).Status, Is.EqualTo(PathStatus.Unreachable),
                "The query restriction must preserve the actor's original traversal permissions.");
            dirty.Add(At(3));
            Assert.That(nav.FindPathAvoiding(At(0), At(4), policy, allowed).Status, Is.EqualTo(PathStatus.Unreachable),
                "The same predicate instance reads live pollution without reusing an unrestricted cached route.");
            Assert.That(nav.FindNearestAvoiding(At(0), policy, cell => cell == At(4), allowed, out _).Status,
                Is.EqualTo(PathStatus.Unreachable));
            Assert.That(nav.FindPath(At(0), At(4), policy).Status, Is.EqualTo(PathStatus.Success),
                "Query-local restrictions must not change ordinary navigation.");
        }
    }
}
