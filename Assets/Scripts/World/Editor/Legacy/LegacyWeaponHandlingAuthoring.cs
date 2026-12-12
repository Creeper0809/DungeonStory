using System;
using System.Collections.Generic;
using System.IO;
using DungeonStory.World.Content;
using UnityEditor;
using UnityEngine;

namespace DungeonStory.World.Editor.Legacy
{
    public static class LegacyWeaponHandlingAuthoring
    {
        private const string Folder = "Assets/Settings/World";

        [MenuItem("DungeonStory/World/Legacy/Migrate Weapon Handling")]
        public static void Migrate()
        {
            string[] changed = Apply();
            if (Apply().Length != 0)
                throw new InvalidOperationException("Weapon handling migration changed assets on reapplication.");
            Debug.Log("Weapon handling materialized; reapplication unchanged. Updated: " + string.Join(", ", changed));
        }

        public static string[] Apply()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling || EditorApplication.isUpdating)
                throw new InvalidOperationException("Weapon handling migration requires an idle Editor in Edit mode.");
            if (!AssetDatabase.IsValidFolder(Folder))
                throw new InvalidOperationException("Missing original weapon content folder: " + Folder);
            var paths = new SortedSet<string>(StringComparer.Ordinal);
            foreach (string guid in AssetDatabase.FindAssets("t:WeaponSpecSO", new[] { Folder }))
                paths.Add(AssetDatabase.GUIDToAssetPath(guid));
            if (paths.Count == 0) throw new InvalidOperationException("No weapon specifications found in " + Folder);

            var prepared = new List<(WeaponSpecSO asset, string path, string before, string values)>();
            foreach (string path in paths)
            {
                var asset = AssetDatabase.LoadMainAssetAtPath(path) as WeaponSpecSO;
                if (!asset) throw new InvalidOperationException("Unexpected weapon migration asset type: " + path);
                if (EditorUtility.IsDirty(asset))
                    throw new InvalidOperationException("Save or revert pending asset edits before weapon handling migration: " + path);
                asset.CompileWeapon();
                string before = File.ReadAllText(path);
                if (!before.StartsWith("%YAML", StringComparison.Ordinal))
                    throw new InvalidOperationException("Weapon handling migration requires text-serialized weapon assets: " + path);
                if (!HasSerializedField(before, "minimumWeaponHoldSeconds") || !HasSerializedField(before, "weaponSwitchAdvantage"))
                    prepared.Add((asset, path, before, EditorJsonUtility.ToJson(asset)));
            }

            var changed = new List<string>();
            foreach (var row in prepared)
            {
                // Persist initialized defaults without resetting either authored value or any relationship.
                EditorUtility.SetDirty(row.asset);
                AssetDatabase.SaveAssetIfDirty(row.asset);
                if (!string.Equals(row.values, EditorJsonUtility.ToJson(row.asset), StringComparison.Ordinal))
                    throw new InvalidOperationException("Weapon handling migration changed authored values or relationships: " + row.path);
                string after = File.ReadAllText(row.path);
                if (!HasSerializedField(after, "minimumWeaponHoldSeconds") || !HasSerializedField(after, "weaponSwitchAdvantage"))
                    throw new InvalidOperationException("Weapon handling fields were not serialized: " + row.path);
                if (!string.Equals(row.before, after, StringComparison.Ordinal)) changed.Add(row.path);
            }
            return changed.ToArray();
        }

        internal static void WriteOriginalWeaponHandling(SerializedObject data)
        {
            Field(data, "minimumWeaponHoldSeconds").floatValue = 1.5f;
            Field(data, "weaponSwitchAdvantage").floatValue = .25f;
        }

        private static bool HasSerializedField(string source, string field) => source.Contains("\n  " + field + ":", StringComparison.Ordinal);

        private static SerializedProperty Field(SerializedObject data, string name) => data.FindProperty(name)
            ?? throw new InvalidOperationException("Missing weapon handling field: " + data.targetObject.name + "." + name);
    }
}
