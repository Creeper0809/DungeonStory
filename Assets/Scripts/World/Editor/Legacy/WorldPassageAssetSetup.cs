using System;
using DungeonStory.World.Authoring;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Navigation;
using DungeonStory.World.Spatial;
using UnityEditor;
using UnityEngine;

namespace DungeonStory.World.Editor
{
    public static class WorldPassageAssetSetup
    {
        private const string Folder = "Assets/Settings/World/SandboxContent/";
        private const string GridAsset = "Assets/Settings/World/GridSandbox.asset";

        public static void Generate()
        {
            var grid = Require<GridDefinitionSO>(GridAsset);
            var smoke = Require<EnvironmentChannelSO>(Folder + "Smoke.asset");
            var staffDoor = Create<DoorAccessSO>("Staff passage", data =>
                data.FindProperty("requiredAccess").longValue = 1);
            var staff = Create<TraversalProfileSO>("Staff resident", data =>
                Append(data.FindProperty("grants"), staffDoor));
            var sensitive = Create<TraversalProfileSO>("Smoke-sensitive resident", data =>
            {
                var rules = data.FindProperty("environment");
                rules.arraySize = 1;
                var rule = rules.GetArrayElementAtIndex(0);
                rule.FindPropertyRelative("channel").objectReferenceValue = smoke;
                rule.FindPropertyRelative("hasMaximum").boolValue = true;
                rule.FindPropertyRelative("maximum").floatValue = 5;
                rule.FindPropertyRelative("forbidOutside").boolValue = true;
            });
            var definition = new SerializedObject(grid);
            Append(definition.FindProperty("traversalProfiles"), staff);
            Append(definition.FindProperty("traversalProfiles"), sensitive);
            Append(definition.FindProperty("doorProfiles"), staffDoor);
            definition.ApplyModifiedPropertiesWithoutUndo();
            AssetDatabase.SaveAssets();

        }

        internal static T Require<T>(string path) where T : ScriptableObject =>
            AssetDatabase.LoadAssetAtPath<T>(path) ?? throw new InvalidOperationException("Missing world content asset: " + path);

        internal static T Create<T>(string name, Action<SerializedObject> configure) where T : ScriptableObject
        {
            string path = Folder + name + ".asset";
            var existing = AssetDatabase.LoadMainAssetAtPath(path);
            if (existing != null)
                return existing as T ?? throw new InvalidOperationException("Unexpected asset type at " + path);
            var asset = ScriptableObject.CreateInstance<T>();
            asset.name = name;
            var data = new SerializedObject(asset);
            configure(data);
            data.ApplyModifiedPropertiesWithoutUndo();
            AssetDatabase.CreateAsset(asset, path);
            return asset;
        }

        internal static void Append(SerializedProperty list, UnityEngine.Object value)
        {
            for (int i = 0; i < list.arraySize; i++)
                if (list.GetArrayElementAtIndex(i).objectReferenceValue == value) return;
            int next = list.arraySize;
            list.arraySize++;
            list.GetArrayElementAtIndex(next).objectReferenceValue = value;
        }
    }
}
