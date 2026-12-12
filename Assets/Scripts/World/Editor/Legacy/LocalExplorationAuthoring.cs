using System;
using DungeonStory.World.Content;
using UnityEditor;
using UnityEngine;

namespace DungeonStory.World.Editor
{
    internal static class LocalExplorationAuthoring
    {
        private const string Folder = "Assets/Settings/World/Demo/Exploration";
        [MenuItem("DungeonStory/Demo/Connect Local Exploration")]
        internal static void Install()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Author exploration outside Play.");
            var catalog = AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/Demo/DemoCatalog.asset");
            if (!catalog) throw new InvalidOperationException("Demo catalog is missing.");
            if (!AssetDatabase.IsValidFolder(Folder)) AssetDatabase.CreateFolder("Assets/Settings/World/Demo", "Exploration");
            using var content = new SerializedObject(catalog);
            var profile = Create<LocalExplorationProfileSO>("LocalExploration", out bool created);
            if (created)
            {
                EnvironmentChannelSO light = null;
                var channels = content.FindProperty("channels");
                for (int i = 0; i < channels.arraySize; i++)
                    if (channels.GetArrayElementAtIndex(i).objectReferenceValue is EnvironmentChannelSO channel && channel.Id == Environment.EnvironmentChannels.Light) light = channel;
                if (!light) throw new InvalidOperationException("Demo light channel is missing.");
                using var definition = new SerializedObject(profile);
                definition.FindProperty("lightChannel").objectReferenceValue = light;
                definition.ApplyModifiedPropertiesWithoutUndo();
            }
            var connection = content.FindProperty("localExploration");
            if (connection.objectReferenceValue && connection.objectReferenceValue != profile)
                throw new InvalidOperationException("Demo already uses another exploration profile.");
            connection.objectReferenceValue = profile;
            var source = content.FindProperty("residentRoutine").objectReferenceValue as ResidentRoutineSO;
            if (!source) throw new InvalidOperationException("Demo routine is missing.");
            var routine = AssetDatabase.LoadAssetAtPath<ResidentRoutineSO>(Folder + "/ExplorationRoutine.asset");
            if (!routine)
            {
                routine = UnityEngine.Object.Instantiate(source);
                AssetDatabase.CreateAsset(routine, Folder + "/ExplorationRoutine.asset");
            }
            var executor = Create<ResidentSurveySO>("Survey", out _);
            var activity = Create<ResidentActivitySO>("SurveyActivity", out bool activityCreated);
            if (activityCreated)
            {
                using var edit = new SerializedObject(activity);
                edit.FindProperty("id").stringValue = "activity:survey";
                edit.FindProperty("action").objectReferenceValue = executor;
                edit.FindProperty("baseScore").floatValue = .65f;
                edit.ApplyModifiedPropertiesWithoutUndo();
            }
            using (var edit = new SerializedObject(routine))
            {
                var activities = edit.FindProperty("activities");
                bool found = false;
                for (int i = 0; i < activities.arraySize; i++) found |= activities.GetArrayElementAtIndex(i).objectReferenceValue == activity;
                if (!found) activities.GetArrayElementAtIndex(activities.arraySize++).objectReferenceValue = activity;
                edit.ApplyModifiedPropertiesWithoutUndo();
            }
            content.FindProperty("residentRoutine").objectReferenceValue = routine;
            content.ApplyModifiedPropertiesWithoutUndo();
            UndergroundContentAuthoring.Install();
            AssetDatabase.SaveAssets();
        }
        private static T Create<T>(string name, out bool created) where T : ScriptableObject
        {
            string path = Folder + "/" + name + ".asset";
            var asset = AssetDatabase.LoadAssetAtPath<T>(path);
            created = !asset;
            if (created) { asset = ScriptableObject.CreateInstance<T>(); AssetDatabase.CreateAsset(asset, path); }
            return asset;
        }
    }
}
