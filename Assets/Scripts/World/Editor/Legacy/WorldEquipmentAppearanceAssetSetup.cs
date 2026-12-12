using System;
using System.Collections.Generic;
using DungeonStory.World.Content;
using DungeonStory.World.Presentation;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;
using static DungeonStory.World.Editor.WorldPassageAssetSetup;

namespace DungeonStory.World.Editor
{
    // Representative pixel art for validating layered equipment; not final production artwork.
    internal static class WorldEquipmentAppearanceAssetSetup
    {
        private const string Root = WorldContentAssetSetup.Folder + "/Equipment";
        private const string Art = Root + "/Appearance";
        private const string Resources = "Assets/Scripts/World/Presentation/Resources";
        private const string CatalogPath = Resources + "/EquipmentAppearanceCatalog.asset";
        private const int TileWidth = 24, TileHeight = 32, Columns = 8;
        private static readonly string[] SpriteNames = { "skin-torso", "skin-head", "skin-arm", "skin-hand", "skin-leg",
            "underwear", "shirt", "shirt-sleeve", "cuirass", "coat-open", "coat-sleeve", "longsword" };

        private sealed class SlotArt
        {
            internal BodySlotSO Slot;
            internal string Kind;
            internal Vector2 Position;
            internal int Band;
        }
        private readonly struct PieceArt
        {
            internal readonly BodySlotSO Slot;
            internal readonly Sprite Sprite;
            internal readonly Vector2 Offset;
            internal readonly int Band, MountIndex;
            internal PieceArt(BodySlotSO slot, Sprite sprite, Vector2 offset, int band, int mountIndex = -1)
            { Slot = slot; Sprite = sprite; Offset = offset; Band = band; MountIndex = mountIndex; }
        }

        internal static void EnsureAssets()
        {
            EnsureFolder(Art);
            EnsureFolder(Resources);
            var sprites = EnsureAtlas();
            var world = Require<WorldContentCatalogSO>(WorldContentAssetSetup.Folder + "/WorldCatalog.asset");
            var definitions = new[] { Require<EquipmentDefinitionSO>(Root + "/Underwear.asset"),
                Require<EquipmentDefinitionSO>(Root + "/Shirt.asset"), Require<EquipmentDefinitionSO>(Root + "/Cuirass.asset"),
                Require<EquipmentDefinitionSO>(Root + "/Coat.asset"), Require<EquipmentDefinitionSO>(Root + "/Longsword.asset") };
            var expected = new[] { "gear:underwear", "gear:shirt", "gear:cuirass", "gear:coat", "gear:longsword" };
            for (int i = 0; i < definitions.Length; i++)
                if (definitions[i].Id != expected[i]) throw new InvalidOperationException("Unexpected equipment definition at " + AssetDatabase.GetAssetPath(definitions[i]));
            var rigs = new List<CharacterRenderRigSO>();
            var appearances = new List<EquipmentAppearanceSO>();
            using var worldData = new SerializedObject(world);
            var plans = worldData.FindProperty("bodyPlans");
            if (plans.arraySize == 0) throw new InvalidOperationException("Equipment appearance requires sandbox body plans.");
            var bodies = new HashSet<BodyPlanSO>();
            for (int i = 0; i < plans.arraySize; i++)
            {
                var body = plans.GetArrayElementAtIndex(i).objectReferenceValue as BodyPlanSO;
                if (body == null || !bodies.Add(body)) throw new InvalidOperationException("Missing or duplicate sandbox body plan.");
                var slots = ReadVisibleSlots(body);
                string key = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(body));
                if (string.IsNullOrEmpty(key)) throw new InvalidOperationException("Body plan is not a persistent asset: " + body.name);
                var rig = Create<CharacterRenderRigSO>(Art + "/Rig " + key + ".asset", data =>
                {
                    data.FindProperty("bodyPlan").objectReferenceValue = body;
                    var pieces = data.FindProperty("bodyPieces"); pieces.arraySize = slots.Count;
                    var anchors = data.FindProperty("anchors"); anchors.arraySize = slots.Count;
                    for (int j = 0; j < slots.Count; j++)
                    {
                        var slot = slots[j];
                        if (slot.Kind == "torso") data.FindProperty("medicalStatusSlot").objectReferenceValue = slot.Slot;
                        var piece = pieces.GetArrayElementAtIndex(j);
                        piece.FindPropertyRelative("slot").objectReferenceValue = slot.Slot;
                        piece.FindPropertyRelative("sprite").objectReferenceValue = sprites["skin-" + slot.Kind];
                        piece.FindPropertyRelative("position").vector2Value = slot.Position;
                        piece.FindPropertyRelative("scale").vector2Value = Vector2.one;
                        piece.FindPropertyRelative("band").intValue = slot.Band;
                        var anchor = anchors.GetArrayElementAtIndex(j);
                        anchor.FindPropertyRelative("slot").objectReferenceValue = slot.Slot;
                        anchor.FindPropertyRelative("position").vector2Value = slot.Position;
                    }
                });
                using (var rigData = new SerializedObject(rig))
                    if (rigData.FindProperty("bodyPlan").objectReferenceValue != body)
                        throw new InvalidOperationException("Existing render rig points to another body: " + rig.name);
                rigs.Add(rig);
                for (int equipmentIndex = 0; equipmentIndex < definitions.Length; equipmentIndex++)
                {
                    var definition = definitions[equipmentIndex];
                    var pieces = ClothingPieces(equipmentIndex, slots, sprites);
                    appearances.Add(Create<EquipmentAppearanceSO>(Art + "/" + definition.Id.Replace(':', '-') + " " + key + ".asset", data =>
                    {
                        data.FindProperty("equipment").objectReferenceValue = definition;
                        data.FindProperty("rig").objectReferenceValue = rig;
                        var list = data.FindProperty("pieces"); list.arraySize = pieces.Count;
                        for (int j = 0; j < pieces.Count; j++)
                        {
                            var source = pieces[j]; var piece = list.GetArrayElementAtIndex(j);
                            piece.FindPropertyRelative("slot").objectReferenceValue = source.Slot;
                            piece.FindPropertyRelative("sprite").objectReferenceValue = source.Sprite;
                            piece.FindPropertyRelative("offset").vector2Value = source.Offset;
                            piece.FindPropertyRelative("scale").vector2Value = Vector2.one;
                            piece.FindPropertyRelative("band").intValue = source.Band;
                            piece.FindPropertyRelative("selectedMountOnly").boolValue = false;
                            piece.FindPropertyRelative("mountIndex").intValue = source.MountIndex;
                        }
                    }));
                }
            }
            WorldHealthSilhouetteAuthoring.EnsureAssets();
            var catalog = Create<CharacterAppearanceCatalogSO>(CatalogPath, data =>
            {
                References(data.FindProperty("rigs"), rigs);
                References(data.FindProperty("appearances"), appearances);
            });
            // Existing catalogs are preserved; reject an incomplete installation instead of replacing user content.
            using var catalogData = new SerializedObject(catalog);
            RequireReferences(catalogData.FindProperty("rigs"), rigs, catalog.name);
            RequireReferences(catalogData.FindProperty("appearances"), appearances, catalog.name);
            var grid = Require<DungeonStory.World.Authoring.GridDefinitionSO>(WorldContentAssetSetup.GridAsset);
            using var gridData = new SerializedObject(grid);
            var assigned = gridData.FindProperty("characterAppearance");
            if (assigned.objectReferenceValue != null && assigned.objectReferenceValue != catalog)
                throw new InvalidOperationException("Existing world uses another character appearance catalog; preserve that configuration.");
            assigned.objectReferenceValue = catalog;
            gridData.ApplyModifiedPropertiesWithoutUndo();
            AssetDatabase.SaveAssetIfDirty(grid);
        }

        private static List<SlotArt> ReadVisibleSlots(BodyPlanSO body)
        {
            var kinds = new Dictionary<BodyAttachmentKindSO, string>();
            foreach (var kind in new[] { "torso", "head", "arm", "hand", "leg" })
                kinds.Add(Require<BodyAttachmentKindSO>(Root + "/Attachment " + kind + ".asset"), kind);
            var groups = new Dictionary<string, List<BodySlotSO>>(StringComparer.Ordinal);
            using var data = new SerializedObject(body);
            var slots = data.FindProperty("slots");
            for (int i = 0; i < slots.arraySize; i++)
            {
                var slot = slots.GetArrayElementAtIndex(i).objectReferenceValue as BodySlotSO;
                if (slot == null) throw new InvalidOperationException("Missing body slot on " + body.name);
                using var slotData = new SerializedObject(slot);
                var attachments = slotData.FindProperty("attachments");
                string selected = null;
                for (int j = 0; j < attachments.arraySize; j++)
                {
                    var attachment = attachments.GetArrayElementAtIndex(j).objectReferenceValue as BodyAttachmentKindSO;
                    if (attachment == null) throw new InvalidOperationException("Missing body attachment on " + slot.name);
                    if (!kinds.TryGetValue(attachment, out var kind)) continue;
                    if (selected != null) throw new InvalidOperationException("Ambiguous visible body attachment on " + slot.name);
                    selected = kind;
                }
                if (selected == null) continue; // Internal organs have no visible attachment and no body artwork.
                if (!groups.TryGetValue(selected, out var group)) groups.Add(selected, group = new List<BodySlotSO>());
                group.Add(slot);
            }
            if (!groups.ContainsKey("torso")) throw new InvalidOperationException("No explicit torso attachment on " + body.name);
            var result = new List<SlotArt>();
            foreach (var group in groups)
                for (int i = 0; i < group.Value.Count; i++)
                {
                    var position = Position(group.Key, i, group.Value.Count);
                    result.Add(new SlotArt { Slot = group.Value[i], Kind = group.Key, Position = position,
                        Band = group.Key == "arm" || group.Key == "hand" ? (position.x < 0 ? 0 : 20) : group.Key == "leg" ? 5 : 10 });
                }
            return result;
        }

        private static Vector2 Position(string kind, int index, int count)
        {
            float spread = count == 1 ? 0 : (index / (float)(count - 1) - .5f);
            switch (kind)
            {
                case "torso": return new Vector2(spread * .35f, .48f);
                case "head": return new Vector2(spread * .35f, .83f);
                case "arm": return new Vector2(spread * .48f, .47f);
                case "hand": return new Vector2(spread * .48f, .25f);
                case "leg": return new Vector2(spread * .32f, .12f);
                default: throw new InvalidOperationException("Unknown debug-art attachment " + kind);
            }
        }

        private static List<PieceArt> ClothingPieces(int equipment, List<SlotArt> slots, Dictionary<string, Sprite> sprites)
        {
            var result = new List<PieceArt>();
            if (equipment == 4)
            {
                // One blade follows binding zero; the second hand is a usage requirement, not a second sword.
                result.Add(new PieceArt(null, sprites["longsword"], new Vector2(.04f, .14f), 30, 0));
                return result;
            }
            foreach (var slot in slots)
            {
                if (slot.Kind == "torso")
                {
                    string sprite = equipment == 0 ? "underwear" : equipment == 1 ? "shirt" : equipment == 2 ? "cuirass" : "coat-open";
                    result.Add(new PieceArt(slot.Slot, sprites[sprite], equipment == 0 ? new Vector2(0, -.14f) : Vector2.zero, slot.Band));
                }
                else if (slot.Kind == "arm" && (equipment == 1 || equipment == 3))
                    result.Add(new PieceArt(slot.Slot, sprites[equipment == 1 ? "shirt-sleeve" : "coat-sleeve"], Vector2.zero, slot.Band));
            }
            return result;
        }

        private static Dictionary<string, Sprite> EnsureAtlas()
        {
            string path = Art + "/Equipment debug atlas.asset";
            var texture = AssetDatabase.LoadMainAssetAtPath(path);
            if (texture == null)
            {
                var atlas = new Texture2D(TileWidth * Columns, TileHeight * 2, TextureFormat.RGBA32, false)
                { name = "Equipment debug atlas", filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
                var pixels = new Color32[atlas.width * atlas.height];
                for (int i = 0; i < SpriteNames.Length; i++) Paint(pixels, atlas.width, i, SpriteNames[i]);
                atlas.SetPixels32(pixels); atlas.Apply(false, false);
                AssetDatabase.CreateAsset(atlas, path);
                for (int i = 0; i < SpriteNames.Length; i++)
                {
                    var sprite = Sprite.Create(atlas, new Rect(i % Columns * TileWidth, i / Columns * TileHeight, TileWidth, TileHeight),
                        new Vector2(.5f, .5f), 32, 0, SpriteMeshType.FullRect);
                    sprite.name = SpriteNames[i];
                    AssetDatabase.AddObjectToAsset(sprite, atlas);
                }
                AssetDatabase.SaveAssetIfDirty(atlas);
                texture = atlas;
            }
            if (texture is not Texture2D existing || existing.width != TileWidth * Columns ||
                existing.height != TileHeight * 2 || existing.filterMode != FilterMode.Point)
                throw new InvalidOperationException("Unexpected existing equipment debug atlas: " + path);
            var result = new Dictionary<string, Sprite>(StringComparer.Ordinal);
            foreach (var asset in AssetDatabase.LoadAllAssetsAtPath(path))
                if (asset is Sprite sprite && !result.TryAdd(sprite.name, sprite))
                    throw new InvalidOperationException("Duplicate equipment debug sprite " + sprite.name);
            foreach (var name in SpriteNames)
                if (!result.ContainsKey(name)) throw new InvalidOperationException("Missing equipment debug sprite " + name);
            return result;
        }

        private static void Paint(Color32[] pixels, int width, int index, string sprite)
        {
            int originX = index % Columns * TileWidth, originY = index / Columns * TileHeight;
            var skin = new Color32(226, 172, 126, 255);
            var blue = new Color32(50, 121, 224, 255);
            var red = new Color32(188, 43, 55, 255);
            void Box(int x, int y, int w, int h, Color32 color)
            {
                for (int dy = y; dy < y + h; dy++) for (int dx = x; dx < x + w; dx++)
                    pixels[(originY + dy) * width + originX + dx] = color;
            }
            switch (sprite)
            {
                case "skin-torso": Box(7, 9, 10, 14, skin); break;
                case "skin-head": Box(8, 12, 8, 8, skin); Box(9, 16, 1, 1, new Color32(47, 33, 29, 255)); break;
                case "skin-arm": Box(10, 9, 4, 14, skin); break;
                case "skin-hand": Box(10, 14, 4, 4, skin); break;
                case "skin-leg": Box(10, 9, 5, 14, skin); break;
                case "underwear": Box(7, 13, 10, 6, new Color32(245, 244, 231, 255)); break;
                case "shirt": Box(6, 8, 12, 16, blue); break;
                case "shirt-sleeve": Box(9, 14, 6, 10, blue); break;
                case "cuirass": Box(5, 8, 14, 16, new Color32(132, 143, 154, 255));
                    Box(7, 10, 1, 12, new Color32(194, 202, 211, 255)); break;
                case "coat-open": Box(4, 5, 5, 22, red); Box(15, 5, 5, 22, red); break;
                case "coat-sleeve": Box(8, 8, 8, 17, red); break;
                case "longsword": Box(11, 8, 2, 20, new Color32(209, 224, 235, 255));
                    Box(8, 8, 8, 2, new Color32(174, 131, 62, 255)); Box(11, 3, 2, 5, new Color32(95, 66, 43, 255)); break;
                default: throw new InvalidOperationException("Unknown equipment debug sprite " + sprite);
            }
        }

        private static T Create<T>(string path, Action<SerializedObject> initialize) where T : ScriptableObject
        {
            var existing = AssetDatabase.LoadMainAssetAtPath(path);
            if (existing != null || System.IO.File.Exists(path))
                return existing as T ?? throw new InvalidOperationException("Unexpected asset type at " + path);
            var asset = ScriptableObject.CreateInstance<T>();
            asset.name = System.IO.Path.GetFileNameWithoutExtension(path);
            try
            {
                using var data = new SerializedObject(asset);
                initialize(data); data.ApplyModifiedPropertiesWithoutUndo();
                AssetDatabase.CreateAsset(asset, path); AssetDatabase.SaveAssetIfDirty(asset);
                return asset;
            }
            catch
            {
                if (!AssetDatabase.Contains(asset)) Object.DestroyImmediate(asset);
                throw;
            }
        }
        private static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            string parent = System.IO.Path.GetDirectoryName(path).Replace('\\', '/');
            EnsureFolder(parent);
            if (string.IsNullOrEmpty(AssetDatabase.CreateFolder(parent, System.IO.Path.GetFileName(path))))
                throw new InvalidOperationException("Could not create equipment appearance folder " + path);
        }
        private static void References<T>(SerializedProperty list, List<T> values) where T : Object
        {
            list.arraySize = values.Count;
            for (int i = 0; i < values.Count; i++) list.GetArrayElementAtIndex(i).objectReferenceValue = values[i];
        }
        private static void RequireReferences<T>(SerializedProperty list, List<T> values, string owner) where T : Object
        {
            foreach (var value in values)
            {
                bool found = false;
                for (int i = 0; i < list.arraySize; i++) if (list.GetArrayElementAtIndex(i).objectReferenceValue == value) found = true;
                if (!found) throw new InvalidOperationException("Existing appearance catalog is missing " + value.name + " on " + owner);
            }
        }
    }
}
