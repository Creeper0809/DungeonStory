using System.Linq;
using DungeonStory.World.Navigation;
using DungeonStory.World.Environment;
using DungeonStory.World.Residents;
using DungeonStory.World.Spatial;
using NUnit.Framework;

namespace DungeonStory.Tests.WorldContracts
{
    public static class DynamicRouteWorldTests
    {
        [Test]
        public static void ActualFlameKeepsItsRouteDuringFuelBurnAndInvalidatesAfterPhysicalWater()
        {
            var world = FireExposureWorldTests.Create(1);
            Assert.That(world.Construction.Workforce.SetPaused(FireExposureWorldTests.Person, true), Is.True);
            var policy = new TraversalPolicy(environmentLimits: new[] { new TraversalLimit(EnvironmentChannels.Flame, 0, 0) });
            var from = new CellCoord(0, 0); var to = new CellCoord(4, 0);
            var safe = world.Navigation.FindPath(from, to, policy);
            Assert.That(safe.Status, Is.EqualTo(PathStatus.Success));
            FireExposureWorldTests.Ignite(world);
            Assert.That(world.Navigation.IsPathCurrent(safe, policy), Is.False);
            var danger = world.Navigation.FindPath(from, to, policy);
            Assert.That(danger.Status, Is.EqualTo(PathStatus.Unreachable));
            long field = world.Fire.ExposureRevision, general = world.Fire.Revision;
            long context = world.Navigation.GetTraversalRevision(policy);
            FireExposureWorldTests.Step(world, 5);
            Assert.That(world.Fire.Revision, Is.GreaterThan(general));
            Assert.That(world.Fire.ExposureRevision, Is.EqualTo(field));
            Assert.That(world.Navigation.GetTraversalRevision(policy), Is.EqualTo(context));
            Assert.That(world.Navigation.FindPath(from, to, policy), Is.SameAs(danger));
            Assert.That(world.Residents.TrySetWorkPriority(FireWorldTests.Other, ResidentWorkKinds.Firefighting, 1), Is.True);
            FireWorldTests.AdvanceUntil(world, () => world.Fire.TryRead(FireExposureWorldTests.Contact, out var f) && !f.Burning,
                "A real water carrier must extinguish the fire before the route reopens.");
            Assert.That(FireWorldTests.PhysicalWater(world), Is.EqualTo(8));
            Assert.That(world.Navigation.IsPathCurrent(danger, policy), Is.False);
            var reopened = world.Navigation.FindPath(from, to, policy);
            Assert.That(reopened.Status, Is.EqualTo(PathStatus.Success));
            world = FireWorldTests.Reload(world);
            Assert.That(world.Navigation.IsPathCurrent(reopened, policy), Is.False);
            Assert.That(world.Navigation.FindPath(from, to, policy).Cost, Is.EqualTo(safe.Cost));
            FireExposureWorldTests.Step(world, 5);
            int completions = world.Residents.GetRecentActivity(FireWorldTests.Other)
                .Where(e => e.Description.Contains("진화 · " + FireExposureWorldTests.Contact)).Sum(e => e.Count);
            Assert.That(completions, Is.EqualTo(1));
        }
    }
}
