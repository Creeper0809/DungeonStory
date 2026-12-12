using System;
using DungeonStory.World.Content;
using DungeonStory.World.Presentation;
using UnityEditor;
using UnityEngine;

namespace DungeonStory.World.Editor
{
    // Content relationships only: combat variants reuse the exact original layers,
    // masks and wet-surface settings. No missing-outfit runtime fallback is added.
    public static class CombatEquipmentArtAuthoring
    {
        private const string Root = "Assets/Settings/World/Demo/CombatComposition/Shield/";
        public static void RegisterDerivedGear(EquipmentDefinitionSO source, EquipmentDefinitionSO derived)
            => Register(source, derived, null);
        public static void RegisterShield(EquipmentDefinitionSO gripTemplate, EquipmentDefinitionSO shield)
        {
            var texture = AssetDatabase.LoadAssetAtPath<Texture2D>(Root + "Held shield pixels.asset");
            if (!texture)
            {
                texture = new Texture2D(128, 128, TextureFormat.RGBA32, false) { name = "Held wooden shield", filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
                var pixels = new Color32[128 * 128];
                // Original W02 palette, upper-left light. Coordinates share its
                // real hand grip and the existing 128px held-equipment canvas.
                Color32 outline = new(29,11,11,255), wood = new(124,73,46,255),
                    dark = new(63,59,60,255), metal = new(166,163,164,255), light = new(205,209,210,255);
                for (int y = 47; y <= 76; y++)
                {
                    int inset = y < 51 ? (51-y)/2 : y > 66 ? (y-66)/2 : 0;
                    int left = 50 + inset, right = 73 - inset;
                    for (int x = left; x <= right; x++)
                    {
                        bool edge = x <= left+1 || x >= right-1 || y <= 48 || y >= 75;
                        var color = edge ? (x <= left+1 || y <= 48 ? light : dark) : wood;
                        if (x == left || x == right || y == 47 || y == 76) color = outline;
                        else if (!edge && (x-52)%6 == 0) color = dark;
                        if ((x-62)*(x-62)+(y-59)*(y-59) <= 9) color = x<62 ? light : metal;
                        pixels[y*128+x] = color;
                    }
                }
                texture.SetPixels32(pixels); texture.Apply(false, false);
                AssetDatabase.CreateAsset(texture, Root + "Held shield pixels.asset");
            }
            Register(gripTemplate, shield, texture);
        }
        private static Texture2D ReadShieldData()
        {
            string path = Root + "Held shield material data.asset";
            var texture = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            if (texture) return texture;
            texture = new Texture2D(128, 128, TextureFormat.RGBA32, false) { name = "Held shield fixed palette data", filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
            texture.SetPixels32(new Color32[128 * 128]); texture.Apply(false, false);
            AssetDatabase.CreateAsset(texture, path);
            return texture;
        }
        private static void Register(EquipmentDefinitionSO source, EquipmentDefinitionSO derived, Texture2D shield)
        {
            if (!source || !derived) throw new ArgumentException("Equipment artwork requires its actual source and destination.");
            int mapped = 0;
            foreach (string guid in AssetDatabase.FindAssets("t:CharacterVisualStyleSO"))
            {
                var style = AssetDatabase.LoadAssetAtPath<CharacterVisualStyleSO>(AssetDatabase.GUIDToAssetPath(guid));
                if (EditorUtility.IsDirty(style)) throw new InvalidOperationException("Preserving unsaved character artwork: " + style.name);
                using var data = new SerializedObject(style);
                var rows = data.FindProperty("outfits"); int sourceIndex = -1; bool present = false;
                for (int i=0;i<rows.arraySize;i++)
                {
                    var selected = rows.GetArrayElementAtIndex(i).FindPropertyRelative("equipment").objectReferenceValue;
                    if (selected == source) sourceIndex = i;
                    if (selected == derived) present = true;
                }
                if (present) { mapped++; continue; }
                if (sourceIndex < 0) continue; // this style never supported the source equipment
                rows.InsertArrayElementAtIndex(sourceIndex);
                var row = rows.GetArrayElementAtIndex(sourceIndex);
                row.FindPropertyRelative("equipment").objectReferenceValue = derived;
                if (shield)
                {
                    row.FindPropertyRelative("clipping").enumValueIndex = 2; // held prop keeps its shape
                    row.FindPropertyRelative("occlusionMasks").arraySize = 0;
                    row.FindPropertyRelative("rainBlocking").floatValue = 0;
                    row.FindPropertyRelative("bodyContactWetness").floatValue = 0;
                    row.FindPropertyRelative("wetTransmission").floatValue = 0;
                    var layers = row.FindPropertyRelative("layers");
                    if (layers.arraySize == 0) throw new InvalidOperationException("Held grip template has no actual artwork: " + style.name);
                    layers.arraySize = 1;
                    var layer = layers.GetArrayElementAtIndex(0);
                    layer.FindPropertyRelative("rgba").objectReferenceValue = shield;
                    layer.FindPropertyRelative("data").objectReferenceValue = ReadShieldData();
                    foreach (string field in new[] { "occlusion", "effects", "occlusionGroup", "requiredSlot" })
                        layer.FindPropertyRelative(field).objectReferenceValue = null;
                    layer.FindPropertyRelative("wetSurface").stringValue = "shield-face";
                    layer.FindPropertyRelative("stage").intValue = Math.Max(8, layer.FindPropertyRelative("stage").intValue);
                }
                data.ApplyModifiedPropertiesWithoutUndo();
                AssetDatabase.SaveAssetIfDirty(style); mapped++;
            }
            if (mapped == 0) throw new InvalidOperationException("No character style supports the actual artwork source: " + source.Id);
        }
    }
}
