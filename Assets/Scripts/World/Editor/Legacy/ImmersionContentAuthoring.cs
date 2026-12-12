using System;
using DungeonStory.World.Content;
using UnityEditor;
using UnityEngine;

namespace DungeonStory.World.Editor
{
    public static class ImmersionContentAuthoring
    {
        [MenuItem("DungeonStory/Demo/Finish Flood Refuge At Safe Ground")]
        public static void FinishDemoFloodRefugeAtSafeGround()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Leave Play before changing flood refuge content.");
            var response = AssetDatabase.LoadAssetAtPath<ResidentRefugeResponseSO>(
                "Assets/Settings/World/Demo/NaturalTerrain/FloodRefuge.asset");
            if (!response) throw new InvalidOperationException("Missing authored Demo flood refuge response.");
            Edit(response, so => so.FindProperty("waitForOriginClear").boolValue = false);
        }

        public static void ConfigureImmersion(WorldContentCatalogSO catalog, EnvironmentChannelSO depthChannel, string folder)
        {
            if (!catalog || !depthChannel || !AssetDatabase.IsValidFolder(folder))
                throw new ArgumentException("Immersion authoring requires a catalog, depth channel and existing destination folder.");
            var content = new SerializedObject(catalog);
            var bodies = content.FindProperty("bodyPlans");
            var trigger = Create<ImmersionExposureTriggerSO>(folder + "/ImmersionBreathing.asset", out bool triggerCreated);
            if (triggerCreated)
                Edit(trigger, so => { so.FindProperty("breathingHeight").floatValue = .85f; so.FindProperty("breathHoldSeconds").floatValue = 30; so.FindProperty("clearancePerSecond").floatValue = 1; });
            for (int i = 0; i < bodies.arraySize; i++)
            {
                var plan = bodies.GetArrayElementAtIndex(i).objectReferenceValue as BodyPlanSO;
                if (!plan) continue;
                var body = new SerializedObject(plan);
                var capacities = body.FindProperty("capacities");
                BodyCapacitySO respiratory = null;
                for (int c = 0; c < capacities.arraySize; c++)
                {
                    var capacity = capacities.GetArrayElementAtIndex(c).FindPropertyRelative("capacity").objectReferenceValue as BodyCapacitySO;
                    if (capacity && capacity.Id == "capacity:respiratory-exchange") { respiratory = capacity; break; }
                }
                if (!respiratory) continue;
                var illness = Create<WoundIllnessSO>(folder + "/Immersion-" + plan.name + ".asset", out bool illnessCreated);
                if (illnessCreated)
                    Edit(illness, so =>
                    {
                        so.FindProperty("id").stringValue = "illness:immersion";
                        so.FindProperty("label").stringValue = "침수 호흡 장애";
                        so.FindProperty("affectedCapacity").objectReferenceValue = respiratory;
                        so.FindProperty("trigger").objectReferenceValue = trigger;
                        so.FindProperty("capacityFactor").floatValue = 0;
                    });
                Append(body.FindProperty("woundIllnesses"), illness);
                body.ApplyModifiedPropertiesWithoutUndo(); AssetDatabase.SaveAssetIfDirty(plan);
            }
            var source = content.FindProperty("residentRoutine").objectReferenceValue as ResidentRoutineSO;
            if (!source) throw new InvalidOperationException("Demo immersion requires an existing resident routine.");
            string routinePath = folder + "/ImmersionRoutine.asset";
            var routine = AssetDatabase.LoadAssetAtPath<ResidentRoutineSO>(routinePath);
            if (!routine) { routine = UnityEngine.Object.Instantiate(source); routine.name = "ImmersionRoutine"; AssetDatabase.CreateAsset(routine, routinePath); }
            var response = Create<ResidentRefugeResponseSO>(folder + "/FloodRefuge.asset", out bool responseCreated);
            if (responseCreated) Edit(response, so =>
            {
                so.FindProperty("id").stringValue = "activity:flood-refuge";
                so.FindProperty("waitForOriginClear").boolValue = false;
            });
            var hazard = Create<ResidentImmersionHazardSO>(folder + "/FloodHazard.asset", out bool hazardCreated);
            if (hazardCreated)
                Edit(hazard, so =>
                {
                    so.FindProperty("channel").objectReferenceValue = depthChannel;
                    so.FindProperty("response").objectReferenceValue = response;
                    so.FindProperty("dangerAt").floatValue = .65f;
                    so.FindProperty("safeAt").floatValue = .1f;
                });
            Edit(routine, so => Append(so.FindProperty("hazards"), hazard));
            content.FindProperty("residentRoutine").objectReferenceValue = routine;
            content.ApplyModifiedPropertiesWithoutUndo(); AssetDatabase.SaveAssetIfDirty(catalog);
        }
        private static T Create<T>(string path, out bool created) where T : ScriptableObject
        {
            var asset = AssetDatabase.LoadAssetAtPath<T>(path);
            created = !asset;
            if (created) { asset = ScriptableObject.CreateInstance<T>(); AssetDatabase.CreateAsset(asset, path); }
            return asset;
        }
        private static void Edit(UnityEngine.Object asset, Action<SerializedObject> change)
        {
            var so = new SerializedObject(asset); change(so); so.ApplyModifiedPropertiesWithoutUndo(); AssetDatabase.SaveAssetIfDirty(asset);
        }
        private static void Append(SerializedProperty array, UnityEngine.Object asset)
        {
            for (int i = 0; i < array.arraySize; i++) if (array.GetArrayElementAtIndex(i).objectReferenceValue == asset) return;
            int index = array.arraySize++; array.GetArrayElementAtIndex(index).objectReferenceValue = asset;
        }
    }
}
