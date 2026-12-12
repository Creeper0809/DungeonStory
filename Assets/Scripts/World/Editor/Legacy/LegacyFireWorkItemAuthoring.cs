using System;
using System.Collections.Generic;
using DungeonStory.World.Content;
using DungeonStory.World.Fire.Work;
using UnityEditor;
using UnityEngine;

namespace DungeonStory.World.Editor.Legacy
{
    public static class LegacyFireWorkItemAuthoring
    {
        private const string Root = "Assets/Settings/World/";
        [MenuItem("DungeonStory/World/Legacy/Migrate Fire Work Items")]
        public static void Migrate() => Debug.Log("Fire work items updated: " + string.Join(", ", Apply()));
        public static string[] Apply()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling || EditorApplication.isUpdating)
                throw new InvalidOperationException("Fire work migration requires an idle Editor.");
            var response = Require<FireResponseWorkSO>(Root + "SandboxContent/Fire/Fire response work.asset", "5953cabf0b6d6394abe29bb7fbb51121");
            var water = Require<WorldItemSO>(Root + "SandboxContent/Water.asset", "dd414c7aca8756644aea6394ab4ecdc6");
            if (water.Id != "water") throw new InvalidOperationException("Original fire supply identity changed.");
            using var edit = new SerializedObject(response);
            var legacy = Field(edit, "water").objectReferenceValue;
            var allowed = Field(edit, "allowedItems");
            if (legacy && legacy != water) throw new InvalidOperationException("Original fire supply reference changed.");
            if (legacy && allowed.arraySize != 0 && (allowed.arraySize != 1 || allowed.GetArrayElementAtIndex(0).objectReferenceValue != water))
                throw new InvalidOperationException("Authored fire supplies conflict with legacy input.");
            var proposed = new List<WorldItemSO>();
            if (legacy && allowed.arraySize == 0) proposed.Add(water);
            else for (int i = 0; i < allowed.arraySize; i++) proposed.Add(allowed.GetArrayElementAtIndex(i).objectReferenceValue as WorldItemSO);
            foreach (var source in new[]
            {
                (path: Root + "Demo/DemoCatalog.asset", guid: "290e54813741ac142a86ce74a16259fa"),
                (path: Root + "SandboxContent/WorldCatalog.asset", guid: "f9de6b6d6e9ab8842b5e2c2261a9869a")
            })
            {
                var catalog = Require<WorldContentCatalogSO>(source.path, source.guid);
                using var data = new SerializedObject(catalog);
                if (Field(data, "fireResponse").objectReferenceValue != response)
                    throw new InvalidOperationException("Original catalog fire response reference changed: " + catalog.name);
                var registered = new Dictionary<string, WorldItemSO>(StringComparer.Ordinal);
                var items = Field(data, "items");
                for (int i = 0; i < items.arraySize; i++)
                {
                    var item = items.GetArrayElementAtIndex(i).objectReferenceValue as WorldItemSO;
                    if (!item || !registered.TryAdd(item.Id, item)) throw new InvalidOperationException("Invalid catalog item identity: " + catalog.name);
                }
                var keys = new List<string>();
                foreach (var item in proposed)
                {
                    if (!item || !registered.TryGetValue(item.Id, out var actual) || actual != item)
                        throw new InvalidOperationException("Unregistered fire supply on " + catalog.name);
                    keys.Add(item.Id);
                }
                _ = new FireWorkDefinition(keys, Field(edit, "carryUnits").intValue, Field(edit, "burstSeconds").floatValue);
            }
            if (!legacy) return Array.Empty<string>();
            allowed.arraySize = proposed.Count;
            for (int i = 0; i < proposed.Count; i++) allowed.GetArrayElementAtIndex(i).objectReferenceValue = proposed[i];
            Field(edit, "water").objectReferenceValue = null;
            if (!edit.ApplyModifiedPropertiesWithoutUndo()) return Array.Empty<string>();
            EditorUtility.SetDirty(response); AssetDatabase.SaveAssetIfDirty(response);
            return new[] { AssetDatabase.GetAssetPath(response) };
        }
        private static T Require<T>(string path, string guid) where T : UnityEngine.Object =>
            AssetDatabase.AssetPathToGUID(path) == guid && AssetDatabase.LoadAssetAtPath<T>(path) is T asset ? asset :
            throw new InvalidOperationException("Original fire content changed: " + path);
        private static SerializedProperty Field(SerializedObject data, string name) => data.FindProperty(name)
            ?? throw new InvalidOperationException("Missing fire authoring field: " + name);
    }
}
