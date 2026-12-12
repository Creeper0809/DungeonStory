using System;
using System.Linq;
using DungeonStory.World.Environment;
using DungeonStory.World.Industry;
using DungeonStory.World.Persistence;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEngine;

namespace DungeonStory.Tests.WorldContracts
{
    public static class ResidentNutritionTests
    {
        private const string Person = ResidentNeedTests.Person, Canteen = "canteen";
        private const string Ration = "survival:preserved_food", Water = "drinking-water";
        private const string Stomach = "stomach", MealEvent = "journal:meal", DrinkEvent = "journal:drink";
        private const float InitialSatisfaction = .25f;
        private const double BaseRelief = .65, Epsilon = 1e-6;
        private static readonly EnvironmentStepInputs Ambient = new EnvironmentStepInputs(20, 70);

        public static void Verify()
        {
            ReservedRationUsesTheConsumersCurrentBodyAfterReload();
            DigestiveInjuryLeavesDrinkingReliefIntact();
            ServedRestaurantMealUsesNutritionAndTheResidentsTrait();
        }

        [Test]
        public static void ReservedRationUsesTheConsumersCurrentBodyAfterReload()
        {
            var pending = Reserve(ResidentNeedTests.Hunger, Ration);
            FinishRation(Reload(pending), "healthy", 1);

            var kidney = Reload(pending);
            Assert.That(kidney.Bodies.TryInjure(Person, "kidney:left", 10), Is.True);
            // One kidney supplied .5 of the human's 1.6 purification baseline.
            FinishRation(kidney, "kidney-injury", 1 - .20 * (.5 / 1.6));

            Assert.That(pending.Bodies.TryInjure(Person, Stomach, 14), Is.True);
            var injured = Reload(pending);
            // The liver supplies .6 intake. Its bottleneck caps the result below the weighted mean.
            FinishRation(injured, "stomach-injury", .25 + .75 * .6);

            var treated = Reload(pending);
            Assert.That(treated.Bodies.TryTreat(Person, Stomach, 7), Is.True);
            FinishRation(treated, "stomach-treated", .25 + .75 * .8);
        }

        [Test]
        public static void DigestiveInjuryLeavesDrinkingReliefIntact()
        {
            var world = Reserve(ResidentNeedTests.Thirst, Water);
            Assert.That(world.Bodies.TryInjure(Person, Stomach, 14), Is.True);
            double before = ResidentNeedTests.Read(world, Person, ResidentNeedTests.Thirst);
            Until(world, () => Events(world, Person, DrinkEvent) > 0, "Drink the reserved water.");
            AssertRelief(world, Person, ResidentNeedTests.Thirst, "drinking", before, BaseRelief);
            Assert.That(ResidentNeedTests.Read(world, Person, ResidentNeedTests.Hunger), Is.EqualTo(1));
            Assert.That(Service(world, Canteen).Inventory.Count(Water), Is.Zero);
            Assert.That(Events(world, Person, DrinkEvent), Is.EqualTo(1));
            AssertMealCount(world, Person, 0);
        }

        [Test]
        public static void ServedRestaurantMealUsesNutritionAndTheResidentsTrait()
        {
            const string diner = ResidentRestaurantTests.Diner;
            var world = ResidentRestaurantTests.EatingScene();
            Assert.That(world.Residents.TryGainTrait(diner, "trait:small-appetite"), Is.True);
            Assert.That(world.Bodies.TryInjure(diner, Stomach, 14), Is.True);
            world = Reload(world);
            double before = ResidentNeedTests.Read(world, diner, ResidentNeedTests.Hunger);
            AssertMealCount(world, diner, 0);
            Until(world, () => Events(world, diner, MealEvent) > 0, "Finish the stew after service and reload.");
            AssertRelief(world, diner, ResidentNeedTests.Hunger, "restaurant-small-appetite", before, BaseRelief * .7 * 1.1);
            AssertMealCount(world, diner, 1);
            Assert.That(Service(world, "table").OccupiedSeats, Is.Zero);
            Assert.That(Service(world, "kitchen").Inventory.Count(Ration), Is.Zero);
            Assert.That(Service(world, "kitchen").Inventory.Count(Water), Is.Zero);
        }

        private static GridWorld Reserve(string need, string item)
        {
            var world = ResidentNeedTests.World(settings =>
            {
                // Stay below the onset of starvation and dehydration so organ injuries are the only input that changes.
                ResidentNeedTests.HoldNeedsAtFraction(settings);
                ResidentNeedTests.ConfigureNeed(settings, need, InitialSatisfaction, 0);
            });
            Assert.That(world.Facilities.TryPlaceForSetup(Canteen, "table", new CellCoord(8, 0), 0, out var error), Is.True, error);
            Assert.That(world.Facilities.TryDepositItem(Canteen, item, 1), Is.True);
            Until(world, () => Service(world, Canteen).OccupiedSeats == 1, "Reserve the seat and the portion before arrival.");
            Assert.That(Service(world, Canteen).Inventory.Count(item), Is.EqualTo(1));
            Assert.That(Service(world, Canteen).Inventory.Available(item), Is.Zero);
            Assert.That(ResidentNeedTests.Read(world, Person, need), Is.EqualTo(InitialSatisfaction));
            AssertMealCount(world, Person, 0);
            return world;
        }

        private static void FinishRation(GridWorld world, string condition, double expectedFactor)
        {
            var reserved = Service(world, Canteen);
            Assert.That(reserved.SeatHolder(0), Is.EqualTo(Person));
            Assert.That(reserved.Inventory.Count(Ration), Is.EqualTo(1));
            Assert.That(reserved.Inventory.Available(Ration), Is.Zero);
            AssertMealCount(world, Person, 0);
            double before = ResidentNeedTests.Read(world, Person, ResidentNeedTests.Hunger);
            Assert.That(before, Is.EqualTo(InitialSatisfaction));
            Until(world, () => Events(world, Person, MealEvent) > 0, "Reach the table and consume the reserved ration.");
            AssertRelief(world, Person, ResidentNeedTests.Hunger, condition, before, BaseRelief * expectedFactor);
            var finished = Service(world, Canteen);
            Assert.That(finished.Inventory.Count(Ration), Is.Zero);
            Assert.That(finished.OccupiedSeats, Is.Zero);
            AssertMealCount(world, Person, 1);

            var resumed = Reload(world);
            resumed.Tick(3, Ambient);
            Assert.That(ResidentNeedTests.Read(resumed, Person, ResidentNeedTests.Hunger),
                Is.EqualTo(before + BaseRelief * expectedFactor).Within(Epsilon));
            Assert.That(Service(resumed, Canteen).Inventory.Count(Ration), Is.Zero);
            AssertMealCount(resumed, Person, 1);
        }

        private static void AssertRelief(GridWorld world, string actor, string need, string condition, double before, double expected)
        {
            double after = ResidentNeedTests.Read(world, actor, need);
            Assert.That(after - before, Is.EqualTo(expected).Within(Epsilon), condition);
            Debug.Log(FormattableString.Invariant($"NUTRITION_RESULT condition={condition} need={need} before={before:F8} after={after:F8} relief={after - before:F8}"));
        }

        private static void AssertMealCount(GridWorld world, string actor, int count)
        {
            Assert.That(world.Residents.TryRead(actor, out var resident), Is.True);
            Assert.That(resident.Meals, Is.EqualTo(count));
            Assert.That(Events(world, actor, MealEvent), Is.EqualTo(count));
        }

        private static int Events(GridWorld world, string actor, string kind) =>
            world.Residents.GetRecentActivity(actor).Where(row => row.KindId == kind).Sum(row => row.Count);

        private static FacilitySnapshot Service(GridWorld world, string id)
        {
            Assert.That(world.Facilities.TryGetSnapshot(id, out var service), Is.True, id);
            return service;
        }

        private static GridWorld Reload(GridWorld world)
        {
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(ResidentNeedTests.Save(world), world,
                out var restored, out var error), Is.True, error);
            return restored;
        }

        private static void Until(GridWorld world, Func<bool> done, string expectation)
        {
            for (int i = 0; i < 200 && !done(); i++) world.Tick(.1, Ambient);
            Assert.That(done(), Is.True, expectation);
        }
    }
}
