using DungeonStory.World.Content;
using UnityEditor;
using UnityEngine;

namespace DungeonStory.World.Editor
{
    internal static class WorldCalendarAuthoring
    {
        [MenuItem("DungeonStory/Content/Apply Demo Daily Food And Water Budget")]
        internal static void ApplyDemoDailyConsumption()
        {
            var catalog = AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/Demo/DemoCatalog.asset");
            using var content = new SerializedObject(catalog);
            using var calendar = new SerializedObject(content.FindProperty("calendar").objectReferenceValue);
            float day = calendar.FindProperty("secondsPerDay").floatValue;
            if (!(day > 0)) throw new System.InvalidOperationException("Invalid Demo day duration.");
            using var routine = new SerializedObject(content.FindProperty("residentRoutine").objectReferenceValue);
            var needs = routine.FindProperty("needs");
            Set("need:hunger", 3, "Assets/Settings/World/SandboxContent/Eat stocked food.asset");
            Set("need:thirst", 4, "Assets/Settings/World/WaterCycle/Water action-activity_drink.asset");
            routine.ApplyModifiedPropertiesWithoutUndo();
            AssetDatabase.SaveAssets();
            void Set(string id, int servings, string actionPath)
            {
                using var action = new SerializedObject(AssetDatabase.LoadAssetAtPath<ResidentMealSO>(actionPath));
                float loss = action.FindProperty("relief").floatValue * servings / day;
                for (int i = 0; i < needs.arraySize; i++)
                {
                    var row = needs.GetArrayElementAtIndex(i);
                    var definition = row.FindPropertyRelative("definition").objectReferenceValue as ResidentNeedSO;
                    if (definition == null || definition.Id != id) continue;
                    row.FindPropertyRelative("perSecond").floatValue = loss;
                    Debug.Log($"Demo daily need budget: {id}, {servings} standard servings / {day}s, drain={loss:R}/s. Trait and activity modifiers remain active.");
                    return;
                }
                throw new System.InvalidOperationException("Missing Demo need: " + id);
            }
        }
        [MenuItem("DungeonStory/Content/Connect Demo Calendar")]
        internal static void EnsureAssets()
        {
            const string path = "Assets/Settings/World/Demo/WorldCalendar.asset";
            var calendar = AssetDatabase.LoadAssetAtPath<WorldCalendarSO>(path);
            if (!calendar) { calendar = ScriptableObject.CreateInstance<WorldCalendarSO>(); AssetDatabase.CreateAsset(calendar, path); }
            var catalog = AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/Demo/DemoCatalog.asset");
            if (!catalog) throw new System.InvalidOperationException("Missing Demo content catalog.");
            var serialized = new SerializedObject(catalog);
            if (!serialized.FindProperty("calendar").objectReferenceValue)
            {
                serialized.FindProperty("calendar").objectReferenceValue = calendar;
                serialized.ApplyModifiedPropertiesWithoutUndo(); AssetDatabase.SaveAssetIfDirty(catalog);
            }
            AssetDatabase.SaveAssetIfDirty(calendar);
            const string weatherPath = "Assets/Settings/World/Demo/WorldWeather.asset";
            var weather = AssetDatabase.LoadAssetAtPath<WeatherProfileSO>(weatherPath);
            if (!weather) { weather = ScriptableObject.CreateInstance<WeatherProfileSO>(); AssetDatabase.CreateAsset(weather, weatherPath); }
            if (!serialized.FindProperty("weather").objectReferenceValue)
            {
                serialized.FindProperty("weather").objectReferenceValue = weather;
                serialized.ApplyModifiedPropertiesWithoutUndo(); AssetDatabase.SaveAssetIfDirty(catalog);
            }
            AssetDatabase.SaveAssetIfDirty(weather);
            Legacy.LegacyWeatherEventAuthoring.Apply(weather);
        }
    }
}
