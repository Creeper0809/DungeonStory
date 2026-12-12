using System;
using System.Collections.Generic;
using DungeonStory.World.Authoring;
using DungeonStory.World.Environment;
using DungeonStory.World.Presentation;
using UnityEditor;
using UnityEngine;

namespace DungeonStory.World.Editor
{
    public static class ScenarioLaunchSettingsAuthoring
    {
        private const string SettingsPath = "Assets/Settings/World/SandboxSettings.asset";

        [MenuItem("DungeonStory/World/Apply Scenario Launch Settings")]
        public static void Install()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Leave Play mode before authoring launch settings.");
            var scenario = Require<DemoScenarioSO>("Assets/Settings/World/Demo/DemoScenario.asset");
            var demo = Require<GridDefinitionSO>("Assets/Settings/World/Demo/DemoGrid.asset");
            var sandbox = Require<GridDefinitionSO>("Assets/Settings/World/GridSandbox.asset");
            var settings = AssetDatabase.LoadAssetAtPath<SandboxSettingsSO>(SettingsPath);
            if (!settings)
            {
                settings = ScriptableObject.CreateInstance<SandboxSettingsSO>();
                AssetDatabase.CreateAsset(settings, SettingsPath);
            }
            var updated = new List<string>(Apply(scenario, demo, settings));
            updated.AddRange(Apply(null, sandbox, settings));
            AssetDatabase.SaveAssets();
            Debug.Log("Scenario launch settings updated: " + string.Join(", ", updated));
        }

        public static string[] Apply(DemoScenarioSO scenario, GridDefinitionSO grid, SandboxSettingsSO settings)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || !grid || !settings)
                throw new InvalidOperationException("Launch authoring requires a grid, settings and Edit mode.");
            var updated = new List<string>();
            using (var edit = new SerializedObject(grid))
            {
                var reference = edit.FindProperty("sandboxSettings");
                if (reference.objectReferenceValue && reference.objectReferenceValue != settings)
                    throw new InvalidOperationException("Grid already references different sandbox settings: " + grid.name);
            }
            using (var edit = new SerializedObject(settings))
            {
                Fill(edit, "saveDirectory", "GridSandbox");
                Fill(edit, "saveFileName", "world.grid.gz");
                var presets = edit.FindProperty("sourcePresets");
                if (presets.arraySize == 0)
                {
                    var tools = new[] { "heater", "cooler", "smoke", "toxic", "vent", "lamp" };
                    var channels = new[] { EnvironmentChannels.Temperature, EnvironmentChannels.Temperature,
                        EnvironmentChannels.Smoke, EnvironmentChannels.ToxicGas, EnvironmentChannels.Ventilation, EnvironmentChannels.Light };
                    var rates = new[] { 3f, -3f, 12f, 12f, 12f, 100f };
                    presets.arraySize = tools.Length;
                    for (int i = 0; i < tools.Length; i++)
                    {
                        var preset = presets.GetArrayElementAtIndex(i);
                        preset.FindPropertyRelative("tool").stringValue = tools[i];
                        preset.FindPropertyRelative("channel").stringValue = channels[i];
                        preset.FindPropertyRelative("rate").floatValue = rates[i];
                    }
                }
                Apply(edit, settings, updated);
            }
            using (var edit = new SerializedObject(grid))
            {
                edit.FindProperty("sandboxSettings").objectReferenceValue = settings;
                Apply(edit, grid, updated);
            }
            if (scenario)
            {
                using var edit = new SerializedObject(scenario);
                Fill(edit, "titleScene", "DemoTitle");
                Fill(edit, "gameScene", "Demo");
                Fill(edit, "saveDirectory", "Demo");
                Fill(edit, "saveFileName", "world.grid.gz");
                Apply(edit, scenario, updated);
            }
            return updated.ToArray();
        }

        private static void Fill(SerializedObject edit, string field, string value)
        {
            var property = edit.FindProperty(field) ?? throw new InvalidOperationException("Missing launch field: " + field);
            if (string.IsNullOrWhiteSpace(property.stringValue)) property.stringValue = value;
        }
        private static void Apply(SerializedObject edit, UnityEngine.Object target, List<string> updated)
        {
            if (!edit.ApplyModifiedPropertiesWithoutUndo()) return;
            EditorUtility.SetDirty(target);
            updated.Add(AssetDatabase.GetAssetPath(target));
        }
        private static T Require<T>(string path) where T : UnityEngine.Object => AssetDatabase.LoadAssetAtPath<T>(path)
            ? AssetDatabase.LoadAssetAtPath<T>(path) : throw new InvalidOperationException("Missing launch asset: " + path);
    }
}
