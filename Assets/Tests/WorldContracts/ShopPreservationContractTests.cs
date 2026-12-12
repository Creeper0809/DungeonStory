using System;
using System.Linq;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Persistence;
using DungeonStory.World.Runtime;
using DungeonStory.World.Residents;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class ShopPreservationContractTests
    {
        private const string Water = "drinking-water";
        private static readonly EnvironmentStepInputs Ambient = new(20, 70);

        private static void WithShop(Action<GridWorld> test)
        {
            var profile = ScriptableObject.CreateInstance<PerishabilityProfileSO>();
            WorldItemSO water = null;
            Object previous = null;
            string path = "Assets/Tests/WorldContracts/qa-shop-preservation-" + Guid.NewGuid().ToString("N") + ".asset";
            bool created = false;
            try
            {
                using (var values = new SerializedObject(profile))
                {
                    values.FindProperty("id").stringValue = "preservation:shop-test";
                    values.FindProperty("lifetimeSeconds").doubleValue = 30;
                    values.ApplyModifiedPropertiesWithoutUndo();
                }
                AssetDatabase.CreateAsset(profile, path);
                created = true;
                var world = PatronageTests.World(routine =>
                {
                    ResidentNeedTests.HoldNeedsAtFraction(routine);
                    routine.FindProperty("workSeconds").floatValue = 1000000;
                    routine.FindProperty("freeSeconds").floatValue = 0;
                }, configureCatalog: catalog =>
                {
                    var items = catalog.FindProperty("items");
                    for (int i = 0; i < items.arraySize; i++)
                    {
                        if (items.GetArrayElementAtIndex(i).objectReferenceValue is not WorldItemSO item || item.Id != Water) continue;
                        water = item;
                        using var settings = new SerializedObject(water);
                        previous = settings.FindProperty("preservation").objectReferenceValue;
                        settings.FindProperty("preservation").objectReferenceValue = profile;
                        settings.ApplyModifiedPropertiesWithoutUndo();
                    }
                });
                Assert.That(water, Is.Not.Null);
                Assert.That(water.Preservation, Is.SameAs(profile));
                Assert.That(world.Facilities.TryPlaceForSetup("shelf", "shop-shelf", new CellCoord(3, 0), 0, out var reason), Is.True, reason);
                Assert.That(world.Facilities.TryPlaceForSetup("checkout", "shop-checkout", new CellCoord(12, 0), 0, out reason), Is.True, reason);
                Assert.That(world.Facilities.TryDepositItem("shelf", Water, 1), Is.True);
                world.Tick(6, Ambient);
                Assert.That(world.Shops.TryAdmit(new CellCoord(0, 0), 10, 1), Is.True);
                test(world);
            }
            finally
            {
                if (water != null)
                {
                    using var settings = new SerializedObject(water);
                    settings.FindProperty("preservation").objectReferenceValue = previous;
                    settings.ApplyModifiedPropertiesWithoutUndo();
                }
                if (created)
                {
                    if (!AssetDatabase.DeleteAsset(path)) throw new InvalidOperationException("Cannot remove the temporary shop preservation fixture.");
                }
                else Object.DestroyImmediate(profile);
            }
        }

        private static void Until(GridWorld world, Func<bool> condition)
        {
            for (int i = 0; i < 600 && !condition(); i++) world.Tick(.25, Ambient);
            Assert.That(condition(), Is.True, "The customer must reach the tested public shop state.");
        }

        private static GridWorldSaveData JsonSave(GridWorld world) =>
            JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(GridWorldPersistence.Capture(world)));

        [TestCase(0)]
        [TestCase(1)]
        [TestCase(2)]
        public void ReturningPatron_CarriesOriginalPurchaseLot_WithNoCareProfile_AndAcrossReload(int mode)
        {
            var profile = ScriptableObject.CreateInstance<PerishabilityProfileSO>();
            var item = AssetDatabase.LoadAssetAtPath<WorldItemSO>("Assets/Settings/World/SandboxContent/Wood.asset");
            Assert.That(item, Is.Not.Null);
            var authoring = new SerializedObject(item);
            var previous = authoring.FindProperty("preservation").objectReferenceValue;
            string path = "Assets/Tests/WorldContracts/qa-return-preservation-" + Guid.NewGuid().ToString("N") + ".asset";
            bool created = false;
            try
            {
                var values = new SerializedObject(profile);
                values.FindProperty("id").stringValue = "preservation:returning-purchases";
                values.FindProperty("lifetimeSeconds").doubleValue = 1000;
                values.ApplyModifiedPropertiesWithoutUndo();
                AssetDatabase.CreateAsset(profile, path); created = true;
                authoring.FindProperty("preservation").objectReferenceValue = profile;
                authoring.ApplyModifiedPropertiesWithoutUndo();
                var world = NeighborPatronTests.NewGame(false);
                Assert.That(world.Facilities.TryConfigureShelf(NeighborPatronTests.Shelf, "wood", 1, out var reason), Is.True, reason);
                Assert.That(world.Facilities.TryDepositItem(NeighborPatronTests.Shelf, "wood", 12), Is.True);
                GridWorldSaveData paid = null;
                for (int n = 0; n < 4000; n++)
                {
                    world.Tick(.1, Ambient);
                    var data = JsonSave(world);
                    if (!data.shops.customers.Any(c => c.boughtFood.Any(f => f.item == "wood"))) continue;
                    paid = data; break;
                }
                Assert.That(paid, Is.Not.Null, "A travelled patron must actually pay for shelf stock.");
                var buyer = paid.shops.customers.First(c => c.boughtFood.Any(f => f.item == "wood"));
                string guest = buyer.characterId;
                var lot = buyer.boughtFood.Single(f => f.item == "wood");
                long id = lot.id; int before = lot.remaining;
                if (mode == 1) { lot.remaining = 0; lot.spoiled = true; }
                if (mode == 2)
                {
                    var original = paid.journeyCare.packs.Single(p => p.actor == guest);
                    Assert.That(original.stock, Is.Empty); Assert.That(original.food, Is.Empty);
                    paid.journeyCare.packs = paid.journeyCare.packs.Where(p => p.actor != guest).ToArray();
                }
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(paid, world, out var restored, out reason), Is.True, reason);
                world = restored;
                world.ClosePatronEntrance();
                bool returning = false;
                for (int n = 0; n < 3000; n++)
                {
                    world.Tick(.1, Ambient);
                    if (!NeighborPatronTests.Trips(world).Any(t => t.Members.Contains(guest) && t.Phase == DungeonStory.World.PatronJourneys.PatronTripPhase.Returning)) continue;
                    returning = true; break;
                }
                Assert.That(returning, Is.True, "The customer must leave the shop and enter actual return travel.");
                var onRoad = JsonSave(world);
                Assert.That(onRoad.shops.customers.Any(c => c.characterId == guest), Is.False);
                var carried = onRoad.journeyCare.packs.Single(p => p.actor == guest).food.Single(f => f.item == "wood");
                Assert.That(carried.id, Is.EqualTo(id)); Assert.That(carried.units, Is.EqualTo(1));
                Assert.That(carried.spoiled, Is.EqualTo(mode == 1));
                Assert.That(carried.remaining, Is.InRange(0, before));
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(onRoad, world, out restored, out reason), Is.True, reason);
                world = restored; world.Tick(1, Ambient);
                var resumed = JsonSave(world).journeyCare.packs.Single(p => p.actor == guest).food.Single(f => f.item == "wood");
                Assert.That(resumed.id, Is.EqualTo(id)); Assert.That(resumed.units, Is.EqualTo(1));
                Assert.That(resumed.spoiled, Is.EqualTo(mode == 1));
                Assert.That(resumed.remaining, Is.LessThanOrEqualTo(carried.remaining + 1));
            }
            finally
            {
                authoring.FindProperty("preservation").objectReferenceValue = previous;
                authoring.ApplyModifiedPropertiesWithoutUndo();
                if (created) Assert.That(AssetDatabase.DeleteAsset(path), Is.True); else Object.DestroyImmediate(profile);
            }
        }

        [Test]
        public void UnpaidBasket_JsonRestoreThenExpiry_DropsOneSpoiledUnitWithoutRevenue()
        {
            WithShop(world =>
            {
                Assert.That(world.Residents.TrySetWorkPriority(ResidentNeedTests.Person, ResidentWorkKinds.Checkout, 0), Is.True);
                Until(world, () => GridWorldPersistence.Capture(world).shops.customers.Any(c => c.basket.Length == 1));
                var saved = JsonSave(world);
                Assert.That(saved.shops.customers.Single().basket.Single().food.Single().units, Is.EqualTo(1));
                Assert.That(saved.shops.revenue, Is.Zero);
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out var restored, out var reason), Is.True, reason);
                restored.Tick(31, Ambient);
                var after = JsonSave(restored);
                string details = JsonUtility.ToJson(after.shops);
                foreach (var actor in after.shops.customers)
                    if (restored.Bodies.TryReadVitals(actor.characterId, out var vitals)) details += " downed=" + vitals.IsDowned + "/conscious=" + vitals.IsConscious;
                Assert.That(restored.Construction.Ground.PileSnapshots.Sum(p => p.Inventory.SpoiledCount(Water)), Is.EqualTo(1), details);
                Assert.That(restored.Shops.Revenue, Is.Zero);
                Assert.That(restored.Shops.CompletedSales, Is.Zero);
                Assert.That(restored.Construction.Ground.PileSnapshots.Sum(p => p.Inventory.Count(Water)), Is.EqualTo(1));
                Assert.That(JsonSave(restored).shops.customers.Sum(c => c.basket.Length), Is.Zero);
            });
        }

        [Test]
        public void PaidPurchase_JsonRestore_PreservesLotAgeAndExactlyOnePhysicalUnit()
        {
            WithShop(world =>
            {
                Assert.That(world.Shops.TryAssignCashier("checkout", ResidentNeedTests.Person), Is.True);
                Until(world, () => world.Shops.CompletedSales == 1);
                var saved = JsonSave(world);
                var customer = saved.shops.customers.Single();
                var lot = customer.boughtFood.Single();
                Assert.That(lot.units, Is.EqualTo(1));
                Assert.That(lot.remaining, Is.InRange(1, 999));
                Assert.That(customer.basket, Is.Empty);
                Assert.That(customer.boughtItems.Count(item => item == Water), Is.EqualTo(1));
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out var restored, out var reason), Is.True, reason);
                var again = JsonSave(restored);
                var restoredLot = again.shops.customers.Single().boughtFood.Single();
                Assert.That(restoredLot.id, Is.EqualTo(lot.id));
                Assert.That(restoredLot.units, Is.EqualTo(1));
                Assert.That(restoredLot.remaining, Is.InRange(lot.remaining, Math.Min(1000, lot.remaining + 1)));
                Assert.That(again.shops.completedSales, Is.EqualTo(1));
                Assert.That(again.shops.revenue, Is.EqualTo(saved.shops.revenue));
                Assert.That(restored.Construction.Ground.PileSnapshots.Sum(p => p.Inventory.Count(Water)), Is.Zero);
            });
        }
    }
}
