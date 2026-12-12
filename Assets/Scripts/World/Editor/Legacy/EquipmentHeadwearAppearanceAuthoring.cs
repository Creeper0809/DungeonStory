using System;
using System.Collections.Generic;
using System.IO;
using DungeonStory.World.Content;
using DungeonStory.World.Presentation;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DungeonStory.World.Editor
{
    // Authored native-pixel overlays. No runtime species or missing-art fallback.
    public static class EquipmentHeadwearAppearanceAuthoring
    {
        private const string Root = "Assets/Settings/World/";
        private const string Art = "Assets/Art/Characters/EquipmentHeadwear/";
        private const string Gear = Root + "SandboxContent/Outfitting/Equipment care/";
        private static readonly string[] Kinds = { "cloth-cap", "iron-helmet", "ember-charm" };
        private static readonly string[] Files = { "Cloth cap", "Iron helmet", "Ember charm" };

        [MenuItem("DungeonStory/Art/Connect Equipment Headwear Surfaces")]
        public static void Install()
        {
            var equipment = new EquipmentDefinitionSO[3];
            for (int i = 0; i < equipment.Length; i++) equipment[i] = Require<EquipmentDefinitionSO>(Gear + Files[i] + ".asset");
            var edits = new List<SerializedObject>();
            try
            {
                // Missing files are an authoring failure before any style changes are committed.
                foreach (string species in new[] { "human", "beastfolk", "slime" })
                    foreach (string sex in new[] { "female", "male" })
                        foreach (string kind in Kinds)
                            foreach (string suffix in new[] { ".png", "-data.png" })
                            {
                                string path = Art + species + "-" + sex + "-" + kind + suffix;
                                if (!File.Exists(path)) throw new InvalidDataException("Generate equipment pixels first: " + path);
                            }
                foreach (string species in new[] { "human", "beastfolk", "slime" })
                    foreach (string sex in new[] { "female", "male" })
                    {
                        string path = species == "slime" ? Root + "Slime/Style slime_adult-" + sex + ".asset" :
                            Root + "CharacterAppearance/" + species + "_" + sex + "_legacy128 style.asset";
                        var style = Require<CharacterVisualStyleSO>(path);
                        if (EditorUtility.IsDirty(style)) throw new InvalidOperationException("Save the style before applying equipment art: " + path);
                        var edit = new SerializedObject(style); edits.Add(edit);
                        var body = edit.FindProperty("body");
                        BodySlotSO head = null;
                        for (int b = 0; b < body.arraySize; b++)
                        {
                            var layer = body.GetArrayElementAtIndex(b);
                            if (layer.FindPropertyRelative("stage").intValue == 6)
                                head = layer.FindPropertyRelative("requiredSlot").objectReferenceValue as BodySlotSO;
                        }
                        if (!head) throw new InvalidDataException("Style has no authored head/core slot: " + path);
                        var torso = Require<BodySlotSO>(species == "slime" ? Root + "Slime/Slot envelope.asset" :
                            Root + "SandboxContent/Human body slots/torso.asset");
                        RequireRegion(edit, head); RequireRegion(edit, torso);
                        for (int i = 0; i < Kinds.Length; i++)
                        {
                            string prefix = Art + species + "-" + sex + "-" + Kinds[i];
                            var rgba = Import(prefix + ".png", false);
                            var data = Import(prefix + "-data.png", true);
                            ValidatePixels(rgba, data);
                            Bind(edit.FindProperty("outfits"), equipment[i], rgba, data, i == 2 ? torso : head, i == 2);
                        }
                    }
                var charm = new SerializedObject(equipment[2]); edits.Add(charm);
                SetCharmTorso(charm);
                foreach (var edit in edits)
                    if (edit.ApplyModifiedPropertiesWithoutUndo()) EditorUtility.SetDirty(edit.targetObject);
                AssetDatabase.SaveAssets();
                Debug.Log("Equipment headwear: 18 real garment surfaces bound across all six current humanoid styles (including beastfolk/female_legacy128); charm uses torso/envelope.");
            }
            finally { foreach (var edit in edits) edit.Dispose(); }
        }

        private static void RequireRegion(SerializedObject style, BodySlotSO slot)
        {
            var regions = style.FindProperty("missingRegions");
            for (int i = 0; i < regions.arraySize; i++)
                if (regions.GetArrayElementAtIndex(i).FindPropertyRelative("slot").objectReferenceValue == slot) return;
            throw new InvalidDataException("Equipment requires an unregistered body region " + slot.name + " on " + style.targetObject.name);
        }

        private static void Bind(SerializedProperty outfits, EquipmentDefinitionSO equipment, Texture2D rgba, Texture2D data, BodySlotSO slot, bool charm)
        {
            SerializedProperty row = null;
            for (int i = 0; i < outfits.arraySize; i++)
                if (outfits.GetArrayElementAtIndex(i).FindPropertyRelative("equipment").objectReferenceValue == equipment)
                {
                    if (row != null) throw new InvalidDataException("Duplicate equipment appearance: " + equipment.name);
                    row = outfits.GetArrayElementAtIndex(i);
                }
            bool added = row == null;
            if (added) row = outfits.GetArrayElementAtIndex(outfits.arraySize++);
            var layers = row.FindPropertyRelative("layers");
            if (!added && (layers.arraySize != 1 || layers.GetArrayElementAtIndex(0).FindPropertyRelative("rgba").objectReferenceValue != rgba ||
                           layers.GetArrayElementAtIndex(0).FindPropertyRelative("data").objectReferenceValue != data))
                throw new InvalidDataException("Preserve user equipment art; expected this authored surface: " + equipment.name);
            row.FindPropertyRelative("equipment").objectReferenceValue = equipment;
            row.FindPropertyRelative("rainBlocking").floatValue = charm ? 0 : .85f;
            row.FindPropertyRelative("bodyContactWetness").floatValue = 0;
            row.FindPropertyRelative("wetTransmission").floatValue = 0;
            row.FindPropertyRelative("clipping").intValue = 1; // FollowBody, with explicit native shape and required slot.
            row.FindPropertyRelative("occlusionMasks").arraySize = 0;
            foreach (string key in new[] { "head", "back", "body" })
            {
                row.FindPropertyRelative(key + "Mask").objectReferenceValue = null;
                row.FindPropertyRelative(key + "Alpha").boolValue = false;
            }
            layers.arraySize = 1;
            var layer = layers.GetArrayElementAtIndex(0);
            layer.FindPropertyRelative("rgba").objectReferenceValue = rgba;
            layer.FindPropertyRelative("data").objectReferenceValue = data;
            foreach (string field in new[] { "occlusion", "effects", "occlusionGroup" }) layer.FindPropertyRelative(field).objectReferenceValue = null;
            layer.FindPropertyRelative("wetSurface").stringValue = "";
            layer.FindPropertyRelative("occlusionAlpha").boolValue = false;
            layer.FindPropertyRelative("stage").intValue = charm ? 9 : 8;
            layer.FindPropertyRelative("requiredSlot").objectReferenceValue = slot;
            layer.FindPropertyRelative("keepShapeWhenOtherPartsMissing").boolValue = !charm;
            if (row.FindPropertyRelative("equipment").objectReferenceValue != equipment || layers.arraySize != 1 ||
                layer.FindPropertyRelative("requiredSlot").objectReferenceValue != slot ||
                layer.FindPropertyRelative("rgba").objectReferenceValue != rgba || layer.FindPropertyRelative("data").objectReferenceValue != data)
                throw new InvalidDataException("Equipment surface/slot binding was not prepared: " + equipment.name);
        }

        private static void SetCharmTorso(SerializedObject charm)
        {
            var head = Require<BodyAttachmentKindSO>(Root + "SandboxContent/Equipment/Attachment head.asset");
            var torso = Require<BodyAttachmentKindSO>(Root + "SandboxContent/Equipment/Attachment torso.asset");
            var mounts = charm.FindProperty("mounts");
            var protection = charm.FindProperty("protectionKinds");
            if (mounts.arraySize != 1 || protection.arraySize != 1) throw new InvalidDataException("Unexpected ember charm mount/coverage count.");
            var mount = mounts.GetArrayElementAtIndex(0).FindPropertyRelative("kind");
            var coverage = protection.GetArrayElementAtIndex(0);
            if ((mount.objectReferenceValue != head && mount.objectReferenceValue != torso) ||
                (coverage.objectReferenceValue != head && coverage.objectReferenceValue != torso))
                throw new InvalidDataException("Unexpected ember charm attachment/coverage; preserve custom authoring.");
            mount.objectReferenceValue = torso; coverage.objectReferenceValue = torso;
        }

        private static Texture2D Import(string path, bool data)
        {
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            if (AssetImporter.GetAtPath(path) is not TextureImporter importer) throw new InvalidDataException(path);
            bool change = importer.textureType != TextureImporterType.Default || importer.filterMode != FilterMode.Point ||
                importer.textureCompression != TextureImporterCompression.Uncompressed || !importer.isReadable || importer.mipmapEnabled ||
                importer.sRGBTexture == data || importer.alphaIsTransparency || importer.npotScale != TextureImporterNPOTScale.None ||
                importer.wrapMode != TextureWrapMode.Clamp;
            if (change)
            {
                importer.textureType = TextureImporterType.Default;
                importer.filterMode = FilterMode.Point;
                importer.textureCompression = TextureImporterCompression.Uncompressed;
                importer.isReadable = true; importer.mipmapEnabled = false;
                importer.sRGBTexture = !data; importer.alphaIsTransparency = false;
                importer.npotScale = TextureImporterNPOTScale.None;
                importer.wrapMode = TextureWrapMode.Clamp;
                importer.SaveAndReimport();
            }
            return Require<Texture2D>(path);
        }
        private static void ValidatePixels(Texture2D rgba, Texture2D data)
        {
            if (rgba.width != 128 || rgba.height != 128 || data.width != 128 || data.height != 128)
                throw new InvalidDataException("Equipment surfaces require a native 128x128 canvas: " + rgba.name);
            var colors = rgba.GetPixels32(); var metadata = data.GetPixels32(); int visible = 0;
            for (int i = 0; i < colors.Length; i++)
            {
                if (colors[i].a != 0 && colors[i].a != 255) throw new InvalidDataException("Partial-alpha equipment pixel: " + rgba.name);
                if (colors[i].a == 0) continue;
                visible++;
                if (metadata[i].r != 255 || metadata[i].g != 0 || metadata[i].b != 0 || metadata[i].a != 255)
                    throw new InvalidDataException("Equipment surface palette metadata mismatch: " + data.name);
            }
            if (visible == 0) throw new InvalidDataException("Empty equipment surface: " + rgba.name);
        }
        private static T Require<T>(string path) where T : Object =>
            AssetDatabase.LoadAssetAtPath<T>(path) ?? throw new InvalidDataException("Missing typed equipment art input: " + path);
    }
}
