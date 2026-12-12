using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DungeonStory.World.Editor.Legacy
{
    public static class LegacyWeatherEventAuthoring
    {
        private const string Root = "Assets/Settings/World";
        private const string Folder = Root + "/WeatherEvents/Legacy";

        public static string[] Apply(params WeatherProfileSO[] profiles)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling || EditorApplication.isUpdating)
                throw new InvalidOperationException("Weather migration requires an idle Editor in Edit mode.");
            if (profiles == null || profiles.Length == 0) throw new ArgumentException("Explicit weather profiles are required.", nameof(profiles));
            if (!AssetDatabase.IsValidFolder(Root)) throw new InvalidOperationException("Missing world content folder: " + Root);
            var prepared = new Dictionary<string, WeatherEventSO>(StringComparer.Ordinal);
            var created = new HashSet<WeatherEventSO>();
            var plans = new List<(WeatherProfileSO profile, WeatherEventSO clear, WeatherEventSO rain, WeatherEventSO snow)>();
            var seen = new HashSet<Object>();
            var checkedGraph = new HashSet<Object>();
            try
            {
                foreach (var profile in profiles)
                {
                    RequireClean(profile);
                    string path = AssetDatabase.GetAssetPath(profile);
                    if (!path.StartsWith(Root + "/", StringComparison.Ordinal) || !seen.Add(profile))
                        throw new ArgumentException("Duplicate or non-world weather profile: " + path, nameof(profiles));
                    CheckGraph(profile, checkedGraph);
                    using var data = new SerializedObject(profile);
                    var clearReference = Field(data, "clearWeather");
                    var choices = Field(data, "choices");
                    bool missing = !clearReference.objectReferenceValue && choices.arraySize == 0;
                    if (!missing)
                    {
                        profile.Compile(0); // Explicit authored choices are validated and preserved.
                        continue;
                    }
                    float light = Field(data, "overcastLightMultiplier").floatValue;
                    // Validate the original schedule before constructing candidate relationships.
                    _ = new WeatherDefinition(0, Field(data, "cycleMinutes").intValue,
                        Field(data, "minimumPrecipitationMinutes").intValue, Field(data, "maximumPrecipitationMinutes").intValue,
                        Field(data, "transitionMinutes").intValue, Field(data, "precipitationProbability").floatValue,
                        Field(data, "minimumIntensity").floatValue, Field(data, "maximumIntensity").floatValue,
                        light, Field(data, "snowTemperature").floatValue);
                    string key = BitConverter.SingleToInt32Bits(light).ToString("x8", CultureInfo.InvariantCulture);
                    var clear = Prepare("Clear", "weather:clear", "맑음", WeatherKind.Clear, 1);
                    var rain = Prepare("Rain-" + key, "weather:legacy-rain-" + key, "비", WeatherKind.Rain, light);
                    var snow = Prepare("Snow-" + key, "weather:legacy-snow-" + key, "눈", WeatherKind.Snow, light);
                    var candidate = Object.Instantiate(profile);
                    try { Connect(candidate, clear, rain, snow); candidate.Compile(0); }
                    finally { Object.DestroyImmediate(candidate); }
                    plans.Add((profile, clear, rain, snow));
                }

                var changed = new SortedSet<string>(StringComparer.Ordinal);
                if (created.Count != 0)
                {
                    EnsureFolder(Root + "/WeatherEvents");
                    EnsureFolder(Folder);
                    foreach (var entry in prepared)
                    {
                        if (!created.Contains(entry.Value)) continue;
                        AssetDatabase.CreateAsset(entry.Value, entry.Key);
                        AssetDatabase.SaveAssetIfDirty(entry.Value);
                        changed.Add(entry.Key);
                    }
                }
                foreach (var plan in plans)
                {
                    Connect(plan.profile, plan.clear, plan.rain, plan.snow);
                    AssetDatabase.SaveAssetIfDirty(plan.profile);
                    changed.Add(AssetDatabase.GetAssetPath(plan.profile));
                }
                var result = new string[changed.Count]; changed.CopyTo(result); return result;
            }
            finally
            {
                foreach (var asset in created) if (asset && !EditorUtility.IsPersistent(asset)) Object.DestroyImmediate(asset);
            }

            WeatherEventSO Prepare(string fileName, string id, string label, WeatherKind kind, float light)
            {
                string path = Folder + "/" + fileName + ".asset";
                if (prepared.TryGetValue(path, out var cached)) return cached;
                PreflightFolder(Root + "/WeatherEvents"); PreflightFolder(Folder);
                var existing = AssetDatabase.LoadMainAssetAtPath(path);
                WeatherEventSO asset;
                if (existing)
                {
                    asset = existing as WeatherEventSO;
                    RequireClean(asset);
                    var value = asset.Compile();
                    if (value.Id != id || value.DisplayName != label || value.Kind != kind || value.LightMultiplier != light ||
                        value.TemperatureOffset != 0 || value.FogOpacity != 0 || value.WindMultiplier != 1 ||
                        !value.FogColor.Equals(new Color32(255, 255, 255, 255)) || value.OutdoorGases.Count != 0)
                        throw new InvalidOperationException("Conflicting shared legacy weather definition: " + path);
                }
                else
                {
                    if (File.Exists(path) || File.Exists(path + ".meta")) throw new InvalidOperationException("Unregistered weather output exists: " + path);
                    asset = ScriptableObject.CreateInstance<WeatherEventSO>();
                    created.Add(asset); asset.name = fileName;
                    using var edit = new SerializedObject(asset);
                    Field(edit, "id").stringValue = id; Field(edit, "displayName").stringValue = label;
                    Field(edit, "kind").intValue = (int)kind; Field(edit, "lightMultiplier").floatValue = light;
                    Field(edit, "temperatureOffset").floatValue = 0; Field(edit, "fogOpacity").floatValue = 0;
                    Field(edit, "fogColor").colorValue = Color.white; Field(edit, "windMultiplier").floatValue = 1;
                    Field(edit, "outdoorGases").arraySize = 0;
                    edit.ApplyModifiedPropertiesWithoutUndo(); asset.Compile();
                }
                prepared.Add(path, asset); return asset;
            }
        }

        private static void Connect(WeatherProfileSO profile, WeatherEventSO clear, WeatherEventSO rain, WeatherEventSO snow)
        {
            using var edit = new SerializedObject(profile);
            Field(edit, "clearWeather").objectReferenceValue = clear;
            var choices = Field(edit, "choices"); choices.arraySize = 1;
            var choice = choices.GetArrayElementAtIndex(0);
            choice.FindPropertyRelative("warmWeather").objectReferenceValue = rain;
            choice.FindPropertyRelative("coldWeather").objectReferenceValue = snow;
            choice.FindPropertyRelative("weight").doubleValue = 1;
            edit.ApplyModifiedPropertiesWithoutUndo();
        }
        private static void CheckGraph(Object asset, HashSet<Object> checkedGraph)
        {
            if (!checkedGraph.Add(asset)) return;
            RequireClean(asset);
            using var data = new SerializedObject(asset);
            var property = data.GetIterator();
            while (property.Next(true))
            {
                if (property.propertyType != SerializedPropertyType.ObjectReference || property.propertyPath == "m_Script") continue;
                var target = property.objectReferenceValue;
                if (target) CheckGraph(target, checkedGraph);
                else if (property.objectReferenceInstanceIDValue != 0)
                    throw new InvalidOperationException("Broken weather reference on " + AssetDatabase.GetAssetPath(asset) + ": " + property.propertyPath);
            }
        }
        private static void RequireClean(Object asset)
        {
            if (!asset || !EditorUtility.IsPersistent(asset)) throw new InvalidOperationException("Missing persistent weather migration input.");
            if (EditorUtility.IsDirty(asset)) throw new InvalidOperationException("Save or revert pending weather edits: " + AssetDatabase.GetAssetPath(asset));
        }
        private static void PreflightFolder(string path)
        {
            if (!AssetDatabase.IsValidFolder(path) && (Directory.Exists(path) || File.Exists(path) || File.Exists(path + ".meta") || AssetDatabase.LoadMainAssetAtPath(path)))
                throw new InvalidOperationException("Weather output folder conflicts with an existing asset: " + path);
        }
        private static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            string parent = path.Substring(0, path.LastIndexOf('/'));
            if (string.IsNullOrEmpty(AssetDatabase.CreateFolder(parent, path.Substring(parent.Length + 1))))
                throw new InvalidOperationException("Could not create weather output folder: " + path);
        }
        private static SerializedProperty Field(SerializedObject data, string name) => data.FindProperty(name)
            ?? throw new InvalidOperationException("Missing weather migration field: " + data.targetObject.name + "." + name);
    }
}
