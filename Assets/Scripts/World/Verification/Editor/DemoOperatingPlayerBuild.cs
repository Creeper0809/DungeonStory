using System;
using System.IO;
using DungeonStory.World.Presentation;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace DungeonStory.World.Editor
{
    internal static class DemoOperatingPlayerBuild
    {
        internal static string PrepareScene()
        {
            const string path = "Assets/Scenes/QA/DemoOperational.unity";
            Directory.CreateDirectory("Assets/Scenes/QA");
            var scene = EditorSceneManager.OpenScene("Assets/Scenes/Demo.unity", OpenSceneMode.Single);
            var runner = new GameObject("Demo operating verification").AddComponent<DemoOperatingPlayer>();
            var serialized = new SerializedObject(runner);
            serialized.FindProperty("scenario").objectReferenceValue = AssetDatabase.LoadAssetAtPath<DemoScenarioSO>("Assets/Settings/World/Demo/DemoScenario.asset");
            serialized.ApplyModifiedPropertiesWithoutUndo();
            if (!EditorSceneManager.SaveScene(scene, path, true)) throw new InvalidOperationException("Cannot save QA copy of Demo scene.");
            return path;
        }
    }
}
