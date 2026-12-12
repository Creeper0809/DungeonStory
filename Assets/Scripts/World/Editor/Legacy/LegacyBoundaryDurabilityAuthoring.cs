using System;
using System.Collections.Generic;
using System.IO;
using DungeonStory.World.Content;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DungeonStory.World.Editor.Legacy
{
    public static class LegacyBoundaryDurabilityAuthoring
    {
        private const string Root = "Assets/Settings/World";

        [MenuItem("DungeonStory/World/Legacy/Migrate Boundary Durability")]
        public static void Migrate()
        {
            string[] changed = Apply();
            if (Apply().Length != 0)
                throw new InvalidOperationException("Boundary durability migration changed assets on reapplication.");
            Debug.Log("Boundary durability materialized; reapplication unchanged. Updated: " + string.Join(", ", changed));
        }

        public static string[] Apply()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling || EditorApplication.isUpdating)
                throw new InvalidOperationException("Boundary durability migration requires an idle Editor in Edit mode.");
            if (!AssetDatabase.IsValidFolder(Root)) throw new InvalidOperationException("Missing world content folder: " + Root);
            var catalogs = new SortedSet<string>(StringComparer.Ordinal);
            foreach (string guid in AssetDatabase.FindAssets("t:WorldContentCatalogSO", new[] { Root }))
                catalogs.Add(AssetDatabase.GUIDToAssetPath(guid));
            if (catalogs.Count == 0) throw new InvalidOperationException("No world catalogs found in " + Root);
            var prepared = new Dictionary<BoundaryConstructionSO, (string path, string before, string values)>();
            var boundaries = new HashSet<BoundaryConstructionSO>();
            foreach (string path in catalogs)
            {
                var catalog = AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>(path);
                RequireClean(catalog);
                using var data = new SerializedObject(catalog);
                var entries = Field(data, "boundaryConstruction");
                for (int i = 0; i < entries.arraySize; i++)
                {
                    var boundary = entries.GetArrayElementAtIndex(i).objectReferenceValue as BoundaryConstructionSO;
                    RequireClean(boundary);
                    using var definition = new SerializedObject(boundary);
                    RequireClean(Field(definition, "physics").objectReferenceValue as BoundaryPhysicsSO);
                    var stages = Field(definition, "stages");
                    for (int stage = 0; stage < stages.arraySize; stage++)
                        RequireClean(stages.GetArrayElementAtIndex(stage).objectReferenceValue as ConstructionStageSO);
                    boundary.Compile(item => Registered(item, Field(data, "items"), value => value.Id),
                        skill => Registered(skill, Field(data, "constructionSkills"), value => value.Id));
                    if (!boundaries.Add(boundary)) continue;
                    string assetPath = AssetDatabase.GetAssetPath(boundary);
                    string before = File.ReadAllText(assetPath);
                    if (!before.StartsWith("%YAML", StringComparison.Ordinal))
                        throw new InvalidOperationException("Boundary durability migration requires text-serialized assets: " + assetPath);
                    if (HasHitPoints(before)) continue;
                    if (Field(definition, "hitPoints").doubleValue != 100)
                        throw new InvalidOperationException("Missing serialized boundary durability did not initialize to 100: " + assetPath);
                    prepared.Add(boundary, (assetPath, before, EditorJsonUtility.ToJson(boundary)));
                }
            }
            if (boundaries.Count == 0) throw new InvalidOperationException("No registered boundary construction definitions found.");

            var changed = new SortedSet<string>(StringComparer.Ordinal);
            foreach (var entry in prepared)
            {
                EditorUtility.SetDirty(entry.Key);
                AssetDatabase.SaveAssetIfDirty(entry.Key);
                if (!string.Equals(entry.Value.values, EditorJsonUtility.ToJson(entry.Key), StringComparison.Ordinal))
                    throw new InvalidOperationException("Boundary durability migration changed authored values or relationships: " + entry.Value.path);
                string after = File.ReadAllText(entry.Value.path);
                if (!HasHitPoints(after)) throw new InvalidOperationException("Boundary hit points were not serialized: " + entry.Value.path);
                if (!string.Equals(entry.Value.before, after, StringComparison.Ordinal)) changed.Add(entry.Value.path);
            }
            var result = new string[changed.Count];
            changed.CopyTo(result);
            return result;
        }

        private static bool HasHitPoints(string source) => source.Contains("\n  hitPoints:", StringComparison.Ordinal);

        private static string Registered<T>(T asset, SerializedProperty entries, Func<T, string> identity) where T : Object
        {
            RequireClean(asset);
            for (int i = 0; i < entries.arraySize; i++)
                if (entries.GetArrayElementAtIndex(i).objectReferenceValue == asset) return identity(asset);
            throw new InvalidOperationException("Unregistered boundary construction relationship: " + AssetDatabase.GetAssetPath(asset)
                + " in " + AssetDatabase.GetAssetPath(entries.serializedObject.targetObject));
        }

        private static void RequireClean(Object asset)
        {
            if (!asset || !EditorUtility.IsPersistent(asset)) throw new InvalidOperationException("Missing persistent boundary durability migration input.");
            if (EditorUtility.IsDirty(asset))
                throw new InvalidOperationException("Save or revert pending asset edits before boundary durability migration: " + AssetDatabase.GetAssetPath(asset));
        }

        private static SerializedProperty Field(SerializedObject data, string name) => data.FindProperty(name)
            ?? throw new InvalidOperationException("Missing boundary durability migration field: " + data.targetObject.name + "." + name);
    }
}
