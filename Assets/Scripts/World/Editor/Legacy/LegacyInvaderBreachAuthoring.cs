using System;
using System.Collections.Generic;
using System.IO;
using DungeonStory.World.Content;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DungeonStory.World.Editor.Legacy
{
    public static class LegacyInvaderBreachAuthoring
    {
        private const string Root = "Assets/Settings/World";
        private const string Folder = Root + "/InvaderBreach";
        private const string StandardPath = Folder + "/Standard.asset";

        [MenuItem("DungeonStory/World/Legacy/Migrate Invader Breach")]
        public static void Migrate()
        {
            string[] changed = Apply();
            if (Apply().Length != 0)
                throw new InvalidOperationException("Invader breach migration changed assets on reapplication.");
            Debug.Log("Invader breach connected; reapplication unchanged. Updated: " + string.Join(", ", changed));
        }

        public static string[] Apply()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling || EditorApplication.isUpdating)
                throw new InvalidOperationException("Invader breach migration requires an idle Editor in Edit mode.");
            if (!AssetDatabase.IsValidFolder(Root)) throw new InvalidOperationException("Missing world content folder: " + Root);
            var catalogs = new SortedSet<string>(StringComparer.Ordinal);
            foreach (string guid in AssetDatabase.FindAssets("t:WorldContentCatalogSO", new[] { Root }))
                catalogs.Add(AssetDatabase.GUIDToAssetPath(guid));
            if (catalogs.Count == 0) throw new InvalidOperationException("No world catalogs found in " + Root);

            InvaderBreachSO standard = null;
            bool createStandard = false;
            var registered = new HashSet<InvaderBlueprintSO>();
            var prepared = new Dictionary<InvaderBlueprintSO, string>();
            try
            {
                foreach (string path in catalogs)
                {
                    var catalog = AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>(path);
                    RequireClean(catalog);
                    using var data = new SerializedObject(catalog);
                    var entries = Field(data, "invaders");
                    var identities = new HashSet<string>(StringComparer.Ordinal);
                    for (int i = 0; i < entries.arraySize; i++)
                    {
                        var invader = entries.GetArrayElementAtIndex(i).objectReferenceValue as InvaderBlueprintSO;
                        RequireClean(invader);
                        if (!identities.Add(invader.Id)) throw new InvalidOperationException("Repeated invader identity in " + path + ": " + invader.Id);
                        registered.Add(invader);
                        using var original = new SerializedObject(invader);
                        RequireClean(Field(original, "movement").objectReferenceValue as InvaderMovementSO);
                        RequireOptionalClean(Field(original, "durability"));
                        RequireOptionalClean(Field(original, "humanTraining"));
                        var reference = Field(original, "breach");
                        var breach = reference.objectReferenceValue as InvaderBreachSO;
                        bool missing = !breach;
                        if (missing && reference.objectReferenceInstanceIDValue != 0)
                            throw new InvalidOperationException("Missing referenced invader breach on " + AssetDatabase.GetAssetPath(invader));
                        if (breach) RequireClean(breach);
                        else
                        {
                            if (!standard) standard = PrepareStandard(out createStandard);
                            breach = standard;
                            prepared[invader] = AssetDatabase.GetAssetPath(invader);
                        }
                        var candidate = missing ? Object.Instantiate(invader) : invader;
                        try
                        {
                            if (missing)
                            {
                                using var edit = new SerializedObject(candidate);
                                Field(edit, "breach").objectReferenceValue = breach;
                                edit.ApplyModifiedPropertiesWithoutUndo();
                            }
                            candidate.Compile(item =>
                            {
                                string id = Registered(item, Field(data, "items"), value => value.Id);
                                using var itemData = new SerializedObject(item);
                                if (Field(itemData, "handling").intValue != (int)WorldItemHandling.Individual)
                                    throw new InvalidOperationException("Invader equipment requires an individual item: " + AssetDatabase.GetAssetPath(item));
                                return id;
                            }, skill => Registered(skill, Field(data, "constructionSkills"), value => value.Id),
                                species => Registered(species, Field(data, "species"), value => value.Id));
                        }
                        finally { if (missing) Object.DestroyImmediate(candidate); }
                    }
                }
                if (registered.Count == 0) throw new InvalidOperationException("No registered invader definitions found.");

                var changed = new SortedSet<string>(StringComparer.Ordinal);
                if (createStandard)
                {
                    if (!AssetDatabase.IsValidFolder(Folder) && string.IsNullOrEmpty(AssetDatabase.CreateFolder(Root, "InvaderBreach")))
                        throw new InvalidOperationException("Could not create invader breach output folder: " + Folder);
                    AssetDatabase.CreateAsset(standard, StandardPath);
                    AssetDatabase.SaveAssetIfDirty(standard);
                    changed.Add(StandardPath);
                }
                foreach (var entry in prepared)
                {
                    using var edit = new SerializedObject(entry.Key);
                    Field(edit, "breach").objectReferenceValue = standard;
                    edit.ApplyModifiedPropertiesWithoutUndo();
                    AssetDatabase.SaveAssetIfDirty(entry.Key);
                    changed.Add(entry.Value);
                }
                var result = new string[changed.Count];
                changed.CopyTo(result);
                return result;
            }
            finally
            {
                if (createStandard && standard && !EditorUtility.IsPersistent(standard)) Object.DestroyImmediate(standard);
            }
        }

        private static InvaderBreachSO PrepareStandard(out bool created)
        {
            if (!AssetDatabase.IsValidFolder(Folder) && (File.Exists(Folder) || File.Exists(Folder + ".meta") || AssetDatabase.LoadMainAssetAtPath(Folder)))
                throw new InvalidOperationException("Invader breach output folder conflicts with an asset: " + Folder);
            var existing = AssetDatabase.LoadMainAssetAtPath(StandardPath);
            if (existing)
            {
                var standard = existing as InvaderBreachSO;
                RequireClean(standard);
                using var data = new SerializedObject(standard);
                if (!Field(data, "canBreakDoors").boolValue || !Field(data, "canBreakWalls").boolValue
                    || Field(data, "damagePerStrike").doubleValue != 10 || Field(data, "strikeSeconds").doubleValue != 1)
                    throw new InvalidOperationException("Shared default invader breach has conflicting values: " + StandardPath);
                created = false;
                return standard;
            }
            if (File.Exists(StandardPath) || File.Exists(StandardPath + ".meta"))
                throw new InvalidOperationException("Unregistered invader breach output exists: " + StandardPath);
            var result = ScriptableObject.CreateInstance<InvaderBreachSO>();
            try
            {
                result.name = "Standard";
                using var data = new SerializedObject(result);
                Field(data, "canBreakDoors").boolValue = true;
                Field(data, "canBreakWalls").boolValue = true;
                Field(data, "damagePerStrike").doubleValue = 10;
                Field(data, "strikeSeconds").doubleValue = 1;
                data.ApplyModifiedPropertiesWithoutUndo();
                created = true;
                return result;
            }
            catch { Object.DestroyImmediate(result); throw; }
        }

        private static string Registered<T>(T asset, SerializedProperty entries, Func<T, string> identity) where T : Object
        {
            RequireClean(asset);
            for (int i = 0; i < entries.arraySize; i++)
                if (entries.GetArrayElementAtIndex(i).objectReferenceValue == asset) return identity(asset);
            throw new InvalidOperationException("Unregistered invader relationship: " + AssetDatabase.GetAssetPath(asset)
                + " in " + AssetDatabase.GetAssetPath(entries.serializedObject.targetObject));
        }

        private static void RequireOptionalClean(SerializedProperty reference)
        {
            if (reference.objectReferenceValue) RequireClean(reference.objectReferenceValue);
            else if (reference.objectReferenceInstanceIDValue != 0)
                throw new InvalidOperationException("Missing optional invader relationship: " + reference.propertyPath);
        }

        private static void RequireClean(Object asset)
        {
            if (!asset || !EditorUtility.IsPersistent(asset)) throw new InvalidOperationException("Missing persistent invader breach migration input.");
            if (EditorUtility.IsDirty(asset))
                throw new InvalidOperationException("Save or revert pending asset edits before invader breach migration: " + AssetDatabase.GetAssetPath(asset));
        }

        private static SerializedProperty Field(SerializedObject data, string name) => data.FindProperty(name)
            ?? throw new InvalidOperationException("Missing invader breach migration field: " + data.targetObject.name + "." + name);
    }
}
