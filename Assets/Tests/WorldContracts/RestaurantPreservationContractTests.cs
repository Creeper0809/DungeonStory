using System;
using System.Linq;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Persistence;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class RestaurantPreservationContractTests
    {
        private static readonly EnvironmentStepInputs Ambient = new(20, 70);

        [Test]
        public void IngredientsExpiringDuringCooking_CancelWithoutDishOrPayment_AndReloadKeepsWaste()
        {
            var profile = ScriptableObject.CreateInstance<PerishabilityProfileSO>();
            var food = AssetDatabase.LoadAssetAtPath<WorldItemSO>("Assets/Settings/World/SandboxContent/PreservedFood.asset");
            var recipe = AssetDatabase.LoadAssetAtPath<FacilityRecipeSO>("Assets/Settings/World/SandboxContent/Ration plate recipe.asset");
            Object previous = null; float previousSeconds = 0;
            bool created = false, connected = false, changedRecipe = false;
            string path = "Assets/Tests/WorldContracts/qa-restaurant-preservation-" + Guid.NewGuid().ToString("N") + ".asset";
            try
            {
                var p = new SerializedObject(profile);
                p.FindProperty("id").stringValue = "preservation:raw-cooking-test";
                p.FindProperty("lifetimeSeconds").doubleValue = 10;
                p.ApplyModifiedPropertiesWithoutUndo();
                AssetDatabase.CreateAsset(profile, path); created = true;
                var f = new SerializedObject(food);
                previous = f.FindProperty("preservation").objectReferenceValue;
                f.FindProperty("preservation").objectReferenceValue = profile;
                f.ApplyModifiedPropertiesWithoutUndo(); connected = true;
                var r = new SerializedObject(recipe);
                previousSeconds = r.FindProperty("seconds").floatValue;
                r.FindProperty("seconds").floatValue = 30;
                r.ApplyModifiedPropertiesWithoutUndo(); changedRecipe = true;
                var world = RestaurantContractTests.Restaurant();
                string product = world.Shops.Menus("kitchen").Single(menu => menu.Id == "ration-plate").Item;
                Assert.That(world.Shops.TrySetMenuPrice("kitchen", "ration-plate", 3), Is.True);
                Assert.That(world.Facilities.TryDepositItem("kitchen", "survival:preserved_food", 1), Is.True);
                Assert.That(world.Shops.TryAdmitDiner(new CellCoord(19, 0), 10, "kitchen", "ration-plate"), Is.True);
                Until(world, () => GridWorldPersistence.Capture(world).shops.orders.Any(order => !order.prepared && order.cooking > 0));
                world.Tick(11, Ambient);
                var saved = JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(GridWorldPersistence.Capture(world)));
                Assert.That(saved.shops.orders, Is.Empty);
                Assert.That(world.Shops.Revenue, Is.Zero);
                Assert.That(world.Shops.CompletedSales, Is.Zero);
                Assert.That(world.Facilities.TryGetSnapshot("kitchen", out var kitchen), Is.True);
                Assert.That(kitchen.Inventory.SpoiledCount("survival:preserved_food"), Is.EqualTo(1));
                Assert.That(kitchen.Inventory.Count(product), Is.Zero);
                Assert.That(world.Construction.Ground.PileSnapshots.Sum(pile => pile.Inventory.Count(product)), Is.Zero);
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out var restored, out var reason), Is.True, reason);
                Assert.That(restored.Facilities.TryDepositItem("kitchen", "survival:preserved_food", 1), Is.True);
                Assert.That(restored.Facilities.TryGetSnapshot("kitchen", out kitchen), Is.True);
                Assert.That(kitchen.Inventory.Available("survival:preserved_food"), Is.EqualTo(1));
            }
            finally
            {
                if (connected)
                {
                    var f = new SerializedObject(food); f.FindProperty("preservation").objectReferenceValue = previous;
                    f.ApplyModifiedPropertiesWithoutUndo();
                }
                if (changedRecipe)
                {
                    var r = new SerializedObject(recipe); r.FindProperty("seconds").floatValue = previousSeconds;
                    r.ApplyModifiedPropertiesWithoutUndo();
                }
                if (created)
                { if (!AssetDatabase.DeleteAsset(path)) throw new InvalidOperationException("Cannot remove the temporary raw-cooking fixture."); }
                else Object.DestroyImmediate(profile);
            }
        }

        [TestCase(100, false)]
        [TestCase(.2, true)]
        public void PreparedStew_JsonRestoreThenEvacuation_PreservesDishLotAndDropsItWithoutPayment(double lifetime, bool expire)
        {
            var profile = ScriptableObject.CreateInstance<PerishabilityProfileSO>();
            WorldItemSO stew = null;
            Object previous = null;
            bool connected = false, created = false;
            string path = "Assets/Tests/WorldContracts/qa-restaurant-preservation-" + Guid.NewGuid().ToString("N") + ".asset";
            try
            {
                using (var settings = new SerializedObject(profile))
                {
                    settings.FindProperty("id").stringValue = "preservation:restaurant-test";
                    settings.FindProperty("lifetimeSeconds").doubleValue = lifetime;
                    settings.ApplyModifiedPropertiesWithoutUndo();
                }
                AssetDatabase.CreateAsset(profile, path);
                created = true;
                stew = AssetDatabase.LoadAssetAtPath<WorldItemSO>("Assets/Settings/World/SandboxContent/Stew.asset");
                Assert.That(stew, Is.Not.Null);
                using (var settings = new SerializedObject(stew))
                {
                    previous = settings.FindProperty("preservation").objectReferenceValue;
                    settings.FindProperty("preservation").objectReferenceValue = profile;
                    settings.ApplyModifiedPropertiesWithoutUndo();
                    connected = true;
                }
                Assert.That(stew.Preservation, Is.SameAs(profile));
                var world = RestaurantContractTests.Restaurant();
                Assert.That(world.Shops.TrySetMenuPrice("kitchen", "stew", 7), Is.True);
                Assert.That(world.Facilities.TryDepositItem("kitchen", "survival:preserved_food", 1), Is.True);
                Assert.That(world.Facilities.TryDepositItem("kitchen", "drinking-water", 1), Is.True);
                Assert.That(world.Shops.TryAdmitDiner(new CellCoord(19, 0), 10, "kitchen", "stew"), Is.True);
                Until(world, () => world.Shops.Customers.Count == 1 && world.Shops.Customers[0].MealPrepared);
                if (expire)
                {
                    long id = GridWorldPersistence.Capture(world).shops.orders.Single().food.Single().id;
                    world.Tick(.5, Ambient);
                    Until(world, () => world.Shops.TotalExited == 1);
                    Assert.That(world.Shops.Revenue, Is.Zero);
                    Assert.That(world.Shops.CompletedSales, Is.Zero);
                    Assert.That(world.Construction.Ground.PileSnapshots.Sum(pile => pile.Inventory.SpoiledCount("stew")), Is.EqualTo(1));
                    var spoiled = JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(GridWorldPersistence.Capture(world)));
                    Assert.That(spoiled.construction.groundStock.Where(pile => pile.item == "stew").SelectMany(pile => pile.food).Single().id, Is.EqualTo(id));
                    Assert.That(GridWorldPersistence.TryRestoreForSceneReload(spoiled, world, out var again, out var failure), Is.True, failure);
                    Assert.That(again.Construction.Ground.PileSnapshots.Sum(pile => pile.Inventory.SpoiledCount("stew")), Is.EqualTo(1));
                    return;
                }
                world.Tick(1, Ambient);
                var saved = JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(GridWorldPersistence.Capture(world)));
                var order = saved.shops.orders.Single();
                Assert.That(order.prepared, Is.True);
                Assert.That(order.food.Length, Is.EqualTo(1));
                var lot = order.food[0];
                Assert.That(lot.item, Is.EqualTo("stew"));
                Assert.That(lot.units, Is.EqualTo(1));
                Assert.That(lot.remaining, Is.InRange(1, 999));
                Assert.That(saved.shops.revenue, Is.Zero);
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out var restored, out var reason), Is.True, reason);
                var reloaded = GridWorldPersistence.Capture(restored).shops.orders.Single().food.Single();
                Assert.That(reloaded.id, Is.EqualTo(lot.id));
                Assert.That(reloaded.units, Is.EqualTo(1));
                Assert.That(reloaded.remaining, Is.InRange(lot.remaining, Math.Min(1000, lot.remaining + 1)));
                restored.Shops.BeginEvacuation();
                Until(restored, () => restored.Shops.TotalExited == 1);
                Assert.That(restored.Shops.Revenue, Is.Zero);
                Assert.That(restored.Shops.CompletedSales, Is.Zero);
                Assert.That(restored.Shops.Customers, Is.Empty);
                Assert.That(restored.Construction.Ground.PileSnapshots.Sum(p => p.Inventory.Count("stew")), Is.EqualTo(1));
                var dropped = GridWorldPersistence.Capture(restored).construction.groundStock
                    .Where(p => p.item == "stew").SelectMany(p => p.food).Single();
                Assert.That(dropped.id, Is.EqualTo(lot.id));
                Assert.That(dropped.units, Is.EqualTo(1));
                Assert.That(dropped.remaining, Is.InRange(0, reloaded.remaining));
                Assert.That(GridWorldPersistence.Capture(restored).shops.orders, Is.Empty);
            }
            finally
            {
                if (connected)
                {
                    using var settings = new SerializedObject(stew);
                    settings.FindProperty("preservation").objectReferenceValue = previous;
                    settings.ApplyModifiedPropertiesWithoutUndo();
                }
                if (created)
                {
                    if (!AssetDatabase.DeleteAsset(path)) throw new InvalidOperationException("Cannot remove the temporary restaurant preservation fixture.");
                }
                else Object.DestroyImmediate(profile);
            }
        }

        private static void Until(GridWorld world, Func<bool> condition)
        {
            for (int i = 0; i < 1200 && !condition(); i++) world.Tick(.1, Ambient);
            Assert.That(condition(), Is.True, "The diner must reach the tested restaurant state.");
        }
    }
}
