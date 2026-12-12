using DungeonStory.World.Environment;
using DungeonStory.World.Persistence;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;

namespace DungeonStory.Tests.WorldContracts
{
    public static class ConsumerDemandTests
    {
        [Test]
        public static void Verify()
        {
            var world = ContractFacilityContent.CreateWorld(7);
            var air = new EnvironmentStepInputs(20, 70);
            var industry = world.Facilities;
            void Place(string id, string kind, int x, int rotation = 0)
            {
                Assert.That(industry.TryPlaceForSetup(id, kind, new CellCoord(x, 0), rotation, out var reason), Is.True, reason);
            }
            Place("left", "warehouse", 0);
            Place("a", "ejector", 1);
            Place("eastbound", "belt", 2);
            Place("bin", "warehouse", 3);
            Place("westbound", "belt", 4, 2);
            Place("b", "ejector", 5, 2);
            Place("right", "warehouse", 6);
            Assert.That(industry.TryDepositItem("left", "ore", 8), Is.True);
            Assert.That(industry.TryDepositItem("right", "ore", 8), Is.True);
            Assert.That(industry.ConfigureEjector("a", "bin", "ore", 8, 4), Is.True);
            Assert.That(industry.TryRouteEjector("b", "bin", "ore", 4), Is.True);
            Assert.That(industry.RequestedStock("bin", "ore"), Is.EqualTo(8));
            Assert.That(industry.TryRequestStock("bin", "ore", 5), Is.True);
            Assert.That(industry.TryRequestStock("bin", "ore", 129), Is.False);
            world.Tick(.4, air);
            var save = GridWorldPersistence.Capture(world);
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(save, world, out world, out var reason), Is.True, reason);
            industry = world.Facilities;
            Assert.That(industry.RequestedStock("bin", "ore"), Is.EqualTo(5));
            world.Tick(10, air);
            Assert.That(industry.TryGetSnapshot("bin", out var bin), Is.True);
            Assert.That(bin.Inventory.Count("ore"), Is.EqualTo(5));
            Assert.That(industry.IncomingUnits("bin", "ore"), Is.Zero);
            Assert.That(industry.TryGetSnapshot("left", out var left), Is.True);
            Assert.That(industry.TryGetSnapshot("right", out var right), Is.True);
            Assert.That(left.Inventory.Count("ore") + right.Inventory.Count("ore"), Is.EqualTo(11));
        }
    }
}
