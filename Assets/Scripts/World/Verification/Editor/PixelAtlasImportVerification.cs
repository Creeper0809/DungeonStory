using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace DungeonStory.World.Editor
{
    internal static class PixelAtlasImportVerification
    {
        private const string Props = "Assets/Art/Items/WorldProps/world-props.png";
        private const string Scratch = "Assets/NativeAtlasVerificationScratch";

        internal static void Verify(string report)
        {
            Assert.That(EditorApplication.isPlayingOrWillChangePlaymode, Is.False);
            VerifyUpsert(report);
            var paths = new[] { CarriedGoodsAuthoring.Atlas, Props };
            var before = paths.ToDictionary(path => path, Snapshot, StringComparer.Ordinal);
            var sourceBytes = paths.ToDictionary(path => path, File.ReadAllBytes, StringComparer.Ordinal);
            CarriedGoodsAuthoring.Install();
            WorldPropsAuthoring.Install();
            RequirePreserved(before);
            CarriedGoodsAuthoring.Install();
            WorldPropsAuthoring.Install();
            RequirePreserved(before);
            foreach (string path in paths)
            {
                Assert.That(File.ReadAllBytes(path), Is.EqualTo(sourceBytes[path]), "Authoring must preserve the source PNG: " + path);
                var importer = (TextureImporter)AssetImporter.GetAtPath(path);
                Assert.That(importer.spritePixelsPerUnit, Is.EqualTo(64));
                Assert.That(importer.filterMode, Is.EqualTo(FilterMode.Point));
                Assert.That(importer.textureCompression, Is.EqualTo(TextureImporterCompression.Uncompressed));
            }
            File.AppendAllText(report, "PASS real carry/prop authoring twice: all pre-existing sprite identities, rects, pivots, borders and extra/ground slices preserved; source PNG bytes unchanged, Point/64PPU/uncompressed.\n");
        }

        private static void VerifyUpsert(string report)
        {
            Assert.That(AssetDatabase.IsValidFolder(Scratch) || Directory.Exists(Scratch), Is.False, "Do not replace an existing scratch asset.");
            Assert.That(AssetDatabase.CreateFolder("Assets", Path.GetFileName(Scratch)), Is.Not.Empty);
            string path = Scratch + "/atlas.png";
            try
            {
                var texture = new Texture2D(16, 8, TextureFormat.RGBA32, false);
                try
                {
                    var colors = Enumerable.Range(0, 128).Select(i => new Color32((byte)(i * 2), 128, 64, 255)).ToArray();
                    texture.SetPixels32(colors); texture.Apply();
                    File.WriteAllBytes(path, texture.EncodeToPNG());
                }
                finally { UnityEngine.Object.DestroyImmediate(texture); }
                SpriteMetaData main = Slice("main", 0), custom = Slice("custom", 8);
                NativePixelAtlasImporter.Import(path, 64, new[] { main, custom });
                var original = Snapshot(path);
                var importer = (TextureImporter)AssetImporter.GetAtPath(path);
                importer.spritePixelsPerUnit = 37;
                importer.wrapMode = TextureWrapMode.Repeat;
                importer.maxTextureSize = 1024;
                importer.SaveAndReimport();
                main.pivot = new Vector2(.25f, .75f);
                main.border = new Vector4(1, 1, 1, 1);
                NativePixelAtlasImporter.UpsertSlices(importer, new[] { main });
                importer = (TextureImporter)AssetImporter.GetAtPath(path);
                Assert.That(importer.spritePixelsPerUnit, Is.EqualTo(37));
                Assert.That(importer.wrapMode, Is.EqualTo(TextureWrapMode.Repeat));
                Assert.That(importer.maxTextureSize, Is.EqualTo(1024));
                var updated = Sprites(path);
                Assert.That(Identity(updated["main"]), Is.EqualTo(original["main"].identity));
                Assert.That(Identity(updated["custom"]), Is.EqualTo(original["custom"].identity));
                Assert.That(updated["custom"].rect, Is.EqualTo(original["custom"].rect));
                Assert.That(updated["main"].pivot, Is.EqualTo(new Vector2(1, 3)));
                Assert.That(updated["main"].border, Is.EqualTo(main.border));
                NativePixelAtlasImporter.Import(path, 64, new[] { main }, preserveExistingSlices: true);
                Assert.That(Sprites(path).ContainsKey("custom"), Is.True);
                Assert.That(Identity(Sprites(path)["custom"]), Is.EqualTo(original["custom"].identity));
                var stable = Snapshot(path);
                importer = (TextureImporter)AssetImporter.GetAtPath(path);
                var outside = Slice("outside", 16);
                Assert.Throws<InvalidDataException>(() => NativePixelAtlasImporter.UpsertSlices(importer, new[] { outside }));
                Assert.Throws<InvalidDataException>(() => NativePixelAtlasImporter.UpsertSlices(importer, new[] { main, main }));
                var invalid = main; invalid.rect = new Rect(float.NaN, 0, 4, 4);
                Assert.Throws<InvalidDataException>(() => NativePixelAtlasImporter.UpsertSlices(importer, new[] { invalid }));
                RequirePreserved(new Dictionary<string, Dictionary<string, SpriteState>> { [path] = stable });
                var replaced = NativePixelAtlasImporter.Import(path, 64, new[] { main });
                Assert.That(replaced.Keys, Is.EquivalentTo(new[] { "main" }));
                Assert.That(Identity(replaced["main"]), Is.EqualTo(original["main"].identity));
                File.WriteAllText(report, "PASS actual TextureImporter/provider: merge retains custom slice and GUID/fileID, updates pivot/border, preserves37PPU/wrap/max settings; explicit full replacement removes omitted slices and retains kept IDs; outside/duplicate/NaN input rejects before metadata changes.\n");
            }
            finally
            {
                // This literal folder was created by this invocation, after an absence check.
                Assert.That(AssetDatabase.DeleteAsset(Scratch), Is.True, "Remove only the owned scratch fixture.");
            }
        }
        private static SpriteMetaData Slice(string name, int x) => new()
        {
            name = name, rect = new Rect(x, 0, 4, 4), alignment = (int)SpriteAlignment.Custom, pivot = new Vector2(.5f, .5f)
        };
        private static Dictionary<string, Sprite> Sprites(string path) => AssetDatabase.LoadAllAssetsAtPath(path).OfType<Sprite>()
            .ToDictionary(sprite => sprite.name, StringComparer.Ordinal);
        private static (string guid, long fileId) Identity(Sprite sprite)
        {
            Assert.That(AssetDatabase.TryGetGUIDAndLocalFileIdentifier(sprite, out string guid, out long fileId), Is.True);
            return (guid, fileId);
        }
        private readonly struct SpriteState
        {
            internal readonly (string guid, long fileId) identity;
            internal readonly Rect rect;
            internal readonly Vector2 pivot;
            internal readonly Vector4 border;
            internal SpriteState(Sprite sprite) { identity = Identity(sprite); rect = sprite.rect; pivot = sprite.pivot; border = sprite.border; }
        }
        private static Dictionary<string, SpriteState> Snapshot(string path) => Sprites(path)
            .ToDictionary(pair => pair.Key, pair => new SpriteState(pair.Value), StringComparer.Ordinal);
        private static void RequirePreserved(Dictionary<string, Dictionary<string, SpriteState>> before)
        {
            foreach (var atlas in before)
            {
                var sprites = Sprites(atlas.Key);
                foreach (var row in atlas.Value)
                {
                    Assert.That(sprites.TryGetValue(row.Key, out var sprite), Is.True, atlas.Key + "/" + row.Key);
                    Assert.That(Identity(sprite), Is.EqualTo(row.Value.identity), atlas.Key + "/" + row.Key);
                    Assert.That(sprite.rect, Is.EqualTo(row.Value.rect));
                    Assert.That(sprite.pivot, Is.EqualTo(row.Value.pivot));
                    Assert.That(sprite.border, Is.EqualTo(row.Value.border));
                }
            }
        }
    }
}
