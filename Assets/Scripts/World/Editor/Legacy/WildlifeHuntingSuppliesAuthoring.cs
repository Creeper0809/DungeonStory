using System;
using System.Linq;
using DungeonStory.World.Authoring;
using DungeonStory.World.Content;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DungeonStory.World.Editor
{
    // Demo content only. Runtime hunting owns carrying, use and return of these real items.
    internal static class WildlifeHuntingSuppliesAuthoring
    {
        private const string Demo = "Assets/Settings/World/Demo/";
        private const string Shared = "Assets/Settings/World/SandboxContent/";
        internal const string HarpoonPath = Demo + "Wildlife line harpoon.asset";
        internal const string ArrowPath = Shared + "Equipment/Weapons/Item ammo_arrow.asset";
        internal const string ShortbowPath = Shared + "Equipment/Weapons/Item weapon_shortbow.asset";

        [MenuItem("DungeonStory/Demo/Install Wildlife Hunting Supplies")]
        internal static void Install()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling || EditorApplication.isUpdating)
                throw new InvalidOperationException("Finish Play, compilation and import before authoring hunting supplies.");

            var catalog = Need<WorldContentCatalogSO>(Demo + "DemoCatalog.asset");
            var wood = Need<WorldItemSO>(Shared + "Wood.asset");
            var stone = Need<WorldItemSO>(Shared + "Stone.asset");
            var straw = Need<WorldItemSO>(Shared + "GrassStraw.asset");
            var arrow = Need<WorldItemSO>(ArrowPath);
            var bow = Need<WorldItemSO>(ShortbowPath);
            var spear = Need<WorldItemSO>(Shared + "Equipment/Weapons/Item weapon_spear.asset");
            var cloth = Need<FacilityRecipeSO>(Shared + "Outfitting/Weave cloth.asset");
            var bowRecipe = Need<FacilityRecipeSO>(Shared + "Outfitting/Make shortbow.asset");
            var shelter = Need<ResearchProjectSO>(Demo + "CoreResearch/shelter.asset");
            var trade = Need<ResearchProjectSO>(Demo + "CoreResearch/trade.asset");
            var defense = Need<ResearchProjectSO>(Demo + "CoreResearch/defense.asset");
            var deer = Need<WorldHarvestSourceSO>(Demo + "SurfaceLife/deer.asset");
            var boar = Need<WorldHarvestSourceSO>(Demo + "SurfaceLife/boar.asset");
            var rabbit = Need<WorldHarvestSourceSO>(Demo + "SurfaceLife/rabbit.asset");
            var fish = Need<WorldHarvestSourceSO>(Demo + "SurfaceLife/Swimming fish.asset");
            using var catalogData = new SerializedObject(catalog);
            var facilities = Read<FacilityBlueprintSO>(P(catalogData, "facilities"));
            var field = facilities.Single(f => f.Id == "quest:furnishing-bench");
            var smith = facilities.Single(f => f.Id == "blacksmith-workbench");
            var tailoring = facilities.Single(f => f.Id == "tailoring-workbench");
            if (AssetDatabase.GetAssetPath(field) != Demo + "FieldEquipment/Field equipment workbench.asset" ||
                AssetDatabase.GetAssetPath(smith) != Demo + "CombatComposition/Weapons/Blacksmith workbench.asset" ||
                wood.Id != "wood" || straw.Id != "resource:grass-straw" || arrow.Id != "ammo:arrow" ||
                bow.Id != "equipment-item:weapon:shortbow" || !spear.Appearance)
                throw new InvalidOperationException("Unexpected demo hunting supply inputs; preserve the authored content and inspect its references.");
            RequireFeature(smith, bowRecipe);
            RequireFeature(tailoring, cloth);
            var fieldStockSource = Inventory(field);
            var smithStock = Inventory(smith);
            if (!AssetDatabase.GetAssetPath(smithStock).StartsWith(Demo, StringComparison.Ordinal))
                throw new InvalidOperationException("Hunting must extend the demo blacksmith inventory only.");
            const string stockPath = Demo + "Wildlife field equipment inventory.asset";
            const string arrowRecipePath = Demo + "Make hunting arrows.asset";
            const string harpoonRecipePath = Demo + "Make line harpoon.asset";
            CheckPath<WorldItemSO>(HarpoonPath);
            CheckPath<FacilityInventorySO>(stockPath);
            CheckPath<FacilityRecipeSO>(arrowRecipePath);
            CheckPath<FacilityRecipeSO>(harpoonRecipePath);
            CheckIdentity(HarpoonPath, "id", "tool:line-harpoon");
            CheckIdentity(arrowRecipePath, "recipeKey", "make-hunting-arrows");
            CheckIdentity(harpoonRecipePath, "recipeKey", "make-line-harpoon");
            var existingHarpoon = AssetDatabase.LoadAssetAtPath<WorldItemSO>(HarpoonPath);
            foreach (var animal in new[] { deer, boar, rabbit, fish })
            {
                Clean(animal);
                using var data = new SerializedObject(animal);
                foreach (string fieldName in new[] { "huntingTool", "huntingAmmo", "animalHealth", "retaliates", "alertRange", "fleeSeconds", "animalEvasion", "strikeDamage" })
                    P(data, fieldName);
                var tool = P(data, "huntingTool").objectReferenceValue;
                var ammo = P(data, "huntingAmmo").objectReferenceValue;
                var expectedTool = animal == fish ? existingHarpoon : bow;
                if (tool && tool != expectedTool || ammo && (animal == fish || ammo != arrow))
                    throw new InvalidOperationException("Preserve custom hunting equipment on " + animal.name + " before installing demo supplies.");
            }
            foreach (var item in Read<WorldItemSO>(P(catalogData, "items")))
                if (item.Id == "tool:line-harpoon" && AssetDatabase.GetAssetPath(item) != HarpoonPath)
                    throw new InvalidOperationException("A different line harpoon is already registered.");
            foreach (var asset in new Object[] { catalog, field, smith, tailoring, fieldStockSource, smithStock,
                shelter, trade, defense, wood, stone, straw, arrow, bow, spear, cloth, bowRecipe })
                Clean(asset);

            var harpoon = CreateOnce<WorldItemSO>(HarpoonPath, data =>
            {
                P(data, "id").stringValue = "tool:line-harpoon";
                P(data, "displayName").stringValue = "줄작살";
                P(data, "handling").enumValueIndex = (int)WorldItemHandling.Counted;
                P(data, "unitMassGrams").intValue = 1320;
                P(data, "appearance").objectReferenceValue = spear.Appearance;
            });
            var arrows = CreateOnce<FacilityRecipeSO>(arrowRecipePath, data =>
            {
                P(data, "recipeKey").stringValue = "make-hunting-arrows";
                P(data, "seconds").floatValue = 4;
                Amounts(P(data, "inputs"), (wood, 1), (stone, 1));
                Amounts(P(data, "outputs"), (arrow, 6));
            });
            var harpoons = CreateOnce<FacilityRecipeSO>(harpoonRecipePath, data =>
            {
                P(data, "recipeKey").stringValue = "make-line-harpoon";
                P(data, "seconds").floatValue = 6;
                Amounts(P(data, "inputs"), (wood, 2), (straw, 4));
                Amounts(P(data, "outputs"), (harpoon, 1));
            });
            var fieldStock = AssetDatabase.LoadAssetAtPath<FacilityInventorySO>(stockPath);
            if (!fieldStock)
            {
                fieldStock = Object.Instantiate(fieldStockSource);
                fieldStock.name = "Wildlife field equipment inventory";
                AssetDatabase.CreateAsset(fieldStock, stockPath);
            }
            Edit(fieldStock, data =>
            {
                Allow(P(data, "allowedItems"), wood, straw, harpoon);
                Target(P(data, "replenishmentTargets"), wood, 4);
                Target(P(data, "replenishmentTargets"), straw, 8);
            });
            Edit(field, data =>
            {
                var features = P(data, "features");
                for (int i = 0; i < features.arraySize; i++)
                    if (features.GetArrayElementAtIndex(i).objectReferenceValue == fieldStockSource)
                        features.GetArrayElementAtIndex(i).objectReferenceValue = fieldStock;
                Append(features, harpoons);
            });
            Edit(smithStock, data =>
            {
                Allow(P(data, "allowedItems"), wood, stone, arrow);
                Target(P(data, "replenishmentTargets"), stone, 2);
            });
            Edit(smith, data => Append(P(data, "features"), arrows));
            Edit(shelter, data => Unlock(P(data, "unlockedRecipes"), field, harpoons));
            Edit(trade, data => Unlock(P(data, "unlockedRecipes"), tailoring, cloth));
            Edit(defense, data =>
            {
                Unlock(P(data, "unlockedRecipes"), smith, bowRecipe);
                Unlock(P(data, "unlockedRecipes"), smith, arrows);
            });
            Append(P(catalogData, "items"), harpoon);
            Save(catalogData);
            Animal(deer, bow, arrow, 9, false, 6, .28f, 3, 0);
            Animal(boar, bow, arrow, 17, true, 4, .31f, 1, 6);
            Animal(rabbit, bow, arrow, 4, false, 5, .24f, 8, 0);
            Animal(fish, harpoon, null, 3, false, 2, .38f, 3, 0);
            Debug.Log("Demo hunting supplies connected: counted reusable line harpoon, ordinary arrows, workbenches and existing research. No starting inventory changed.");
        }

        private static void Animal(WorldHarvestSourceSO animal, WorldItemSO tool, WorldItemSO ammo,
            float health, bool retaliates, float alertRange, float fleeSeconds, float evasion, float damage)
        {
            Edit(animal, data =>
            {
                // An already connected animal keeps designer-tuned behavior values on reinstall.
                if (P(data, "huntingTool").objectReferenceValue) return;
                P(data, "huntingTool").objectReferenceValue = tool;
                P(data, "huntingAmmo").objectReferenceValue = ammo;
                P(data, "animalHealth").floatValue = health;
                P(data, "retaliates").boolValue = retaliates;
                P(data, "alertRange").floatValue = alertRange;
                P(data, "fleeSeconds").floatValue = fleeSeconds;
                P(data, "animalEvasion").floatValue = evasion;
                P(data, "strikeDamage").floatValue = damage;
            });
        }

        private static FacilityInventorySO Inventory(FacilityBlueprintSO facility)
        {
            using var data = new SerializedObject(facility);
            return Read<FacilityFeatureSO>(P(data, "features")).OfType<FacilityInventorySO>().Single();
        }

        private static void RequireFeature(FacilityBlueprintSO facility, FacilityRecipeSO recipe)
        {
            using var data = new SerializedObject(facility);
            if (!Read<FacilityFeatureSO>(P(data, "features")).Contains(recipe))
                throw new InvalidOperationException("Expected existing recipe on " + facility.name + ": " + recipe.name);
        }

        private static T Need<T>(string path) where T : Object => AssetDatabase.LoadAssetAtPath<T>(path)
            ?? throw new InvalidOperationException("Missing hunting supply input: " + path);
        private static SerializedProperty P(SerializedObject data, string name) => data.FindProperty(name)
            ?? throw new InvalidOperationException("Missing authored property: " + name);
        private static T[] Read<T>(SerializedProperty rows) where T : Object => Enumerable.Range(0, rows.arraySize)
            .Select(i => rows.GetArrayElementAtIndex(i).objectReferenceValue as T
                ?? throw new InvalidOperationException("Missing or mistyped reference: " + rows.propertyPath)).ToArray();
        private static void Clean(Object asset)
        {
            if (EditorUtility.IsDirty(asset)) throw new InvalidOperationException("Preserve unsaved edits before installing: " + AssetDatabase.GetAssetPath(asset));
        }
        private static void CheckPath<T>(string path) where T : Object
        {
            var asset = AssetDatabase.LoadMainAssetAtPath(path);
            if (asset && asset is not T) throw new InvalidOperationException("Conflicting hunting output type: " + path);
            if (asset) Clean(asset);
        }
        private static void CheckIdentity(string path, string property, string expected)
        {
            var asset = AssetDatabase.LoadMainAssetAtPath(path);
            if (!asset) return;
            using var data = new SerializedObject(asset);
            if (P(data, property).stringValue != expected) throw new InvalidOperationException("Conflicting hunting output identity: " + path);
        }
        private static T CreateOnce<T>(string path, Action<SerializedObject> configure) where T : ScriptableObject
        {
            var asset = AssetDatabase.LoadAssetAtPath<T>(path);
            if (asset) return asset;
            asset = ScriptableObject.CreateInstance<T>();
            using (var data = new SerializedObject(asset)) { configure(data); data.ApplyModifiedPropertiesWithoutUndo(); }
            AssetDatabase.CreateAsset(asset, path);
            return asset;
        }
        private static void Edit(Object asset, Action<SerializedObject> configure)
        {
            using var data = new SerializedObject(asset);
            configure(data);
            Save(data);
        }
        private static void Save(SerializedObject data)
        {
            if (data.ApplyModifiedPropertiesWithoutUndo()) AssetDatabase.SaveAssetIfDirty(data.targetObject);
        }
        private static void Append(SerializedProperty rows, Object value)
        {
            for (int i = 0; i < rows.arraySize; i++) if (rows.GetArrayElementAtIndex(i).objectReferenceValue == value) return;
            rows.GetArrayElementAtIndex(rows.arraySize++).objectReferenceValue = value;
        }
        private static void Allow(SerializedProperty rows, params WorldItemSO[] items)
        {
            // An empty allow-list already accepts every item; never turn it into a restrictive list.
            if (rows.arraySize > 0) foreach (var item in items) Append(rows, item);
        }
        private static void Amounts(SerializedProperty rows, params (WorldItemSO item, int units)[] amounts)
        {
            rows.arraySize = amounts.Length;
            for (int i = 0; i < amounts.Length; i++)
            {
                var row = rows.GetArrayElementAtIndex(i);
                row.FindPropertyRelative("item").objectReferenceValue = amounts[i].item;
                row.FindPropertyRelative("units").intValue = amounts[i].units;
            }
        }
        private static void Target(SerializedProperty rows, WorldItemSO item, int units)
        {
            for (int i = 0; i < rows.arraySize; i++) if (rows.GetArrayElementAtIndex(i).FindPropertyRelative("item").objectReferenceValue == item) return;
            var row = rows.GetArrayElementAtIndex(rows.arraySize++);
            row.FindPropertyRelative("item").objectReferenceValue = item;
            row.FindPropertyRelative("units").intValue = units;
        }
        private static void Unlock(SerializedProperty rows, FacilityBlueprintSO facility, FacilityRecipeSO recipe)
        {
            for (int i = 0; i < rows.arraySize; i++)
            {
                var row = rows.GetArrayElementAtIndex(i);
                if (row.FindPropertyRelative("facility").objectReferenceValue == facility && row.FindPropertyRelative("recipe").objectReferenceValue == recipe) return;
            }
            var added = rows.GetArrayElementAtIndex(rows.arraySize++);
            added.FindPropertyRelative("facility").objectReferenceValue = facility;
            added.FindPropertyRelative("recipe").objectReferenceValue = recipe;
        }
    }
}
