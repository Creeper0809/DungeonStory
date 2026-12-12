using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Industry;
using DungeonStory.World.Persistence;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using Object = UnityEngine.Object;

namespace DungeonStory.Tests.WorldContracts
{
    public static class ResidentPerformanceTests
    {
        private const string Person = ResidentNeedTests.Person, Hunger = ResidentNeedTests.Hunger;
        private const string Sleep = "need:sleep", Other = "healthy-neighbour";
        private const string FoodCost = "performance:survival:food-consumption", FatigueCost = "performance:survival:fatigue-rate";
        private const string SleepRecovery = "performance:work:rest:sleep-recovery", MoodDuration = "performance:social:negative-mood-duration";
        private static readonly EnvironmentStepInputs Ambient = new EnvironmentStepInputs(20, 70);

        public static void Verify()
        {
            InjuryAndTreatmentChangeOnlyThatResidentsNeedRates();
            BedReliefUsesTheSleepersCurrentCapacityThroughReload();
            NegativeMoodLifetimeRespondsToItsOwnersCondition();
            UnregisteredNeedFormulaWithTheSameIdIsRejected();
            PatronBudgetControlsNewPurchasesAndHonorsTheBasket();
            PatronSelectsAndPaysForAnAffordableMeal();
        }

        [Test]
        public static void InjuryAndTreatmentChangeOnlyThatResidentsNeedRates()
        {
            const float rate = .02f;
            var world = ResidentNeedTests.World(settings =>
            {
                ResidentNeedTests.HoldNeedsAtFraction(settings);
                ResidentNeedTests.ConfigureNeed(settings, Hunger, 1, rate);
                ResidentNeedTests.ConfigureNeed(settings, Sleep, 1, rate);
            });
            Assert.That(world.Construction.Workforce.TryAdd(Other, new CellCoord(2, 0), 4), Is.True);
            Assert.That(world.Residents.TryEnroll(Other), Is.True);
            Assert.That(world.Bodies.TryInjure(Person, "liver", 8), Is.True);
            double food = Factor(world, FoodCost), fatigue = Factor(world, FatigueCost);
            Assert.That(food, Is.GreaterThan(1));
            Assert.That(fatigue, Is.GreaterThan(1));
            world.Tick(1, Ambient);
            CheckChange(world, Person, Hunger, 1, -rate * food);
            CheckChange(world, Person, Sleep, 1, -rate * fatigue);
            CheckChange(world, Other, Hunger, 1, -rate);
            CheckChange(world, Other, Sleep, 1, -rate);

            // With the required vitality below threshold, passive fatigue still accrues.
            Assert.That(world.Bodies.TryInjure(Person, "liver", 8), Is.True);
            Assert.That(world.TryReadPerformance(Person, FatigueCost, out _), Is.False);
            double before = ResidentNeedTests.Read(world, Person, Sleep);
            world.Tick(1, Ambient);
            CheckChange(world, Person, Sleep, before, -rate);
            Assert.That(world.Bodies.TryTreat(Person, "liver", 16), Is.True);
            before = ResidentNeedTests.Read(world, Person, Hunger);
            world.Tick(1, Ambient);
            CheckChange(world, Person, Hunger, before, -rate);
        }

        [Test]
        public static void BedReliefUsesTheSleepersCurrentCapacityThroughReload()
        {
            var world = ResidentNeedTests.World(settings =>
            {
                ResidentNeedTests.HoldNeedsAtFraction(settings);
                ResidentNeedTests.ConfigureNeed(settings, Sleep, .25f, 0);
            });
            Assert.That(world.Facilities.TryPlaceForSetup("bedside", "bed", new CellCoord(2, 0), 0, out var error), Is.True, error);
            for (int i = 0; i < 50; i++)
            {
                world.Tick(.1, Ambient);
                if (world.Residents.TryRead(Person, out var actor) && actor.UsingFacility) break;
            }
            Assert.That(world.Residents.TryRead(Person, out var sleeping) && sleeping.UsingFacility, Is.True);
            double before = ResidentNeedTests.Read(world, Person, Sleep);
            world.Tick(.1, Ambient);
            double healthyChange = ResidentNeedTests.Read(world, Person, Sleep) - before;
            Assert.That(healthyChange, Is.GreaterThan(0));
            Assert.That(world.Bodies.TryInjure(Person, "liver", 8), Is.True);
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(ResidentNeedTests.Save(world), world, out var resumed, out error), Is.True, error);
            double recovery = Factor(resumed, SleepRecovery);
            Assert.That(recovery, Is.InRange(.01, .99));
            before = ResidentNeedTests.Read(resumed, Person, Sleep);
            resumed.Tick(.1, Ambient);
            CheckChange(resumed, Person, Sleep, before, healthyChange * recovery);
        }

        [Test]
        public static void NegativeMoodLifetimeRespondsToItsOwnersCondition()
        {
            var world = ResidentNeedTests.World(settings =>
            {
                ResidentNeedTests.HoldNeedsAtFraction(settings);
                ResidentNeedTests.ConfigureNeed(settings, "need:fun", .3f, 0);
            });
            world.Tick(30, Ambient);
            double Remaining(GridWorld current)
            {
                var actor = Array.Find(ResidentNeedTests.Save(current).residents.actors, row => row.id == Person);
                var cause = Array.Find(actor.distress, row => row.cause == "distress:fun-low");
                Assert.That(cause, Is.Not.Null);
                Assert.That(cause.remaining, Has.Length.EqualTo(1));
                return cause.remaining[0];
            }
            double before = Remaining(world);
            Assert.That(world.Bodies.TryInjure(Person, "brain", 4), Is.True);
            double duration = Factor(world, MoodDuration);
            Assert.That(duration, Is.InRange(.01, .99));
            world.Tick(1, Ambient);
            Assert.That(Remaining(world), Is.EqualTo(before - 1 / duration).Within(1e-6));
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(ResidentNeedTests.Save(world), world,
                out var resumed, out var error), Is.True, error);
            Assert.That(resumed.Bodies.TryTreat(Person, "brain", 4), Is.True);
            before = Remaining(resumed);
            resumed.Tick(1, Ambient);
            Assert.That(Remaining(resumed), Is.EqualTo(before - 1).Within(1e-6));
        }

        private static double Factor(GridWorld world, string formula)
        {
            Assert.That(world.TryReadPerformance(Person, formula, out double value), Is.True, formula);
            return value;
        }

        [Test]
        public static void UnregisteredNeedFormulaWithTheSameIdIsRejected()
        {
            var source = AssetDatabase.LoadAssetAtPath<CharacterPerformanceSO>(
                "Assets/Settings/World/SandboxContent/Performance/performance_survival_food-consumption.asset");
            Assert.That(source, Is.Not.Null);
            var copy = Object.Instantiate(source);
            try
            {
                var failure = Assert.Throws<ArgumentException>(() => ResidentNeedTests.World(settings =>
                {
                    var entry = settings.FindProperty("needs").GetArrayElementAtIndex(0);
                    entry.FindPropertyRelative("progressionPerformance").objectReferenceValue = copy;
                }));
                Assert.That(failure.Message, Does.Contain(FoodCost));
            }
            finally { Object.DestroyImmediate(copy); }
        }

        private static void CheckChange(GridWorld world, string actor, string need, double before, double expected) =>
            Assert.That(ResidentNeedTests.Read(world, actor, need) - before, Is.EqualTo(expected).Within(1e-6), actor + "/" + need);

        private static GridWorld HalfBudgetWorld()
        {
            var source = AssetDatabase.LoadAssetAtPath<CharacterPerformanceSO>(
                "Assets/Settings/World/SandboxContent/Performance/performance_social_spending.asset");
            var formula = Object.Instantiate(source);
            try
            {
                using var fields = new SerializedObject(formula);
                fields.FindProperty("baseValue").doubleValue = .5;
                fields.ApplyModifiedPropertiesWithoutUndo();
                return ResidentNeedTests.World(routine =>
                {
                    ResidentNeedTests.HoldNeedsAtFraction(routine);
                    routine.FindProperty("workSeconds").floatValue = 150;
                    routine.FindProperty("freeSeconds").floatValue = 0;
                }, catalog =>
                {
                    var definitions = catalog.FindProperty("characterPerformance");
                    for (int i = 0; i < definitions.arraySize; i++)
                    {
                        var entry = definitions.GetArrayElementAtIndex(i);
                        if (entry.objectReferenceValue == source) entry.objectReferenceValue = formula;
                    }
                    catalog.FindProperty("spending").objectReferenceValue = formula;
                });
            }
            finally { Object.DestroyImmediate(formula); }
        }

        [Test]
        public static void PatronBudgetControlsNewPurchasesAndHonorsTheBasket()
        {
            var world = HalfBudgetWorld();
            void Shelf(string id, int x)
            {
                Assert.That(world.Facilities.TryPlaceForSetup(id, "shop-shelf", new CellCoord(x, 0), 0, out var error), Is.True, error);
                Assert.That(world.Facilities.TryDepositItem(id, "drinking-water", 1), Is.True);
            }
            Shelf("near", 3);
            Shelf("far", 6);
            Assert.That(world.Facilities.TryPlaceForSetup("till", "shop-checkout", new CellCoord(12, 0), 0, out var why), Is.True, why);
            Assert.That(world.Shops.TryAssignCashier("till", Person), Is.True);
            var entrance = new CellCoord(0, 0);
            Assert.That(world.Shops.TryAdmit(entrance, 5), Is.True);
            Assert.That(world.Shops.Customers.Single().Phase, Is.EqualTo(ShopPhase.Leaving));
            Until(world, () => world.Shops.Customers.Count == 0);
            Assert.That(world.Shops.Revenue, Is.Zero);
            Assert.That(world.Shops.TryAdmit(entrance, 10), Is.True);
            string guest = world.Shops.Customers.Single().CharacterId;
            Assert.That(world.Bodies.TryInjure(guest, "brain", 4), Is.True);
            Assert.That(world.TryReadPerformance(guest, "performance:social:spending", out var factor), Is.True);
            Assert.That(factor * 10, Is.InRange(6d, 9d));
            Until(world, () => world.Shops.Customers.Single().BasketUnits == 2);
            Assert.That(world.Bodies.TryTreat(guest, "brain", 4), Is.True);
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(ResidentNeedTests.Save(world), world, out var resumed, out why), Is.True, why);
            Until(resumed, () => resumed.Shops.CompletedSales == 1);
            Assert.That(resumed.Shops.Revenue, Is.EqualTo(6));
            Assert.That(resumed.Shops.Customers.Single().Wallet, Is.EqualTo(4));
            Assert.That(resumed.Shops.Customers.Single().PurchasedUnits, Is.EqualTo(2));
        }

        [Test]
        public static void PatronSelectsAndPaysForAnAffordableMeal()
        {
            const string food = "survival:preserved_food", menu = "ration-plate";
            var world = HalfBudgetWorld();
            var shell = new List<BoundaryEdit>();
            for (int x = 0; x < world.Grid.Width; x++)
                shell.Add(new BoundaryEdit(new BoundaryCoord(x, 1, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Roof)));
            foreach (int x in new[] { 0, world.Grid.Width })
                shell.Add(new BoundaryEdit(new BoundaryCoord(x, 0, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.Wall)));
            Assert.That(world.TryChangeBoundaries(shell, out _, out var failure), Is.True, failure.ToString());
            Assert.That(world.Facilities.TryPlaceForSetup("kitchen", "restaurant-kitchen", new CellCoord(4, 0), 0, out var error), Is.True, error);
            Assert.That(world.Facilities.TryPlaceForSetup("table", "table", new CellCoord(12, 0), 0, out error), Is.True, error);
            Assert.That(world.Shops.TryAssignCook("kitchen", Person), Is.True);
            Assert.That(world.Facilities.TryDepositItem("kitchen", food, 1), Is.True);
            var entrance = new CellCoord(19, 0);
            Assert.That(world.Shops.TrySetMenuPrice("kitchen", menu, 6), Is.True);
            Assert.That(world.Shops.TryAdmitDiner(entrance, 10, "kitchen", menu), Is.True);
            Assert.That(world.Shops.Customers.Single().Phase, Is.EqualTo(ShopPhase.Leaving));
            Assert.That(world.Facilities.TryGetSnapshot("table", out var table), Is.True);
            Assert.That(table.OccupiedSeats, Is.Zero);
            Assert.That(world.Facilities.TryGetSnapshot("kitchen", out var stock), Is.True);
            Assert.That(stock.Inventory.Available(food), Is.EqualTo(1));
            Until(world, () => world.Shops.Customers.Count == 0);
            Assert.That(world.Shops.TrySetMenuPrice("kitchen", menu, 5), Is.True);
            Assert.That(world.Shops.TryAdmitDiner(entrance, 10, "kitchen", menu), Is.True);
            Until(world, () => world.Shops.CompletedSales == 1);
            Assert.That(world.Shops.Revenue, Is.EqualTo(5));
            Assert.That(world.Shops.Customers.Single().Wallet, Is.EqualTo(5));
            Assert.That(world.Facilities.TryGetSnapshot("kitchen", out stock), Is.True);
            Assert.That(stock.Inventory.Count(food), Is.Zero);
        }

        private static void Until(GridWorld world, Func<bool> done)
        {
            for (int i = 0; i < 800 && !done(); i++) world.Tick(.1, Ambient);
            Assert.That(done(), Is.True);
        }
    }
}
