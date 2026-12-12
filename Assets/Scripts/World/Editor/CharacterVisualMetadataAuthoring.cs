using System;
using System.Collections.Generic;
using System.IO;
using DungeonStory.World.Presentation;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DungeonStory.World.Editor
{
    // Compatibility importer for the original stage/data-channel metadata format.
    internal static class CharacterVisualMetadataAuthoring
    {
        private const string GroupFolder = "Assets/Settings/World/CharacterOcclusionGroups";
        private const string EffectsFolder = "Assets/Art/Characters/GeneratedMetadata";
        private static readonly string[] Groups = { "Back", "Body", "Head" };

        internal static void UpgradeLegacy(SerializedObject data)
        {
            var plan = Prepare(data);
            plan.Commit(data, new List<string>());
        }
        internal static Plan Prepare(SerializedObject data)
        {
            var result = new Plan();
            foreach (string name in Groups)
            {
                string path = GroupFolder + "/" + name + ".asset";
                var existing = AssetDatabase.LoadMainAssetAtPath(path);
                if (existing && existing is not CharacterOcclusionGroupSO)
                    throw new InvalidOperationException("Unexpected occlusion group asset: " + path);
            }
            var bodyGroups = new HashSet<Object>();
            var pendingGroups = new HashSet<string>(StringComparer.Ordinal);
            var body = Field(data, "body"); bool liquidPixels = false;
            for (int i = 0; i < body.arraySize; i++)
            {
                var layer = body.GetArrayElementAtIndex(i);
                RequireLayer(layer);
                int stage = layer.FindPropertyRelative("stage").intValue;
                string group = stage == 1 ? "Back" : stage == 3 ? "Body" : stage == 6 ? "Head" : null;
                var authoredGroup = layer.FindPropertyRelative("occlusionGroup").objectReferenceValue;
                if (authoredGroup)
                {
                    if (authoredGroup is not CharacterOcclusionGroupSO) throw new InvalidOperationException("Invalid body occlusion group: " + layer.propertyPath);
                    bodyGroups.Add(authoredGroup);
                }
                else if (group != null)
                {
                    result.groups.Add((layer.propertyPath + ".occlusionGroup", group));
                    pendingGroups.Add(group);
                }
                var effect = layer.FindPropertyRelative("effects").objectReferenceValue as Texture2D;
                if (effect)
                {
                    foreach (var pixel in Read(effect)) if (pixel.r >= 128) liquidPixels = true;
                    continue;
                }
                var color = Read(layer.FindPropertyRelative("rgba").objectReferenceValue as Texture2D);
                var dye = Read(layer.FindPropertyRelative("data").objectReferenceValue as Texture2D);
                var pixels = new Color32[color.Length]; bool nonzero = false;
                for (int n = 0; n < pixels.Length; n++)
                {
                    bool marked = color[n].a > 0 && dye[n].g == 4;
                    bool liquid = marked && color[n].r + color[n].g + color[n].b > 100;
                    pixels[n] = new Color32(liquid ? (byte)255 : (byte)0, marked ? (byte)255 : (byte)0, marked ? (byte)255 : (byte)0, 255);
                    liquidPixels |= liquid; nonzero |= marked;
                }
                if (nonzero)
                {
                    string colorGuid = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(layer.FindPropertyRelative("rgba").objectReferenceValue));
                    string dataGuid = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(layer.FindPropertyRelative("data").objectReferenceValue));
                    if (string.IsNullOrEmpty(colorGuid) || string.IsNullOrEmpty(dataGuid)) throw new InvalidOperationException("Legacy layer textures must be assets.");
                    string path = EffectsFolder + "/" + colorGuid + "-" + dataGuid + "-effects.png";
                    var existing = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
                    if (!existing && File.Exists(path)) throw new InvalidOperationException("Generated effect file exists without a texture asset: " + path);
                    if (existing && !Same(Read(existing), pixels)) throw new InvalidOperationException("Existing generated effect pixels conflict: " + path);
                    result.effects.Add((layer.propertyPath + ".effects", path, pixels));
                }
            }
            if (Field(data, "liquidStrength").floatValue > 0 && !liquidPixels)
                throw new InvalidOperationException("Liquid style requires authored liquid effect pixels: " + data.targetObject.name);
            var outfits = Field(data, "outfits");
            for (int i = 0; i < outfits.arraySize; i++)
            {
                var outfit = outfits.GetArrayElementAtIndex(i);
                var layers = outfit.FindPropertyRelative("layers");
                for (int n = 0; n < layers.arraySize; n++)
                {
                    var layer = layers.GetArrayElementAtIndex(n); RequireLayer(layer);
                    if (layer.FindPropertyRelative("occlusionGroup").objectReferenceValue)
                        throw new InvalidOperationException("Outfit layers cannot own a body occlusion group: " + layer.propertyPath);
                }
                var masks = outfit.FindPropertyRelative("occlusionMasks");
                var mapped = new Dictionary<Object, (Object texture, bool alpha)>();
                for (int n = 0; n < masks.arraySize; n++)
                {
                    var row = masks.GetArrayElementAtIndex(n);
                    var group = row.FindPropertyRelative("group").objectReferenceValue;
                    var texture = row.FindPropertyRelative("texture").objectReferenceValue;
                    if (group is not CharacterOcclusionGroupSO || texture is not Texture2D image || !mapped.TryAdd(group, (texture, row.FindPropertyRelative("alpha").boolValue)))
                        throw new InvalidOperationException("Invalid or duplicate authored occlusion mask: " + row.propertyPath);
                    Read(image);
                    bool pending = false;
                    foreach (string name in pendingGroups)
                        pending |= AssetDatabase.GetAssetPath(group) == GroupFolder + "/" + name + ".asset";
                    if (!bodyGroups.Contains(group) && !pending)
                        throw new InvalidOperationException("Occlusion mask group is not used by this body's authored or pending layers: " + row.propertyPath);
                }
                foreach (string name in Groups)
                {
                    string legacy = name.ToLowerInvariant();
                    var texture = outfit.FindPropertyRelative(legacy + "Mask").objectReferenceValue as Texture2D;
                    bool alpha = outfit.FindPropertyRelative(legacy + "Alpha").boolValue;
                    if (texture)
                    {
                        Read(texture);
                        var group = AssetDatabase.LoadAssetAtPath<CharacterOcclusionGroupSO>(GroupFolder + "/" + name + ".asset");
                        if (!pendingGroups.Contains(name) && (!group || !bodyGroups.Contains(group)))
                            throw new InvalidOperationException("Legacy occlusion mask cannot bind to this body's authored groups: " + outfit.propertyPath + "." + legacy);
                        if (group && mapped.TryGetValue(group, out var prior))
                        {
                            if (prior.texture != texture || prior.alpha != alpha) throw new InvalidOperationException("Legacy and authored mask conflict: " + outfit.propertyPath + "." + legacy);
                        }
                        else result.masks.Add((outfit.propertyPath + ".occlusionMasks", name, texture, alpha));
                    }
                    if (texture || alpha) result.clear.Add((outfit.propertyPath + "." + legacy + "Mask", outfit.propertyPath + "." + legacy + "Alpha"));
                }
            }
            return result;
        }
        internal sealed class Plan
        {
            internal readonly List<(string field, string group)> groups = new();
            internal readonly List<(string field, string path, Color32[] pixels)> effects = new();
            internal readonly List<(string field, string group, Texture2D texture, bool alpha)> masks = new();
            internal readonly List<(string texture, string alpha)> clear = new();
            internal void Commit(SerializedObject data, List<string> changed)
            {
                var definitions = new Dictionary<string, CharacterOcclusionGroupSO>();
                foreach (var binding in groups) Group(binding.group);
                foreach (var mask in masks) Group(mask.group);
                foreach (var binding in groups) Field(data, binding.field).objectReferenceValue = definitions[binding.group];
                foreach (var effect in effects)
                {
                    var texture = AssetDatabase.LoadAssetAtPath<Texture2D>(effect.path);
                    if (!texture)
                    {
                        EnsureFolder(EffectsFolder);
                        var image = new Texture2D(128, 128, TextureFormat.RGBA32, false, true);
                        try { image.SetPixels32(effect.pixels); image.Apply(); File.WriteAllBytes(effect.path, image.EncodeToPNG()); }
                        finally { Object.DestroyImmediate(image); }
                        AssetDatabase.ImportAsset(effect.path, ImportAssetOptions.ForceSynchronousImport);
                        var importer = (TextureImporter)AssetImporter.GetAtPath(effect.path);
                        importer.textureType = TextureImporterType.Default; importer.filterMode = FilterMode.Point;
                        importer.isReadable = true; importer.mipmapEnabled = false; importer.sRGBTexture = false;
                        importer.textureCompression = TextureImporterCompression.Uncompressed; importer.npotScale = TextureImporterNPOTScale.None;
                        importer.SaveAndReimport();
                        texture = AssetDatabase.LoadAssetAtPath<Texture2D>(effect.path);
                        changed.Add(effect.path);
                    }
                    Field(data, effect.field).objectReferenceValue = texture;
                }
                foreach (var mask in masks)
                {
                    var list = Field(data, mask.field); var row = list.GetArrayElementAtIndex(list.arraySize++);
                    row.FindPropertyRelative("group").objectReferenceValue = definitions[mask.group];
                    row.FindPropertyRelative("texture").objectReferenceValue = mask.texture;
                    row.FindPropertyRelative("alpha").boolValue = mask.alpha;
                }
                foreach (var legacy in clear)
                { Field(data, legacy.texture).objectReferenceValue = null; Field(data, legacy.alpha).boolValue = false; }
                void Group(string name)
                {
                    if (definitions.ContainsKey(name)) return;
                    string path = GroupFolder + "/" + name + ".asset";
                    var definition = AssetDatabase.LoadAssetAtPath<CharacterOcclusionGroupSO>(path);
                    if (!definition)
                    {
                        EnsureFolder(GroupFolder); definition = ScriptableObject.CreateInstance<CharacterOcclusionGroupSO>();
                        definition.name = name; AssetDatabase.CreateAsset(definition, path); changed.Add(path);
                    }
                    definitions.Add(name, definition);
                }
            }
        }
        private static void RequireLayer(SerializedProperty layer)
        {
            if (layer.FindPropertyRelative("stage").intValue < 0) throw new InvalidOperationException("Layer stage must be nonnegative: " + layer.propertyPath);
            Read(layer.FindPropertyRelative("rgba").objectReferenceValue as Texture2D);
            Read(layer.FindPropertyRelative("data").objectReferenceValue as Texture2D);
            if (layer.FindPropertyRelative("effects") == null || layer.FindPropertyRelative("occlusionGroup") == null)
                throw new InvalidOperationException("Missing new visual metadata schema: " + layer.propertyPath);
        }
        private static Color32[] Read(Texture2D texture)
        {
            if (!texture || texture.width != 128 || texture.height != 128 || !texture.isReadable)
                throw new InvalidOperationException("Visual metadata requires a readable 128x128 texture: " + texture?.name);
            return texture.GetPixels32();
        }
        private static bool Same(Color32[] a, Color32[] b)
        { if (a.Length != b.Length) return false; for (int i = 0; i < a.Length; i++) if (!a[i].Equals(b[i])) return false; return true; }
        private static SerializedProperty Field(SerializedObject data, string field) => data.FindProperty(field)
            ?? throw new InvalidOperationException("Missing visual metadata field: " + field);
        private static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            string parent = Path.GetDirectoryName(path).Replace('\\', '/'); EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
        }
    }
}
