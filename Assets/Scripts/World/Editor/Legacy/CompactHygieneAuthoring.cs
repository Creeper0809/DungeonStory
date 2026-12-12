using System;
using System.Collections.Generic;
using System.IO;
using DungeonStory.World.Content;
using UnityEditor;
using UnityEngine;

namespace DungeonStory.World.Editor
{
    // Explicit content correction. Logical occupancy and visible pipe height are separate data.
    internal static class CompactHygieneAuthoring
    {
        private const string Art = "Assets/Art/Environment/CompactHygiene/";
        private static readonly string[] Paths = {
            "Assets/Settings/World/SandboxContent/Washbasin.asset",
            "Assets/Settings/World/SandboxContent/Toilet.asset",
            "Assets/Settings/World/Hygiene/Shower.asset" };
        private static readonly string[] Keys = { "washbasin", "toilet", "shower" };
        private static readonly int[] Heights = { 64, 64, 128 };

        [MenuItem("DungeonStory/Art/Apply Compact Hygiene")]
        internal static void Apply()
        {
            var definitions = new FacilityBlueprintSO[Keys.Length];
            for (int i = 0; i < Keys.Length; i++)
            {
                definitions[i] = AssetDatabase.LoadAssetAtPath<FacilityBlueprintSO>(Paths[i]);
                if (!definitions[i] || definitions[i].Id != Keys[i] || !File.Exists(Art + Keys[i] + ".png"))
                    throw new InvalidDataException("Missing compact hygiene input: " + Paths[i]);
                if (EditorUtility.IsDirty(definitions[i])) throw new InvalidOperationException("Save before correcting: " + Paths[i]);
            }
            var catalogs = new List<ScriptableObject>();
            var matches = new int[Keys.Length];
            foreach (string guid in AssetDatabase.FindAssets("t:FacilityArtCatalogSO"))
            {
                var catalog = AssetDatabase.LoadMainAssetAtPath(AssetDatabase.GUIDToAssetPath(guid)) as ScriptableObject;
                if (!catalog) continue;
                using var data = new SerializedObject(catalog);
                var entries = data.FindProperty("entries");
                bool used = false;
                for (int row = 0; row < entries.arraySize; row++)
                {
                    int index = Array.IndexOf(definitions, entries.GetArrayElementAtIndex(row).FindPropertyRelative("definition").objectReferenceValue as FacilityBlueprintSO);
                    if (index < 0) continue;
                    matches[index]++; used = true;
                }
                if (!used) continue;
                if (EditorUtility.IsDirty(catalog)) throw new InvalidOperationException("Save before correcting: " + catalog.name);
                catalogs.Add(catalog);
            }
            for (int i = 0; i < matches.Length; i++)
                if (matches[i] == 0) throw new InvalidDataException("No artwork entry for " + Keys[i]);

            var sprites = new Sprite[Keys.Length];
            for (int i = 0; i < Keys.Length; i++)
                sprites[i] = NativePixelAtlasImporter.Import(Art + Keys[i] + ".png", 64,
                    new[] { new SpriteMetaData { name = Keys[i], rect = new Rect(0, 0, 64, Heights[i]),
                        alignment = (int)SpriteAlignment.BottomCenter, pivot = new Vector2(.5f, 0) } })[Keys[i]];

            foreach (var definition in definitions)
            {
                using var data = new SerializedObject(definition);
                var cells = data.FindProperty("cells"); cells.arraySize = 1;
                cells.GetArrayElementAtIndex(0).vector2IntValue = Vector2Int.zero;
                data.ApplyModifiedPropertiesWithoutUndo();
            }
            foreach (var catalog in catalogs)
            {
                using var data = new SerializedObject(catalog);
                var entries = data.FindProperty("entries");
                for (int row = 0; row < entries.arraySize; row++)
                {
                    var entry = entries.GetArrayElementAtIndex(row);
                    int index = Array.IndexOf(definitions, entry.FindPropertyRelative("definition").objectReferenceValue as FacilityBlueprintSO);
                    if (index < 0) continue;
                    entry.FindPropertyRelative("body").objectReferenceValue = sprites[index];
                    foreach (string field in new[] { "contents", "activity", "foreground", "occupiedForeground" })
                        entry.FindPropertyRelative(field).objectReferenceValue = null;
                    entry.FindPropertyRelative("activitySource").enumValueIndex = 0;
                    entry.FindPropertyRelative("pixelsPerCell").floatValue = 64;
                    entry.FindPropertyRelative("floorPixel").vector2Value = new Vector2(32, 0);
                    entry.FindPropertyRelative("mountOffset").vector2Value = Vector2.zero;
                    entry.FindPropertyRelative("contactShadowSize").vector2Value = new Vector2(.75f, .1f);
                    entry.FindPropertyRelative("constructionWidth").floatValue = .9f;
                    entry.FindPropertyRelative("constructionHeight").floatValue = Heights[index] / 64f;
                    entry.FindPropertyRelative("detailWidth").floatValue = .7f;
                }
                data.ApplyModifiedPropertiesWithoutUndo();
            }
            AssetDatabase.SaveAssets();
            Debug.Log("COMPACT_HYGIENE=PASS three 1x1 definitions; native64 art; shower visual height2; original services/inputs preserved.");
        }
    }
}
