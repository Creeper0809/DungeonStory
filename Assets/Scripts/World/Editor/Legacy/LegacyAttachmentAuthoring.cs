using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DungeonStory.World.Content;
using DungeonStory.World.Industry;
using UnityEditor;
using UnityEngine;

namespace DungeonStory.World.Editor
{
    // One-time extraction of legacy prop tags. Runtime rendering reads explicit item/slot data.
    public static class LegacyAttachmentAuthoring
    {
        private static readonly string[] Tags = { "#tablecloth", "#vase", "#bedside-keepsake" };
        private static readonly string[] Kinds = { "Tablecloth", "Vase", "Keepsake" };

        [MenuItem("DungeonStory/Legacy/Migrate Attachment Definitions")]
        public static void Migrate()
        {
            const string artPath = "Assets/Resources/FacilityArtCatalog.asset";
            var tablePaths = new[] { "Assets/Settings/World/SandboxContent/CommonsTable.asset",
                "Assets/Settings/World/SandboxContent/Quests/Quest dining table.asset" };
            foreach (string tablePath in tablePaths) AdjustLegacyTable(artPath, tablePath, false);
            var changes = new List<string>(Apply(Find<FacilityFurnishingSO>(), Find<WorldItemSO>(),
                AssetDatabase.LoadAssetAtPath<ScriptableObject>("Assets/Resources/WorldPropArt.asset")));
            foreach (string tablePath in tablePaths)
                if (AdjustLegacyTable(artPath, tablePath, true) && !changes.Contains(artPath)) changes.Add(artPath);
            Debug.Log("Attachment migration changed " + changes.Count + " assets:\n" + string.Join("\n", changes));
        }

        private static T[] Find<T>() where T : ScriptableObject => AssetDatabase
            .FindAssets("t:" + typeof(T).Name, new[] { "Assets/Settings/World" })
            .Select(AssetDatabase.GUIDToAssetPath).OrderBy(path => path, StringComparer.Ordinal)
            .Select(AssetDatabase.LoadAssetAtPath<T>).ToArray();

        private sealed class SlotChange
        {
            internal FacilityFurnishingSO Furnishing;
            internal int Index, Kind, Count;
        }

        private sealed class ItemChange
        {
            internal WorldItemSO Item;
            internal Sprite Sprite;
            internal string ProfilePath;
            internal Vector2 Anchor;
        }

        public static IReadOnlyList<string> Apply(FacilityFurnishingSO[] furnishings, WorldItemSO[] items, ScriptableObject legacyPropArt)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Migrate attachments outside Play mode.");
            if (furnishings == null || items == null || !legacyPropArt)
                throw new ArgumentException("Attachment migration needs furnishings, items and legacy prop art.");
            var legacy = new SerializedObject(legacyPropArt);
            var densityProperty = legacy.FindProperty("pixelsPerCell");
            var entries = legacy.FindProperty("entries");
            if (densityProperty == null || entries == null || !entries.isArray)
                throw new ArgumentException("Legacy art must expose pixelsPerCell and entries.");
            float density = densityProperty.floatValue;
            if (!float.IsFinite(density) || density <= 0)
                throw new ArgumentException("Legacy prop pixel density must be finite and positive.");
            var sprites = ReadSprites(entries);
            var anchors = Array.ConvertAll(sprites, ReadBottomContact);
            var slots = new List<SlotChange>();
            var itemKinds = new Dictionary<WorldItemSO, int>();
            var knownItems = new HashSet<WorldItemSO>(items);
            var itemChanges = new List<ItemChange>();
            var anchorChanges = new Dictionary<WorldSymbolProfileSO, Vector2>();
            var plannedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var furnishing in furnishings.Distinct())
            {
                RequireAsset(furnishing);
                var serialized = new SerializedObject(furnishing);
                var definitions = serialized.FindProperty("attachmentSlots");
                if (definitions == null || !definitions.isArray) throw new ArgumentException("Missing attachmentSlots on " + furnishing.name);
                for (int i = 0; i < definitions.arraySize; i++)
                {
                    var slot = definitions.GetArrayElementAtIndex(i);
                    int kind = LegacyKind(slot.FindPropertyRelative("tags"), furnishing.name);
                    if (kind < 0) continue;
                    slots.Add(new SlotChange { Furnishing = furnishing, Index = i, Kind = kind, Count = definitions.arraySize });
                    // Legacy rendering classified the slot, not necessarily the item's own tags.
                    // For example, keepsakes have no item tag but are explicitly allowed by bedside slots.
                    var allowed = slot.FindPropertyRelative("allowedItems");
                    for (int j = 0; j < allowed.arraySize; j++)
                    {
                        if (allowed.GetArrayElementAtIndex(j).objectReferenceValue is not WorldItemSO item || !knownItems.Contains(item))
                            throw new ArgumentException("Missing attachment item on " + furnishing.name + "/" + i);
                        if (itemKinds.TryGetValue(item, out int previous) && previous != kind)
                            throw new ArgumentException("Conflicting legacy slot art for " + item.name);
                        itemKinds[item] = kind;
                    }
                }
            }
            foreach (var item in items.Distinct())
            {
                string path = RequireAsset(item);
                int kind = LegacyKind(new SerializedObject(item).FindProperty("tags"), item.name);
                if (itemKinds.TryGetValue(item, out int slotKind))
                {
                    if (kind >= 0 && kind != slotKind) throw new ArgumentException("Conflicting item and slot art for " + item.name);
                    kind = slotKind;
                }
                if (kind < 0) continue;
                var appearance = item.Appearance;
                if (appearance && appearance.AttachmentSprite)
                {
                    if (appearance.AttachmentSprite != sprites[kind] || appearance.AttachmentPixelsPerCell != density)
                        throw new InvalidOperationException("Existing attachment art conflicts with legacy art for " + path);
                    Vector2 oldAnchor = appearance.AttachmentAnchor;
                    if (oldAnchor != anchors[kind])
                    {
                        if (oldAnchor != new Vector2(.5f, 0))
                            throw new InvalidOperationException("Existing attachment contact conflicts with PNG bounds for " + path);
                        RequireAsset(appearance);
                        anchorChanges[appearance] = anchors[kind];
                    }
                    continue;
                }
                string profilePath = Path.ChangeExtension(path, null) + ".Attachment.asset";
                if (!plannedPaths.Add(profilePath) || AssetDatabase.LoadMainAssetAtPath(profilePath))
                    throw new InvalidOperationException("Cannot create an item-specific attachment profile at " + profilePath);
                itemChanges.Add(new ItemChange { Item = item, Sprite = sprites[kind], ProfilePath = profilePath, Anchor = anchors[kind] });
            }

            // Validate all source references and collisions before changing any asset.
            var changed = new HashSet<string>(StringComparer.Ordinal);
            foreach (var change in itemChanges)
            {
                var profile = change.Item.Appearance ? UnityEngine.Object.Instantiate(change.Item.Appearance)
                    : ScriptableObject.CreateInstance<WorldSymbolProfileSO>();
                profile.name = change.Item.name + " Attachment";
                var serializedProfile = new SerializedObject(profile);
                serializedProfile.FindProperty("attachmentSprite").objectReferenceValue = change.Sprite;
                serializedProfile.FindProperty("attachmentPixelsPerCell").floatValue = density;
                serializedProfile.FindProperty("attachmentAnchor").vector2Value = change.Anchor;
                serializedProfile.ApplyModifiedPropertiesWithoutUndo();
                AssetDatabase.CreateAsset(profile, change.ProfilePath);
                var serializedItem = new SerializedObject(change.Item);
                serializedItem.FindProperty("appearance").objectReferenceValue = profile;
                serializedItem.ApplyModifiedPropertiesWithoutUndo();
                changed.Add(change.ProfilePath);
                changed.Add(AssetDatabase.GetAssetPath(change.Item));
            }
            foreach (var change in anchorChanges)
            {
                var serializedProfile = new SerializedObject(change.Key);
                serializedProfile.FindProperty("attachmentAnchor").vector2Value = change.Value;
                if (serializedProfile.ApplyModifiedPropertiesWithoutUndo()) changed.Add(AssetDatabase.GetAssetPath(change.Key));
            }
            foreach (var group in slots.GroupBy(row => row.Furnishing))
            {
                var serialized = new SerializedObject(group.Key);
                var definitions = serialized.FindProperty("attachmentSlots");
                foreach (var change in group)
                {
                    var slot = definitions.GetArrayElementAtIndex(change.Index);
                    bool cloth = change.Kind == 0;
                    int ownership = (int)(change.Kind == 2 ? AttachmentOwnershipScope.AssignedResident : AttachmentOwnershipScope.Facility);
                    // Legacy placement counted all slots, including the tablecloth.
                    var offset = cloth ? new Vector2(0, -.08f)
                        : new Vector2(change.Count > 1 ? -.2f + .4f * change.Index / (change.Count - 1) : 0,
                            change.Kind == 2 ? -.25f : -2 / density);
                    float depth = cloth ? .113f : .119f;
                    int alignment = (int)(cloth ? AttachmentAlignment.Center : AttachmentAlignment.BottomCenter);
                    var ownershipProperty = slot.FindPropertyRelative("ownership");
                    var offsetProperty = slot.FindPropertyRelative("displayOffset");
                    var depthProperty = slot.FindPropertyRelative("displayDepth");
                    var alignmentProperty = slot.FindPropertyRelative("alignment");
                    if (ownershipProperty.intValue != ownership) ownershipProperty.intValue = ownership;
                    if (offsetProperty.vector2Value != offset) offsetProperty.vector2Value = offset;
                    if (depthProperty.floatValue != depth) depthProperty.floatValue = depth;
                    if (alignmentProperty.intValue != alignment) alignmentProperty.intValue = alignment;
                }
                if (serialized.ApplyModifiedPropertiesWithoutUndo()) changed.Add(AssetDatabase.GetAssetPath(group.Key));
            }
            foreach (string path in changed) AssetDatabase.SaveAssetIfDirty(AssetDatabase.LoadMainAssetAtPath(path));
            return changed.OrderBy(path => path, StringComparer.Ordinal).ToArray();
        }

        private static Vector2 ReadBottomContact(Sprite sprite)
        {
            string path = AssetDatabase.GetAssetPath(sprite);
            if (string.IsNullOrEmpty(path) || !path.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("Legacy attachment sprite needs its source PNG: " + sprite.name);
            var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            try
            {
                if (!texture.LoadImage(File.ReadAllBytes(Path.GetFullPath(path))))
                    throw new ArgumentException("Cannot decode attachment PNG: " + path);
                Rect rect = sprite.rect;
                int left = Mathf.RoundToInt(rect.x), bottom = Mathf.RoundToInt(rect.y);
                int width = Mathf.RoundToInt(rect.width), height = Mathf.RoundToInt(rect.height);
                if (width <= 0 || height <= 0 || left < 0 || bottom < 0 || left + width > texture.width || bottom + height > texture.height)
                    throw new ArgumentException("Attachment sprite rect is outside source PNG: " + sprite.name);
                var pixels = texture.GetPixels32();
                int minX = width, maxX = -1, minY = height;
                for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                    if (pixels[(bottom + y) * texture.width + left + x].a > 0)
                    { minX = Math.Min(minX, x); maxX = Math.Max(maxX, x); minY = Math.Min(minY, y); }
                if (maxX < minX) throw new ArgumentException("Attachment sprite has no visible pixels: " + sprite.name);
                return new Vector2((minX + maxX + 1) * .5f / width, (float)minY / height);
            }
            finally { UnityEngine.Object.DestroyImmediate(texture); }
        }

        private static bool AdjustLegacyTable(string catalogPath, string definitionPath, bool apply)
        {
            var catalog = AssetDatabase.LoadAssetAtPath<ScriptableObject>(catalogPath);
            var definition = AssetDatabase.LoadAssetAtPath<FacilityBlueprintSO>(definitionPath);
            if (!catalog || !definition) throw new ArgumentException("Missing explicit legacy table migration inputs.");
            var serialized = new SerializedObject(catalog);
            var entries = serialized.FindProperty("entries");
            SerializedProperty selected = null;
            for (int i = 0; i < entries.arraySize; i++)
            {
                var entry = entries.GetArrayElementAtIndex(i);
                if (entry.FindPropertyRelative("definition").objectReferenceValue != definition) continue;
                if (selected != null) throw new ArgumentException("Duplicate legacy table art entry: " + definitionPath);
                selected = entry;
            }
            if (selected == null) throw new ArgumentException("Missing legacy table art entry: " + definitionPath);
            var origin = selected.FindPropertyRelative("detailOrigin");
            var width = selected.FindPropertyRelative("detailWidth");
            var target = new Vector2(0, .9375f);
            if (origin.vector2Value != new Vector2(0, .25f) && origin.vector2Value != target || width.floatValue != .55f && width.floatValue != .85f)
                throw new InvalidOperationException("Existing table surface settings conflict with the legacy migration: " + definitionPath);
            if (!apply || origin.vector2Value == target && width.floatValue == .85f) return false;
            origin.vector2Value = target;
            width.floatValue = .85f;
            if (!serialized.ApplyModifiedPropertiesWithoutUndo()) return false;
            AssetDatabase.SaveAssetIfDirty(catalog);
            return true;
        }

        private static Sprite[] ReadSprites(SerializedProperty entries)
        {
            var result = new Sprite[Kinds.Length];
            for (int i = 0; i < entries.arraySize; i++)
            {
                var entry = entries.GetArrayElementAtIndex(i);
                var kind = entry.FindPropertyRelative("kind");
                var sprite = entry.FindPropertyRelative("sprite");
                if (kind == null || sprite == null || kind.propertyType != SerializedPropertyType.Enum ||
                    kind.enumValueIndex < 0 || kind.enumValueIndex >= kind.enumNames.Length)
                    throw new ArgumentException("Invalid legacy prop art entry at " + i);
                int index = Array.IndexOf(Kinds, kind.enumNames[kind.enumValueIndex]);
                if (index < 0) continue;
                if (result[index] || sprite.objectReferenceValue is not Sprite value)
                    throw new ArgumentException("Duplicate or missing legacy prop sprite: " + Kinds[index]);
                result[index] = value;
            }
            for (int i = 0; i < result.Length; i++)
                if (!result[i]) throw new ArgumentException("Missing legacy prop sprite: " + Kinds[i]);
            return result;
        }

        private static int LegacyKind(SerializedProperty tags, string owner)
        {
            if (tags == null || !tags.isArray) throw new ArgumentException("Missing tags on " + owner);
            int result = -1;
            for (int i = 0; i < tags.arraySize; i++)
            {
                if (tags.GetArrayElementAtIndex(i).objectReferenceValue is not WorldTagSO tag)
                    throw new ArgumentException("Missing tag on " + owner);
                int kind = Array.IndexOf(Tags, tag.Key);
                if (kind < 0) continue;
                if (result >= 0 && result != kind) throw new ArgumentException("Conflicting legacy attachment tags on " + owner);
                result = kind;
            }
            return result;
        }

        private static string RequireAsset(UnityEngine.Object value)
        {
            string path = value ? AssetDatabase.GetAssetPath(value) : null;
            if (string.IsNullOrEmpty(path) || !path.EndsWith(".asset", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("Attachment migration inputs must be saved .asset definitions.");
            return path;
        }
    }
}
