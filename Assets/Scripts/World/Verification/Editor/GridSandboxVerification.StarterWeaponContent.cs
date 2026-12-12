using System;
using System.Collections.Generic;
using DungeonStory.World.Authoring;
using DungeonStory.World.Navigation;
using DungeonStory.World.Presentation;
using DungeonStory.World.Spatial;
using DungeonStory.World.Content;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        public static void EnsureStarterWeaponContent()
        {
            const string root = "Assets/Settings/World/SandboxContent";
            const string recipePath = root + "/Outfitting/Make shortbow.asset";
            var demo = StarterWeaponRequire<WorldContentCatalogSO>("Assets/Settings/World/Demo/DemoCatalog.asset");
            var sandbox = StarterWeaponRequire<WorldContentCatalogSO>(root + "/WorldCatalog.asset");
            var smith = StarterWeaponRequire<FacilityBlueprintSO>(root + "/Outfitting/Blacksmith workbench.asset");
            var tailor = StarterWeaponRequire<FacilityBlueprintSO>(root + "/Outfitting/Tailoring workbench.asset");
            var weave = StarterWeaponRequire<FacilityRecipeSO>(root + "/Outfitting/Weave cloth.asset");
            var stock = StarterWeaponRequire<FacilityInventorySO>(root + "/Outfitting/Blacksmith stock.asset");
            var wood = StarterWeaponRequire<WorldItemSO>(root + "/Wood.asset");
            var cloth = StarterWeaponRequire<WorldItemSO>(root + "/Equipment/Weapons/Item material_cloth.asset");
            var straw = StarterWeaponRequire<WorldItemSO>(root + "/GrassStraw.asset");
            var bow = StarterWeaponRequire<EquipmentDefinitionSO>(root + "/Equipment/Weapons/weapon_shortbow equipment.asset");
            if (bow.Id != "weapon:shortbow" || bow.Item == null || bow.Item.Id != "equipment-item:weapon:shortbow")
                throw new InvalidOperationException("Starter shortbow equipment/item identity does not match existing content.");
            foreach (var catalog in new[] { demo, sandbox })
            {
                StarterWeaponRequireReference(catalog, "facilities", smith);
                StarterWeaponRequireReference(catalog, "facilities", tailor);
                foreach (var item in new[] { wood, cloth, straw, bow.Item })
                    StarterWeaponRequireReference(catalog, "items", item);
                using var data = new SerializedObject(catalog);
                var equipment = data.FindProperty("equipment").objectReferenceValue;
                if (!equipment) throw new InvalidOperationException("Missing equipment catalog: " + catalog.name);
                StarterWeaponRequireReference(equipment, "definitions", bow);
            }
            StarterWeaponRequireReference(tailor, "features", weave);
            StarterWeaponRequireReference(smith, "features", stock);
            using (var data = new SerializedObject(weave))
            {
                if (data.FindProperty("recipeKey").stringValue != "outfitting:cloth")
                    throw new InvalidOperationException("Existing cloth recipe key changed.");
                StarterWeaponCheckAmounts(data, "inputs", (straw, 4));
                StarterWeaponCheckAmounts(data, "outputs", (cloth, 2));
            }
            // A conflicting authored recipe is reported before any catalog or inventory mutation.
            var existing = AssetDatabase.LoadMainAssetAtPath(recipePath);
            if (existing && existing is not FacilityRecipeSO)
                throw new InvalidOperationException("Starter recipe path has another asset type: " + recipePath);
            var recipe = existing as FacilityRecipeSO;
            using (var data = new SerializedObject(smith))
            {
                var features = data.FindProperty("features");
                for (int i = 0; i < features.arraySize; i++)
                {
                    if (features.GetArrayElementAtIndex(i).objectReferenceValue is not FacilityRecipeSO candidate) continue;
                    using var candidateData = new SerializedObject(candidate);
                    if (candidateData.FindProperty("recipeKey").stringValue == "outfitting:shortbow" && candidate != recipe)
                        throw new InvalidOperationException("Another smith recipe already owns outfitting:shortbow: " + AssetDatabase.GetAssetPath(candidate));
                }
            }
            if (recipe)
            {
                using var data = new SerializedObject(recipe);
                if (data.FindProperty("recipeKey").stringValue != "outfitting:shortbow" || data.FindProperty("seconds").floatValue != 6)
                    throw new InvalidOperationException("Existing starter recipe differs from its authored contract: " + recipePath);
                StarterWeaponCheckAmounts(data, "inputs", (wood, 3), (cloth, 1));
                StarterWeaponCheckAmounts(data, "outputs", (bow.Item, 1));
                if (data.FindProperty("fluid").objectReferenceValue || data.FindProperty("fluidUnits").intValue != 0)
                    throw new InvalidOperationException("Starter shortbow recipe unexpectedly requires fluid.");
            }
            else
            {
                recipe = ScriptableObject.CreateInstance<FacilityRecipeSO>();
                recipe.name = "Make shortbow";
                using (var data = new SerializedObject(recipe))
                {
                    data.FindProperty("recipeKey").stringValue = "outfitting:shortbow";
                    data.FindProperty("seconds").floatValue = 6;
                    WorldContentAssetSetup.Amounts(data, "inputs", (wood, 3), (cloth, 1));
                    WorldContentAssetSetup.Amounts(data, "outputs", (bow.Item, 1));
                    data.ApplyModifiedPropertiesWithoutUndo();
                }
                AssetDatabase.CreateAsset(recipe, recipePath);
                AssetDatabase.SaveAssetIfDirty(recipe);
            }
            StarterWeaponAppend(smith, "features", recipe);
            foreach (var item in new[] { wood, cloth, bow.Item }) StarterWeaponAppend(stock, "allowedItems", item);
            StarterWeaponEnsureNaturalGrass(demo, straw);
            EnsureStarterSpearContent(demo, sandbox, smith, stock, wood);
            Debug.Log("Starter weapon content ready: outfitting:shortbow uses wood 3 + cloth 1; existing workshops and equipment are shared by Demo and Sandbox.");
        }

        private static void EnsureStarterSpearContent(WorldContentCatalogSO demo, WorldContentCatalogSO sandbox,
            FacilityBlueprintSO smith, FacilityInventorySO stock, WorldItemSO wood)
        {
            const string root = "Assets/Settings/World/SandboxContent";
            const string path = root + "/Outfitting/Make spear.asset";
            var stone = StarterWeaponRequire<WorldItemSO>(root + "/Stone.asset");
            var spear = StarterWeaponRequire<EquipmentDefinitionSO>(root + "/Equipment/Weapons/weapon_spear equipment.asset");
            foreach (var catalog in new[] { demo, sandbox })
            {
                StarterWeaponRequireReference(catalog, "items", spear.Item);
                using var data = new SerializedObject(catalog);
                StarterWeaponRequireReference(data.FindProperty("equipment").objectReferenceValue, "definitions", spear);
            }
            var existing = AssetDatabase.LoadMainAssetAtPath(path);
            if (existing && existing is not FacilityRecipeSO)
                throw new InvalidOperationException("Starter spear recipe path has another asset type: " + path);
            var recipe = existing as FacilityRecipeSO;
            if (!recipe)
            {
                recipe = ScriptableObject.CreateInstance<FacilityRecipeSO>();
                recipe.name = "Make spear";
                using var data = new SerializedObject(recipe);
                data.FindProperty("recipeKey").stringValue = "outfitting:spear";
                data.FindProperty("seconds").floatValue = 6;
                WorldContentAssetSetup.Amounts(data, "inputs", (wood, 2), (stone, 1));
                WorldContentAssetSetup.Amounts(data, "outputs", (spear.Item, 1));
                data.ApplyModifiedPropertiesWithoutUndo();
                AssetDatabase.CreateAsset(recipe, path);
                AssetDatabase.SaveAssetIfDirty(recipe);
            }
            // Authored recipes remain editable; only identity and references are mandatory.
            using (var data = new SerializedObject(recipe))
                if (data.FindProperty("recipeKey").stringValue != "outfitting:spear")
                    throw new InvalidOperationException("Starter spear recipe identity changed: " + path);
            StarterWeaponAppend(smith, "features", recipe);
            foreach (var item in new[] { wood, stone, spear.Item }) StarterWeaponAppend(stock, "allowedItems", item);
        }

        private static void StarterWeaponEnsureNaturalGrass(WorldContentCatalogSO demo, WorldItemSO straw)
        {
            var source = StarterWeaponRequire<WorldHarvestSourceSO>("Assets/Settings/World/SandboxContent/GrassGathering.asset");
            if (source.Id != "source:grass" || source.GenerationGroup != HarvestGenerationGroup.Resource)
                throw new InvalidOperationException("Starter fiber needs the existing resource-group source:grass.");
            StarterWeaponRequireReference(demo, "harvestSources", source);
            using (var definition = new SerializedObject(source))
                if (definition.FindProperty("item").objectReferenceValue != straw)
                    throw new InvalidOperationException("Existing grass source does not yield the registered straw item.");
            var scenarios = AssetDatabase.FindAssets("t:DemoScenarioSO", new[] { "Assets/Settings/World/Demo" });
            if (scenarios.Length == 0) throw new InvalidOperationException("No authored Demo starting scenario exists.");
            foreach (var guid in scenarios)
            {
                var scenario = StarterWeaponRequire<DemoScenarioSO>(AssetDatabase.GUIDToAssetPath(guid));
                using var data = new SerializedObject(scenario);
                var resources = data.FindProperty("naturalResources");
                var occupied = new HashSet<Vector2Int>();
                var anchors = new List<Vector2Int>();
                bool hasGrass = false;
                for (int i = 0; i < resources.arraySize; i++)
                {
                    var row = resources.GetArrayElementAtIndex(i);
                    if (row.FindPropertyRelative("source").objectReferenceValue is WorldHarvestSourceSO existing && existing.Id == source.Id)
                        hasGrass = true;
                    var cell = row.FindPropertyRelative("cell").vector2IntValue;
                    occupied.Add(cell); anchors.Add(cell);
                }
                if (hasGrass) continue;
                if (anchors.Count == 0) throw new InvalidOperationException("No authored resource coordinates to place grass beside: " + scenario.name);
                var grid = data.FindProperty("grid").objectReferenceValue as GridDefinitionSO;
                if (!grid) throw new InvalidOperationException("Starting scenario has no grid: " + scenario.name);
                var preview = grid.CreateWorld();
                var policy = new TraversalPolicy();
                var additions = new List<Vector2Int>();
                foreach (var anchor in anchors)
                {
                    var cell = anchor + Vector2Int.right;
                    if (occupied.Contains(cell) || !preview.Navigation.CanOccupy(new CellCoord(cell.x, cell.y), policy)) continue;
                    occupied.Add(cell); additions.Add(cell);
                    if (additions.Count == 3) break;
                }
                if (additions.Count != 3) throw new InvalidOperationException("Cannot locate three clear grass template cells beside existing resources: " + scenario.name);
                foreach (var cell in additions)
                {
                    int index = resources.arraySize;
                    resources.InsertArrayElementAtIndex(index);
                    var row = resources.GetArrayElementAtIndex(index);
                    row.FindPropertyRelative("source").objectReferenceValue = source;
                    row.FindPropertyRelative("cell").vector2IntValue = cell;
                    row.FindPropertyRelative("units").intValue = 8;
                }
                if (data.ApplyModifiedPropertiesWithoutUndo()) AssetDatabase.SaveAssetIfDirty(scenario);
            }
        }

        private static T StarterWeaponRequire<T>(string path) where T : Object =>
            AssetDatabase.LoadAssetAtPath<T>(path) ?? throw new InvalidOperationException("Missing starter weapon content: " + path);

        private static void StarterWeaponRequireReference(Object owner, string field, Object expected)
        {
            using var data = new SerializedObject(owner);
            var entries = data.FindProperty(field);
            if (entries == null || !entries.isArray) throw new InvalidOperationException("Missing content relation: " + owner.name + "." + field);
            for (int i = 0; i < entries.arraySize; i++)
                if (entries.GetArrayElementAtIndex(i).objectReferenceValue == expected) return;
            throw new InvalidOperationException("Unregistered starter weapon relation: " + owner.name + "." + field + " -> " + expected.name);
        }

        private static void StarterWeaponCheckAmounts(SerializedObject data, string field, params (WorldItemSO item, int units)[] expected)
        {
            var entries = data.FindProperty(field);
            if (entries.arraySize != expected.Length) throw new InvalidOperationException("Unexpected starter recipe amounts: " + data.targetObject.name + "." + field);
            for (int i = 0; i < expected.Length; i++)
            {
                var row = entries.GetArrayElementAtIndex(i);
                if (row.FindPropertyRelative("item").objectReferenceValue != expected[i].item || row.FindPropertyRelative("units").intValue != expected[i].units)
                    throw new InvalidOperationException("Unexpected starter recipe amount: " + data.targetObject.name + "." + field + "[" + i + "]");
            }
        }

        private static void StarterWeaponAppend(Object owner, string field, Object value)
        {
            using var data = new SerializedObject(owner);
            var entries = data.FindProperty(field);
            for (int i = 0; i < entries.arraySize; i++)
                if (entries.GetArrayElementAtIndex(i).objectReferenceValue == value) return;
            int index = entries.arraySize;
            entries.InsertArrayElementAtIndex(index);
            entries.GetArrayElementAtIndex(index).objectReferenceValue = value;
            if (data.ApplyModifiedPropertiesWithoutUndo()) AssetDatabase.SaveAssetIfDirty(owner);
        }
    }
}
