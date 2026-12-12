using DungeonStory.World.Content;
using DungeonStory.World.Industry;
using UnityEditor;
using UnityEngine;
using static DungeonStory.World.Editor.WorldPassageAssetSetup;

namespace DungeonStory.World.Editor
{
    internal static class WorldInteractionAssetSetup
    {
        internal static void Install(SerializedObject catalog, WorldItemSO wood, WorldItemSO water)
        {
            const string folder = WorldContentAssetSetup.Folder + "/";
            var bedPose = Interaction("Bed sleeping position", FacilityInteractionKind.Bed, new Vector2(0, .05f));
            AddFeature(Require<FacilityBlueprintSO>(folder + "Bed.asset"), bedPose);
            var doublePlaces = Create<FacilitySeatsSO>("Double bed capacity", fields =>
            {
                fields.FindProperty("count").intValue = 2;
                fields.FindProperty("serviceTag").objectReferenceValue = Require<WorldTagSO>(folder + "Bed service.asset");
            });
            var doubleBed = Create<FacilityBlueprintSO>("Double bed", fields =>
            {
                fields.FindProperty("id").stringValue = "double-bed";
                WorldContentAssetSetup.Amounts(fields, "materials", (wood, 4));
                Append(fields.FindProperty("features"), doublePlaces);
                Append(fields.FindProperty("features"), bedPose);
            });
            Append(catalog.FindProperty("facilities"), doubleBed);
            AddFeature(Require<FacilityBlueprintSO>(folder + "Washbasin.asset"),
                Interaction("Basin faucet", FacilityInteractionKind.Tap, new Vector2(.18f, .25f)));

            var inventory = Create<FacilityInventorySO>("Retail shelf stock", fields =>
            {
                fields.FindProperty("capacity").intValue = 256;
                fields.FindProperty("beltIn").intValue = (int)FacilityPortSides.All;
                WorldContentAssetSetup.Amounts(fields, "replenishmentTargets", (water, 8));
            });
            var shelf = Create<FacilityBlueprintSO>("Shop shelf", fields =>
            {
                fields.FindProperty("id").stringValue = "shop-shelf";
                WorldContentAssetSetup.Amounts(fields, "materials", (wood, 2));
                Append(fields.FindProperty("features"), inventory);
            });
            AddFeature(shelf, Interaction("Water for sale", FacilityInteractionKind.Shelf, new Vector2(0, .15f), water, 3, 1.2f));
            Append(catalog.FindProperty("facilities"), shelf);

            var service = Create<WorldTagSO>("Checkout service", fields => fields.FindProperty("id").stringValue = "#checkout");
            var counters = Create<FacilitySeatsSO>("Checkout capacity", fields =>
            {
                fields.FindProperty("count").intValue = 1;
                fields.FindProperty("serviceTag").objectReferenceValue = service;
            });
            var checkout = Create<FacilityBlueprintSO>("Shop checkout", fields =>
            {
                fields.FindProperty("id").stringValue = "shop-checkout";
                WorldContentAssetSetup.Amounts(fields, "materials", (wood, 2));
                Append(fields.FindProperty("features"), counters);
            });
            AddFeature(checkout, Interaction("Checkout counter", FacilityInteractionKind.Checkout, new Vector2(0, .15f), seconds: 1));
            Append(catalog.FindProperty("facilities"), checkout);
            Append(catalog.FindProperty("tags"), service);
            InstallRestaurant(catalog, wood, water);
        }

        private static void InstallRestaurant(SerializedObject catalog, WorldItemSO wood, WorldItemSO water)
        {
            const string folder = WorldContentAssetSetup.Folder + "/";
            var ration = Require<WorldItemSO>(folder + "PreservedFood.asset");
            var food = Require<WorldTagSO>(folder + "Food.asset");
            var stew = Dish("Stew", "stew", 5, 2, 3, (ration, 1), (water, 1));
            var plate = Dish("Ration plate", "ration-plate", 3, 1, 2, (ration, 1));
            var menus = Create<FacilityKitchenSO>("Kitchen menus", fields =>
            {
                Append(fields.FindProperty("menus"), stew.menu);
                Append(fields.FindProperty("menus"), plate.menu);
            });
            var inventory = Pantry("Kitchen pantry", ration, water);
            var kitchen = Create<FacilityBlueprintSO>("Restaurant kitchen", fields =>
            {
                fields.FindProperty("id").stringValue = "restaurant-kitchen";
                WorldContentAssetSetup.Amounts(fields, "materials", (wood, 2));
                Append(fields.FindProperty("features"), inventory);
                Append(fields.FindProperty("features"), menus);
            });
            Append(catalog.FindProperty("facilities"), kitchen);

            var buffetStew = Menu("Buffet stew menu", "buffet-stew", stew.recipe, 3, 3);
            var buffetPlate = Menu("Buffet ration plate menu", "buffet-ration-plate", plate.recipe, 2, 2);
            var buffetMenus = Create<FacilityKitchenSO>("Buffet menus", fields =>
            {
                var targets = fields.FindProperty("servingTargets");
                targets.arraySize = 2;
                SetServing(targets.GetArrayElementAtIndex(0), buffetStew, 3);
                SetServing(targets.GetArrayElementAtIndex(1), buffetPlate, 2);
            });
            var buffetPantry = Pantry("Buffet pantry", ration, water, stew.product, plate.product);
            var buffetSeats = Create<FacilitySeatsSO>("Buffet seats", fields => fields.FindProperty("count").intValue = 2);
            var buffet = Create<FacilityBlueprintSO>("Buffet counter", fields =>
            {
                fields.FindProperty("id").stringValue = "buffet-counter";
                WorldContentAssetSetup.Amounts(fields, "materials", (wood, 2));
                Append(fields.FindProperty("features"), buffetPantry);
                Append(fields.FindProperty("features"), buffetSeats);
                Append(fields.FindProperty("features"), buffetMenus);
                Append(fields.FindProperty("features"), Legacy.LegacyFacilityServiceAuthoring.RequireOrCreateDining());
            });
            Append(catalog.FindProperty("facilities"), buffet);

            static void SetServing(SerializedProperty target, DiningMenuSO menu, int count)
            {
                target.FindPropertyRelative("menu").objectReferenceValue = menu;
                target.FindPropertyRelative("portions").intValue = count;
            }

            FacilityInventorySO Pantry(string name, params WorldItemSO[] items) => Create<FacilityInventorySO>(name, fields =>
            {
                fields.FindProperty("capacity").intValue = 32;
                foreach (var item in items) Append(fields.FindProperty("allowedItems"), item);
                WorldContentAssetSetup.Amounts(fields, "replenishmentTargets", (ration, 8), (water, 4));
            });

            (DiningMenuSO menu, FacilityRecipeSO recipe, WorldItemSO product) Dish(string name, string id, int price, float cooking, float eating, params (WorldItemSO item, int count)[] ingredients)
            {
                var product = Create<WorldItemSO>(name, fields =>
                {
                    fields.FindProperty("id").stringValue = id;
                    Append(fields.FindProperty("tags"), food);
                });
                Append(catalog.FindProperty("items"), product);
                var recipe = Create<FacilityRecipeSO>(name + " recipe", fields =>
                {
                    fields.FindProperty("seconds").floatValue = cooking;
                    WorldContentAssetSetup.Amounts(fields, "inputs", ingredients);
                    WorldContentAssetSetup.Amounts(fields, "outputs", (product, 1));
                });
                return (Menu(name + " menu", id, recipe, price, eating), recipe, product);
            }

            static DiningMenuSO Menu(string name, string id, FacilityRecipeSO recipe, int price, float eating) =>
                Create<DiningMenuSO>(name, fields =>
                {
                    fields.FindProperty("id").stringValue = id;
                    fields.FindProperty("recipe").objectReferenceValue = recipe;
                    fields.FindProperty("price").intValue = price;
                    fields.FindProperty("eatSeconds").floatValue = eating;
                });
        }

        private static FacilityInteractionSO Interaction(string name, FacilityInteractionKind kind, Vector2 anchor,
            WorldItemSO item = null, int price = 1, float seconds = 1) =>
            Create<FacilityInteractionSO>(name, fields =>
            {
                fields.FindProperty("kind").intValue = (int)kind;
                fields.FindProperty("interactionKey").stringValue = kind.ToString();
                fields.FindProperty("anchor").vector2Value = anchor;
                fields.FindProperty("item").objectReferenceValue = item;
                fields.FindProperty("unitPrice").intValue = price;
                fields.FindProperty("serviceSeconds").floatValue = seconds;
            });

        private static void AddFeature(FacilityBlueprintSO blueprint, FacilityInteractionSO feature)
        {
            using var fields = new SerializedObject(blueprint);
            var features = fields.FindProperty("features");
            for (int i = 0; i < features.arraySize; i++)
                if (features.GetArrayElementAtIndex(i).objectReferenceValue is FacilityInteractionSO) return;
            Append(features, feature);
            if (fields.ApplyModifiedPropertiesWithoutUndo()) AssetDatabase.SaveAssetIfDirty(blueprint);
        }
    }
}
