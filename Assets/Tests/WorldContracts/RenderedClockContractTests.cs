using System;
using System.Linq;
using DungeonStory.World.Environment;
using DungeonStory.World.Persistence;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;
using NUnit.Framework;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class RenderedClockContractTests
    {
        [Test]
        public void StallsRetainTimePauseDebtAndPreserveMealConsumption()
        {
            var world = ResidentBreakdownEpisodeTests.CreateScenario(ResidentBreakdownKind.FoodBinge);
            var saved = GridWorldPersistence.CaptureForSceneReload(world);
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out var reference, out var failure), Is.True, failure);
            var inputs = new EnvironmentStepInputs(20, 70);
            double start = world.Facilities.SimulatedSeconds, total = 0;
            void Frame(double elapsed)
            {
                double before = world.Facilities.SimulatedSeconds;
                world.AdvanceFrame(elapsed, inputs); total += elapsed;
                Assert.That(world.Facilities.SimulatedSeconds - before, Is.InRange(0, .100000001));
                Assert.That(world.Facilities.SimulatedSeconds - start + world.PendingFrameSeconds, Is.EqualTo(total).Within(1e-8));
            }
            Frame(.027); Frame(.48);
            double debt = world.PendingFrameSeconds;
            Assert.That(debt, Is.GreaterThan(.3));
            Frame(0); Assert.That(world.PendingFrameSeconds, Is.EqualTo(debt));
            Assert.Throws<ArgumentOutOfRangeException>(() => world.AdvanceFrame(double.NaN, inputs));
            Assert.Throws<ArgumentNullException>(() => world.AdvanceFrame(.1, null));
            Assert.That(world.PendingFrameSeconds, Is.EqualTo(debt));
            for (int i = 0; i < 4000; i++) Frame(i % 701 == 0 ? .8 : .03);
            for (int i = 0; world.PendingFrameSeconds > 1e-10 && i < 100; i++) Frame(.01);
            Assert.That(world.PendingFrameSeconds, Is.Zero.Within(1e-10));
            reference.Tick(total, inputs);
            string actor = ResidentBreakdownEpisodeTests.ScenarioActor;
            Assert.That(world.Residents.TryRead(actor, out var actual), Is.True);
            Assert.That(reference.Residents.TryRead(actor, out var expected), Is.True);
            Assert.That(actual.Meals, Is.GreaterThan(0), "Real meals must finish while catching up.");
            Assert.That(actual.Meals, Is.EqualTo(expected.Meals));
            Assert.That(Food(world), Is.EqualTo(Food(reference)), "Catch-up must not consume food twice or skip consumption.");
            Frame(.9);
            Assert.That(world.Residents.TryRead(actor, out actual), Is.True);
            saved = GridWorldPersistence.CaptureForSceneReload(world);
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out var restored, out failure), Is.True, failure);
            Assert.That(restored.PendingFrameSeconds, Is.Zero, "Saved gameplay resumes without replaying the previous process's wall-clock stall.");
            Assert.That(Food(restored), Is.EqualTo(Food(world)));
            Assert.That(restored.Residents.TryRead(actor, out var loaded), Is.True);
            Assert.That(loaded.Meals, Is.EqualTo(actual.Meals));
        }

        private static int Food(GridWorld world) =>
            world.Construction.Ground.PileSnapshots.Sum(p => p.Inventory.Count("food:grain")) +
            world.Facilities.Snapshots.Sum(f => f.Inventory.Count("food:grain")) +
            world.Construction.Workforce.WorkerSnapshots.Sum(w => w.Bag.Count("food:grain"));
    }
}
