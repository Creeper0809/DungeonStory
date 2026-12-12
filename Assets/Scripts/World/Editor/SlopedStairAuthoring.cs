using DungeonStory.World.Content;
using UnityEditor;
using UnityEngine;
using UnityEngine.Tilemaps;

namespace DungeonStory.World.Editor
{
    internal static class SlopedStairAuthoring
    {
        internal static void Install()
        {
            const string path = "Assets/Art/Environment/SlopedStairs/slope-right.png";
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            var importer = (TextureImporter)AssetImporter.GetAtPath(path);
            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Single;
            importer.spritePixelsPerUnit = 64;
            importer.filterMode = FilterMode.Point;
            importer.mipmapEnabled = false;
            importer.textureCompression = TextureImporterCompression.Uncompressed;
            importer.alphaIsTransparency = true;
            importer.SaveAndReimport();
            const string tilePath = "Assets/Art/Environment/SlopedStairs/SlopedStair.asset";
            var tile = AssetDatabase.LoadAssetAtPath<Tile>(tilePath);
            if (!tile) { tile = ScriptableObject.CreateInstance<Tile>(); AssetDatabase.CreateAsset(tile, tilePath); }
            tile.sprite = AssetDatabase.LoadAssetAtPath<Sprite>(path);
            tile.colliderType = Tile.ColliderType.None;
            EditorUtility.SetDirty(tile);
            foreach (var guid in AssetDatabase.FindAssets("t:WorldSiteArtSO"))
            {
                var art = AssetDatabase.LoadAssetAtPath<WorldSiteArtSO>(AssetDatabase.GUIDToAssetPath(guid));
                using var edit = new SerializedObject(art);
                var slot = edit.FindProperty("slopedStair");
                if (slot.objectReferenceValue) continue;
                slot.objectReferenceValue = tile;
                edit.ApplyModifiedPropertiesWithoutUndo();
            }
            AssetDatabase.SaveAssets();
        }
    }
}
