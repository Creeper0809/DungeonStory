using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Environment;
using DungeonStory.World.Industry;
using DungeonStory.World.Persistence;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DungeonStory.Tests.WorldContracts
{
    public static class ServingParityTests
    {
        private const string Folder = "Assets/Settings/World/SandboxContent/";
        private const string Food = "survival:preserved_food", Hunger = "need:hunger", Thirst = "need:thirst";
        private static readonly EnvironmentStepInputs Air = new(20, 70);

        public static void Verify()
        {
            RaiderAppliesTheUrgentMatchingActivity(false);
            RaiderAppliesTheUrgentMatchingActivity(true);
            DiningKeepsTheSelectedEffectAcrossDelayAndReload();
            UnsupportedMenuDoesNotReserveFoodOrSell();
            FailedMealReturnsThePreparedDishWithoutPayment();
            RestaurantContractTests.AReservedMealSurvivesCookingDeliveryAndPaymentAcrossReload();
        }

        [TestCase(false)]
        [TestCase(true)]
        public static void RaiderAppliesTheUrgentMatchingActivity(bool reverse)
        {
            var world = World(reverse: reverse);
            Place(world, "store", "warehouse", 6);
            Assert.That(world.Facilities.TryDepositItem("store", Food, 2), Is.True);
            Assert.That(world.Defense.TryAnnounceRaid("warehouse-raid", "store", out var warning), Is.True);
            Assert.That(world.Defense.TrySendRaider(warning, "invader:scout", new CellCoord(0, 0)), Is.True);
            string id = world.Defense.ReadInvader(0).CharacterId;
            Until(world, () => world.Defense.LootTaken == 2);
            world = Reload(ResidentNeedTests.Save(world), world);
            world.Tick(.1, Air);
            Assert.That(ResidentNeedTests.Read(world, id, Hunger), Is.EqualTo(1));
            Assert.That(ResidentNeedTests.Read(world, id, Thirst), Is.GreaterThan(.7));
            Assert.That(world.Defense.LootConsumed, Is.EqualTo(1));
            Assert.That(world.Defense.ReadInvader(0).CargoUnits, Is.EqualTo(1));
            world.Tick(.1, Air);
            Assert.That(world.Defense.LootConsumed, Is.EqualTo(1), "The fulfilled need must not consume another unit.");
        }

        [Test]
        public static void DiningKeepsTheSelectedEffectAcrossDelayAndReload()
        {
            var world = Restaurant(World());
            Assert.That(world.Shops.TryAdmitDiner(new CellCoord(19, 0), 10, "kitchen", "stew"), Is.True);
            string id = world.Shops.Customers.Single().CharacterId;
            var save = ResidentNeedTests.Save(world);
            Assert.That(save.shops.orders.Single().servingActivity, Is.EqualTo("activity:drink"));
            save.shops.orders.Single().servingActivity = "missing-consumption-activity";
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(save, world, out _, out var invalid), Is.False);
            Assert.That(invalid, Does.Contain("selected consumption activity"));
            save.shops.orders.Single().servingActivity = "activity:drink";
            var needs = save.residents.visitors.Single(row => row.id == id).needs;
            needs.Single(row => row.id == Hunger).value = .05;
            needs.Single(row => row.id == Thirst).value = .9;
            var legacySave = JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(save));
            legacySave.version = 58;
            legacySave.shops.orders.Single().servingActivity = null;
            var legacy = Reload(legacySave, world);
            var upgraded = ResidentNeedTests.Save(legacy);
            Assert.That(upgraded.version, Is.EqualTo(GridWorldPersistence.CurrentVersion));
            Assert.That(upgraded.shops.orders.Single().servingActivity, Is.EqualTo("activity:eat"),
                "An old order with no selected effect resumes using the actual restored needs.");
            legacy = Reload(upgraded, world);
            Assert.That(ResidentNeedTests.Save(legacy).shops.orders.Single().servingActivity, Is.EqualTo("activity:eat"));
            Until(legacy, () => legacy.Shops.CompletedSales == 1);
            Assert.That(ResidentNeedTests.Read(legacy, id, Hunger), Is.GreaterThan(.05));
            Assert.That(ResidentNeedTests.Read(legacy, id, Thirst), Is.EqualTo(.9).Within(1e-6));
            world = Reload(save, world);
            Assert.That(ResidentNeedTests.Save(world).shops.orders.Single().servingActivity, Is.EqualTo("activity:drink"));
            Until(world, () => world.Shops.CompletedSales == 1);
            Assert.That(ResidentNeedTests.Read(world, id, Hunger), Is.EqualTo(.05).Within(1e-6));
            Assert.That(ResidentNeedTests.Read(world, id, Thirst), Is.EqualTo(1));
            Assert.That(world.Shops.Revenue, Is.EqualTo(5));
            world = Reload(ResidentNeedTests.Save(world), world);
            world.Tick(.1, Air);
            Assert.That(world.Shops.CompletedSales, Is.EqualTo(1));
            Assert.That(world.Shops.Revenue, Is.EqualTo(5));
        }

        [Test]
        public static void UnsupportedMenuDoesNotReserveFoodOrSell()
        {
            var world = Restaurant(World(unsupported: true));
            Assert.That(world.Shops.TryAdmitDiner(new CellCoord(19, 0), 10, "kitchen", "stew"), Is.False);
            Assert.That(world.Facilities.TryGetSnapshot("kitchen", out var kitchen), Is.True);
            Assert.That(kitchen.Inventory.Available(Food), Is.EqualTo(2));
            Assert.That(kitchen.Inventory.Available("drinking-water"), Is.EqualTo(1));
            Assert.That(world.Facilities.TryGetSnapshot("table", out var table), Is.True);
            Assert.That(table.OccupiedSeats, Is.Zero);
            Assert.That(world.Shops.CompletedSales, Is.Zero);
            Assert.That(world.Shops.Revenue, Is.Zero);
            var zero = Restaurant(World(dual: false, zeroNutrition: true));
            Assert.That(zero.Shops.TryAdmitDiner(new CellCoord(19, 0), 10, "kitchen", "stew"), Is.False);
            Assert.That(zero.Facilities.TryGetSnapshot("kitchen", out var stock), Is.True);
            Assert.That(stock.Inventory.Available(Food), Is.EqualTo(2));
            Assert.That(zero.Shops.CompletedSales, Is.Zero);
        }

        [Test]
        public static void FailedMealReturnsThePreparedDishWithoutPayment()
        {
            var world = Restaurant(World(dual: false));
            Assert.That(world.Shops.TryAdmitDiner(new CellCoord(19, 0), 10, "kitchen", "stew"), Is.True);
            Until(world, () => world.Shops.Customers.Single().MealPrepared);
            var saved = ResidentNeedTests.Save(world);
            var changedContent = World(dual: false, zeroNutrition: true);
            world = Reload(saved, changedContent);
            Until(world, () => world.Shops.ReturnedUnits == 1);
            Assert.That(world.Shops.CompletedSales, Is.Zero);
            Assert.That(world.Shops.Revenue, Is.Zero);
            Assert.That(world.Shops.Customers.Single().Wallet, Is.EqualTo(10));
            Assert.That(world.Construction.Ground.PileSnapshots.Sum(pile => pile.Inventory.Count("stew")), Is.EqualTo(1));
            world = Reload(ResidentNeedTests.Save(world), changedContent);
            world.Tick(.1, Air);
            Assert.That(world.Shops.ReturnedUnits, Is.EqualTo(1));
            Assert.That(world.Shops.CompletedSales, Is.Zero);
        }

        private static GridWorld World(bool reverse = false, bool unsupported = false, bool dual = true, bool zeroNutrition = false)
        {
            var copies = new List<Object>();
            Object Clone(string name)
            {
                var copy = Object.Instantiate(AssetDatabase.LoadMainAssetAtPath(Folder + name + ".asset"));
                copies.Add(copy);
                return copy;
            }
            var drink = Clone("Drink water");
            var action = Clone("Drink stocked water");
            var objective = Clone("Warehouse raid");
            var nutrition = Clone("Nutrition efficiency");
            try
            {
                using (var a = new SerializedObject(action))
                using (var eat = new SerializedObject(AssetDatabase.LoadMainAssetAtPath(Folder + "Eat stocked food.asset")))
                {
                    a.FindProperty("foodTag").objectReferenceValue = eat.FindProperty("foodTag").objectReferenceValue;
                    a.ApplyModifiedPropertiesWithoutUndo();
                }
                using (var a = new SerializedObject(drink))
                { a.FindProperty("action").objectReferenceValue = action; a.ApplyModifiedPropertiesWithoutUndo(); }
                using (var a = new SerializedObject(objective))
                {
                    a.FindProperty("item").objectReferenceValue = AssetDatabase.LoadMainAssetAtPath(Folder + "PreservedFood.asset");
                    a.ApplyModifiedPropertiesWithoutUndo();
                }
                using (var a = new SerializedObject(nutrition))
                { a.FindProperty("baseValue").floatValue = 0; a.ApplyModifiedPropertiesWithoutUndo(); }
                var world = ResidentNeedTests.World(routine =>
                {
                    ResidentNeedTests.HoldNeedsAtFraction(routine);
                    ResidentNeedTests.ConfigureNeed(routine, Hunger, dual ? 1 : .1f, 0);
                    ResidentNeedTests.ConfigureNeed(routine, Thirst, .1f, 0);
                    var activities = routine.FindProperty("activities");
                    var selected = new List<Object>();
                    for (int i = 0; i < activities.arraySize; i++)
                    {
                        var original = activities.GetArrayElementAtIndex(i).objectReferenceValue;
                        if (unsupported && (original.name == "Eat a meal" || original.name == "Drink water")) continue;
                        selected.Add(dual && original.name == "Drink water" ? drink : original);
                    }
                    if (reverse) selected.Reverse();
                    activities.arraySize = selected.Count;
                    for (int i = 0; i < selected.Count; i++) activities.GetArrayElementAtIndex(i).objectReferenceValue = selected[i];
                    var sustained = routine.FindProperty("sustainedNeeds");
                    for (int i = 0; i < sustained.arraySize; i++)
                    {
                        var slot = sustained.GetArrayElementAtIndex(i);
                        using var original = new SerializedObject(slot.objectReferenceValue);
                        var response = original.FindProperty("recoveryActivity").objectReferenceValue;
                        if (!response || response.name != "Drink water" && response.name != "Eat a meal") continue;
                        if (!unsupported && (!dual || response.name != "Drink water")) continue;
                        var replacement = Object.Instantiate(original.targetObject);
                        copies.Add(replacement);
                        using var settings = new SerializedObject(replacement);
                        settings.FindProperty("recoveryActivity").objectReferenceValue = unsupported ? null : drink;
                        settings.ApplyModifiedPropertiesWithoutUndo();
                        slot.objectReferenceValue = replacement;
                    }
                }, catalog =>
                {
                    // This fixture replaces water intake with food intake. Its role/dining cases do not
                    // travel, so keep the party graph but omit unrelated journey supply requirements.
                    var parties = catalog.FindProperty("travelParties");
                    var expedition = catalog.FindProperty("expeditionTravel");
                    var expeditionSource = expedition.objectReferenceValue;
                    for (int i = 0; i < parties.arraySize; i++)
                    {
                        var row = parties.GetArrayElementAtIndex(i);
                        var source = row.objectReferenceValue;
                        var copy = Object.Instantiate(source); copies.Add(copy);
                        using var settings = new SerializedObject(copy);
                        settings.FindProperty("care").objectReferenceValue = null;
                        settings.ApplyModifiedPropertiesWithoutUndo();
                        row.objectReferenceValue = copy;
                        if (source == expeditionSource) expedition.objectReferenceValue = copy;
                    }
                    var raids = catalog.FindProperty("raidObjectives");
                    raids.arraySize = 1;
                    raids.GetArrayElementAtIndex(0).objectReferenceValue = objective;
                    if (zeroNutrition)
                    {
                        var nutritionSlot = catalog.FindProperty("nutritionEfficiency");
                        var originalNutrition = nutritionSlot.objectReferenceValue;
                        var formulas = catalog.FindProperty("characterPerformance");
                        int replacements = 0;
                        for (int i = 0; i < formulas.arraySize; i++)
                        {
                            var slot = formulas.GetArrayElementAtIndex(i);
                            if (slot.objectReferenceValue != originalNutrition) continue;
                            slot.objectReferenceValue = nutrition;
                            replacements++;
                        }
                        Assert.That(replacements, Is.EqualTo(1), "The nutrition binding and registered formula must reference the same definition.");
                        nutritionSlot.objectReferenceValue = nutrition;
                    }
                });
                var ready = ResidentNeedTests.Save(world);
                foreach (var need in ready.residents.actors.Single(actor => actor.id == ResidentNeedTests.Person).needs) need.value = 1;
                return Reload(ready, world);
            }
            finally { foreach (var copy in copies) Object.DestroyImmediate(copy); }
        }

        private static GridWorld Restaurant(GridWorld world)
        {
            var shell = new List<BoundaryEdit>();
            for (int x = 0; x < world.Grid.Width; x++) shell.Add(new BoundaryEdit(new BoundaryCoord(x, 1, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Roof)));
            foreach (int x in new[] { 0, world.Grid.Width }) shell.Add(new BoundaryEdit(new BoundaryCoord(x, 0, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.Wall)));
            Assert.That(world.TryChangeBoundaries(shell, out _, out var failure), Is.True, failure.ToString());
            Place(world, "kitchen", "restaurant-kitchen", 4);
            Place(world, "table", "table", 16);
            Assert.That(world.Shops.TryAssignCook("kitchen", ResidentNeedTests.Person), Is.True);
            Assert.That(world.Shops.TrySetMenuPrice("kitchen", "stew", 5), Is.True);
            Assert.That(world.Facilities.TryDepositItem("kitchen", Food, 2), Is.True);
            Assert.That(world.Facilities.TryDepositItem("kitchen", "drinking-water", 1), Is.True);
            return world;
        }
        private static void Place(GridWorld world, string id, string definition, int x) =>
            Assert.That(world.Facilities.TryPlaceForSetup(id, definition, new CellCoord(x, 0), 0, out var error), Is.True, error);
        private static GridWorld Reload(GridWorldSaveData save, GridWorld source)
        {
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(save, source, out var world, out var error), Is.True, error);
            return world;
        }
        private static void Until(GridWorld world, Func<bool> done)
        {
            for (int step = 0; step < 1200 && !done(); step++) world.Tick(.1, Air);
            Assert.That(done(), Is.True, "The expected serving transition did not occur.");
        }
    }
}
