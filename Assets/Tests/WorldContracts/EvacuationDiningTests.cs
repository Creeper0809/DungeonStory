using System;
using System.Linq;
using DungeonStory.World.Environment;
using DungeonStory.World.Persistence;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;

namespace DungeonStory.Tests.WorldContracts
{
    public static class EvacuationDiningTests
    {
        private const string Food = "survival:preserved_food", Meal = "ration-plate", Person = ResidentNeedTests.Person;
        private static readonly EnvironmentStepInputs Ambient = new(20, 70);

        public static void Verify()
        {
            BuffetPreparationSurvivesVisitorEvacuationAndReload();
            ResidentRestaurantMealFinishesDuringEvacuation(true);
            ResidentRestaurantMealFinishesDuringEvacuation(false);
        }

        private static GridWorld Create() => ResidentNeedTests.World(routine =>
        {
            ResidentNeedTests.HoldNeedsAtFraction(routine);
            routine.FindProperty("workSeconds").floatValue = 120;
            routine.FindProperty("freeSeconds").floatValue = 0;
        });

        [Test]
        public static void BuffetPreparationSurvivesVisitorEvacuationAndReload()
        {
            var world = Create();
            Assert.That(world.Facilities.TryPlaceForSetup("buffet", "unattended-buffet", new CellCoord(5, 0), 0, out var error), Is.True, error);
            Assert.That(world.Facilities.TryDepositItem("buffet", Food, 1), Is.True);
            Assert.That(world.Shops.TrySetMenuOffer("buffet", "buffet-ration-plate", true, 2), Is.True);
            Assert.That(world.Shops.TrySetBuffetPlan("buffet", "buffet-ration-plate", 0, 1), Is.True);
            Until(world, () => world.Shops.TryReadBuffetPlan("buffet", "buffet-ration-plate", out var p) && p.InProgress == 1);
            world.Shops.BeginEvacuation();
            Assert.That(world.Shops.TryReadBuffetPlan("buffet", "buffet-ration-plate", out var held) && held.InProgress == 1, Is.True);
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(ResidentNeedTests.Save(world), world, out var restored, out error), Is.True, error);
            world = restored;
            Assert.That(world.Shops.IsEvacuating, Is.True);
            Assert.That(world.Shops.TryAdmitDiner(new CellCoord(19, 0), 10, "buffet", "buffet-ration-plate"), Is.False);
            Until(world, () => world.Shops.TryReadBuffetPlan("buffet", "buffet-ration-plate", out var p) && p.Ready == 1);
            for (int i = 0; i < 20; i++) world.Tick(.1, Ambient);
            Assert.That(world.Facilities.TryGetSnapshot("buffet", out var buffet), Is.True);
            Assert.That(buffet.Inventory.Count(Food), Is.Zero);
            Assert.That(buffet.Inventory.Count(Meal), Is.EqualTo(1));
            Assert.That(world.Shops.CompletedSales, Is.Zero);
            Assert.That(world.Shops.IsEvacuating, Is.True);
        }

        [TestCase(true)]
        [TestCase(false)]
        public static void ResidentRestaurantMealFinishesDuringEvacuation(bool closeBeforeOrder)
        {
            var world = Create();
            Assert.That(world.Construction.Workforce.TryAdd("cook", new CellCoord(18, 0), 4), Is.True);
            Assert.That(world.Residents.TryEnroll("cook"), Is.True);
            Assert.That(world.Facilities.TryPlaceForSetup("kitchen", "restaurant-kitchen", new CellCoord(4, 0), 0, out var error), Is.True, error);
            Assert.That(world.Facilities.TryPlaceForSetup("table", "table", new CellCoord(9, 0), 0, out error), Is.True, error);
            Assert.That(world.Shops.TrySetMenuOffer("kitchen", Meal, true, 3), Is.True);
            Assert.That(world.Facilities.TryDepositItem("kitchen", Food, 1), Is.True);
            var saved = ResidentNeedTests.Save(world);
            saved.residents.actors.Single(a => a.id == Person).needs.Single(n => n.id == ResidentNeedTests.Hunger).value = .15;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out var restored, out error), Is.True, error);
            world = restored;
            if (!closeBeforeOrder)
                Until(world, () => world.Shops.TryReadResidentMeal(Person, out _, out _, out _));
            world.Shops.BeginEvacuation();
            Assert.That(world.Shops.TryAdmitDiner(new CellCoord(19, 0), 10, "kitchen", Meal), Is.False);
            Until(world, () => world.Residents.TryRead(Person, out var resident) && resident.Meals == 1);
            for (int i = 0; i < 20; i++) world.Tick(.1, Ambient);
            Assert.That(world.Facilities.TryGetSnapshot("kitchen", out var kitchen), Is.True);
            Assert.That(kitchen.Inventory.Count(Food), Is.Zero);
            Assert.That(world.Facilities.TryGetSnapshot("table", out var table), Is.True);
            Assert.That(table.OccupiedSeats, Is.Zero);
            Assert.That(world.Construction.Ground.PileSnapshots.Sum(p => p.Inventory.Count(Meal)), Is.Zero);
            Assert.That(world.Shops.CompletedSales, Is.Zero);
            Assert.That(world.Shops.Revenue, Is.Zero);
            Assert.That(world.Shops.IsEvacuating, Is.True);
            Assert.That(world.Residents.TryRead(Person, out var completed) && completed.Meals == 1, Is.True);
            Assert.That(world.Residents.GetRecentActivity("cook").Where(e => e.KindId == "journal:facility-use" &&
                e.Description.Contains("주방")).Sum(e => e.Count), Is.EqualTo(1));
        }

        private static void Until(GridWorld world, Func<bool> condition)
        {
            for (int i = 0; i < 1200 && !condition(); i++) world.Tick(.1, Ambient);
            Assert.That(condition(), Is.True, "Resident dining or preparation did not progress while visitor admission remained closed.");
        }
    }
}
