using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace DungeonStory.World.Editor
{
    // Import completed artwork without inventing species anatomy or unfitted equipment.
    // These prefabs are art assets; the gameplay appearance catalog remains authoritative.
    internal static class AuthoredCharacterRevisionImporter
    {
        private const string Root = "Assets/Art/Characters/AuthoredRevisions/";
        [Serializable] private sealed class Manifest { public int schemaVersion, pixelsPerUnit; public Entry[] entries; public TextureEntry[] textures; }
        [Serializable] private sealed class TextureEntry { public string path; public bool isData; }
        [Serializable] private sealed class Entry
        {
            public string id, label, previewPath, sourcePath;
            public int canvasWidth, canvasHeight;
            public float pivotX, pivotY;
            public Layer[] layers;
        }
        [Serializable] private sealed class Layer
        {
            public string name, path;
            public bool visible, normalBlend, parentCompositionSupported;
            public int order, opacity, celOpacity;
        }

        [MenuItem("DungeonStory/Art/Import Authored Character Revisions")]
        public static void Import()
        {
            var manifest = JsonUtility.FromJson<Manifest>(File.ReadAllText(Root + "manifest.json"));
            if (manifest.schemaVersion != 1 || manifest.pixelsPerUnit != 128 || manifest.entries == null || manifest.entries.Length == 0)
                throw new InvalidDataException("Unsupported authored character revision manifest.");
            var ids = new HashSet<string>(StringComparer.Ordinal);
            // Validate the whole selection before changing Unity import settings or prefabs.
            foreach (var entry in manifest.entries)
            {
                if (string.IsNullOrWhiteSpace(entry.id) || entry.id.IndexOfAny(new[] {'/', '\\', ':'}) >= 0 ||
                    !ids.Add(entry.id) || entry.layers == null || entry.layers.Length == 0 ||
                    entry.canvasWidth <= 0 || entry.canvasHeight <= 0 ||
                    !float.IsFinite(entry.pivotX) || !float.IsFinite(entry.pivotY) ||
                    entry.pivotX < 0 || entry.pivotX > 1 || entry.pivotY < 0 || entry.pivotY > 1)
                    throw new InvalidDataException("Invalid character entry: " + entry.id);
                RequirePath(entry.previewPath); RequirePath(entry.sourcePath);
                foreach (var layer in entry.layers)
                {
                    RequirePath(layer.path);
                    if (layer.visible && (!layer.normalBlend || !layer.parentCompositionSupported) ||
                        layer.opacity < 0 || layer.opacity > 255 || layer.celOpacity < 0 || layer.celOpacity > 255)
                        throw new InvalidDataException("Unsupported layer composition: " + entry.id + "/" + layer.name);
                }
            }
            if (manifest.textures == null) throw new InvalidDataException("Missing character texture import roles.");
            foreach (var texture in manifest.textures) RequirePath(texture.path);
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            var spritePaths = new HashSet<string>(StringComparer.Ordinal);
            foreach (var entry in manifest.entries)
            {
                var pivot = new Vector2(entry.pivotX, entry.pivotY);
                ImportSprite(entry.previewPath, entry, pivot);
                spritePaths.Add(entry.previewPath);
                foreach (var layer in entry.layers)
                {
                    ImportSprite(layer.path, entry, pivot);
                    spritePaths.Add(layer.path);
                }
            }
            // Preserve indexed masks and LUTs, including byte values and transparent texels.
            foreach (var texture in manifest.textures)
            {
                if (spritePaths.Contains(texture.path)) continue;
                ConfigureTexture(RequirePath(texture.path), !texture.isData, false, Vector2.zero);
            }
            if (!AssetDatabase.IsValidFolder(Root + "Prefabs")) AssetDatabase.CreateFolder(Root.TrimEnd('/'), "Prefabs");
            foreach (var entry in manifest.entries)
            {
                var root = new GameObject(entry.label);
                try
                {
                    root.AddComponent<SortingGroup>();
                    root.transform.localScale = Vector3.one * 2; // Existing character display scale; source PPU remains 128.
                    foreach (var layer in entry.layers)
                    {
                        var child = new GameObject(layer.name);
                        child.transform.SetParent(root.transform, false);
                        var renderer = child.AddComponent<SpriteRenderer>();
                        renderer.sprite = AssetDatabase.LoadAssetAtPath<Sprite>(RequirePath(layer.path));
                        renderer.sortingOrder = layer.order;
                        renderer.color = new Color(1, 1, 1, layer.opacity * layer.celOpacity / (255f * 255f));
                        child.SetActive(layer.visible);
                    }
                    PrefabUtility.SaveAsPrefabAsset(root, Root + "Prefabs/" + entry.id + ".prefab", out bool saved);
                    if (!saved) throw new IOException("Cannot save character art prefab " + entry.id);
                }
                finally { UnityEngine.Object.DestroyImmediate(root); }
            }
            AssetDatabase.SaveAssets();
            foreach (var texture in manifest.textures)
            {
                var importer = (TextureImporter)AssetImporter.GetAtPath(RequirePath(texture.path));
                if (importer.sRGBTexture == texture.isData || importer.mipmapEnabled ||
                    importer.filterMode != FilterMode.Point || importer.textureCompression != TextureImporterCompression.Uncompressed)
                    throw new InvalidDataException("Invalid colour/data texture settings: " + texture.path);
            }
            foreach (var entry in manifest.entries)
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(Root + "Prefabs/" + entry.id + ".prefab");
                var renderers = prefab.GetComponentsInChildren<SpriteRenderer>(true);
                if (renderers.Length != entry.layers.Length) throw new InvalidDataException("Missing character parts: " + entry.id);
                for (int i = 0; i < renderers.Length; i++)
                {
                    var sprite = renderers[i].sprite;
                    if (!sprite || sprite.pixelsPerUnit != 128 || sprite.rect.width != entry.canvasWidth || sprite.rect.height != entry.canvasHeight ||
                        sprite.texture.filterMode != FilterMode.Point || sprite.texture.mipmapCount != 1 ||
                        renderers[i].gameObject.activeSelf != entry.layers[i].visible ||
                        Vector2.Distance(sprite.pivot, new Vector2(entry.pivotX * entry.canvasWidth, entry.pivotY * entry.canvasHeight)) > .01f)
                        throw new InvalidDataException("Invalid imported sprite/pivot/visibility: " + entry.id);
                }
            }
            string result = "PASS authored character art import: " + manifest.entries.Length + " prefabs; PPU128, Point, native pivots, independent layers. Gameplay species/wardrobe bindings unchanged.";
            File.WriteAllText(Path.Combine(Path.GetDirectoryName(Application.consoleLogPath), "authored-character-import.txt"), result);
            Debug.Log(result);
        }

        private static void ImportSprite(string relative, Entry entry, Vector2 pivot)
        {
            string path = RequirePath(relative);
            ConfigureTexture(path, true, true, pivot);
            var texture = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            if (!texture || texture.width != entry.canvasWidth || texture.height != entry.canvasHeight)
                throw new InvalidDataException("Native canvas changed during import: " + path);
        }

        private static void ConfigureTexture(string path, bool color, bool sprite, Vector2 pivot)
        {
            if (!(AssetImporter.GetAtPath(path) is TextureImporter importer)) throw new InvalidDataException("Missing texture importer: " + path);
            importer.textureType = sprite ? TextureImporterType.Sprite : TextureImporterType.Default;
            importer.spriteImportMode = SpriteImportMode.Single;
            importer.spritePixelsPerUnit = 128;
            var settings = new TextureImporterSettings(); importer.ReadTextureSettings(settings);
            settings.spriteAlignment = (int)SpriteAlignment.Custom;
            settings.spritePivot = pivot; settings.spriteMeshType = SpriteMeshType.FullRect;
            importer.SetTextureSettings(settings);
            importer.sRGBTexture = color; importer.alphaIsTransparency = false;
            importer.mipmapEnabled = false; importer.isReadable = true;
            importer.filterMode = FilterMode.Point; importer.wrapMode = TextureWrapMode.Clamp;
            importer.textureCompression = TextureImporterCompression.Uncompressed;
            importer.npotScale = TextureImporterNPOTScale.None; importer.maxTextureSize = 2048;
            var platform = importer.GetDefaultPlatformTextureSettings();
            platform.format = TextureImporterFormat.RGBA32;
            platform.textureCompression = TextureImporterCompression.Uncompressed;
            importer.SetPlatformTextureSettings(platform);
            importer.SaveAndReimport();
        }

        private static string RequirePath(string relative)
        {
            if (string.IsNullOrWhiteSpace(relative) || Path.IsPathRooted(relative)) throw new InvalidDataException("Invalid character art path.");
            string root = Path.GetFullPath(Root), path = Path.GetFullPath(Path.Combine(Root, relative));
            if (!path.StartsWith(root, StringComparison.OrdinalIgnoreCase) || !File.Exists(path))
                throw new InvalidDataException("Missing/external character art path: " + relative);
            return Root + relative.Replace('\\', '/');
        }
    }
}
