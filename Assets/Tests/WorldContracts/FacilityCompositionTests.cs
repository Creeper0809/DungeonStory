using System;
using System.Linq;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Industry;
using DungeonStory.World.Persistence;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DungeonStory.Tests.WorldContracts
{
    public static class FacilityCompositionTests
    {
        private const string Folder = "Assets/Settings/World/SandboxContent/";
        private static readonly EnvironmentStepInputs Ambient = new(20, 70);

        [Test]
        public static void ShelfAndCheckoutShareStockButRestoreIndependentServiceAddresses()
        {
            var blueprint = Object.Instantiate(Load<FacilityBlueprintSO>("Shop shelf"));
            try
            {
                Configure(blueprint, "contract-shop", Features(Load<FacilityBlueprintSO>("Shop shelf"))
                    .Concat(Features(Load<FacilityBlueprintSO>("Shop checkout"))).ToArray());
                var world = World(blueprint);
                Place(world, "shop", blueprint.Id, 5);
                foreach (var serviceDefinition in world.Facilities.Definitions)
                    if (serviceDefinition.FindInteraction(FacilityInteractionKind.Bed) != null ||
                        serviceDefinition.FindInteraction(FacilityInteractionKind.Tap) != null)
                        Assert.That(serviceDefinition.HasDiningService, Is.False, serviceDefinition.Id);
                var definition = world.Facilities.Definitions.Single(d => d.Id == blueprint.Id);
                string checkout = definition.InteractionStationId("shop", FacilityInteractionKind.Checkout);
                Assert.That(checkout, Is.Not.EqualTo("shop"));
                Assert.That(world.Facilities.TryPlaceForSetup(checkout, "shop-shelf", new CellCoord(12, 0), 0, out _), Is.False);
                Assert.That(world.Facilities.TryGetServiceSnapshot("shop", out var shelf), Is.True);
                Assert.That(world.Facilities.TryGetServiceSnapshot(checkout, out var till), Is.True);
                Assert.That(till.Id, Is.EqualTo(shelf.Id));
                Assert.That(world.Facilities.TryDepositItem("shop", "drinking-water", 2), Is.True);
                Assert.That(world.Shops.TryAssignCashier(checkout, ResidentNeedTests.Person), Is.True);
                Assert.That(world.Shops.TryAdmit(new CellCoord(7, 0), 10, 1), Is.True);
                Until(world, () => world.Shops.Customers.Any(c => c.Phase == ShopPhase.Paying && c.Progress > 0));
                world = Reload(world);
                Assert.That(world.Shops.Customers.Single().CheckoutId, Is.EqualTo(checkout));
                Until(world, () => world.Shops.CompletedSales == 1);
                Assert.That(world.Shops.Revenue, Is.EqualTo(3));
                Assert.That(world.Facilities.TryGetSnapshot("shop", out var stock), Is.True);
                Assert.That(stock.Inventory.Count("drinking-water"), Is.EqualTo(1));
                Assert.That(world.Residents.GetRecentActivity(ResidentNeedTests.Person)
                    .Where(row => row.KindId == "journal:checkout").Sum(row => row.Count), Is.EqualTo(1));
            }
            finally { Object.DestroyImmediate(blueprint); }
        }

        [Test]
        public static void ShelfAndDiningSeatsKeepOneSeatOwnerAcrossReload()
        {
            var blueprint = Object.Instantiate(Load<FacilityBlueprintSO>("Shop shelf"));
            var diningFeature = ScriptableObject.CreateInstance<FacilityDiningSO>();
            try
            {
                Configure(blueprint, "contract-dining-shelf", Features(blueprint)
                    .Concat(new FacilityFeatureSO[] { Load<FacilitySeatsSO>("Buffet seats"), diningFeature }).ToArray());
                var world = World(blueprint);
                Place(world, "table-shop", blueprint.Id, 5);
                var definition = world.Facilities.Definitions.Single(d => d.Id == blueprint.Id);
                string dining = definition.DiningStationId("table-shop");
                Assert.That(dining, Is.Not.EqualTo("table-shop"));
                Assert.That(world.Facilities.TryGetServiceSnapshot("table-shop", out var shelf), Is.True);
                Assert.That(world.Facilities.TryGetServiceSnapshot(dining, out var table), Is.True);
                Assert.That(table.Id, Is.EqualTo(shelf.Id));
                Assert.That(world.Facilities.TryDepositItem("table-shop", "drinking-water", 2), Is.True);
                Assert.That(world.Facilities.TryReserveSeat("table-shop", "seat-probe", out _), Is.True);
                Assert.That(world.Facilities.TryGetSnapshot("table-shop", out var before), Is.True);
                Assert.That(before.OccupiedSeats, Is.EqualTo(1));
                Assert.That(world.Facilities.TryReleaseSeat("table-shop", "seat-probe"), Is.True);
                Place(world, "kitchen", "restaurant-kitchen", 9);
                Assert.That(world.Facilities.TryDepositItem("kitchen", "survival:preserved_food", 1), Is.True);
                Assert.That(world.Facilities.TryDepositItem("kitchen", "drinking-water", 1), Is.True);
                Assert.That(world.Shops.TrySetMenuPrice("kitchen", "stew", 3), Is.True);
                Assert.That(world.Shops.TryAssignCook("kitchen", ResidentNeedTests.Person), Is.True);
                Assert.That(world.Shops.TryAdmitDiner(new CellCoord(6, 0), 10, "kitchen", "stew"), Is.True);
                Until(world, () => world.Shops.Customers.Any(c => c.Phase == ShopPhase.AwaitingMeal));
                Assert.That(world.Shops.Customers.Single().TableId, Is.EqualTo(dining));
                world = Reload(world);
                Assert.That(world.Shops.Customers.Single().TableId, Is.EqualTo(dining));
                Assert.That(world.Facilities.TryGetSnapshot("table-shop", out var after), Is.True);
                Assert.That(after.OccupiedSeats, Is.EqualTo(1));
                Assert.That(world.Facilities.TryReserveSeat("table-shop", "other-guest", out _), Is.True);
                Assert.That(world.Facilities.TryReserveSeat("table-shop", "third-guest", out _), Is.False);
                Assert.That(world.Facilities.TryReleaseSeat("table-shop", "other-guest"), Is.True);
                Until(world, () => world.Shops.CompletedSales == 1);
                Assert.That(world.Facilities.TryGetSnapshot("table-shop", out after), Is.True);
                Assert.That(after.Inventory.Count("drinking-water"), Is.EqualTo(2));
                Assert.That(after.OccupiedSeats, Is.Zero);
            }
            finally { Object.DestroyImmediate(diningFeature); Object.DestroyImmediate(blueprint); }
        }

        [Test]
        public static void BuffetEmitsHeatOnlyWhileActualCookingAdvances()
        {
            var blueprint = Object.Instantiate(Load<FacilityBlueprintSO>("Buffet counter"));
            var kitchen = CookingFeature(blueprint);
            try
            {
                Configure(blueprint, "contract-hot-buffet", Features(blueprint)
                    .Concat(new FacilityFeatureSO[] { Load<FacilityEmissionSO>("OperatingHeat") }).ToArray());
                using (var data = new SerializedObject(blueprint))
                {
                    data.FindProperty("productionStaffing").enumValueIndex = 2;
                    data.ApplyModifiedPropertiesWithoutUndo();
                }
                var world = World(blueprint);
                var cookingCell = new CellCoord(8, 0);
                Assert.That(world.Rooms.IsExterior(cookingCell), Is.True, "The fixture starts with open map edges and no roof.");
                var enclosure = Enumerable.Range(0, world.Grid.Width)
                    .Select(x => new BoundaryEdit(new BoundaryCoord(x, 3, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Roof)))
                    .Concat(Enumerable.Range(0, 3).SelectMany(y => new[] {
                        new BoundaryEdit(new BoundaryCoord(0, y, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.Wall)),
                        new BoundaryEdit(new BoundaryCoord(world.Grid.Width, y, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.Wall))
                    })).ToArray();
                Assert.That(world.TryChangeBoundaries(enclosure, out _, out var enclosureFailure), Is.True, enclosureFailure.ToString());
                Assert.That(world.Rooms.IsExterior(cookingCell), Is.False, "Cooking heat must be observed in an enclosed room.");
                Place(world, "buffet", blueprint.Id, 8);
                Assert.That(world.Shops.TrySetMenuPrice("buffet", "buffet-stew", 3), Is.True);
                Assert.That(world.Shops.TrySetBuffetPlan("buffet", "buffet-stew", 0, 2), Is.True);
                world.Tick(.2, Ambient);
                float idleTemperature = Temperature(world);
                world.Tick(1, Ambient);
                Assert.That(Temperature(world), Is.EqualTo(idleTemperature).Within(.0001f));
                Assert.That(world.Facilities.TryDepositItem("buffet", "survival:preserved_food", 2), Is.True);
                Assert.That(world.Facilities.TryDepositItem("buffet", "drinking-water", 2), Is.True);
                Until(world, () => Temperature(world) > idleTemperature + .0001f);
                Assert.That(world.Shops.TryReadBuffetPlan("buffet", "buffet-stew", out var cooking), Is.True);
                Assert.That(cooking.InProgress, Is.EqualTo(1));
                Assert.That(world.Shops.TryCancelBuffetPlan("buffet"), Is.True);
                world.Tick(3, Ambient);
                float stoppedTemperature = Temperature(world);
                world.Tick(1, Ambient);
                Assert.That(Temperature(world), Is.LessThanOrEqualTo(stoppedTemperature + .0001f));
            }
            finally { Object.DestroyImmediate(kitchen); Object.DestroyImmediate(blueprint); }
        }

        [Test]
        public static void ResearchUnlocksKitchenRecipesAndRestoresAlreadyReservedBatches()
        {
            var blueprint = Object.Instantiate(Load<FacilityBlueprintSO>("Buffet counter"));
            var kitchen = CookingFeature(blueprint);
            var project = Object.Instantiate(Load<ResearchProjectSO>("Field medicine research"));
            var catalog = Object.Instantiate(Load<ResearchCatalogSO>("Sandbox research catalog"));
            try
            {
                Configure(blueprint, "contract-research-buffet", Features(blueprint));
                using (var data = new SerializedObject(blueprint))
                {
                    data.FindProperty("productionStaffing").enumValueIndex = 2;
                    data.ApplyModifiedPropertiesWithoutUndo();
                }
                using (var data = new SerializedObject(project))
                {
                    data.FindProperty("id").stringValue = "research:contract-menu";
                    data.FindProperty("requiredWork").doubleValue = .1;
                    data.FindProperty("prerequisites").arraySize = 0;
                    data.FindProperty("unlockedFacilities").arraySize = 0;
                    var recipes = data.FindProperty("unlockedRecipes");
                    recipes.arraySize = 1;
                    recipes.GetArrayElementAtIndex(0).FindPropertyRelative("facility").objectReferenceValue = blueprint;
                    recipes.GetArrayElementAtIndex(0).FindPropertyRelative("recipe").objectReferenceValue = Load<FacilityRecipeSO>("Stew recipe");
                    data.ApplyModifiedPropertiesWithoutUndo();
                }
                using (var data = new SerializedObject(catalog))
                {
                    var projects = data.FindProperty("projects");
                    int added = projects.arraySize++;
                    projects.GetArrayElementAtIndex(added).objectReferenceValue = project;
                    data.ApplyModifiedPropertiesWithoutUndo();
                }
                var world = World(blueprint, data => data.FindProperty("research").objectReferenceValue = catalog);
                Place(world, "buffet", blueprint.Id, 8);
                Assert.That(world.Facilities.IsRecipeUnlocked(blueprint.Id, "stew"), Is.False);
                Assert.That(world.Shops.IsMenuUnlocked("buffet", "buffet-stew"), Is.False);
                Assert.That(world.Shops.TrySetMenuPrice("buffet", "buffet-stew", 3), Is.False);
                Assert.That(world.Shops.TrySetBuffetPlan("buffet", "buffet-stew", 0, 2), Is.False);
                Assert.That(world.Shops.TryAdmitDiner(new CellCoord(9, 0), 10, "buffet", "buffet-stew"), Is.False);
                Place(world, "bench", "research-bench", 4);
                Assert.That(world.Residents.TrySetWorkPriority(ResidentNeedTests.Person, ResidentWorkKinds.Research, 1), Is.True);
                Assert.That(world.Research.TryQueue("research:contract-menu", out var reason), Is.True, reason);
                Until(world, () => world.Shops.IsMenuUnlocked("buffet", "buffet-stew"));
                Assert.That(world.Shops.TrySetMenuPrice("buffet", "buffet-stew", 3), Is.True);
                Assert.That(world.Shops.TrySetBuffetPlan("buffet", "buffet-stew", 0, 2), Is.True);
                Assert.That(world.Facilities.TryDepositItem("buffet", "survival:preserved_food", 2), Is.True);
                Assert.That(world.Facilities.TryDepositItem("buffet", "drinking-water", 2), Is.True);
                Until(world, () => GridWorldPersistence.CaptureForSceneReload(world).shops.kitchens
                    .Any(k => k.kitchen == "buffet" && k.servingReserved && k.batchSeconds > 0));
                var saved = ResidentNeedTests.Save(world);
                // Simulate an existing kitchen after content adds a research requirement.
                saved.research.completed = Array.Empty<DungeonStory.World.Research.ResearchCheckpoint.Completion>();
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out var restored, out reason), Is.True, reason);
                world = restored;
                Assert.That(world.Shops.IsMenuUnlocked("buffet", "buffet-stew"), Is.False);
                Assert.That(world.Shops.MenuPrice("buffet", "buffet-stew"), Is.EqualTo(3));
                Assert.That(world.Shops.TrySetMenuPrice("buffet", "buffet-stew", 4), Is.False);
                Assert.That(world.Shops.TrySetBuffetPlan("buffet", "buffet-stew", 0, 3), Is.False);
                Until(world, () => world.Facilities.Snapshots.Single(f => f.Id == "buffet").Inventory.Count("stew") == 1);
                world.Tick(5, Ambient);
                Assert.That(world.Facilities.Snapshots.Single(f => f.Id == "buffet").Inventory.Count("stew"), Is.EqualTo(1));
                Assert.That(world.Facilities.Snapshots.Single(f => f.Id == "buffet").Inventory.Count("survival:preserved_food"), Is.EqualTo(1));
            }
            finally
            {
                Object.DestroyImmediate(catalog);
                Object.DestroyImmediate(project);
                Object.DestroyImmediate(kitchen);
                Object.DestroyImmediate(blueprint);
            }
        }

        private static float Temperature(GridWorld world)
        {
            Assert.That(world.Environment.Query.TryGetValue(EnvironmentChannels.Temperature, new CellCoord(8, 0), out var value), Is.True);
            return value;
        }

        private static T Load<T>(string name) where T : Object => AssetDatabase.LoadAssetAtPath<T>(Folder + name + ".asset");
        // These contracts exercise the reusable cooking capability, independent of
        // whether the shipped serving-counter content currently selects it.
        internal static FacilityKitchenSO CookingFeature(FacilityBlueprintSO blueprint)
        {
            var features = Features(blueprint);
            var kitchen = Object.Instantiate(features.OfType<FacilityKitchenSO>().Single());
            using (var data = new SerializedObject(kitchen))
            {
                data.FindProperty("preparesFood").boolValue = true;
                data.ApplyModifiedPropertiesWithoutUndo();
            }
            Configure(blueprint, blueprint.Id, features.Select(f => f is FacilityKitchenSO ? kitchen : f).ToArray());
            return kitchen;
        }
        internal static FacilityFeatureSO[] Features(FacilityBlueprintSO blueprint)
        {
            using var data = new SerializedObject(blueprint);
            var features = data.FindProperty("features");
            return Enumerable.Range(0, features.arraySize)
                .Select(i => (FacilityFeatureSO)features.GetArrayElementAtIndex(i).objectReferenceValue).ToArray();
        }
        internal static void Configure(FacilityBlueprintSO blueprint, string id, FacilityFeatureSO[] features)
        {
            using var data = new SerializedObject(blueprint);
            data.FindProperty("id").stringValue = id;
            var list = data.FindProperty("features");
            list.arraySize = features.Length;
            for (int i = 0; i < features.Length; i++) list.GetArrayElementAtIndex(i).objectReferenceValue = features[i];
            data.ApplyModifiedPropertiesWithoutUndo();
        }
        internal static GridWorld World(FacilityBlueprintSO blueprint, Action<SerializedObject> configureCatalog = null)
        {
            var world = ResidentNeedTests.World(routine =>
            {
                ResidentNeedTests.HoldNeedsAtFraction(routine);
                routine.FindProperty("workSeconds").floatValue = 120;
                routine.FindProperty("freeSeconds").floatValue = 0;
            }, catalog =>
            {
                var list = catalog.FindProperty("facilities");
                list.arraySize++;
                list.GetArrayElementAtIndex(list.arraySize - 1).objectReferenceValue = blueprint;
                configureCatalog?.Invoke(catalog);
            }, height: 3);
            var floor = Enumerable.Range(0, world.Grid.Width).Select(x => new BoundaryEdit(
                new BoundaryCoord(x, 0, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Floor))).ToArray();
            Assert.That(world.TryChangeBoundaries(floor, out _, out var failure), Is.True, failure.ToString());
            return world;
        }
        internal static void Place(GridWorld world, string id, string definition, int x) =>
            Assert.That(world.Facilities.TryPlaceForSetup(id, definition, new CellCoord(x, 0), 0, out var error), Is.True, error);
        internal static GridWorld Reload(GridWorld world)
        {
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(ResidentNeedTests.Save(world), world, out var restored, out var error), Is.True, error);
            return restored;
        }
        internal static void Until(GridWorld world, Func<bool> ready)
        {
            for (int i = 0; i < 1200 && !ready(); i++) world.Tick(.1, Ambient);
            Assert.That(ready(), Is.True);
        }
    }
}
