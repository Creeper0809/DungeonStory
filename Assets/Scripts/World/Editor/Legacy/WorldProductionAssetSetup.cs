using System;
using System.Collections.Generic;
using DungeonStory.World.Content;
using UnityEditor;
using static DungeonStory.World.Editor.WorldPassageAssetSetup;

namespace DungeonStory.World.Editor
{
    public static class WorldProductionAssetSetup
    {
        private const string Folder = "Assets/Settings/World/SandboxContent/";

        [MenuItem("DungeonStory/World/Install Kiln Recipes")]
        public static void EnsureKilnRecipes()
        {
            var kiln = Require<FacilityBlueprintSO>(Folder + "SmeltingKiln.asset");
            var staffedKiln = Require<FacilityBlueprintSO>(Folder + "Staffed smelting kiln.asset");
            var inventory = Require<FacilityInventorySO>(Folder + "KilnInventory.asset");
            var stone = Require<WorldItemSO>(Folder + "Stone.asset");
            var wood = Require<WorldItemSO>(Folder + "Wood.asset");
            var dressedStone = Require<WorldItemSO>(Folder + "Dressed stone.asset");
            var recipe = WorldContentAssetSetup.Asset<FacilityRecipeSO>("Kiln dressed stone recipe", data =>
            {
                data.FindProperty("recipeKey").stringValue = "kiln-dressed-stone";
                data.FindProperty("seconds").floatValue = 4;
                WorldContentAssetSetup.Amounts(data, "inputs", (stone, 2), (wood, 1));
                WorldContentAssetSetup.Amounts(data, "outputs", (dressedStone, 2));
            });

            using var stock = new SerializedObject(inventory);
            var allowed = stock.FindProperty("allowedItems");
            if (allowed.arraySize > 0)
            {
                Append(allowed, stone);
                Append(allowed, dressedStone);
                if (stock.ApplyModifiedPropertiesWithoutUndo()) AssetDatabase.SaveAssetIfDirty(inventory);
            }
            AddRecipe(kiln);
            AddRecipe(staffedKiln);

            void AddRecipe(FacilityBlueprintSO blueprint)
            {
                using var data = new SerializedObject(blueprint);
                Append(data.FindProperty("features"), recipe);
                if (data.ApplyModifiedPropertiesWithoutUndo()) AssetDatabase.SaveAssetIfDirty(blueprint);
            }
        }

        [MenuItem("DungeonStory/World/Install Production Variants")]
        public static void EnsureVariants()
        {
            var catalog = Require<WorldContentCatalogSO>(Folder + "WorldCatalog.asset");
            using var data = new SerializedObject(catalog);
            var facilities = data.FindProperty("facilities");
            var registered = new Dictionary<string, FacilityBlueprintSO>(StringComparer.Ordinal);
            for (int i = 0; i < facilities.arraySize; i++)
            {
                var entry = facilities.GetArrayElementAtIndex(i).objectReferenceValue as FacilityBlueprintSO;
                if (entry == null || !registered.TryAdd(entry.Id, entry))
                    throw new InvalidOperationException("Missing or duplicate facility at catalog index " + i);
            }

            Install("SmeltingKiln", "Staffed smelting kiln", "staffed-smelting-kiln", "Resident");
            Install("Buffet counter", "Unattended buffet", "unattended-buffet", "Unattended");
            if (data.ApplyModifiedPropertiesWithoutUndo()) AssetDatabase.SaveAssetIfDirty(catalog);

            void Install(string sourceName, string variantName, string id, string staffing)
            {
                string sourcePath = Folder + sourceName + ".asset";
                string path = Folder + variantName + ".asset";
                var source = Require<FacilityBlueprintSO>(sourcePath);
                var existing = AssetDatabase.LoadMainAssetAtPath(path);
                if (registered.TryGetValue(id, out var holder) && holder != existing)
                    throw new InvalidOperationException("Facility ID " + id + " already belongs to " + AssetDatabase.GetAssetPath(holder));

                if (existing == null)
                {
                    if (!AssetDatabase.CopyAsset(sourcePath, path))
                        throw new InvalidOperationException("Could not copy " + sourcePath + " to " + path);
                }
                var variant = Require<FacilityBlueprintSO>(path);
                if (variant.Id != id && (variant.Id != source.Id || registered.ContainsValue(variant)))
                    throw new InvalidOperationException("Unexpected facility ID at " + path + ": " + variant.Id);
                using var blueprint = new SerializedObject(variant);
                var mode = blueprint.FindProperty("productionStaffing");
                int index = Array.IndexOf(mode.enumNames, staffing);
                if (index < 0) throw new InvalidOperationException("Unknown production staffing mode " + staffing);
                blueprint.FindProperty("id").stringValue = id;
                mode.enumValueIndex = index;
                if (blueprint.ApplyModifiedPropertiesWithoutUndo()) AssetDatabase.SaveAssetIfDirty(variant);
                Append(facilities, variant);
            }
        }
    }
}
