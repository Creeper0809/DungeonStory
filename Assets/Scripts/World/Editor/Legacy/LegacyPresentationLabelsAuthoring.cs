using System;
using System.Collections.Generic;
using DungeonStory.World.Content;
using UnityEditor;
using UnityEngine;

namespace DungeonStory.World.Editor.Legacy
{
    // Explicit migration of existing authored data; runtime consumes the resulting references and labels.
    public static class LegacyPresentationLabelsAuthoring
    {
        [MenuItem("DungeonStory/World/Legacy/Migrate Meal Tags and Labels")]
        public static void Migrate()
        {
            foreach (string path in new[] { "Assets/Settings/World/Demo/DemoCatalog.asset", "Assets/Settings/World/SandboxContent/WorldCatalog.asset" })
                ConfigureMeals(AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>(path));
            var labels = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["Construction duty"] = "작업", ["Drink water"] = "물 마시기", ["Eat a meal"] = "식사",
                ["Paired play"] = "함께 놀기", ["Sleep in a bed"] = "수면", ["Wash at a basin"] = "씻기",
                ["Use a toilet"] = "용변", ["Equip activity"] = "장비 착용", ["SurveyActivity"] = "주변 조사",
                ["Water play"] = "물놀이", ["Water activity-activity_drink"] = "물 마시기", ["Withdrawal self care"] = "금단 증상 관리"
            };
            foreach (string guid in AssetDatabase.FindAssets("t:ResidentActivitySO", new[] { "Assets/Settings/World" }))
            {
                var activity = AssetDatabase.LoadAssetAtPath<ResidentActivitySO>(AssetDatabase.GUIDToAssetPath(guid));
                if (labels.TryGetValue(activity.name, out var label)) FillLabel(activity, label);
            }
            foreach (string guid in AssetDatabase.FindAssets("t:WorldHarvestSourceSO", new[] { "Assets/Settings/World" }))
            {
                var source = AssetDatabase.LoadAssetAtPath<WorldHarvestSourceSO>(AssetDatabase.GUIDToAssetPath(guid));
                using var data = new SerializedObject(source);
                var item = data.FindProperty("item").objectReferenceValue as WorldItemSO;
                if (item) FillLabel(source, item.DisplayName);
            }
            AssetDatabase.SaveAssets();
        }

        private static void FillLabel(ScriptableObject source, string label)
        {
            using var data = new SerializedObject(source);
            var field = data.FindProperty("displayName") ?? throw new InvalidOperationException("Missing label field on " + source.name);
            if (!string.IsNullOrWhiteSpace(field.stringValue)) return;
            field.stringValue = label;
            data.ApplyModifiedPropertiesWithoutUndo(); EditorUtility.SetDirty(source);
        }

        private static void ConfigureMeals(WorldContentCatalogSO catalog)
        {
            if (!catalog) throw new InvalidOperationException("Missing catalog for meal tag migration.");
            using var data = new SerializedObject(catalog);
            var tags = data.FindProperty("tags"); WorldTagSO food = null;
            for (int i = 0; i < tags.arraySize; i++)
                if (tags.GetArrayElementAtIndex(i).objectReferenceValue is WorldTagSO tag && tag.Key == "#food") food = tag;
            if (!food) throw new InvalidOperationException("Legacy catalog has no registered food tag: " + catalog.name);
            var facilities = data.FindProperty("facilities");
            for (int i = 0; i < facilities.arraySize; i++)
            {
                using var blueprint = new SerializedObject(facilities.GetArrayElementAtIndex(i).objectReferenceValue);
                var features = blueprint.FindProperty("features");
                for (int j = 0; j < features.arraySize; j++)
                {
                    if (features.GetArrayElementAtIndex(j).objectReferenceValue is not FacilitySeatsSO seats) continue;
                    using var settings = new SerializedObject(seats);
                    if (settings.FindProperty("serviceTag").objectReferenceValue || settings.FindProperty("medicalBed").boolValue) continue;
                    var meals = settings.FindProperty("mealTags");
                    if (meals.arraySize != 0) continue;
                    meals.arraySize = 1; meals.GetArrayElementAtIndex(0).objectReferenceValue = food;
                    settings.ApplyModifiedPropertiesWithoutUndo(); EditorUtility.SetDirty(seats);
                }
            }
        }
    }
}
