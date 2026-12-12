using System;
using System.Collections.Generic;
using DungeonStory.World.Content;
using DungeonStory.World.Industry;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;
using static DungeonStory.World.Editor.WorldPassageAssetSetup;

namespace DungeonStory.World.Editor
{
    public static class WorldOutfittingAssetSetup
    {
        private const string Root = WorldContentAssetSetup.Folder;
        private const string Folder = "Outfitting";

        [MenuItem("DungeonStory/World/Install Equipment Workshops")]
        public static void ConfigureForBatch()
        {
            var catalog = Require<WorldContentCatalogSO>(Root + "/WorldCatalog.asset");
            var wood = CountedItem("Wood");
            var stone = CountedItem("Stone");
            var ingot = CountedItem("Ingot");
            var straw = CountedItem("GrassStraw");
            var cloth = CountedItem("Equipment/Weapons/Item material_cloth");
            var sword = Equipment("Longsword");
            var cuirass = Equipment("Cuirass");
            var shirt = Equipment("Shirt");
            var coat = Equipment("Coat");
            var underwear = Equipment("Underwear");
            EquipmentCatalogSO equipmentCatalog;
            using (var content = new SerializedObject(catalog))
                equipmentCatalog = content.FindProperty("equipment").objectReferenceValue as EquipmentCatalogSO;
            if (equipmentCatalog == null) throw new InvalidOperationException("Workshop policies need the world's equipment catalog.");
            RequireRegisteredEquipment(equipmentCatalog, sword, cuirass, shirt, coat, underwear);
            ValidateHarvest(catalog, straw);
            if (!AssetDatabase.IsValidFolder(Root + "/" + Folder) &&
                string.IsNullOrEmpty(AssetDatabase.CreateFolder(Root, Folder)))
                throw new InvalidOperationException("Cannot create equipment workshop content folder.");

            var swordRecipe = Recipe("Forge longsword", "outfitting:longsword", 6, sword.Item, (ingot, 2), (wood, 1));
            var armorRecipe = Recipe("Forge cuirass", "outfitting:cuirass", 10, cuirass.Item, (ingot, 4), (cloth, 1));
            // Existing gathered grass supplies this counted intermediate before clothing is sewn.
            var clothRecipe = Asset<FacilityRecipeSO>("Weave cloth", recipe =>
            {
                recipe.FindProperty("recipeKey").stringValue = "outfitting:cloth";
                recipe.FindProperty("seconds").floatValue = 4;
                WorldContentAssetSetup.Amounts(recipe, "inputs", (straw, 4));
                WorldContentAssetSetup.Amounts(recipe, "outputs", (cloth, 2));
            });
            var shirtRecipe = Recipe("Sew shirt", "outfitting:shirt", 4, shirt.Item, (cloth, 2));
            var coatRecipe = Recipe("Sew coat", "outfitting:coat", 7, coat.Item, (cloth, 4));
            var underwearRecipe = Recipe("Sew underwear", "outfitting:underwear", 3, underwear.Item, (cloth, 1));
            var smithStock = Inventory("Blacksmith stock", 32,
                new[] { wood, ingot, cloth, sword.Item, cuirass.Item }, (ingot, 8), (wood, 4), (cloth, 2));
            var tailorStock = Inventory("Tailoring stock", 32,
                new[] { straw, cloth, shirt.Item, coat.Item, underwear.Item }, (straw, 16), (cloth, 8));
            var smith = Workshop("Blacksmith workbench", "blacksmith-workbench", smithStock,
                new[] { swordRecipe, armorRecipe }, (wood, 4), (stone, 3));
            var tailor = Workshop("Tailoring workbench", "tailoring-workbench", tailorStock,
                new[] { clothRecipe, shirtRecipe, coatRecipe, underwearRecipe }, (wood, 4), (stone, 1));
            var guardPolicy = Policy("Melee guard policy", "outfitting-policy:melee-guard", "근접 경비", sword, cuirass);
            var workPolicy = Policy("Workwear policy", "outfitting-policy:workwear", "작업복", shirt, coat, underwear);

            using var data = new SerializedObject(catalog);
            var facilities = data.FindProperty("facilities");
            CheckFacilityIdentity(facilities, smith);
            CheckFacilityIdentity(facilities, tailor);
            Append(facilities, smith);
            Append(facilities, tailor);
            var items = data.FindProperty("items");
            foreach (var item in new[] { wood, stone, ingot, straw, cloth, sword.Item, cuirass.Item, shirt.Item, coat.Item, underwear.Item })
                Append(items, item);
            Save(catalog, data);
            using (var equipment = new SerializedObject(equipmentCatalog))
            {
                var policies = equipment.FindProperty("policies");
                CheckPolicyIdentity(policies, guardPolicy);
                CheckPolicyIdentity(policies, workPolicy);
                Append(policies, guardPolicy);
                Append(policies, workPolicy);
                Save(equipmentCatalog, equipment);
            }
            equipmentCatalog.CompilePolicies();
            Debug.Log("Equipment workshops configured: ingots feed forging; gathered straw feeds cloth and clothing. Existing content values are preserved.");
        }

        private static WorldItemSO CountedItem(string file)
        {
            var item = Require<WorldItemSO>(Root + "/" + file + ".asset");
            using var data = new SerializedObject(item);
            if (data.FindProperty("handling").intValue != (int)WorldItemHandling.Counted)
                throw new InvalidOperationException("Workshop material must be counted: " + item.Id);
            return item;
        }

        private static EquipmentDefinitionSO Equipment(string file)
        {
            var definition = Require<EquipmentDefinitionSO>(Root + "/Equipment/" + file + ".asset");
            if (definition.Item == null) throw new InvalidOperationException("Equipment has no physical item: " + definition.Id);
            using var item = new SerializedObject(definition.Item);
            if (item.FindProperty("handling").intValue != (int)WorldItemHandling.Individual)
                throw new InvalidOperationException("Equipment workshop output needs an individual identity: " + definition.Id);
            return definition;
        }

        private static void ValidateHarvest(WorldContentCatalogSO catalog, WorldItemSO material)
        {
            using var data = new SerializedObject(catalog);
            var sources = data.FindProperty("harvestSources");
            for (int i = 0; i < sources.arraySize; i++)
            {
                var source = sources.GetArrayElementAtIndex(i).objectReferenceValue;
                if (source == null) continue;
                using var harvest = new SerializedObject(source);
                if (harvest.FindProperty("item").objectReferenceValue == material) return;
            }
            throw new InvalidOperationException("Cloth production requires a registered harvest source for " + material.Id);
        }

        private static void RequireRegisteredEquipment(EquipmentCatalogSO catalog, params EquipmentDefinitionSO[] definitions)
        {
            using var data = new SerializedObject(catalog);
            var registered = data.FindProperty("definitions");
            foreach (var definition in definitions)
            {
                bool found = false;
                for (int i = 0; i < registered.arraySize; i++)
                    if (registered.GetArrayElementAtIndex(i).objectReferenceValue == definition) { found = true; break; }
                if (!found) throw new InvalidOperationException("Workshop equipment is not registered in the world's equipment catalog: " + definition.Id);
            }
        }

        private static EquipmentPolicySO Policy(string file, string id, string label, params EquipmentDefinitionSO[] definitions) =>
            Asset<EquipmentPolicySO>(file, data =>
            {
                data.FindProperty("id").stringValue = id;
                data.FindProperty("label").stringValue = label;
                data.FindProperty("minimumCondition").floatValue = .3f;
                var byLayer = new Dictionary<Object, List<EquipmentDefinitionSO>>();
                var groups = new List<List<EquipmentDefinitionSO>>();
                foreach (var definition in definitions)
                {
                    using var equipment = new SerializedObject(definition);
                    var layer = equipment.FindProperty("layer").objectReferenceValue;
                    if (layer == null) throw new InvalidOperationException("Equipment policy choice has no wear layer: " + definition.Id);
                    if (!byLayer.TryGetValue(layer, out var choices))
                    {
                        choices = new List<EquipmentDefinitionSO>();
                        byLayer.Add(layer, choices); groups.Add(choices);
                    }
                    choices.Add(definition);
                }
                var rules = data.FindProperty("rules"); rules.arraySize = groups.Count;
                for (int i = 0; i < groups.Count; i++)
                {
                    var rule = rules.GetArrayElementAtIndex(i);
                    rule.FindPropertyRelative("label").stringValue = groups[i][0].Label;
                    var choices = rule.FindPropertyRelative("choices"); choices.arraySize = groups[i].Count;
                    for (int j = 0; j < groups[i].Count; j++) choices.GetArrayElementAtIndex(j).objectReferenceValue = groups[i][j];
                }
            });

        private static FacilityRecipeSO Recipe(string file, string key, float seconds, WorldItemSO output,
            params (WorldItemSO item, int count)[] inputs) => Asset<FacilityRecipeSO>(file, data =>
        {
            data.FindProperty("recipeKey").stringValue = key;
            data.FindProperty("seconds").floatValue = seconds;
            WorldContentAssetSetup.Amounts(data, "inputs", inputs);
            WorldContentAssetSetup.Amounts(data, "outputs", (output, 1));
        });

        private static FacilityInventorySO Inventory(string file, int capacity, WorldItemSO[] allowed,
            params (WorldItemSO item, int count)[] targets) => Asset<FacilityInventorySO>(file, data =>
        {
            data.FindProperty("transport").intValue = (int)TransportRole.Storage;
            data.FindProperty("capacity").intValue = capacity;
            data.FindProperty("offersHauling").boolValue = true;
            data.FindProperty("beltIn").intValue = (int)FacilityPortSides.All;
            References(data, "allowedItems", allowed);
            WorldContentAssetSetup.Amounts(data, "replenishmentTargets", targets);
        });

        private static FacilityBlueprintSO Workshop(string file, string id, FacilityInventorySO inventory,
            FacilityRecipeSO[] recipes, params (WorldItemSO item, int count)[] materials) => Asset<FacilityBlueprintSO>(file, data =>
        {
            data.FindProperty("id").stringValue = id;
            data.FindProperty("buildSeconds").floatValue = 4;
            WorldContentAssetSetup.Amounts(data, "materials", materials);
            var staffing = data.FindProperty("productionStaffing");
            int resident = Array.IndexOf(staffing.enumNames, "Resident");
            if (resident < 0) throw new InvalidOperationException("Missing resident production staffing mode.");
            staffing.enumValueIndex = resident;
            var features = new Object[recipes.Length + 1]; features[0] = inventory;
            for (int i = 0; i < recipes.Length; i++) features[i + 1] = recipes[i];
            References(data, "features", features);
        });

        private static void CheckFacilityIdentity(SerializedProperty facilities, FacilityBlueprintSO workshop)
        {
            for (int i = 0; i < facilities.arraySize; i++)
                if (facilities.GetArrayElementAtIndex(i).objectReferenceValue is FacilityBlueprintSO existing &&
                    existing.Id == workshop.Id && existing != workshop)
                    throw new InvalidOperationException("Another facility already owns " + workshop.Id);
        }

        private static void CheckPolicyIdentity(SerializedProperty policies, EquipmentPolicySO policy)
        {
            for (int i = 0; i < policies.arraySize; i++)
                if (policies.GetArrayElementAtIndex(i).objectReferenceValue is EquipmentPolicySO existing &&
                    existing.Id == policy.Id && existing != policy)
                    throw new InvalidOperationException("Another equipment policy already owns " + policy.Id);
        }

        private static T Asset<T>(string file, Action<SerializedObject> initialize) where T : ScriptableObject =>
            WorldContentAssetSetup.Asset<T>(Folder + "/" + file, initialize);
        private static void References(SerializedObject data, string field, params Object[] values)
        {
            var rows = data.FindProperty(field); rows.arraySize = values.Length;
            for (int i = 0; i < values.Length; i++) rows.GetArrayElementAtIndex(i).objectReferenceValue = values[i];
        }
        private static void Save(Object asset, SerializedObject data)
        {
            if (data.ApplyModifiedPropertiesWithoutUndo()) AssetDatabase.SaveAssetIfDirty(asset);
        }
    }
}
