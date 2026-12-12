using System;
using DungeonStory.World.Residents;
using NUnit.Framework;

namespace DungeonStory.Tests.WorldContracts
{
    public static class ItemHandlingPauseTests
    {
        [Test]
        public static void NoHoldPreservesMovementBudget()
        {
            var pause = new ItemHandlingPause();
            Assert.That(pause.IsHolding, Is.False);
            Assert.That(pause.MovementSeconds(.2), Is.EqualTo(.2));
            pause.BeginStep(.05);
            Assert.That(pause.MovementSeconds(.2), Is.EqualTo(.2));
        }

        [Test]
        public static void RepeatedHoldDoesNotAccumulateAndOnlyUnblockedStepTimeMoves()
        {
            var pause = new ItemHandlingPause();
            pause.BeginStep(.05);
            pause.Hold();
            pause.Hold();
            Assert.That(pause.IsHolding, Is.True);
            Assert.That(pause.MovementSeconds(.05), Is.Zero);
            pause.BeginStep(.05);
            Assert.That(pause.MovementSeconds(.05), Is.Zero);
            pause.BeginStep(.1);
            Assert.That(pause.IsHolding, Is.False);
            Assert.That(pause.MovementSeconds(.1), Is.EqualTo(.05).Within(1e-9));
        }

        [Test]
        public static void QueriesDoNotConsumeTimeAndInvalidArgumentsAreRejected()
        {
            var pause = new ItemHandlingPause();
            pause.Hold();
            pause.BeginStep(.15);
            Assert.That(pause.MovementSeconds(.15), Is.EqualTo(.05).Within(1e-9));
            Assert.That(pause.MovementSeconds(.15), Is.EqualTo(.05).Within(1e-9));
            Assert.That(pause.MovementSeconds(.05), Is.EqualTo(.05).Within(1e-9));
            Assert.That(pause.MovementSeconds(.02), Is.EqualTo(.02));
            foreach (double invalid in new[] { -.1, double.NaN, double.PositiveInfinity, double.NegativeInfinity })
            {
                Assert.Throws<ArgumentOutOfRangeException>(() => pause.BeginStep(invalid));
                Assert.Throws<ArgumentOutOfRangeException>(() => pause.Hold(invalid));
                Assert.Throws<ArgumentOutOfRangeException>(() => pause.MovementSeconds(invalid));
            }
            Assert.That(pause.MovementSeconds(.15), Is.EqualTo(.05).Within(1e-9));
        }
    }
}
