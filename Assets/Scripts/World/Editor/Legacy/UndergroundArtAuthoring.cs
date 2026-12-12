using System;
using System.IO;
using System.Linq;
using DungeonStory.World.Content;
using UnityEditor;
using UnityEngine;
using UnityEngine.Tilemaps;

namespace DungeonStory.World.Editor
{
    internal static class UndergroundArtAuthoring
    {
        private const string Root = "Assets/Art/Environment/Underground/";
        private const string Settings = "Assets/Settings/World/Demo/UndergroundHarvest/";
        [Serializable] private sealed class Manifest { public Slice[] sprites; }
        [Serializable] private sealed class Slice { public string name; public int x, y, width, height; }

        [MenuItem("DungeonStory/Art/Install Underground Artwork")]
        public static void Install()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Import cave artwork outside Play.");
            UndergroundContentAuthoring.Install();
            var manifest = JsonUtility.FromJson<Manifest>(File.ReadAllText(Root + "underground.json"));
            string path = Root + "underground.png";
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            var importer = (TextureImporter)AssetImporter.GetAtPath(path);
            importer.textureType = TextureImporterType.Sprite; importer.spriteImportMode = SpriteImportMode.Multiple;
            importer.spritePixelsPerUnit = 64; importer.filterMode = FilterMode.Point; importer.mipmapEnabled = false;
            importer.textureCompression = TextureImporterCompression.Uncompressed; importer.npotScale = TextureImporterNPOTScale.None;
            importer.alphaIsTransparency = false; importer.wrapMode = TextureWrapMode.Clamp; importer.sRGBTexture = true;
            importer.maxTextureSize = 1024;
            var settings = new TextureImporterSettings(); importer.ReadTextureSettings(settings);
            settings.spriteMeshType = SpriteMeshType.FullRect; importer.SetTextureSettings(settings);
#pragma warning disable 618
            importer.spritesheet = manifest.sprites.Select(s => new SpriteMetaData { name = s.name,
                rect = new Rect(s.x, s.y, s.width, s.height), alignment = (int)SpriteAlignment.BottomCenter,
                pivot = new Vector2(.5f, 0) }).ToArray();
#pragma warning restore 618
            importer.SaveAndReimport();
            var sprites = AssetDatabase.LoadAllAssetsAtPath(path).OfType<Sprite>().ToDictionary(s => s.name);
            var profile = AssetDatabase.LoadAssetAtPath<UndergroundSceneryProfileSO>(Settings + "Underground scenery.asset");
            using var edit = new SerializedObject(profile);
            SetSprites("dryMoss", "moss-0", "moss-1", "shelf-fungus");
            SetSprites("wetMoss", "wet-moss-0", "wet-moss-1");
            SetSprites("gravel", "crag-0", "crag-1", "crag-2");
            SetSprites("ceiling", "stalactite-0", "stalactite-1", "stalactite-2", "root-0", "root-1");
            SetTiles("walls", "wall", 8); SetTiles("floors", "floor", 4);
            edit.FindProperty("wallColumns").intValue = 4;
            edit.FindProperty("pixelsPerCell").floatValue = 64;
            edit.FindProperty("dryMossDensity").floatValue = .32f;
            edit.FindProperty("wetMossDensity").floatValue = .5f;
            edit.FindProperty("gravelDensity").floatValue = .42f;
            edit.FindProperty("ceilingDensity").floatValue = .48f;
            foreach (string field in new[] { "dryTint", "wetTint", "rockTint" }) edit.FindProperty(field).colorValue = Color.white;
            edit.ApplyModifiedPropertiesWithoutUndo(); EditorUtility.SetDirty(profile);
            AssetDatabase.SaveAssets();
            Debug.Log("UNDERGROUND_ART=PASS sprites=" + sprites.Count + " native64, authored wall/floor and batched cave decorations");

            void SetSprites(string field, params string[] names)
            {
                var values = edit.FindProperty(field); values.arraySize = names.Length;
                for (int i = 0; i < names.Length; i++) values.GetArrayElementAtIndex(i).objectReferenceValue = sprites[names[i]];
            }
            void SetTiles(string field, string prefix, int count)
            {
                var values = edit.FindProperty(field); values.arraySize = count;
                for (int i = 0; i < count; i++)
                {
                    string tilePath = Settings + "Cave " + prefix + " " + i + ".asset";
                    var tile = AssetDatabase.LoadAssetAtPath<Tile>(tilePath);
                    if (!tile) { tile = ScriptableObject.CreateInstance<Tile>(); AssetDatabase.CreateAsset(tile, tilePath); }
                    tile.sprite = sprites[prefix + "-" + i]; tile.colliderType = Tile.ColliderType.None;
                    tile.flags = TileFlags.None; EditorUtility.SetDirty(tile);
                    values.GetArrayElementAtIndex(i).objectReferenceValue = tile;
                }
            }
        }
    }
}
