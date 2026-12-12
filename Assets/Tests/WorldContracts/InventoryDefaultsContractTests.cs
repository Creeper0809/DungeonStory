using System;
using System.Linq;
using DungeonStory.World.Environment;
using DungeonStory.World.Persistence;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;

namespace DungeonStory.Tests.WorldContracts
{
    public static class InventoryDefaultsContractTests
    {
        private const string Water = "drinking-water";
        private static readonly EnvironmentStepInputs Ambient = new(20, 70);

        [TestCase(11, 7)]
        [TestCase(3, 2)]
        public static void AuthoredCapacitiesCreateRealBagsAndSurviveRecruitmentAndJsonRestore(int personal, int recruited)
        {
            var world = Create(personal, recruited);
            string first = Admit(world, personal, out string firstShirt);
            Recruit(world, first, recruited);
            world = Reload(world);
            AssertWorker(world, first, recruited, firstShirt);

            string second = Admit(world, personal, out string secondShirt);
            Assert.That(second, Is.Not.EqualTo(first));
            Recruit(world, second, recruited);
            world = Reload(world);
            AssertWorker(world, first, recruited, firstShirt);
            AssertWorker(world, second, recruited, secondShirt);
        }

        [TestCase(0, 4)]
        [TestCase(8, 0)]
        public static void InvalidGenerationCapacityIsRejected(int personal, int recruited) =>
            Assert.Throws<ArgumentOutOfRangeException>(() => Create(personal, recruited));

        private static GridWorld Create(int personal, int recruited)
        {
            var world = PatronageTests.World(routine =>
            {
                ResidentNeedTests.HoldNeedsAtFraction(routine);
                routine.FindProperty("workSeconds").floatValue = 1000000;
                routine.FindProperty("freeSeconds").floatValue = 0;
            }, configureCatalog: catalog =>
            {
                catalog.FindProperty("personalPossessionsCapacity").intValue = personal;
                catalog.FindProperty("recruitedWorkerCapacity").intValue = recruited;
            }, height:3);
            Assert.That(world.Facilities.TryPlaceForSetup("shelf", "shop-shelf", new CellCoord(3, 0), 0, out var reason), Is.True, reason);
            Assert.That(world.Facilities.TryPlaceForSetup("checkout", "shop-checkout", new CellCoord(12, 0), 0, out reason), Is.True, reason);
            Assert.That(world.Shops.TryAssignCashier("checkout", ResidentNeedTests.Person), Is.True);
            return world;
        }

        private static string Admit(GridWorld world, int capacity, out string shirt)
        {
            Assert.That(world.Facilities.TryDepositItem("shelf", Water, 1), Is.True);
            Assert.That(world.Shops.TryAdmit(new CellCoord(0, 0), 10, 1), Is.True);
            string guest = world.Shops.Customers.Single().CharacterId;
            Assert.That(world.TryGrantStartingEquipmentForSetup(guest, new[] { EquipmentWorldTests.Shirt }), Is.True);
            shirt = world.EquipmentQuery.ReadLoadout(guest).Single().Instance;
            var saved = ResidentNeedTests.Save(world);
            Assert.That(saved.equipmentCapacities.Single(row => row.actor == guest).capacity, Is.EqualTo(capacity));
            return guest;
        }

        private static void Recruit(GridWorld world, string guest, int capacity)
        {
            for (int i = 0; i < 600 && !world.Patrons.AvailableOffers.Contains(guest); i++) world.Tick(.25, Ambient);
            Assert.That(world.Patrons.AvailableOffers, Does.Contain(guest));
            Assert.That(world.TryRecruitCharacter(guest), Is.True);
            Assert.That(world.TryRecruitCharacter(guest), Is.False);
            Assert.That(world.Construction.Workforce.TryReadWorker(guest, out var worker), Is.True);
            Assert.That(worker.Bag.Capacity, Is.EqualTo(capacity));
        }

        private static void AssertWorker(GridWorld world, string actor, int capacity, string shirt)
        {
            Assert.That(world.Construction.Workforce.TryReadWorker(actor, out var worker), Is.True);
            Assert.That(worker.Bag.Capacity, Is.EqualTo(capacity));
            Assert.That(world.EquipmentQuery.ReadLoadout(actor).Single().Instance, Is.EqualTo(shirt));
            Assert.That(ResidentNeedTests.Save(world).itemInstances.Count(row => row.id == shirt), Is.EqualTo(1));
        }

        private static GridWorld Reload(GridWorld world)
        {
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(ResidentNeedTests.Save(world), world, out var restored, out var reason), Is.True, reason);
            return restored;
        }
    }
}
