using System;
using DungeonStory.World.Navigation;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;

namespace DungeonStory.Tests.WorldContracts
{
    public static class TraversalProgressTests
    {
        [Test]
        public static void CachedDurationCannotBypassANewlyBlockedBoundary()
        {
            var world = new GridWorld(2, 1, new CellData(TerrainKind.Ground, CellArea.Interior));
            var step = new TraversalStep(default, new CellCoord(1, 0));
            var policy = new TraversalPolicy();
            double duration = 0;
            Assert.That(TraversalProgress.TryReadDuration(world.Navigation, step, policy, ref duration), Is.True);
            double cached = duration;
            Assert.That(world.TryChangeBoundary(step.WalkBoundary, new CellBoundary(BoundaryKind.Wall), out _, out var error), Is.True, error.ToString());
            Assert.That(TraversalProgress.TryReadDuration(world.Navigation, step, policy, ref duration), Is.False);
            Assert.That(duration, Is.EqualTo(cached));
        }

        [Test]
        public static void PartialStepAndArrivalPreserveTheRemainingTimeBudget()
        {
            double elapsed = 0, remaining = .25;
            Assert.That(TraversalProgress.Advance(1, 2, ref elapsed, ref remaining), Is.False);
            Assert.That(elapsed, Is.EqualTo(.5));
            Assert.That(remaining, Is.Zero);
            remaining = 1;
            Assert.That(TraversalProgress.Advance(1, 2, ref elapsed, ref remaining), Is.True);
            Assert.That(elapsed, Is.EqualTo(1));
            Assert.That(remaining, Is.EqualTo(.75));
            elapsed = 0;
            Assert.That(TraversalProgress.Advance(.5, 1, ref elapsed, ref remaining), Is.True);
            Assert.That(remaining, Is.EqualTo(.25));
        }

        [Test]
        public static void AStoppedActorKeepsItsProgressAndTimeBudget()
        {
            double elapsed = .5, remaining = 1;
            Assert.That(TraversalProgress.Advance(1, 0, ref elapsed, ref remaining), Is.False);
            Assert.That(elapsed, Is.EqualTo(.5));
            Assert.That(remaining, Is.EqualTo(1));
        }

        [TestCase(0)]
        [TestCase(-1)]
        [TestCase(double.NaN)]
        [TestCase(double.PositiveInfinity)]
        public static void InvalidDurationIsRejectedBeforeProgressChanges(double duration)
        {
            double elapsed = .25, remaining = 1;
            Assert.Throws<ArgumentOutOfRangeException>(() => TraversalProgress.Advance(duration, 1, ref elapsed, ref remaining));
            Assert.That(elapsed, Is.EqualTo(.25));
            Assert.That(remaining, Is.EqualTo(1));
        }
    }
}
