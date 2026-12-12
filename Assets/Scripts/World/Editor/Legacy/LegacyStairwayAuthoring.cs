using System;
using System.Collections.Generic;
using System.IO;
using DungeonStory.World.Authoring;
using DungeonStory.World.Content;
using DungeonStory.World.Spatial;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DungeonStory.World.Editor.Legacy
{
    public static class LegacyStairwayAuthoring
    {
        private const string Root = "Assets/Settings/World";
        private const string Folder = Root + "/Stairways";

        [MenuItem("DungeonStory/World/Legacy/Migrate Selected Grid Stairways")]
        public static void MigrateSelected()
        {
            var definitions = Selection.GetFiltered<GridDefinitionSO>(SelectionMode.Assets);
            string[] changed = Apply(definitions);
            if (Apply(definitions).Length != 0)
                throw new InvalidOperationException("Stairway migration changed assets on reapplication.");
            Debug.Log("Selected grid stairways connected; reapplication unchanged. Updated: " + string.Join(", ", changed));
        }

        public static string[] Apply(params GridDefinitionSO[] definitions)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling || EditorApplication.isUpdating)
                throw new InvalidOperationException("Stairway migration requires an idle Editor in Edit mode.");
            if (definitions == null || definitions.Length == 0)
                throw new ArgumentException("Select or explicitly supply at least one GridDefinitionSO.", nameof(definitions));
            var targets = new List<GridDefinitionSO>();
            var seen = new HashSet<GridDefinitionSO>();
            foreach (var definition in definitions)
            {
                RequireClean(definition);
                if (!seen.Add(definition)) throw new ArgumentException("Duplicate grid migration input: " + definition.name);
                string path = AssetDatabase.GetAssetPath(definition);
                string source = File.ReadAllText(path);
                if (!source.StartsWith("%YAML", StringComparison.Ordinal))
                    throw new InvalidOperationException("Stairway migration requires text-serialized assets: " + path);
                using var data = new SerializedObject(definition);
                var entries = Field(data, "stairways");
                var identities = new HashSet<string>(StringComparer.Ordinal);
                for (int i = 0; i < entries.arraySize; i++)
                {
                    var stairway = entries.GetArrayElementAtIndex(i).objectReferenceValue as StairwaySO;
                    RequireClean(stairway);
                    Validate(stairway);
                    if (!identities.Add(stairway.Id))
                        throw new InvalidOperationException("Duplicate stairway identity in " + path + ": " + stairway.Id);
                }
                if (source.Contains("\n  stairways:", StringComparison.Ordinal)) continue;
                if (entries.arraySize != 0)
                    throw new InvalidOperationException("Unserialized stairway list contains authored references: " + path);
                targets.Add(definition);
            }
            if (targets.Count == 0) return Array.Empty<string>();
            if (!AssetDatabase.IsValidFolder(Root)) throw new InvalidOperationException("Missing world content folder: " + Root);
            if (!AssetDatabase.IsValidFolder(Folder) && (File.Exists(Folder) || Directory.Exists(Folder)
                || File.Exists(Folder + ".meta") || AssetDatabase.LoadMainAssetAtPath(Folder)))
                throw new InvalidOperationException("Stairway output folder conflicts with an asset: " + Folder);

            var defaults = new List<(StairwaySO asset, string path, bool created)>();
            try
            {
                Prepare("stairs", "계단", 3, defaults);
                Prepare("ladder", "사다리", 1, defaults);
                var identities = new HashSet<string>(StringComparer.Ordinal);
                foreach (var row in defaults)
                    if (!identities.Add(row.asset.Id)) throw new InvalidOperationException("Duplicate shared stairway identity: " + row.asset.Id);

                // All selected definitions, relationships and outputs have passed preflight.
                var changed = new SortedSet<string>(StringComparer.Ordinal);
                if (!AssetDatabase.IsValidFolder(Folder)) AssetDatabase.CreateFolder(Root, "Stairways");
                foreach (var row in defaults)
                    if (row.created)
                    {
                        AssetDatabase.CreateAsset(row.asset, row.path);
                        AssetDatabase.SaveAssetIfDirty(row.asset);
                        changed.Add(row.path);
                    }
                foreach (var definition in targets)
                {
                    using var data = new SerializedObject(definition);
                    var entries = Field(data, "stairways");
                    entries.arraySize = defaults.Count;
                    for (int i = 0; i < defaults.Count; i++)
                        entries.GetArrayElementAtIndex(i).objectReferenceValue = defaults[i].asset;
                    data.ApplyModifiedPropertiesWithoutUndo();
                    AssetDatabase.SaveAssetIfDirty(definition);
                    changed.Add(AssetDatabase.GetAssetPath(definition));
                }
                var result = new string[changed.Count]; changed.CopyTo(result); return result;
            }
            finally
            {
                foreach (var row in defaults)
                    if (row.created && row.asset && !EditorUtility.IsPersistent(row.asset)) Object.DestroyImmediate(row.asset);
            }
        }

        private static void Prepare(string key, string label, int width, List<(StairwaySO asset, string path, bool created)> defaults)
        {
            string path = Folder + "/" + key + ".asset";
            string id = "stairway:" + key;
            var existing = AssetDatabase.LoadMainAssetAtPath(path);
            var stairway = existing as StairwaySO;
            if (existing)
            {
                RequireClean(stairway);
                Validate(stairway);
                var link = stairway.CreateLink("stairway-migration", new CellCoord(0, 0), new CellCoord(0, 1));
                if (stairway.Id != id || stairway.DisplayName != label || link.OpeningWidth != width || link.Cost != 800 || !link.Bidirectional)
                    throw new InvalidOperationException("Shared stairway defaults conflict with authored values: " + path);
            }
            else
            {
                if (File.Exists(path) || Directory.Exists(path) || File.Exists(path + ".meta"))
                    throw new InvalidOperationException("Unregistered stairway output already exists: " + path);
                stairway = ScriptableObject.CreateInstance<StairwaySO>();
                defaults.Add((stairway, path, true));
                stairway.name = key;
                using var data = new SerializedObject(stairway);
                Field(data, "id").stringValue = id;
                Field(data, "displayName").stringValue = label;
                Field(data, "openingWidth").intValue = width;
                Field(data, "cost").intValue = 800;
                Field(data, "bidirectional").boolValue = true;
                data.ApplyModifiedPropertiesWithoutUndo();
                Validate(stairway);
                return;
            }
            defaults.Add((stairway, path, false));
        }

        private static void Validate(StairwaySO stairway) =>
            stairway.CreateLink("stairway-migration", new CellCoord(0, 0), new CellCoord(0, 1));

        private static void RequireClean(Object asset)
        {
            if (!asset || !EditorUtility.IsPersistent(asset))
                throw new InvalidOperationException("Missing persistent stairway migration input.");
            if (EditorUtility.IsDirty(asset))
                throw new InvalidOperationException("Save or revert pending edits before stairway migration: " + AssetDatabase.GetAssetPath(asset));
        }

        private static SerializedProperty Field(SerializedObject data, string name) => data.FindProperty(name)
            ?? throw new InvalidOperationException("Missing stairway migration field: " + data.targetObject.name + "." + name);
    }
}
