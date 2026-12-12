using System;
using DungeonStory.World.Content;
using DungeonStory.World.Residents;
using UnityEditor;
using UnityEngine;

namespace DungeonStory.World.Editor
{
    internal static class PrimitiveCareAuthoring
    {
        private const string Root = "Assets/Settings/World/SandboxContent/";
        internal static void ConnectStoredDrinkPickup()
        {
            const string path = "Assets/Settings/World/WaterCycle/Water action-activity_drink.asset";
            var action = AssetDatabase.LoadAssetAtPath<ResidentMealSO>(path)
                ?? throw new InvalidOperationException("Missing drinking action: " + path);
            using var edit = new SerializedObject(action);
            edit.FindProperty("allowGroundFood").boolValue = true;
            edit.FindProperty("preferDirectPickup").boolValue = true;
            edit.FindProperty("groundFoodBelow").floatValue = .2f;
            edit.FindProperty("groundFoodMoodCost").floatValue = 0;
            edit.ApplyModifiedPropertiesWithoutUndo();
            using (var routines = new SerializedObject(AssetDatabase.LoadAssetAtPath<ResidentRoutineSO>("Assets/Settings/World/WaterCycle/Water cycle routine.asset")))
            {
                routines.FindProperty("maximumStationTravelSeconds").floatValue = 35;
                routines.ApplyModifiedPropertiesWithoutUndo();
            }
            using (var toilet = new SerializedObject(Require<ResidentFacilityUseSO>("Toilet use")))
            {
                toilet.FindProperty("maximumTravelSeconds").floatValue = 36;
                toilet.ApplyModifiedPropertiesWithoutUndo();
            }
            using (var meal = new SerializedObject(Require<ResidentMealSO>("Eat stocked food")))
            {
                meal.FindProperty("maximumDiningSeconds").floatValue = 55;
                meal.ApplyModifiedPropertiesWithoutUndo();
            }
            foreach (string activityPath in new[] { "Assets/Settings/World/WaterCycle/Water activity-activity_drink.asset", Root + "Eat a meal.asset", Root + "Use a toilet.asset" })
            {
                var activity = AssetDatabase.LoadAssetAtPath<ResidentActivitySO>(activityPath)
                    ?? throw new InvalidOperationException("Missing survival activity: " + activityPath);
                using var care = new SerializedObject(activity);
                care.FindProperty("urgentAt").floatValue = .6f;
                care.FindProperty("survivalCare").boolValue = true;
                care.ApplyModifiedPropertiesWithoutUndo();
                AssetDatabase.SaveAssetIfDirty(activity);
            }
            AssetDatabase.SaveAssets();
        }
        [MenuItem("DungeonStory/Content/Connect Primitive Survival Care")]
        internal static void Install()
        {
            var hygiene = Require<ResidentNeedSO>("Hygiene");
            var water = AssetDatabase.LoadAssetAtPath<WorldItemSO>("Assets/Settings/World/WaterCycle/Raw water.asset")
                ?? throw new InvalidOperationException("Missing natural raw-water definition.");
            var fluid = AssetDatabase.LoadAssetAtPath<WorldItemSO>(Root + "Water.asset")
                ?? throw new InvalidOperationException("Missing authored natural liquid item.");
            // Both playable catalogues share the wash action; its referenced item must be registered in each.
            foreach (string path in new[] { Root + "WorldCatalog.asset", "Assets/Settings/World/Demo/DemoCatalog.asset" })
            {
                var catalog = AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>(path)
                    ?? throw new InvalidOperationException("Missing playable catalogue: " + path);
                using var edit = new SerializedObject(catalog);
                var items = edit.FindProperty("items"); bool found = false;
                for (int i = 0; i < items.arraySize; i++) found |= items.GetArrayElementAtIndex(i).objectReferenceValue == water;
                if (!found) { items.arraySize++; items.GetArrayElementAtIndex(items.arraySize - 1).objectReferenceValue = water; }
                if (!edit.FindProperty("naturalDrinkingWater").objectReferenceValue)
                    edit.FindProperty("naturalDrinkingWater").objectReferenceValue = water;
                if (!edit.FindProperty("naturalDrinkingFluid").objectReferenceValue)
                    edit.FindProperty("naturalDrinkingFluid").objectReferenceValue = fluid;
                edit.ApplyModifiedPropertiesWithoutUndo();
            }
            ConfigureFacility(ActionOf("Sleep in a bed"), ResidentPrimitiveCareKind.GroundRest,
                60, .55f, 1, null, hygiene, .04f, .03f, "바닥에서 잠");
            ConfigureFacility(Require<ResidentFacilityUseSO>("Toilet use"), ResidentPrimitiveCareKind.OutdoorDefecation,
                6, .85f, 8, null, hygiene, .08f, .02f, "야외에서 배변");
            ConfigureFacility(Require<ResidentFacilityUseSO>("Washbasin use"), ResidentPrimitiveCareKind.RoughWash,
                6, .5f, 1, water, null, 0, .02f, "물가에서 간이 세척");
            using (var edit = new SerializedObject(Require<ResidentMealSO>("Eat stocked food")))
            {
                edit.FindProperty("allowGroundFood").boolValue = true;
                edit.FindProperty("groundFoodBelow").floatValue = .2f;
                edit.FindProperty("groundFoodMoodCost").floatValue = .02f;
                edit.FindProperty("groundFoodMoodSeconds").floatValue = 120;
                edit.ApplyModifiedPropertiesWithoutUndo();
            }
            // Washing is survival care too: fixation must not exclude its urgent path.
            using (var edit = new SerializedObject(Require<ResidentActivitySO>("Wash at a basin")))
            {
                edit.FindProperty("survivalCare").boolValue = true;
                edit.ApplyModifiedPropertiesWithoutUndo();
            }
            InstallRawGrainRisk();
            ConnectStoredDrinkPickup();
            ConnectRecovery("Exhausted", "Sleep in a bed");
            ConnectRecovery("Urgently needs a toilet", "Use a toilet");
            ConnectRecovery("Filthy", "Wash at a basin");
            AssetDatabase.SaveAssets();
        }
        private static void ConnectRecovery(string cause, string activity)
        {
            using var edit = new SerializedObject(Require<ResidentDistressSO>(cause));
            edit.FindProperty("recoveryActivity").objectReferenceValue = Require<ResidentActivitySO>(activity);
            edit.ApplyModifiedPropertiesWithoutUndo();
        }
        private static void InstallRawGrainRisk()
        {
            const string waterRoot = "Assets/Settings/World/WaterCycle/";
            var grain = AssetDatabase.LoadAssetAtPath<WorldItemSO>(Root + "Cultivation/Grain.asset")
                ?? throw new InvalidOperationException("Missing actual edible raw grain.");
            var waterIllness = AssetDatabase.LoadAssetAtPath<WoundIllnessSO>(waterRoot + "Waterborne illness.asset")
                ?? throw new InvalidOperationException("Missing reference ingestion illness.");
            string triggerPath = waterRoot + "Raw grain ingestion.asset";
            var trigger = AssetDatabase.LoadAssetAtPath<IngestionExposureTriggerSO>(triggerPath);
            if (!trigger)
            {
                trigger = ScriptableObject.CreateInstance<IngestionExposureTriggerSO>();
                AssetDatabase.CreateAsset(trigger, triggerPath);
                using var edit = new SerializedObject(trigger);
                edit.FindProperty("item").objectReferenceValue = grain;
                edit.FindProperty("probabilityPerUnit").floatValue = .08f;
                edit.FindProperty("incubationSeconds").doubleValue = 30;
                edit.FindProperty("recoveryWork").doubleValue = 300;
                edit.ApplyModifiedPropertiesWithoutUndo();
            }
            string illnessPath = waterRoot + "Raw food illness.asset";
            var illness = AssetDatabase.LoadAssetAtPath<WoundIllnessSO>(illnessPath);
            if (!illness)
            {
                illness = UnityEngine.Object.Instantiate(waterIllness);
                illness.name = "Raw food illness";
                AssetDatabase.CreateAsset(illness, illnessPath);
                using var edit = new SerializedObject(illness);
                edit.FindProperty("id").stringValue = "illness:raw-food-infection";
                edit.FindProperty("label").stringValue = "날음식 감염";
                edit.FindProperty("trigger").objectReferenceValue = trigger;
                edit.ApplyModifiedPropertiesWithoutUndo();
            }
            foreach (string guid in AssetDatabase.FindAssets("t:BodyPlanSO", new[] { "Assets/Settings/World" }))
            {
                using var body = new SerializedObject(AssetDatabase.LoadAssetAtPath<BodyPlanSO>(AssetDatabase.GUIDToAssetPath(guid)));
                var rules = body.FindProperty("woundIllnesses");
                bool supportsIngestion = false, exists = false;
                for (int i = 0; i < rules.arraySize; i++)
                {
                    var reference = rules.GetArrayElementAtIndex(i).objectReferenceValue;
                    supportsIngestion |= reference == waterIllness;
                    exists |= reference == illness;
                }
                if (!supportsIngestion || exists) continue;
                rules.arraySize++;
                rules.GetArrayElementAtIndex(rules.arraySize - 1).objectReferenceValue = illness;
                body.ApplyModifiedPropertiesWithoutUndo();
            }
        }
        private static ResidentFacilityUseSO ActionOf(string activity)
        {
            using var edit = new SerializedObject(Require<ResidentActivitySO>(activity));
            return edit.FindProperty("action").objectReferenceValue as ResidentFacilityUseSO
                ?? throw new InvalidOperationException("Expected facility action: " + activity);
        }
        private static T Require<T>(string name) where T : UnityEngine.Object =>
            AssetDatabase.LoadAssetAtPath<T>(Root + name + ".asset")
            ?? throw new InvalidOperationException("Missing primitive care content: " + name);
        private static void ConfigureFacility(ResidentFacilityUseSO action, ResidentPrimitiveCareKind kind,
            float seconds, float relief, int units, WorldItemSO resource, ResidentNeedSO hygiene, float hygieneCost,
            float moodCost, string label)
        {
            using var edit = new SerializedObject(action);
            edit.FindProperty("emergencyAlternative").boolValue = true;
            edit.FindProperty("emergencyKind").enumValueIndex = (int)kind;
            edit.FindProperty("emergencyBelow").floatValue = .2f;
            edit.FindProperty("emergencySeconds").floatValue = seconds;
            edit.FindProperty("emergencyRelief").floatValue = relief;
            edit.FindProperty("emergencyResource").objectReferenceValue = resource;
            edit.FindProperty("emergencyUnits").intValue = units;
            edit.FindProperty("hygiene").objectReferenceValue = hygiene;
            edit.FindProperty("hygieneCost").floatValue = hygieneCost;
            edit.FindProperty("moodCost").floatValue = moodCost;
            edit.FindProperty("moodSeconds").floatValue = 120;
            edit.FindProperty("discomfortLabel").stringValue = label;
            edit.ApplyModifiedPropertiesWithoutUndo();
        }
    }
}
