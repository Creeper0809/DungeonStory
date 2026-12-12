using System;
using System.Collections.Generic;
using System.IO;
using DungeonStory.World.Content;
using DungeonStory.World.Spatial;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DungeonStory.World.Editor.Legacy
{
    public static class LegacyServiceDoorAuthoring
    {
        private const string ServiceDoorId = "boundary:service-door";

        [MenuItem("DungeonStory/World/Legacy/Add Service Doors")]
        public static void Install()
        {
            string[] changed = Apply();
            if (Apply().Length != 0)
                throw new InvalidOperationException("Service door authoring changed assets on reapplication.");
            Debug.Log("Service doors authored; reapplication unchanged. Updated: " + string.Join(", ", changed)
                + ". Publish new identities with DungeonStory/Content/Append New Published Identities.");
        }

        public static string[] Apply()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling || EditorApplication.isUpdating)
                throw new InvalidOperationException("Service door authoring requires an idle Editor in Edit mode.");
            var prepared = new List<(WorldContentCatalogSO catalog, BoundaryConstructionSO definition, string path)>();
            try
            {
                // Discover the actual catalog type, without depending on catalog filenames.
                foreach (string root in new[] { "Assets/Settings/World/Demo", "Assets/Settings/World/SandboxContent" })
                {
                    if (!AssetDatabase.IsValidFolder(root))
                        throw new InvalidOperationException("Missing original content folder: " + root);
                    string[] guids = AssetDatabase.FindAssets("t:WorldContentCatalogSO", new[] { root });
                    if (guids.Length == 0) throw new InvalidOperationException("Missing world catalog in " + root);
                    Array.Sort(guids, StringComparer.Ordinal);
                    foreach (string guid in guids)
                    {
                        string path = AssetDatabase.GUIDToAssetPath(guid);
                        var catalog = AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>(path);
                        RequireClean(catalog);
                        using var data = new SerializedObject(catalog);
                        var entries = Field(data, "boundaryConstruction");
                        BoundaryConstructionSO original = null, existing = null;
                        var identities = new HashSet<string>(StringComparer.Ordinal);
                        for (int i = 0; i < entries.arraySize; i++)
                        {
                            var boundary = entries.GetArrayElementAtIndex(i).objectReferenceValue as BoundaryConstructionSO;
                            RequireClean(boundary);
                            using var row = new SerializedObject(boundary);
                            string id = Field(row, "id").stringValue;
                            if (string.IsNullOrWhiteSpace(id) || !identities.Add(id))
                                throw new InvalidOperationException("Missing or duplicate boundary identity in " + path + ": " + id);
                            if (id == ServiceDoorId) existing = boundary;
                            else if (Field(row, "kind").intValue == (int)BoundaryKind.ClosedDoor
                                && !Field(row, "connectsServices").boolValue)
                            {
                                if (original) throw new InvalidOperationException("Ambiguous original closed door in " + path);
                                original = boundary;
                            }
                        }
                        if (!original) throw new InvalidOperationException("Missing original closed door in " + path);
                        ValidateDefinition(original, data);
                        if (existing)
                        {
                            ValidateServiceDoor(existing, original);
                            ValidateDefinition(existing, data);
                            continue;
                        }
                        string target = Path.GetDirectoryName(AssetDatabase.GetAssetPath(original)).Replace('\\', '/') + "/service-door.asset";
                        if (AssetDatabase.LoadMainAssetAtPath(target) || File.Exists(target) || File.Exists(target + ".meta"))
                            throw new InvalidOperationException("Unregistered service door path already exists: " + target);
                        if (prepared.Exists(row => row.path == target))
                            throw new InvalidOperationException("Catalogs require the same service door output path: " + target);
                        var clone = Object.Instantiate(original);
                        prepared.Add((catalog, clone, target));
                        clone.name = "service-door";
                        using var edit = new SerializedObject(clone);
                        Field(edit, "id").stringValue = ServiceDoorId;
                        Field(edit, "displayName").stringValue = "중문";
                        Field(edit, "connectsServices").boolValue = true;
                        edit.ApplyModifiedPropertiesWithoutUndo();
                        ValidateServiceDoor(clone, original);
                        ValidateDefinition(clone, data);
                    }
                }

                // Every catalog, source relationship and output path has passed preflight.
                var changed = new SortedSet<string>(StringComparer.Ordinal);
                foreach (var row in prepared)
                {
                    AssetDatabase.CreateAsset(row.definition, row.path);
                    using var edit = new SerializedObject(row.catalog);
                    var entries = Field(edit, "boundaryConstruction");
                    entries.GetArrayElementAtIndex(entries.arraySize++).objectReferenceValue = row.definition;
                    edit.ApplyModifiedPropertiesWithoutUndo();
                    AssetDatabase.SaveAssetIfDirty(row.definition);
                    AssetDatabase.SaveAssetIfDirty(row.catalog);
                    changed.Add(row.path);
                    changed.Add(AssetDatabase.GetAssetPath(row.catalog));
                }
                var result = new string[changed.Count];
                changed.CopyTo(result);
                return result;
            }
            finally
            {
                foreach (var row in prepared)
                    if (row.definition && !EditorUtility.IsPersistent(row.definition)) Object.DestroyImmediate(row.definition);
            }
        }

        private static void ValidateDefinition(BoundaryConstructionSO definition, SerializedObject catalog)
        {
            using var data = new SerializedObject(definition);
            var stages = Field(data, "stages");
            for (int i = 0; i < stages.arraySize; i++)
                RequireClean(stages.GetArrayElementAtIndex(i).objectReferenceValue as ConstructionStageSO);
            definition.Compile(item => RequireRegistered(item, Field(catalog, "items"), value => value.Id),
                skill => RequireRegistered(skill, Field(catalog, "constructionSkills"), value => value.Id));
        }

        private static string RequireRegistered<T>(T asset, SerializedProperty entries, Func<T, string> identity) where T : Object
        {
            RequireClean(asset);
            for (int i = 0; i < entries.arraySize; i++)
                if (entries.GetArrayElementAtIndex(i).objectReferenceValue == asset) return identity(asset);
            throw new InvalidOperationException("Unregistered construction relationship: " + AssetDatabase.GetAssetPath(asset)
                + " in " + AssetDatabase.GetAssetPath(entries.serializedObject.targetObject));
        }

        private static void ValidateServiceDoor(BoundaryConstructionSO definition, BoundaryConstructionSO original)
        {
            using var door = new SerializedObject(definition);
            using var source = new SerializedObject(original);
            if (Field(door, "id").stringValue != ServiceDoorId || Field(door, "displayName").stringValue != "중문"
                || Field(door, "kind").intValue != (int)BoundaryKind.ClosedDoor || !Field(door, "connectsServices").boolValue)
                throw new InvalidOperationException("Existing service door has conflicting values: " + definition.name);
            var actual = Field(door, "stages");
            var expected = Field(source, "stages");
            if (actual.arraySize != expected.arraySize)
                throw new InvalidOperationException("Service door must preserve the original construction stages: " + definition.name);
            for (int i = 0; i < actual.arraySize; i++)
                if (actual.GetArrayElementAtIndex(i).objectReferenceValue != expected.GetArrayElementAtIndex(i).objectReferenceValue)
                    throw new InvalidOperationException("Service door must reference the original construction stage: " + definition.name);
        }

        private static void RequireClean(Object asset)
        {
            if (!asset) throw new InvalidOperationException("Missing service door authoring input.");
            if (EditorUtility.IsDirty(asset))
                throw new InvalidOperationException("Save or revert pending asset edits before service door authoring: " + AssetDatabase.GetAssetPath(asset));
        }

        private static SerializedProperty Field(SerializedObject data, string name) => data.FindProperty(name)
            ?? throw new InvalidOperationException("Missing service door authoring field: " + data.targetObject.name + "." + name);
    }
}
