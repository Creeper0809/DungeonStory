using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DungeonStory.World.Content;
using DungeonStory.World.Presentation;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DungeonStory.World.Editor
{
    // Imports authored layers into the existing appearance contracts. No live actor state is edited.
    internal static class CurrentSpeciesAuthoring
    {
        internal const string Root = "Assets/Art/Characters/CurrentSpecies/";
        private const string Styles = "Assets/Settings/World/CharacterAppearance/";
        [Serializable] private sealed class Manifest { public int schemaVersion, pixelsPerUnit; public Entry[] entries; }
        [Serializable] private sealed class Entry
        {
            public string id, species, sex, form, templateStyle, stylePath, speciesPath, speciesLabel, sourcePath;
            public float pivotX, pivotY;
            public Layer[] layers;
            public Appendage[] appendages;
            public Outfit[] outfits;
        }
        [Serializable] private sealed class Layer
        { public string rgbaPath, dataPath, group, slot, effects, wetSurface; public int stage; }
        [Serializable] private sealed class Appendage
        { public string kind, rgbaPath, dataPath, group, slot, effects; public float pivotX, pivotY; public bool behindBody; }
        [Serializable] private sealed class Outfit { public string equipmentPath; public int equipmentOrder; public Layer[] layers; }

        [MenuItem("DungeonStory/Art/Connect Current Species Artwork")]
        public static void Install()
        {
            var manifest = JsonUtility.FromJson<Manifest>(File.ReadAllText(Root + "manifest.json"));
            if (manifest.schemaVersion != 1 || manifest.pixelsPerUnit != 128 || manifest.entries == null || manifest.entries.Length == 0)
                throw new InvalidDataException("Invalid current species artwork manifest.");
            var paths = new Dictionary<string, bool>(StringComparer.Ordinal);
            var targets = new HashSet<string>(StringComparer.Ordinal);
            foreach (var entry in manifest.entries)
            {
                if (string.IsNullOrEmpty(entry.form) || string.IsNullOrEmpty(entry.species) || !targets.Add(StylePath(entry)))
                    throw new InvalidDataException("Missing/duplicate current species form: " + entry.id);
                Require<CharacterVisualStyleSO>(entry.templateStyle);
                foreach (var layer in entry.layers) Validate(layer);
                foreach (var app in entry.appendages ?? Array.Empty<Appendage>()) ValidateAppendage(app);
                foreach (var outfit in entry.outfits ?? Array.Empty<Outfit>())
                { Require<EquipmentDefinitionSO>(outfit.equipmentPath); foreach (var layer in outfit.layers) Validate(layer); }
            }
            foreach (var pair in paths) Import(pair.Key, pair.Value);
            var orders = new Dictionary<Object, int>();
            foreach (var entry in manifest.entries) foreach (var outfit in entry.outfits ?? Array.Empty<Outfit>())
            {
                if (outfit.equipmentOrder == 0) continue;
                using var equipment = new SerializedObject(Require<EquipmentDefinitionSO>(outfit.equipmentPath));
                Object layer = equipment.FindProperty("layer").objectReferenceValue;
                if (!layer || orders.TryGetValue(layer, out int previous) && previous != outfit.equipmentOrder)
                    throw new InvalidDataException("Conflicting authored wear layer order: " + outfit.equipmentPath);
                orders[layer] = outfit.equipmentOrder;
            }
            foreach (var order in orders)
            {
                using var data = new SerializedObject(order.Key);
                data.FindProperty("order").intValue = order.Value; Save(data);
            }
            var species = new Dictionary<string, CharacterSpeciesSO>();
            foreach (var entries in manifest.entries.GroupBy(e => e.species))
            {
                var first = entries.First(); string path = SpeciesPath(first);
                var definition = AssetDatabase.LoadAssetAtPath<CharacterSpeciesSO>(path);
                if (!definition)
                {
                    definition = ScriptableObject.CreateInstance<CharacterSpeciesSO>();
                    AssetDatabase.CreateAsset(definition, path);
                    using var data = new SerializedObject(definition);
                    data.FindProperty("id").stringValue = first.species;
                    data.FindProperty("displayName").stringValue = first.speciesLabel;
                    data.FindProperty("body").objectReferenceValue = Require<CharacterSpeciesSO>(Styles + "human species.asset").Body;
                    data.FindProperty("appearanceDyeLabel").stringValue = "머리";
                    var forms = data.FindProperty("forms"); forms.arraySize = entries.Count(); int i = 0;
                    foreach (var entry in entries)
                    {
                        var form = forms.GetArrayElementAtIndex(i++);
                        form.FindPropertyRelative("id").stringValue = entry.form;
                        form.FindPropertyRelative("sex").intValue = entry.sex == "female" ? 1 : entry.sex == "male" ? 2 : 0;
                    }
                    Save(data);
                }
                if (definition.Id != first.species) throw new InvalidDataException("Conflicting species identity at " + path);
                species.Add(first.species, definition);
            }
            var appearance = Require<CharacterAppearanceCatalogSO>("Assets/Scripts/World/Presentation/Resources/EquipmentAppearanceCatalog.asset");
            using var appearanceData = new SerializedObject(appearance);
            foreach (var entry in manifest.entries)
            {
                string path = StylePath(entry);
                var style = AssetDatabase.LoadAssetAtPath<CharacterVisualStyleSO>(path);
                bool created = !style;
                if (!style)
                {
                    style = Object.Instantiate(Require<CharacterVisualStyleSO>(entry.templateStyle));
                    AssetDatabase.CreateAsset(style, path);
                }
                if (!created && EditorUtility.IsDirty(style)) throw new InvalidOperationException("Save current style edits before import: " + path);
                using var data = new SerializedObject(style);
                data.FindProperty("species").objectReferenceValue = species[entry.species];
                data.FindProperty("form").stringValue = entry.form;
                data.FindProperty("pivot").vector2Value = new Vector2(entry.pivotX, entry.pivotY);
                SetLayers(data.FindProperty("body"), entry.layers, entry.species);
                SetAppendages(data.FindProperty("appendages"), entry.appendages, entry.species);
                var outfits = data.FindProperty("outfits");
                foreach (var authored in entry.outfits ?? Array.Empty<Outfit>())
                {
                    var equipment = Require<EquipmentDefinitionSO>(authored.equipmentPath);
                    int index = -1;
                    for (int i = 0; i < outfits.arraySize; i++)
                        if (outfits.GetArrayElementAtIndex(i).FindPropertyRelative("equipment").objectReferenceValue == equipment) index = i;
                    if (index < 0) throw new InvalidDataException("Unregistered fitted outfit in template: " + authored.equipmentPath);
                    SetLayers(outfits.GetArrayElementAtIndex(index).FindPropertyRelative("layers"), authored.layers, entry.species);
                }
                Save(data);
                Merge(appearanceData.FindProperty("styles"), style);
            }
            Save(appearanceData);
            foreach (string path in new[] { "Assets/Settings/World/Demo/DemoCatalog.asset", "Assets/Settings/World/SandboxContent/WorldCatalog.asset" })
            {
                using var data = new SerializedObject(Require<WorldContentCatalogSO>(path));
                foreach (var definition in species.Values) Merge(data.FindProperty("species"), definition);
                Save(data);
            }
            AssetDatabase.SaveAssets();
            if (species.ContainsKey("beastfolk")) BeastfolkDyeAuthoring.Rebuild();
            Debug.Log("CURRENT_SPECIES_ART=IMPORTED " + manifest.entries.Length + " existing/new forms; actor identities, dyes and equipment ownership retained.");

            void Validate(Layer layer)
            {
                AddPath(layer.rgbaPath, false); AddPath(layer.dataPath, true);
                if (!string.IsNullOrEmpty(layer.effects)) AddPath(layer.effects, true);
                if (!string.IsNullOrEmpty(layer.group)) Require<CharacterOcclusionGroupSO>("Assets/Settings/World/CharacterOcclusionGroups/" + layer.group + ".asset");
            }
            void ValidateAppendage(Appendage app)
            {
                AddPath(app.rgbaPath, false); AddPath(app.dataPath, true);
                if (!string.IsNullOrEmpty(app.effects)) AddPath(app.effects, true);
                if (!string.IsNullOrEmpty(app.group)) Require<CharacterOcclusionGroupSO>("Assets/Settings/World/CharacterOcclusionGroups/" + app.group + ".asset");
            }
            void AddPath(string relative, bool data)
            {
                string path = Root + relative;
                if (string.IsNullOrEmpty(relative) || !Path.GetFullPath(path).StartsWith(Path.GetFullPath(Root), StringComparison.OrdinalIgnoreCase) || !File.Exists(path))
                    throw new InvalidDataException("Missing/external artwork path: " + relative);
                if (paths.TryGetValue(path, out bool previous) && previous != data) throw new InvalidDataException("Conflicting texture roles: " + path);
                paths[path] = data;
            }
        }
        private static string SpeciesPath(Entry entry) => string.IsNullOrEmpty(entry.speciesPath) ? Styles + entry.species + " species.asset" : entry.speciesPath;
        private static string StylePath(Entry entry) => string.IsNullOrEmpty(entry.stylePath) ? Styles + entry.species + "_" + entry.sex + " current style.asset" : entry.stylePath;
        private static void SetLayers(SerializedProperty target, Layer[] layers, string species)
        {
            target.arraySize = layers.Length;
            for (int i = 0; i < layers.Length; i++)
            {
                var row = target.GetArrayElementAtIndex(i); var source = layers[i];
                row.FindPropertyRelative("rgba").objectReferenceValue = Require<Texture2D>(Root + source.rgbaPath);
                row.FindPropertyRelative("data").objectReferenceValue = Require<Texture2D>(Root + source.dataPath);
                row.FindPropertyRelative("occlusion").objectReferenceValue = null;
                row.FindPropertyRelative("occlusionAlpha").boolValue = false;
                row.FindPropertyRelative("effects").objectReferenceValue = string.IsNullOrEmpty(source.effects) ? null : Require<Texture2D>(Root + source.effects);
                row.FindPropertyRelative("occlusionGroup").objectReferenceValue = string.IsNullOrEmpty(source.group) ? null : Require<CharacterOcclusionGroupSO>("Assets/Settings/World/CharacterOcclusionGroups/" + source.group + ".asset");
                row.FindPropertyRelative("stage").intValue = source.stage;
                row.FindPropertyRelative("wetSurface").stringValue = source.wetSurface ?? string.Empty;
                string slot = source.slot;
                string slotPath = string.IsNullOrEmpty(slot) ? null : slot.StartsWith("Assets/", StringComparison.Ordinal) ? slot : species == "slime"
                    ? "Assets/Settings/World/Slime/Slot " + slot + ".asset" : "Assets/Settings/World/SandboxContent/Human body slots/" + slot + ".asset";
                row.FindPropertyRelative("requiredSlot").objectReferenceValue = slotPath == null ? null : Require<BodySlotSO>(slotPath);
                row.FindPropertyRelative("keepShapeWhenOtherPartsMissing").boolValue = slotPath != null;
            }
        }
        private static void SetAppendages(SerializedProperty target, Appendage[] appendages, string species)
        {
            if (target == null) return;
            int count = appendages?.Length ?? 0;
            target.arraySize = count;
            for (int i = 0; i < count; i++)
            {
                var row = target.GetArrayElementAtIndex(i); var source = appendages[i];
                int kind = source.kind switch
                {
                    "Tail" => (int)CharacterVisualStyleSO.AppendageKind.Tail,
                    "FarEar" => (int)CharacterVisualStyleSO.AppendageKind.FarEar,
                    "NearEar" => (int)CharacterVisualStyleSO.AppendageKind.NearEar,
                    _ => throw new InvalidDataException("Unknown appendage kind: " + source.kind)
                };
                row.FindPropertyRelative("kind").enumValueIndex = kind;
                row.FindPropertyRelative("rgba").objectReferenceValue = Require<Texture2D>(Root + source.rgbaPath);
                row.FindPropertyRelative("data").objectReferenceValue = Require<Texture2D>(Root + source.dataPath);
                row.FindPropertyRelative("effects").objectReferenceValue = string.IsNullOrEmpty(source.effects) ? null : Require<Texture2D>(Root + source.effects);
                row.FindPropertyRelative("occlusionGroup").objectReferenceValue = string.IsNullOrEmpty(source.group) ? null : Require<CharacterOcclusionGroupSO>("Assets/Settings/World/CharacterOcclusionGroups/" + source.group + ".asset");
                string slot = source.slot;
                string slotPath = string.IsNullOrEmpty(slot) ? null : slot.StartsWith("Assets/", StringComparison.Ordinal) ? slot : species == "slime"
                    ? "Assets/Settings/World/Slime/Slot " + slot + ".asset" : "Assets/Settings/World/SandboxContent/Human body slots/" + slot + ".asset";
                row.FindPropertyRelative("requiredSlot").objectReferenceValue = slotPath == null ? null : Require<BodySlotSO>(slotPath);
                row.FindPropertyRelative("pivotPixel").vector2Value = new Vector2(source.pivotX, source.pivotY);
                row.FindPropertyRelative("behindBody").boolValue = source.behindBody;
            }
        }
        internal static void Import(string path, bool data)
        {
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            var importer = (TextureImporter)AssetImporter.GetAtPath(path);
            importer.textureType = data ? TextureImporterType.Default : TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Single; importer.spritePixelsPerUnit = 128;
            importer.isReadable = true; importer.sRGBTexture = !data; importer.mipmapEnabled = false;
            importer.filterMode = FilterMode.Point; importer.textureCompression = TextureImporterCompression.Uncompressed;
            importer.alphaIsTransparency = false; importer.npotScale = TextureImporterNPOTScale.None;
            importer.wrapMode = TextureWrapMode.Clamp; importer.SaveAndReimport();
        }
        private static T Require<T>(string path) where T : Object => AssetDatabase.LoadAssetAtPath<T>(path) ?? throw new InvalidDataException("Missing " + typeof(T).Name + ": " + path);
        private static void Merge(SerializedProperty list, Object value)
        { for (int i = 0; i < list.arraySize; i++) if (list.GetArrayElementAtIndex(i).objectReferenceValue == value) return; list.GetArrayElementAtIndex(list.arraySize++).objectReferenceValue = value; }
        private static void Save(SerializedObject data)
        { if (data.ApplyModifiedPropertiesWithoutUndo()) EditorUtility.SetDirty(data.targetObject); }
    }
}
