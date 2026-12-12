using System;
using DungeonStory.World.Content;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DungeonStory.World.Editor
{
    // Explicit content migration: reuse the kitchen's ordinary processing queue,
    // and keep the old stove registered so placed/saved instances still resolve.
    internal static class CookingFacilityAuthoring
    {
        private const string Content = "Assets/Settings/World/SandboxContent/";
        private const string Water = "Assets/Settings/World/WaterCycle/";

        [MenuItem("DungeonStory/Content/Connect Cooking and Furnace Facilities")]
        internal static void Apply()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling || EditorApplication.isUpdating)
                throw new InvalidOperationException("Cooking authoring requires an idle Editor.");
            ConnectExisting();
        }

        internal static void ConnectExisting()
        {
            var kitchen = Require<FacilityBlueprintSO>(Content + "Restaurant kitchen.asset");
            var pantry = Require<FacilityInventorySO>(Content + "Kitchen pantry.asset");
            var oldStove = Require<FacilityBlueprintSO>(Water + "Boiling stove.asset");
            var recipe = Require<FacilityRecipeSO>(Water + "Boil drinking water.asset");
            var plan = Require<FacilityProductionPlanSO>(Water + "Boil drinking water plan.asset");
            var raw = Require<WorldItemSO>(Water + "Raw water.asset");
            var wood = Require<WorldItemSO>(Content + "Wood.asset");
            var drink = Require<WorldItemSO>(Content + "Drinking water.asset");
            var automatic = Require<FacilityBlueprintSO>(Content + "SmeltingKiln.asset");
            var manual = Require<FacilityBlueprintSO>(Content + "Staffed smelting kiln.asset");

            Edit(pantry, data =>
            {
                var allowed = data.FindProperty("allowedItems");
                // An empty allow list already accepts every registered item.
                if (allowed.arraySize > 0) { Append(allowed, raw); Append(allowed, wood); Append(allowed, drink); }
                Target(data.FindProperty("replenishmentTargets"), raw, 8);
                Target(data.FindProperty("replenishmentTargets"), wood, 2);
            });
            Edit(kitchen, data =>
            {
                Append(data.FindProperty("features"), recipe);
                Append(data.FindProperty("features"), plan);
                data.FindProperty("displayName").stringValue = "조리대";
                data.FindProperty("showInBuildMenu").boolValue = true;
            });
            Edit(oldStove, data => data.FindProperty("showInBuildMenu").boolValue = false);
            Edit(automatic, data => data.FindProperty("displayName").stringValue = "자동 제련로");
            Edit(manual, data => data.FindProperty("displayName").stringValue = "수동 제련로");
        }

        private static void Target(SerializedProperty rows, WorldItemSO item, int units)
        {
            for (int i = 0; i < rows.arraySize; i++)
                if (rows.GetArrayElementAtIndex(i).FindPropertyRelative("item").objectReferenceValue == item) return;
            var row = rows.GetArrayElementAtIndex(rows.arraySize++);
            row.FindPropertyRelative("item").objectReferenceValue = item;
            row.FindPropertyRelative("units").intValue = units;
        }
        private static void Append(SerializedProperty rows, Object value)
        {
            for (int i = 0; i < rows.arraySize; i++) if (rows.GetArrayElementAtIndex(i).objectReferenceValue == value) return;
            rows.GetArrayElementAtIndex(rows.arraySize++).objectReferenceValue = value;
        }
        private static T Require<T>(string path) where T : Object =>
            AssetDatabase.LoadAssetAtPath<T>(path) ?? throw new InvalidOperationException("Missing cooking content: " + path);
        private static void Edit(Object asset, Action<SerializedObject> configure)
        {
            using var data = new SerializedObject(asset);
            configure(data);
            if (data.ApplyModifiedPropertiesWithoutUndo()) AssetDatabase.SaveAssetIfDirty(asset);
        }
    }
}
