using System;
using System.Collections.Generic;
using DungeonStory.World.Content;
using DungeonStory.World.Residents;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DungeonStory.World.Editor.Legacy
{
    public static class LegacyBreakdownFollowupAuthoring
    {
        private const string Folder = "Assets/Settings/World";

        [MenuItem("DungeonStory/World/Legacy/Migrate Breakdown Followups")]
        public static void Migrate()
        {
            string[] changed = Apply();
            if (Apply().Length != 0)
                throw new InvalidOperationException("Breakdown followup migration changed assets on reapplication.");
            Debug.Log("Breakdown followups migrated; reapplication unchanged. Updated: " + string.Join(", ", changed));
        }

        public static string[] Apply()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling || EditorApplication.isUpdating)
                throw new InvalidOperationException("Breakdown followup migration requires an idle Editor in Edit mode.");
            if (!AssetDatabase.IsValidFolder(Folder))
                throw new InvalidOperationException("Missing original breakdown content folder: " + Folder);
            var paths = new SortedSet<string>(StringComparer.Ordinal);
            foreach (string guid in AssetDatabase.FindAssets("t:ResidentDistressSO", new[] { Folder }))
                paths.Add(AssetDatabase.GUIDToAssetPath(guid));
            if (paths.Count == 0) throw new InvalidOperationException("No sustained need definitions found in " + Folder);

            var prepared = new Dictionary<ResidentBreakdownSO, ResidentBreakdownSO>();
            foreach (string path in paths)
            {
                foreach (Object asset in AssetDatabase.LoadAllAssetsAtPath(path))
                {
                    if (!(asset is ResidentDistressSO distress)) continue;
                    RequireClean(distress);
                    using var data = new SerializedObject(distress);
                    var list = Field(data, "breakdowns");
                    var registered = new HashSet<ResidentBreakdownSO>();
                    for (int i = 0; i < list.arraySize; i++)
                    {
                        var episode = list.GetArrayElementAtIndex(i).objectReferenceValue as ResidentBreakdownSO;
                        RequireClean(episode);
                        if (!registered.Add(episode))
                            throw new InvalidOperationException("Repeated breakdown registration in " + path + ": " + AssetDatabase.GetAssetPath(episode));
                    }
                    foreach (var source in registered)
                    {
                        using var episode = new SerializedObject(source);
                        var reference = Field(episode, "followupDefinition");
                        var target = reference.objectReferenceValue as ResidentBreakdownSO;
                        int legacy = Field(episode, "followup").intValue;
                        if (!target && reference.objectReferenceInstanceIDValue != 0)
                            throw new InvalidOperationException("Missing breakdown followup reference on " + AssetDatabase.GetAssetPath(source));
                        if (target && !registered.Contains(target))
                            throw new InvalidOperationException("Unregistered breakdown followup on " + AssetDatabase.GetAssetPath(source) + " in " + path);
                        if (!target && legacy != (int)ResidentBreakdownKind.None)
                        {
                            int matches = 0;
                            foreach (var candidate in registered)
                            {
                                using var candidateData = new SerializedObject(candidate);
                                if (Field(candidateData, "kind").intValue != legacy) continue;
                                target = candidate;
                                matches++;
                            }
                            if (matches != 1)
                                throw new InvalidOperationException("Legacy breakdown followup requires exactly one registered kind " + legacy
                                    + "; found " + matches + " for " + AssetDatabase.GetAssetPath(source) + " in " + path);
                        }
                        if (target && Field(episode, "kind").intValue != (int)ResidentBreakdownKind.ReliefPanic)
                            throw new InvalidOperationException("This breakdown does not execute a followup: " + AssetDatabase.GetAssetPath(source));
                        if (prepared.TryGetValue(source, out var previous) && previous != target)
                            throw new InvalidOperationException("Sustained need lists require different followups for " + AssetDatabase.GetAssetPath(source));
                        prepared[source] = target;
                    }
                }
            }

            // All lists and shared sources pass preflight before any persistent asset changes.
            var changed = new SortedSet<string>(StringComparer.Ordinal);
            foreach (var row in prepared)
            {
                using var edit = new SerializedObject(row.Key);
                var reference = Field(edit, "followupDefinition");
                var legacy = Field(edit, "followup");
                if (reference.objectReferenceValue == row.Value && legacy.intValue == (int)ResidentBreakdownKind.None) continue;
                reference.objectReferenceValue = row.Value;
                legacy.intValue = (int)ResidentBreakdownKind.None;
                edit.ApplyModifiedPropertiesWithoutUndo();
                AssetDatabase.SaveAssetIfDirty(row.Key);
                changed.Add(AssetDatabase.GetAssetPath(row.Key));
            }
            var result = new string[changed.Count];
            changed.CopyTo(result);
            return result;
        }

        private static void RequireClean(Object asset)
        {
            if (!asset || !EditorUtility.IsPersistent(asset))
                throw new InvalidOperationException("Missing persistent breakdown migration input.");
            if (EditorUtility.IsDirty(asset))
                throw new InvalidOperationException("Save or revert pending asset edits before breakdown migration: " + AssetDatabase.GetAssetPath(asset));
        }

        private static SerializedProperty Field(SerializedObject data, string name) => data.FindProperty(name)
            ?? throw new InvalidOperationException("Missing breakdown migration field: " + data.targetObject.name + "." + name);
    }
}
