using System;
using DungeonStory.World.Content;
using UnityEditor;
using UnityEngine;

namespace DungeonStory.World.Editor
{
    internal static class BackdropGroveAuthoring
    {
        [MenuItem("DungeonStory/Art/Soften Original Forest Skyline")]
        internal static void SoftenOriginalSkyline()
        {
            RestoreOriginalForest();
            foreach (string guid in AssetDatabase.FindAssets("t:WorldSiteArtSO"))
            {
                var art = AssetDatabase.LoadAssetAtPath<WorldSiteArtSO>(AssetDatabase.GUIDToAssetPath(guid));
                if (art.NativePixelsPerCell <= 0 || !art.BackdropTrees) continue;
                using var edit = new SerializedObject(art);
                var relief = edit.FindProperty("backdropCanopyRelief");
                if (relief.arraySize > 3) continue;
                int previous = relief.arraySize; relief.arraySize = 4;
                for (int i = previous; i < 4; i++) relief.GetArrayElementAtIndex(i).vector2Value = Vector2.zero;
                relief.GetArrayElementAtIndex(3).vector2Value = new Vector2(3, 14);
                edit.ApplyModifiedPropertiesWithoutUndo();
            }
            AssetDatabase.SaveAssets();
        }

        [MenuItem("DungeonStory/Art/Restore Original Background Forest")]
        internal static void RestoreOriginalForest()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Restore forest outside Play.");
            foreach (string guid in AssetDatabase.FindAssets("t:WorldSiteArtSO"))
            {
                var art = AssetDatabase.LoadAssetAtPath<WorldSiteArtSO>(AssetDatabase.GUIDToAssetPath(guid));
                using var edit = new SerializedObject(art);
                var layers = edit.FindProperty("backdropScattering");
                for (int i = layers.arraySize - 1; i >= 0; i--)
                {
                    var entry = layers.GetArrayElementAtIndex(i);
                    if (entry.FindPropertyRelative("layer").intValue != 3) continue;
                    var sprites = entry.FindPropertyRelative("sprites");
                    bool generated = sprites.arraySize == 6;
                    for (int j = 0; j < sprites.arraySize && generated; j++)
                        generated = AssetDatabase.GetAssetPath(sprites.GetArrayElementAtIndex(j).objectReferenceValue)
                            == $"Assets/Art/Environment/ForestDetails/Groves/grove-{j+1}.png";
                    if (generated) layers.DeleteArrayElementAtIndex(i);
                }
                edit.ApplyModifiedPropertiesWithoutUndo();
            }
            AssetDatabase.SaveAssets();
        }

        [MenuItem("DungeonStory/Art/Connect Varied Background Groves")]
        internal static void Install()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Connect grove art outside Play.");
            var sprites = new Sprite[6];
            for (int i = 0; i < sprites.Length; i++)
            {
                string path = $"Assets/Art/Environment/ForestDetails/Groves/grove-{i+1}.png";
                AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
                var importer = (TextureImporter)AssetImporter.GetAtPath(path);
                importer.textureType = TextureImporterType.Sprite; importer.spriteImportMode = SpriteImportMode.Single;
                importer.spritePixelsPerUnit = 64; importer.filterMode = FilterMode.Point; importer.mipmapEnabled = false;
                importer.textureCompression = TextureImporterCompression.Uncompressed; importer.npotScale = TextureImporterNPOTScale.None;
                importer.alphaIsTransparency = false; importer.wrapMode = TextureWrapMode.Clamp;
                var settings = new TextureImporterSettings(); importer.ReadTextureSettings(settings);
                settings.spriteMeshType = SpriteMeshType.FullRect; settings.spriteAlignment = (int)SpriteAlignment.BottomCenter;
                importer.SetTextureSettings(settings); importer.SaveAndReimport();
                sprites[i] = AssetDatabase.LoadAssetAtPath<Sprite>(path);
                if (!sprites[i]) throw new InvalidOperationException("Missing grove artwork: " + path);
            }
            foreach (string guid in AssetDatabase.FindAssets("t:WorldSiteArtSO"))
            {
                var art = AssetDatabase.LoadAssetAtPath<WorldSiteArtSO>(AssetDatabase.GUIDToAssetPath(guid));
                if (art.NativePixelsPerCell <= 0 || !art.BackdropTrees) continue;
                using var edit = new SerializedObject(art);
                var layers = edit.FindProperty("backdropScattering");
                if (layers.arraySize != 0) continue;
                layers.arraySize = 1;
                var entry = layers.GetArrayElementAtIndex(0);
                entry.FindPropertyRelative("layer").intValue = 3;
                entry.FindPropertyRelative("spacingCells").floatValue = 5;
                entry.FindPropertyRelative("density").floatValue = .95f;
                entry.FindPropertyRelative("heightVariationCells").floatValue = 2.5f;
                var images = entry.FindPropertyRelative("sprites"); images.arraySize = sprites.Length;
                for (int i = 0; i < sprites.Length; i++) images.GetArrayElementAtIndex(i).objectReferenceValue = sprites[i];
                edit.ApplyModifiedPropertiesWithoutUndo();
            }
            AssetDatabase.SaveAssets();
        }
    }
}
