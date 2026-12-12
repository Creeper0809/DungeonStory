using System;
using System.Linq;
using DungeonStory.World.Navigation;
using DungeonStory.World.Spatial;
using DungeonStory.World.Runtime;
using DungeonStory.World.Persistence;
using NUnit.Framework;

namespace DungeonStory.Tests.WorldContracts
{
    public static class SlopedStairTests
    {
        [TestCase(1)]
        [TestCase(-1)]
        public static void ConnectedSlopesWalkBothWaysWithoutJumpAndRestore(int direction)
        {
            var world = new GridWorld(10, 8, new CellData(TerrainKind.Ground, CellArea.Exterior));
            var start = new CellCoord(direction > 0 ? 2 : 7, 0);
            CellCoord At(int i) => new CellCoord(start.X + direction * i, i);
            Assert.That(world.TryChangeBoundaries(new[] { new BoundaryEdit(new BoundaryCoord(start.X, 0, BoundaryAxis.Horizontal),
                new CellBoundary(BoundaryKind.Floor)) }, out _, out _), Is.True);
            var policy = new TraversalPolicy(allowedKinds: TraversalKind.Walk, canStepLedges: false);
            for (int i = 0; i < 3; i++) Assert.That(world.TryAddTraversalLink(new TraversalLink("slope-" + i,
                At(i), At(i + 1), TraversalKind.Walk, 142), out _), Is.True);
            var up = world.Navigation.FindPath(At(0), At(3), policy);
            Assert.That(up.Status, Is.EqualTo(PathStatus.Success));
            Assert.That(up.Steps.Count, Is.EqualTo(3));
            foreach (var step in up.Steps)
            {
                Assert.That(step.Link.IsSlope, Is.True);
                Assert.That(step.IsLedge, Is.False);
                Assert.That(step.PositionLift(.5), Is.Zero);
                Assert.That(world.Navigation.TryGetStepDuration(step, policy, out var seconds), Is.True);
                Assert.That(seconds, Is.EqualTo(Math.Ceiling(policy.WalkCost * Math.Sqrt(2)) / 100));
            }
            Assert.That(world.Navigation.FindPath(At(3), At(0), policy).Status, Is.EqualTo(PathStatus.Success));
            Assert.That(world.Navigation.IsStairOpening(new BoundaryCoord(At(1).X, 1, BoundaryAxis.Horizontal)), Is.False);
            Assert.That(world.TryAddTraversalLink(new TraversalLink("duplicate", At(1), At(0), TraversalKind.Walk, 142), out _), Is.False);
            var saved = UnityEngine.JsonUtility.FromJson<GridWorldSaveData>(UnityEngine.JsonUtility.ToJson(GridWorldPersistence.Capture(world)));
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out var restored, out var reason), Is.True, reason);
            Assert.That(restored.Navigation.Links.Count, Is.EqualTo(3));
            Assert.That(restored.Navigation.FindPath(At(3), At(0), policy).Status, Is.EqualTo(PathStatus.Success));
            Assert.That(restored.TryRemoveTraversalLink("slope-0", out _), Is.True);
            Assert.That(restored.Navigation.CanOccupy(At(2), policy), Is.False);
            Assert.That(world.TryChangeBoundaries(new[] { new BoundaryEdit(new BoundaryCoord(At(1).X, 2, BoundaryAxis.Horizontal),
                new CellBoundary(BoundaryKind.Roof)) }, out _, out _), Is.True);
            Assert.That(world.Navigation.IsStepCurrent(up.Steps[0], policy), Is.False);
            Assert.That(world.Navigation.FindPath(At(0), At(3), policy).Status, Is.Not.EqualTo(PathStatus.Success));
        }

        [Test]
        public static void SlopeRejectsLongLinksAndReplacesNaturalHop()
        {
            Assert.Throws<ArgumentException>(() => new TraversalLink("bad", new CellCoord(0, 0), new CellCoord(2, 1), TraversalKind.Walk, 142));
            var world = new GridWorld(6, 5, new CellData(TerrainKind.Ground, CellArea.Exterior));
            var a = new CellCoord(1, 0); var b = new CellCoord(2, 1);
            Assert.That(world.TryChangeBoundaries(new[] {
                new BoundaryEdit(new BoundaryCoord(a.X,a.Y,BoundaryAxis.Horizontal),new CellBoundary(BoundaryKind.Floor)),
                new BoundaryEdit(new BoundaryCoord(b.X,b.Y,BoundaryAxis.Horizontal),new CellBoundary(BoundaryKind.Floor))
            }, out _, out _), Is.True);
            var policy = new TraversalPolicy(canStepLedges: true);
            Assert.That(world.Navigation.FindPath(a,b,policy).Steps.Single().IsLedge, Is.True);
            Assert.That(world.TryAddTraversalLink(new TraversalLink("slope",a,b,TraversalKind.Walk,142),out _),Is.True);
            Assert.That(world.Navigation.FindPath(a,b,policy).Steps.Single().Link.IsSlope,Is.True);
            Assert.That(world.TryRemoveTraversalLink("slope",out _),Is.True);
            Assert.That(world.Navigation.FindPath(a,b,policy).Steps.Single().IsLedge,Is.True);
        }

        [TestCase(7,15)]
        [TestCase(50,100)]
        [TestCase(200,400)]
        public static void ActorWalkingCostControlsPathPruning(int walkingCost, int alternativeCost)
        {
            var world = new GridWorld(6,5,new CellData(TerrainKind.Ground,CellArea.Exterior));
            var a = new CellCoord(1,0); var b = new CellCoord(2,1);
            Assert.That(world.TryChangeBoundaries(new[] {new BoundaryEdit(new BoundaryCoord(a.X,a.Y,BoundaryAxis.Horizontal),
                new CellBoundary(BoundaryKind.Floor))},out _,out _),Is.True);
            // Discover the more expensive route first, then improve it via the walking link.
            Assert.That(world.TryAddTraversalLink(new TraversalLink("alternative",a,b,TraversalKind.Portal,alternativeCost),out _),Is.True);
            Assert.That(world.TryAddTraversalLink(new TraversalLink("slope",a,b,TraversalKind.Walk,9999),out _),Is.True);
            var policy = new TraversalPolicy(walkCost: walkingCost,canStepLedges:false);
            long expected = (long)Math.Ceiling(walkingCost * Math.Sqrt(2));
            Assert.That(world.Navigation.FindPath(a,b,policy).Cost,Is.EqualTo(expected));
            Assert.That(world.Navigation.FindPath(b,a,policy).Cost,Is.EqualTo(expected));
            Assert.That(world.Navigation.MapRoutes(b,policy,true).TryGetCost(a,out var reverse),Is.True);
            Assert.That(reverse,Is.EqualTo(expected));
            Assert.That(world.Navigation.MinimumRouteCost(a,b,policy),Is.LessThanOrEqualTo(expected));
        }
    }
}
