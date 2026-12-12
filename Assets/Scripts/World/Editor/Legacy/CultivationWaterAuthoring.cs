using System;
using DungeonStory.World.Content;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DungeonStory.World.Editor
{
    public static class CultivationWaterAuthoring
    {
        private const string Root = "Assets/Settings/World/SandboxContent/";
        // Authored 600-second day: one watering retains half its .6 moisture after a full day.
        internal const double BaseWaterLossPerSecond = .0005;
        internal const double WaterRequestThreshold = .3;

        [MenuItem("DungeonStory/World/Connect Cultivation Natural Water")]
        public static void ApplyNaturalWaterForBatch()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Cultivation water authoring requires an Editor outside Play mode.");
            var raw = Load<WorldItemSO>("Assets/Settings/World/WaterCycle/Raw water.asset");
            var pipe = Load<WorldItemSO>(Root + "Water.asset");
            foreach (string crop in new[] { "Sun grain crop", "Cave mushroom crop" })
                Edit(Load<CropDefinitionSO>(Root + "Cultivation/" + crop + ".asset"), s =>
                {
                    s.FindProperty("waterItem").objectReferenceValue = raw;
                    s.FindProperty("pipeWater").objectReferenceValue = pipe;
                    s.FindProperty("waterLossPerSecond").doubleValue = BaseWaterLossPerSecond;
                    s.FindProperty("waterThreshold").doubleValue = WaterRequestThreshold;
                });
            foreach (string recipe in new[] { "Grain ration recipe", "Mushroom stew recipe" })
                Edit(Load<FacilityRecipeSO>(Root + "Cultivation/" + recipe + ".asset"), s =>
                {
                    var inputs = s.FindProperty("inputs");
                    bool found = false;
                    for (int i = 0; i < inputs.arraySize; i++)
                    {
                        var item = inputs.GetArrayElementAtIndex(i).FindPropertyRelative("item");
                        if (item.objectReferenceValue != pipe && item.objectReferenceValue != raw) continue;
                        item.objectReferenceValue = raw; found = true;
                    }
                    if (!found) throw new InvalidOperationException("Missing cooking water input on " + recipe);
                });
            foreach (string inventory in new[] { "Cultivation/Soil planter inventory", "Cultivation/Mushroom bed inventory",
                "Cultivation/Irrigated planter inventory", "Kitchen pantry", "Buffet pantry" })
                Edit(Load<FacilityInventorySO>(Root + inventory + ".asset"), s => Append(s.FindProperty("allowedItems"), raw));
            foreach (string catalog in new[] { Root + "WorldCatalog.asset", "Assets/Settings/World/Demo/DemoCatalog.asset" })
                Edit(Load<WorldContentCatalogSO>(catalog), s => Append(s.FindProperty("items"), raw));
            AssetDatabase.SaveAssets();
            Debug.Log("CULTIVATION_WATER=PASS authored natural raw-water item for manual irrigation/cooking; pipe water fluid retained. Existing stock is preserved.");
        }

        private static T Load<T>(string path) where T : Object => AssetDatabase.LoadAssetAtPath<T>(path)
            ?? throw new InvalidOperationException("Missing cultivation water content " + path);
        private static void Edit(Object value, Action<SerializedObject> apply)
        { using var s = new SerializedObject(value); apply(s); s.ApplyModifiedPropertiesWithoutUndo(); EditorUtility.SetDirty(value); }
        private static void Append(SerializedProperty rows, Object value)
        {
            for (int i = 0; i < rows.arraySize; i++)
                if (rows.GetArrayElementAtIndex(i).objectReferenceValue == value) return;
            rows.GetArrayElementAtIndex(rows.arraySize++).objectReferenceValue = value;
        }
    }
}
