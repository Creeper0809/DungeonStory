using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DungeonStory.World.Content;
using UnityEditor;
using UnityEngine;

namespace DungeonStory.World.Editor
{
    public static class WorldPropsAuthoring
    {
        private const string Atlas = "Assets/Art/Items/WorldProps/world-props.png";
        private const string Folder = "Assets/Settings/World/WorldProps";
        private const string Catalog = "Assets/Settings/World/Demo/DemoCatalog.asset";
        private static readonly string[] Names = { "basket-empty", "basket-full", "package", "coin", "dish-full", "dish-half", "dish-low", "dish-empty", "spoon", "ladle", "equipment-bundle", "cart", "spring", "deposit", "rubble-0", "rubble-1", "tablecloth", "vase", "keepsake", "shore-collector" };
        [Serializable] private sealed class Slice { public string name; public int x, y, width, height; }
        [Serializable] private sealed class Manifest { public Slice[] slices; }

        [MenuItem("DungeonStory/Art/Install World Props")]
        public static void Install()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Install world props outside Play.");
            EnsureFolder(Folder);
            var sprites = Import();
            var art = AssetDatabase.LoadAssetAtPath<ScriptableObject>("Assets/Resources/WorldPropArt.asset");
            if (!art)
            {
                art = ScriptableObject.CreateInstance("DungeonStory.World.Presentation.WorldPropArtSO");
                if (!art) throw new InvalidOperationException("Missing WorldPropArtSO type.");
                AssetDatabase.CreateAsset(art, "Assets/Resources/WorldPropArt.asset");
            }
            using (var edit = new SerializedObject(art))
            {
                edit.FindProperty("pixelsPerCell").floatValue = 64;
                var entries = edit.FindProperty("entries"); entries.arraySize = Names.Length;
                for (int i = 0; i < Names.Length; i++)
                {
                    var entry = entries.GetArrayElementAtIndex(i);
                    entry.FindPropertyRelative("kind").intValue = i;
                    entry.FindPropertyRelative("sprite").objectReferenceValue = sprites[Names[i]];
                }
                edit.ApplyModifiedPropertiesWithoutUndo();
            }
            AddCollector(sprites["shore-collector"]);
            int count = ConnectItems(sprites);
            int grounded = ConnectGroundSprites();
            AssetDatabase.SaveAssets();
            Debug.Log($"WORLD_PROPS_ART=PASS sprites={sprites.Count}, itemConnections={count}, groundConnections={grounded}, Point/64PPU/uncompressed, existing carry art preserved");
        }

        public static void InstallBatch()
        {
            try { Install(); EditorApplication.Exit(0); }
            catch (Exception error) { Debug.LogException(error); EditorApplication.Exit(1); }
        }

        private static Dictionary<string, Sprite> Import()
        {
            var manifest = JsonUtility.FromJson<Manifest>("{\"slices\":" + File.ReadAllText(Path.ChangeExtension(Atlas, ".json")) + "}");
            if (manifest?.slices == null || manifest.slices.Length != Names.Length || !manifest.slices.Select(s => s.name).SequenceEqual(Names))
                throw new InvalidOperationException("World prop manifest must follow WorldPropKind order.");
            int width, height;
            var source = new Texture2D(2, 2);
            try
            {
                if (!ImageConversion.LoadImage(source, File.ReadAllBytes(Atlas), false))
                    throw new InvalidOperationException("Cannot read world prop atlas: " + Atlas);
                width = source.width; height = source.height;
            }
            finally { UnityEngine.Object.DestroyImmediate(source); }
            var slices = new SpriteMetaData[Names.Length];
            for (int i = 0; i < slices.Length; i++)
            {
                var s = manifest.slices[i];
                if (s.width <= 0 || s.height <= 0 || s.x < 0 || s.y < 0 || s.x + s.width > width || s.y + s.height > height)
                    throw new InvalidOperationException("Invalid world prop rectangle: " + s.name);
                slices[i] = new SpriteMetaData { name = s.name, rect = new Rect(s.x, height - s.y - s.height, s.width, s.height), alignment = (int)SpriteAlignment.Center, pivot = new Vector2(.5f, .5f) };
            }
            var sprites = NativePixelAtlasImporter.Import(Atlas, 64, slices, preserveExistingSlices: true);
            foreach (string name in Names) if (!sprites.ContainsKey(name)) throw new InvalidOperationException("Missing imported world prop: " + name);
            return sprites;
        }

        private static void AddCollector(Sprite sprite)
        {
            var catalog = AssetDatabase.LoadAssetAtPath<ScriptableObject>("Assets/Resources/FacilityArtCatalog.asset");
            if (!catalog) throw new InvalidOperationException("Missing facility artwork catalog.");
            var definition = AssetDatabase.LoadAssetAtPath<FacilityBlueprintSO>("Assets/Settings/World/WaterCycle/Shore collector.asset");
            if (!definition || definition.Id != "shore-water-collector") throw new InvalidOperationException("Missing shore collector definition.");
            using var edit = new SerializedObject(catalog);
            var entries = edit.FindProperty("entries");
            for (int i = 0; i < entries.arraySize; i++)
                if (entries.GetArrayElementAtIndex(i).FindPropertyRelative("definition").objectReferenceValue == definition) return;
            int index = entries.arraySize; entries.arraySize++;
            var entry = entries.GetArrayElementAtIndex(index);
            // Array growth copies the preceding class; create a fresh entry before configuring it.
            var entryType = catalog.GetType().GetNestedType("Entry", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);
            entry.boxedValue = Activator.CreateInstance(entryType, true);
            entry.FindPropertyRelative("definition").objectReferenceValue = definition;
            entry.FindPropertyRelative("body").objectReferenceValue = sprite;
            entry.FindPropertyRelative("pixelsPerCell").floatValue = 64;
            entry.FindPropertyRelative("floorPixel").vector2Value = new Vector2(sprite.rect.width * .5f, 2);
            edit.ApplyModifiedPropertiesWithoutUndo();
        }

        private static int ConnectItems(Dictionary<string, Sprite> sprites)
        {
            var catalog = AssetDatabase.LoadAssetAtPath<ScriptableObject>(Catalog);
            if (!catalog) throw new InvalidOperationException("Missing Demo catalog.");
            using var data = new SerializedObject(catalog);
            var equipmentItems = new HashSet<WorldItemSO>();
            var equipment = data.FindProperty("equipment").objectReferenceValue;
            if (equipment)
            {
                using var equipmentData = new SerializedObject(equipment);
                var definitions = equipmentData.FindProperty("definitions");
                for (int i = 0; i < definitions.arraySize; i++)
                {
                    var definition = definitions.GetArrayElementAtIndex(i).objectReferenceValue as EquipmentDefinitionSO;
                    if (!definition) throw new InvalidOperationException("Missing registered equipment definition.");
                    using var definitionData = new SerializedObject(definition);
                    var features = definitionData.FindProperty("features");
                    for (int f = 0; f < features.arraySize; f++)
                        if (features.GetArrayElementAtIndex(f).objectReferenceValue is WeaponSpecSO) equipmentItems.Add(definition.Item);
                }
            }
            var items = data.FindProperty("items"); int connected = 0;
            for (int i = 0; i < items.arraySize; i++)
            {
                var item = items.GetArrayElementAtIndex(i).objectReferenceValue as WorldItemSO;
                if (!item) throw new InvalidOperationException("Missing registered Demo item.");
                var original = item.Appearance;
                if (original)
                {
                    using var originalData = new SerializedObject(original);
                    if (originalData.FindProperty("carriedSprites").arraySize > 0) continue;
                }
                // Clone incomplete profiles so unrelated consumers keep their original definition.
                string key = original ? AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(original)) : equipmentItems.Contains(item) ? "Equipment bundle" : "Package";
                string path = Folder + "/" + key + ".asset";
                var profile = AssetDatabase.LoadAssetAtPath<WorldSymbolProfileSO>(path);
                if (!profile)
                {
                    profile = original ? UnityEngine.Object.Instantiate(original) : ScriptableObject.CreateInstance<WorldSymbolProfileSO>();
                    profile.name = original ? original.name + " carry" : key;
                    AssetDatabase.CreateAsset(profile, path);
                }
                using (var edit = new SerializedObject(profile))
                {
                    var carried = edit.FindProperty("carriedSprites");
                    if (carried.arraySize == 0)
                    {
                        carried.arraySize = 1;
                        carried.GetArrayElementAtIndex(0).objectReferenceValue = original && original.GroundSprite ? original.GroundSprite : sprites[equipmentItems.Contains(item) ? "equipment-bundle" : "package"];
                        edit.ApplyModifiedPropertiesWithoutUndo();
                    }
                }
                using var itemData = new SerializedObject(item);
                itemData.FindProperty("appearance").objectReferenceValue = profile;
                itemData.ApplyModifiedPropertiesWithoutUndo(); connected++;
            }
            return connected;
        }

        private static int ConnectGroundSprites()
        {
            var catalog = AssetDatabase.LoadAssetAtPath<ScriptableObject>(Catalog);
            using var data = new SerializedObject(catalog);
            var items = data.FindProperty("items");
            var seen = new HashSet<WorldSymbolProfileSO>();
            var groups = new Dictionary<string, List<(WorldSymbolProfileSO profile, string name, Rect rect)>>();
            for (int i = 0; i < items.arraySize; i++)
            {
                var item = (WorldItemSO)items.GetArrayElementAtIndex(i).objectReferenceValue;
                var profile = item.Appearance;
                if (!profile || profile.GroundSprite || !seen.Add(profile)) continue;
                var source = profile.ReadCarriedSprite(profile.CargoUnitsAtFull);
                if (!source) continue;
                string path = AssetDatabase.GetAssetPath(source);
                if (!groups.TryGetValue(path, out var group)) groups.Add(path, group = new());
                group.Add((profile, source.name, source.rect));
            }
            int connected = 0;
            foreach (var pair in groups)
            {
                if (pair.Key == Atlas)
                {
                    var authored = AssetDatabase.LoadAllAssetsAtPath(Atlas).OfType<Sprite>().ToDictionary(sprite => sprite.name);
                    foreach (var value in pair.Value)
                    {
                        using var edit = new SerializedObject(value.profile);
                        edit.FindProperty("groundSprite").objectReferenceValue = authored[value.name];
                        edit.ApplyModifiedPropertiesWithoutUndo(); connected++;
                    }
                    continue;
                }
                var importer = AssetImporter.GetAtPath(pair.Key) as TextureImporter;
                if (!importer || importer.spriteImportMode != SpriteImportMode.Multiple)
                    throw new InvalidOperationException("Ground crop requires a multiple-sprite texture: " + pair.Key);
                var slices = NativePixelAtlasImporter.ReadSlices(importer).ToList();
                var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                try
                {
                    if (!ImageConversion.LoadImage(texture, File.ReadAllBytes(pair.Key), false))
                        throw new InvalidOperationException("Cannot read source alpha: " + pair.Key);
                    var pixels = texture.GetPixels32(); bool changed = false;
                    foreach (var value in pair.Value)
                    {
                        string name = value.name + "-ground";
                        if (slices.Any(slice => slice.name == name)) continue;
                        var rect = value.rect;
                        int x0 = Mathf.RoundToInt(rect.x), y0 = Mathf.RoundToInt(rect.y);
                        int x1 = x0 + Mathf.RoundToInt(rect.width), y1 = y0 + Mathf.RoundToInt(rect.height);
                        int left = x1, right = x0 - 1, bottom = y1, top = y0 - 1;
                        for (int y = y0; y < y1; y++) for (int x = x0; x < x1; x++)
                        {
                            if (pixels[y * texture.width + x].a == 0) continue;
                            left = Math.Min(left, x); right = Math.Max(right, x);
                            bottom = Math.Min(bottom, y); top = Math.Max(top, y);
                        }
                        if (right < left) throw new InvalidOperationException("Empty carried sprite: " + value.name);
                        left = Math.Max(x0, left - 2); bottom = Math.Max(y0, bottom - 2);
                        right = Math.Min(x1 - 1, right + 2); top = Math.Min(y1 - 1, top + 2);
                        slices.Add(new SpriteMetaData { name = name, rect = new Rect(left, bottom, right - left + 1, top - bottom + 1), alignment = (int)SpriteAlignment.Center, pivot = new Vector2(.5f, .5f) });
                        changed = true;
                    }
                    if (changed)
                    {
                        NativePixelAtlasImporter.UpsertSlices(importer, slices);
                    }
                    var sprites = AssetDatabase.LoadAllAssetsAtPath(pair.Key).OfType<Sprite>().ToDictionary(sprite => sprite.name);
                    foreach (var value in pair.Value)
                    {
                        using var edit = new SerializedObject(value.profile);
                        edit.FindProperty("groundSprite").objectReferenceValue = sprites[value.name + "-ground"];
                        edit.ApplyModifiedPropertiesWithoutUndo(); connected++;
                    }
                }
                finally { UnityEngine.Object.DestroyImmediate(texture); }
            }
            return connected;
        }

        private static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            string parent = path.Substring(0, path.LastIndexOf('/')); EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, path.Substring(path.LastIndexOf('/') + 1));
        }
    }
}
