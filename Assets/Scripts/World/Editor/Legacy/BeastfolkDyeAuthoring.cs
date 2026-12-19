using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DungeonStory.World.Presentation;
using UnityEditor;
using UnityEngine;

namespace DungeonStory.World.Editor
{
    // Bake only the lookup data. Source artwork, masking, effects and the original-color path stay independent.
    internal static class BeastfolkDyeAuthoring
    {
        private const string Source = CurrentSpeciesAuthoring.Root + "Runtime/";
        private const string Output = "Assets/Art/Characters/BeastfolkDyeMaps";
        private const string Styles = "Assets/Settings/World/CharacterAppearance/";
        private const byte Fixed = 0, Shirt = 1, Leather = 3, Fur = 4, Trousers = 5, Accent = 6;

        private sealed class Map
        {
            internal Texture2D Art, Original;
            internal string Path;
            internal byte[] Bytes;
            internal CharacterVisualStyleSO Style;
            internal string DataProperty;
        }

        [MenuItem("DungeonStory/Art/Rebuild Beastfolk Dye Maps")]
        internal static void Rebuild()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Leave Play before baking dyes.");
            var maps = new List<Map>();
            foreach (string sex in new[] { "female", "male" })
            {
                string prefix = "beastfolk-" + sex;
                var style = Load<CharacterVisualStyleSO>(Styles + "beastfolk_" + sex + "_legacy128 style.asset");
                if (EditorUtility.IsDirty(style)) throw new InvalidOperationException("Save edits before baking " + style.name);
                using var settings = new SerializedObject(style);
                foreach (string part in new[] { "Head", "Tail", "LeftEar", "RightEar", "Top", "Pants", "Shoes" })
                {
                    string path = Source + prefix + "/" + part;
                    var map = new Map
                    {
                        Art = Load<Texture2D>(path + ".png"), Original = Load<Texture2D>(path + "-data.png"),
                        Path = Output + "/" + prefix + "-" + part + ".png", Style = style
                    };
                    map.DataProperty = FindBinding(settings, map);
                    map.Bytes = Bake(map, part, sex == "female");
                    maps.Add(map);
                }
            }

            if (!AssetDatabase.IsValidFolder(Output) && string.IsNullOrEmpty(AssetDatabase.CreateFolder("Assets/Art/Characters", "BeastfolkDyeMaps")))
                throw new IOException("Cannot create " + Output);
            foreach (var map in maps)
            {
                if (File.Exists(map.Path) && File.ReadAllBytes(map.Path).SequenceEqual(map.Bytes)) continue;
                File.WriteAllBytes(map.Path, map.Bytes);
                CurrentSpeciesAuthoring.Import(map.Path, true);
            }
            foreach (var group in maps.GroupBy(m => m.Style))
            {
                using var settings = new SerializedObject(group.Key);
                foreach (var map in group)
                {
                    var mask = Load<Texture2D>(map.Path);
                    if (!mask.isReadable || mask.width != 128 || mask.height != 128 || mask.filterMode != FilterMode.Point)
                        throw new InvalidDataException("Invalid dye data import " + map.Path);
                    settings.FindProperty(map.DataProperty).objectReferenceValue = mask;
                }
                if (settings.ApplyModifiedPropertiesWithoutUndo()) AssetDatabase.SaveAssetIfDirty(group.Key);
            }
            AsepriteCharacterAuthoring.EnableBeastfolkDyes();
            Debug.Log("Beastfolk dye maps verified: " + maps.Count);
        }

        private static T Load<T>(string path) where T : UnityEngine.Object =>
            AssetDatabase.LoadAssetAtPath<T>(path) ?? throw new InvalidDataException("Missing asset: " + path);

        private static string FindBinding(SerializedObject settings, Map map)
        {
            var property = settings.GetIterator();
            string path = null;
            while (property.Next(true))
            {
                if (property.name != "rgba" || property.propertyType != SerializedPropertyType.ObjectReference || property.objectReferenceValue != map.Art) continue;
                if (path != null) throw new InvalidDataException("Multiple layers for " + map.Art.name);
                path = property.propertyPath.Substring(0, property.propertyPath.Length - 4) + "data";
                var bound = settings.FindProperty(path).objectReferenceValue;
                if (bound != map.Original && AssetDatabase.GetAssetPath(bound) != map.Path)
                    throw new InvalidDataException("Unexpected dye map for " + map.Style.name + "/" + map.Art.name);
            }
            return path ?? throw new InvalidDataException("Unbound layer " + map.Style.name + "/" + map.Art.name);
        }

        private static byte[] Bake(Map map, string part, bool female)
        {
            var pixels = map.Art.GetPixels32();
            var data = map.Original.GetPixels32();
            if (map.Art.width != 128 || map.Art.height != 128 || map.Original.width != 128 || map.Original.height != 128)
                throw new InvalidDataException("Expected 128 x 128 for " + map.Art.name);
            // First strip hue. Each pigment has its own luminance span, including the shirt lining.
            var gray = new byte[pixels.Length];
            var min = Enumerable.Repeat(255, 7).ToArray();
            var max = new int[7];
            for (int i = 0; i < pixels.Length; i++)
            {
                var c = pixels[i];
                if (c.a == 0) continue;
                int rgb = (c.r << 16) | (c.g << 8) | c.b;
                byte material = SelectPigment(part, female, rgb, data[i].g);
                data[i].g = material;
                data[i].b = 0;
                if (material == Fixed) continue;
                int y = Luminance(c.r, c.g, c.b);
                gray[i] = (byte)y;
                min[material] = Math.Min(min[material], y);
                max[material] = Math.Max(max[material], y);
            }
            for (int i = 0; i < data.Length; i++)
            {
                int channel = data[i].g;
                if (channel == Fixed || pixels[i].a == 0) continue;
                int lo = min[channel], hi = max[channel];
                // All fur parts share a ramp. A small ear may contain only the two lightest browns.
                if (channel == Fur) { lo = Luminance(0x7C, 0x49, 0x2E); hi = Luminance(0xE3, 0xAD, 0x60); }
                if (hi <= lo) throw new InvalidDataException("Empty shade range in " + map.Path);
                int light = female && channel == Trousers ? 1 : 0;
                int dark = female && channel == Accent ? 1 : 2;
                float shadow = Mathf.InverseLerp(hi, lo, gray[i]);
                data[i].b = (byte)Mathf.RoundToInt(Mathf.Lerp(light, dark, shadow));
            }
            var texture = new Texture2D(128, 128, TextureFormat.RGBA32, false, true);
            try { texture.SetPixels32(data); texture.Apply(); return texture.EncodeToPNG(); }
            finally { UnityEngine.Object.DestroyImmediate(texture); }
        }

        private static int Luminance(byte r, byte g, byte b) => (299 * r + 587 * g + 114 * b + 500) / 1000;

        private static byte SelectPigment(string part, bool female, int rgb, byte source)
        {
            // The pale turn-ups are a separate textile. Keep seams, ink, eyes, inner ears and white tail markings fixed.
            if (part == "Pants" && female && (rgb is 0xCDD1D2 or 0xA6A3A4)) return Accent;
            if (source == Fixed) return Fixed;
            if (source == Fur || source == Leather) return source;
            if (part == "Top")
            {
                if (female) return Shirt;
                return rgb switch
                {
                    0x8FC26C or 0x406942 => Shirt,
                    0xFDF3ED or 0xCDD1D2 or 0xA6A3A4 or 0x796C6D => Accent,
                    0x3F3B3C or 0x7C492E => Fixed,
                    _ => throw new InvalidDataException("Unknown shirt pigment " + rgb.ToString("X6"))
                };
            }
            if (part == "Pants") return !female && (rgb is 0xA6A3A4 or 0x796C6D) ? Fixed : Trousers;
            throw new InvalidDataException("Unexpected material " + source + " in " + part);
        }
    }
}
