using System;
using DungeonStory.World.Content;
using DungeonStory.World.Presentation;
using UnityEditor;
using UnityEngine;

namespace DungeonStory.World.Editor
{
    // Explicit migration of the new-game scenario; existing save files are never opened here.
    internal static class DungeonStoneStartAuthoring
    {
        private const string Folder = "Assets/Settings/World/Demo/";
        [MenuItem("DungeonStory/Demo/Use Default Starting Residents")]
        internal static void UseDefaultResidents()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Leave Play before authoring.");
            var scenario = AssetDatabase.LoadAssetAtPath<DemoScenarioSO>(Folder + "DemoScenario.asset");
            if (!scenario || EditorUtility.IsDirty(scenario)) throw new InvalidOperationException("Expected a saved Demo scenario.");
            using var edit = new SerializedObject(scenario);
            ClearStartingOverrides(edit);
            if (edit.ApplyModifiedPropertiesWithoutUndo()) AssetDatabase.SaveAssetIfDirty(scenario);
        }

        private static void ClearStartingOverrides(SerializedObject scenario)
        {
            var choices = scenario.FindProperty("startingSpecies");
            var loadouts = scenario.FindProperty("speciesLoadouts");
            for (int i = 0; i < choices.arraySize; i++)
                if (choices.GetArrayElementAtIndex(i).objectReferenceValue is CharacterSpeciesSO species && species.Id != "slime")
                    throw new InvalidOperationException("Review custom starting species before updating the Demo.");
            for (int i = 0; i < loadouts.arraySize; i++)
                if (loadouts.GetArrayElementAtIndex(i).FindPropertyRelative("species").objectReferenceValue is not CharacterSpeciesSO loadout || loadout.Id != "slime")
                    throw new InvalidOperationException("Review custom starting loadouts before updating the Demo.");
            choices.ClearArray();
            loadouts.ClearArray();
        }

        [MenuItem("DungeonStory/Demo/Set Six Day Starting Rations")]
        internal static void SetSixDayStartingRations()
        {
            var scenario = AssetDatabase.LoadAssetAtPath<DemoScenarioSO>(Folder + "DemoScenario.asset");
            var ration = AssetDatabase.LoadAssetAtPath<WorldItemSO>("Assets/Settings/World/SandboxContent/Ration plate.asset");
            if (!scenario || !ration) throw new InvalidOperationException("Missing Demo scenario or starting ration definition.");
            using var edit = new SerializedObject(scenario);
            int meals = checked(edit.FindProperty("partyCount").intValue * 3 * 6);
            var facilities = edit.FindProperty("facilities");
            for (int i = 0; i < facilities.arraySize; i++)
            {
                var facility = facilities.GetArrayElementAtIndex(i);
                if (facility.FindPropertyRelative("id").stringValue != "demo-dungeon-stone") continue;
                var stock = facility.FindPropertyRelative("stock");
                for (int j = 0; j < stock.arraySize; j++)
                {
                    var row = stock.GetArrayElementAtIndex(j);
                    if (row.FindPropertyRelative("item").objectReferenceValue != ration) continue;
                    row.FindPropertyRelative("count").intValue = meals;
                    edit.ApplyModifiedPropertiesWithoutUndo();
                    AssetDatabase.SaveAssetIfDirty(scenario);
                    return;
                }
            }
            throw new InvalidOperationException("Dungeon stone has no starting ration entry.");
        }

        [MenuItem("DungeonStory/Demo/Configure Dungeon Stone Start")]
        internal static void Install()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Leave Play before authoring.");
            var core = AssetDatabase.LoadAssetAtPath<FacilityBlueprintSO>(Folder + "DemoDungeonStone.asset");
            if (!core)
            {
                if (!AssetDatabase.CopyAsset("Assets/Settings/World/SandboxContent/Dungeon core.asset", Folder + "DemoDungeonStone.asset"))
                    throw new InvalidOperationException("Could not copy dungeon stone definition.");
                core = AssetDatabase.LoadAssetAtPath<FacilityBlueprintSO>(Folder + "DemoDungeonStone.asset");
            }
            var inventory = AssetDatabase.LoadAssetAtPath<FacilityInventorySO>(Folder + "DungeonStoneInventory.asset");
            if (!inventory)
            {
                inventory = ScriptableObject.CreateInstance<FacilityInventorySO>();
                AssetDatabase.CreateAsset(inventory, Folder + "DungeonStoneInventory.asset");
                using var edit = new SerializedObject(inventory);
                edit.FindProperty("capacity").intValue = 160;
                edit.FindProperty("offersHauling").boolValue = true;
                edit.ApplyModifiedPropertiesWithoutUndo();
            }
            using (var edit = new SerializedObject(core))
            {
                edit.FindProperty("id").stringValue = "dungeon-stone";
                edit.FindProperty("displayName").stringValue = "던전석";
                // A small, walk-past focal stone must not split the initial open settlement in two.
                edit.FindProperty("blocksMovement").boolValue = false;
                var features = edit.FindProperty("features");
                bool found = false;
                for (int i = 0; i < features.arraySize; i++) found |= features.GetArrayElementAtIndex(i).objectReferenceValue == inventory;
                if (!found) features.GetArrayElementAtIndex(features.arraySize++).objectReferenceValue = inventory;
                edit.ApplyModifiedPropertiesWithoutUndo();
            }
            using (var catalog = new SerializedObject(AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(Folder + "DemoCatalog.asset")))
            {
                var entries = catalog.FindProperty("facilities"); bool found = false;
                for (int i = 0; i < entries.arraySize; i++)
                    if (entries.GetArrayElementAtIndex(i).objectReferenceValue is FacilityBlueprintSO definition && definition.Id == core.Id)
                    { entries.GetArrayElementAtIndex(i).objectReferenceValue = core; found = true; }
                if (!found) entries.GetArrayElementAtIndex(entries.arraySize++).objectReferenceValue = core;
                catalog.ApplyModifiedPropertiesWithoutUndo();
            }
            using (var art = new SerializedObject(AssetDatabase.LoadAssetAtPath<UnityEngine.Object>("Assets/Resources/FacilityArtCatalog.asset")))
            {
                var entries = art.FindProperty("entries"); int source = -1; bool found = false;
                for (int i = 0; i < entries.arraySize; i++)
                    if (entries.GetArrayElementAtIndex(i).FindPropertyRelative("definition").objectReferenceValue is FacilityBlueprintSO definition)
                    { if (definition.Id == "dungeon-core") source = i; found |= definition == core; }
                if (!found)
                {
                    if (source < 0) throw new InvalidOperationException("Missing authored dungeon core art.");
                    entries.InsertArrayElementAtIndex(source);
                    entries.GetArrayElementAtIndex(source).FindPropertyRelative("definition").objectReferenceValue = core;
                    art.ApplyModifiedPropertiesWithoutUndo();
                }
            }
            using (var scenario = new SerializedObject(AssetDatabase.LoadAssetAtPath<DemoScenarioSO>(Folder + "DemoScenario.asset")))
            {
                scenario.FindProperty("partyCount").intValue = 3;
                scenario.FindProperty("centerStartingSettlement").boolValue = true;
                ClearStartingOverrides(scenario);
                scenario.FindProperty("rooms").arraySize = 0;
                scenario.FindProperty("doors").arraySize = 0;
                var facilities = scenario.FindProperty("facilities"); facilities.arraySize = 1;
                var row = facilities.GetArrayElementAtIndex(0);
                row.FindPropertyRelative("id").stringValue = "demo-dungeon-stone";
                row.FindPropertyRelative("definition").objectReferenceValue = core;
                row.FindPropertyRelative("cell").vector2IntValue = new Vector2Int(8, 9);
                var stock = row.FindPropertyRelative("stock"); stock.arraySize = 2;
                var names = new[] { "Ration plate", "Drinking water" }; var counts = new[] { 54, 36 };
                for (int i = 0; i < stock.arraySize; i++)
                {
                    var item = AssetDatabase.LoadAssetAtPath<WorldItemSO>("Assets/Settings/World/SandboxContent/" + names[i] + ".asset");
                    if (!item) throw new InvalidOperationException("Missing starting ration: " + names[i]);
                    stock.GetArrayElementAtIndex(i).FindPropertyRelative("item").objectReferenceValue = item;
                    stock.GetArrayElementAtIndex(i).FindPropertyRelative("count").intValue = counts[i];
                }
                var spawns = scenario.FindProperty("spawnCells"); spawns.arraySize = scenario.FindProperty("partyCount").intValue;
                for (int i = 0; i < spawns.arraySize; i++) spawns.GetArrayElementAtIndex(i).vector2IntValue = new Vector2Int(2 + i * 2, 9);
                scenario.ApplyModifiedPropertiesWithoutUndo();
            }
            AssetDatabase.SaveAssets();
        }
    }
}
