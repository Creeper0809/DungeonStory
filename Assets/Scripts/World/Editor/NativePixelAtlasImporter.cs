using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.U2D.Sprites;
using UnityEngine;

namespace DungeonStory.World.Editor
{
    // Import mechanics stay here; atlas names, crops and content bindings stay with their authoring command.
    internal static class NativePixelAtlasImporter
    {
        internal static Dictionary<string, Sprite> Import(string path, float pixelsPerUnit, SpriteMetaData[] slices,
            bool preserveExistingSlices = false)
        {
            Validate(path, pixelsPerUnit, slices);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            var importer = AssetImporter.GetAtPath(path) as TextureImporter;
            if (!importer) throw new InvalidDataException("Missing texture importer: " + path);
            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Multiple;
            importer.spritePixelsPerUnit = pixelsPerUnit;
            importer.mipmapEnabled = false;
            importer.filterMode = FilterMode.Point;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.alphaIsTransparency = false;
            importer.sRGBTexture = true;
            importer.textureCompression = TextureImporterCompression.Uncompressed;
            importer.npotScale = TextureImporterNPOTScale.None;
            importer.maxTextureSize = 8192;
            var settings = new TextureImporterSettings();
            importer.ReadTextureSettings(settings);
            settings.spriteMeshType = SpriteMeshType.FullRect;
            importer.SetTextureSettings(settings);

            ApplySlices(importer, slices, preserveExistingSlices);
            var platform = importer.GetDefaultPlatformTextureSettings();
            platform.format = TextureImporterFormat.RGBA32;
            platform.textureCompression = TextureImporterCompression.Uncompressed;
            importer.SetPlatformTextureSettings(platform);
            importer.SaveAndReimport();
            var result = new Dictionary<string, Sprite>(StringComparer.Ordinal);
            foreach (var asset in AssetDatabase.LoadAllAssetsAtPath(path))
                if (asset is Sprite sprite) result.Add(sprite.name, sprite);
            foreach (var slice in slices)
                if (!result.ContainsKey(slice.name)) throw new InvalidDataException("Sprite import missing: " + path + "/" + slice.name);
            return result;
        }

        // Ground crops add rectangles without changing the source atlas's density or import policy.
        internal static void UpsertSlices(TextureImporter importer, IEnumerable<SpriteMetaData> slices)
        {
            if (!importer || importer.textureType != TextureImporterType.Sprite || importer.spriteImportMode != SpriteImportMode.Multiple)
                throw new InvalidDataException("Slice updates require a multiple-sprite texture importer.");
            var input = slices?.ToArray() ?? throw new ArgumentNullException(nameof(slices));
            Validate(importer.assetPath, importer.spritePixelsPerUnit, input);
            ApplySlices(importer, input, preserveExisting: true);
            importer.SaveAndReimport();
        }

        internal static SpriteMetaData[] ReadSlices(TextureImporter importer)
        {
            if (!importer || importer.textureType != TextureImporterType.Sprite || importer.spriteImportMode != SpriteImportMode.Multiple)
                throw new InvalidDataException("Slice queries require a multiple-sprite texture importer.");
            return Provider(importer).GetSpriteRects().Select(rect => new SpriteMetaData
            {
                name = rect.name, rect = rect.rect, pivot = rect.pivot, border = rect.border, alignment = (int)rect.alignment
            }).ToArray();
        }

        private static ISpriteEditorDataProvider Provider(TextureImporter importer)
        {
            var factory = new SpriteDataProviderFactories(); factory.Init();
            var provider = factory.GetSpriteEditorDataProviderFromObject(importer);
            if (provider == null) throw new InvalidDataException("Sprite editor unsupported: " + importer.assetPath);
            provider.InitSpriteEditorDataProvider();
            return provider;
        }

        private static void ApplySlices(TextureImporter importer, SpriteMetaData[] slices, bool preserveExisting)
        {
            string path = importer.assetPath;
            var provider = Provider(importer);
            var edit = provider.GetDataProvider<ISpriteFrameEditCapability>();
            if (edit == null) throw new InvalidDataException("Missing sprite edit capability: " + path);
            var capabilities = edit.GetEditCapability();
            foreach (var required in new[] { EEditCapability.CreateAndDeleteSprite, EEditCapability.EditSpriteRect,
                EEditCapability.EditPivot, EEditCapability.EditBorder })
                if (!capabilities.HasCapability(required)) throw new InvalidDataException("Unsupported sprite edit " + required + ": " + path);
            var names = provider.GetDataProvider<ISpriteNameFileIdDataProvider>();
            if (names == null) throw new InvalidDataException("Missing sprite ID registry: " + path);
            var previous = provider.GetSpriteRects();
            var existing = previous.ToDictionary(rect => rect.name, StringComparer.Ordinal);
            var pairs = names.GetNameFileIdPairs().ToList();
            var registry = pairs.ToDictionary(pair => pair.name, StringComparer.Ordinal);
            foreach (var rect in previous)
                if (registry.TryGetValue(rect.name, out var registered) && registered.GetFileGUID() != rect.spriteID)
                    throw new InvalidDataException("Sprite rect and ID registry disagree: " + path + "/" + rect.name);
            var rects = preserveExisting ? previous.ToList() : new List<SpriteRect>(slices.Length);
            for (int i = 0; i < slices.Length; i++)
            {
                var slice = slices[i];
                if (!existing.TryGetValue(slice.name, out var rect))
                {
                    registry.TryGetValue(slice.name, out var pair);
                    rect = new SpriteRect { name = slice.name, spriteID = pair != null ? pair.GetFileGUID() : GUID.Generate() };
                    if (preserveExisting) rects.Add(rect);
                }
                if (!registry.ContainsKey(slice.name))
                {
                    var pair = new SpriteNameFileIdPair(rect.name, rect.spriteID);
                    pairs.Add(pair); registry.Add(pair.name, pair);
                }
                rect.rect = slice.rect;
                rect.pivot = slice.pivot;
                rect.alignment = (SpriteAlignment)slice.alignment;
                rect.border = slice.border;
                if (!preserveExisting) rects.Add(rect);
            }
            provider.SetSpriteRects(rects.ToArray());
            names.SetNameFileIdPairs(pairs);
            provider.Apply();
        }

        private static void Validate(string path, float pixelsPerUnit, SpriteMetaData[] slices)
        {
            if (!File.Exists(path)) throw new InvalidDataException("Missing pixel atlas: " + path);
            if (pixelsPerUnit <= 0 || float.IsNaN(pixelsPerUnit) || float.IsInfinity(pixelsPerUnit) || slices == null || slices.Length == 0)
                throw new InvalidDataException("Invalid native pixel atlas settings: " + path);
            var names = new HashSet<string>(StringComparer.Ordinal);
            var texture = new Texture2D(2, 2);
            try
            {
                if (!texture.LoadImage(File.ReadAllBytes(path))) throw new InvalidDataException("Invalid pixel atlas image: " + path);
                foreach (var slice in slices)
                    if (string.IsNullOrEmpty(slice.name) || !names.Add(slice.name) ||
                        !float.IsFinite(slice.rect.x) || !float.IsFinite(slice.rect.y) ||
                        !float.IsFinite(slice.rect.width) || !float.IsFinite(slice.rect.height) ||
                        !float.IsFinite(slice.pivot.x) || !float.IsFinite(slice.pivot.y) ||
                        slice.rect.width <= 0 || slice.rect.height <= 0 || slice.rect.x < 0 || slice.rect.y < 0 ||
                        slice.rect.xMax > texture.width || slice.rect.yMax > texture.height)
                        throw new InvalidDataException("Invalid pixel atlas slice: " + path + "/" + slice.name);
            }
            finally { UnityEngine.Object.DestroyImmediate(texture); }
        }
    }
}
