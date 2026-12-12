using System;
using System.Collections.Generic;
using System.IO;
using DungeonStory.World.Combat;
using DungeonStory.World.Content;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DungeonStory.World.Editor.Legacy
{
    // Materializes the original weapon parameters through Unity serialization only.
    public static class LegacyWeaponParameterAuthoring
    {
        private const string Folder = "Assets/Settings/World";

        [MenuItem("DungeonStory/World/Legacy/Migrate Weapon Parameters")]
        public static void Migrate()
        {
            string[] changed = Apply();
            string[] repeated = Apply();
            if (repeated.Length != 0)
                throw new InvalidOperationException("Weapon parameter migration changed assets on reapplication: " + string.Join(", ", repeated));
            Debug.Log("Weapon parameters materialized; reapplication unchanged. Updated: " + string.Join(", ", changed));
        }

        public static string[] Apply()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling || EditorApplication.isUpdating)
                throw new InvalidOperationException("Weapon parameter migration requires an idle Editor in Edit mode.");
            if (!AssetDatabase.IsValidFolder(Folder))
                throw new InvalidOperationException("Missing original weapon content folder: " + Folder);
            var paths = new SortedSet<string>(StringComparer.Ordinal);
            foreach (string filter in new[] { "t:WeaponSpecSO", "t:AmmunitionSpecSO" })
                foreach (string guid in AssetDatabase.FindAssets(filter, new[] { Folder }))
                    paths.Add(AssetDatabase.GUIDToAssetPath(guid));
            if (paths.Count == 0) throw new InvalidOperationException("No original weapon or ammunition assets found.");

            var prepared = new List<(Object asset, string path, string before, string values)>();
            foreach (string path in paths)
            {
                var asset = AssetDatabase.LoadMainAssetAtPath(path);
                if (EditorUtility.IsDirty(asset))
                    throw new InvalidOperationException("Save or revert your pending asset edits before weapon migration: " + path);
                // Newly added fields retain their authored values, including Inspector edits.
                // Older assets load the same defaults as a newly created specification.
                if (asset is WeaponSpecSO weapon) weapon.CompileWeapon();
                else if (asset is AmmunitionSpecSO ammunition) ammunition.Compile();
                else throw new InvalidOperationException("Unexpected weapon migration asset type: " + path);
                prepared.Add((asset, path, File.ReadAllText(path), EditorJsonUtility.ToJson(asset)));
            }

            var changed = new List<string>();
            foreach (var row in prepared)
            {
                // No property is reset: Unity persists missing fields from the initialized SO.
                EditorUtility.SetDirty(row.asset);
                AssetDatabase.SaveAssetIfDirty(row.asset);
                if (!string.Equals(row.values, EditorJsonUtility.ToJson(row.asset), StringComparison.Ordinal))
                    throw new InvalidOperationException("Weapon migration changed authored values or relationships: " + row.path);
                if (!string.Equals(row.before, File.ReadAllText(row.path), StringComparison.Ordinal)) changed.Add(row.path);
            }
            return changed.ToArray();
        }

        // The original-source generator writes the same former runtime constants explicitly.
        internal static void WriteOriginalWeaponParameters(SerializedObject data)
        {
            Field(data, "burstRounds").intValue = 3;
            Field(data, "additionalRoundDamage").doubleValue = .55;
            Field(data, "poweredMultiplier").doubleValue = 1.15;
            Field(data, "depletedMultiplier").doubleValue = .75;
            Field(data, "powerCost").doubleValue = 5;
            Field(data, "armorWearMultiplier").doubleValue = 1.75;
            Field(data, "suppressionMultiplier").doubleValue = 1.75;
            WriteRanges(Field(data, "shotgunDamage"), 1.2, 1.1, .65, .35);
        }

        internal static void WriteOriginalAmmunitionParameters(SerializedObject data)
        {
            Field(data, "constructDamage").doubleValue = 1.35;
            WriteRanges(Field(data, "scatterDamage"), 1.35, 1.25, .8, .45);
        }

        private static void WriteRanges(SerializedProperty field, double contact, double near, double medium, double far)
        {
            var values = new[] { contact, near, medium, far, far };
            var bands = new[] { WeaponRangeBand.Contact, WeaponRangeBand.Near, WeaponRangeBand.Medium, WeaponRangeBand.Long, WeaponRangeBand.OutOfRange };
            field.arraySize = bands.Length;
            for (int i = 0; i < bands.Length; i++)
            {
                var row = field.GetArrayElementAtIndex(i);
                row.FindPropertyRelative("band").intValue = (int)bands[i];
                row.FindPropertyRelative("multiplier").doubleValue = values[i];
            }
        }

        private static SerializedProperty Field(SerializedObject data, string name) => data.FindProperty(name)
            ?? throw new InvalidOperationException("Missing weapon parameter field: " + data.targetObject.name + "." + name);
    }
}
