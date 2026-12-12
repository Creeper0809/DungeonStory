using System;
using System.Collections.Generic;
using DungeonStory.World.Presentation;
using UnityEditor;
using UnityEngine;

namespace DungeonStory.World.Editor.Legacy
{
    public static class LegacyCharacterVisualAuthoring
    {
        private static readonly (string path, string guid, int layers)[] styles =
        {
            ("CharacterAppearance/beastfolk_female_legacy128 style.asset", "b712eb15f2f702f4d828fcee603826f4", 3),
            ("CharacterAppearance/beastfolk_male_legacy128 style.asset", "fe4e38c6083a16d49b3664d3942cdae9", 3),
            ("CharacterAppearance/human_female_legacy128 style.asset", "2a4b49e2094390c41a8f81ca6bda2069", 3),
            ("CharacterAppearance/human_male_legacy128 style.asset", "1b5507432e34f2e449cd185b26f6b8ab", 3),
            ("Slime/Style slime_adult-female.asset", "4f305bdc4f5db9847945c272c8a070ca", 2),
            ("Slime/Style slime_adult-male.asset", "52c52edc55a1d0749ab22abee1cf8cec", 2),
            ("Slime/Style slime_young-female.asset", "1d4e0b3d724b2ed4893d70ec675eaf28", 1),
            ("Slime/Style slime_young-male.asset", "dc0a7c2b3ca9fc54b8325069902f90f9", 1)
        };
        [MenuItem("DungeonStory/World/Legacy/Migrate Character Visual Metadata")]
        public static void Migrate() => Debug.Log("Character visual metadata updated: " + string.Join(", ", Apply()));

        public static string[] Apply()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Leave Play mode before visual metadata migration.");
            var plans = new List<(CharacterVisualStyleSO style, CharacterVisualMetadataAuthoring.Plan plan)>();
            foreach (var expected in styles)
            {
                string path = "Assets/Settings/World/" + expected.path;
                var style = AssetDatabase.LoadAssetAtPath<CharacterVisualStyleSO>(path);
                if (!style || AssetDatabase.AssetPathToGUID(path) != expected.guid)
                    throw new InvalidOperationException("Original visual style identity changed: " + path);
                using var data = new SerializedObject(style);
                if (data.FindProperty("body").arraySize != expected.layers)
                    throw new InvalidOperationException("Original body layers were edited; migrate explicitly: " + path);
                plans.Add((style, CharacterVisualMetadataAuthoring.Prepare(data)));
            }
            var changed = new List<string>();
            foreach (var row in plans)
            {
                using var data = new SerializedObject(row.style);
                row.plan.Commit(data, changed);
                if (data.ApplyModifiedPropertiesWithoutUndo())
                {
                    EditorUtility.SetDirty(row.style); AssetDatabase.SaveAssetIfDirty(row.style);
                    changed.Add(AssetDatabase.GetAssetPath(row.style));
                }
            }
            var unique = new SortedSet<string>(changed, StringComparer.Ordinal);
            var result = new string[unique.Count]; unique.CopyTo(result); return result;
        }
    }
}
