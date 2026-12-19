using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DungeonStory.World.Content;
using DungeonStory.World.Presentation;
using UnityEditor;
using UnityEngine;

namespace DungeonStory.World.Editor
{
    // This importer authors content relationships only. Runtime composition belongs to Presentation.
    internal static class AsepriteCharacterAuthoring
    {
        private const string Art = "Assets/Art/Characters/Aseprite/";
        private const string Output = "Assets/Settings/World/CharacterAppearance";
        [MenuItem("DungeonStory/World/Enable Beastfolk Starting Dyes")]
        internal static void EnableBeastfolkDyes()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Leave Play before authoring.");
            var species = Require<CharacterSpeciesSO>(Output + "/beastfolk species.asset");
            if (species.Id != "beastfolk" || EditorUtility.IsDirty(species))
                throw new InvalidOperationException("Expected the saved beastfolk definition.");
            using var edit = new SerializedObject(species);
            EnableStartingDyes(edit);
            if (edit.ApplyModifiedPropertiesWithoutUndo()) AssetDatabase.SaveAssetIfDirty(species);
        }

        private static void EnableStartingDyes(SerializedObject edit)
        {
            edit.FindProperty("randomizeHairDye").boolValue = true;
            edit.FindProperty("randomizeClothDye").boolValue = true;
            edit.FindProperty("separateClothDyes").boolValue = true;
            edit.FindProperty("appearanceDyeLabel").stringValue = "머리·귀·꼬리";
        }

        [MenuItem("DungeonStory/World/Tune Shared Pixel Walk")]
        public static void TuneSharedPixelWalk()
        {
            var catalog = Require<CharacterAppearanceCatalogSO>("Assets/Scripts/World/Presentation/Resources/EquipmentAppearanceCatalog.asset");
            using var edit = new SerializedObject(catalog);
            edit.FindProperty("heightPixels").intValue = 1;
            edit.FindProperty("swayPixels").intValue = 0;
            edit.FindProperty("stopGraceSeconds").floatValue = .15f;
            edit.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(catalog);
            AssetDatabase.SaveAssets();
        }
        [Serializable] private sealed class Manifest { public int schemaVersion, pixelsPerUnit; public Variant[] variants; public Piece[] pieces; public Item[] items; public Palettes palettes; }
        [Serializable] private sealed class Variant { public string id, speciesId, sex, bodyId; public float pivotX, pivotY; public BodyPiece[] bodyPieces; }
        [Serializable] private sealed class BodyPiece { public string role, pieceId; }
        [Serializable] private sealed class Piece { public string id, rgbaPath, dataPath; }
        [Serializable] private sealed class Item { public string id; public ItemVariant[] variants; }
        [Serializable] private sealed class ItemVariant { public string variantId, headMaskPath, headMaskChannel, backMaskPath, backMaskChannel, bodyMaskPath, bodyMaskChannel; public Layer[] layers; }
        [Serializable] private sealed class Layer { public string pieceId, stage, occlusionPath, occlusionChannel; }
        [Serializable] private sealed class Palettes { public string basePath, dyePath; public string[] rampNames; }
        private static readonly string[] Stages = { "under_back", "back", "behind_body", "body", "front", "before_head", "head", "after_head" };
        private static readonly string[] Weapons = { "dagger", "longsword", "spear", "mace", "shortbow", "longbow", "crossbow", "javelin", "throwing-axe", "falchion", "warhammer", "halberd", "greatsword", "composite-bow", "windlass-crossbow", "handgonne", "matchlock-pistol", "arquebus", "siege-arbalest", "rune-blade", "mana-lance", "repeating-crossbow", "matchlock-long-gun", "sniper-arquebus", "heavy-matchlock", "shotgun", "powered-striking-gauntlet", "blacksteel-poleaxe", "estoc", "pollaxe", "rune-bow" };

        [MenuItem("DungeonStory/World/Fit Imported Character Scale")]
        public static void FitImportedCharacterScale()
        {
            var manifest = JsonUtility.FromJson<Manifest>(File.ReadAllText(Art + "manifest.json"));
            var pending = new List<SerializedObject>();
            foreach (var variant in manifest.variants)
            {
                var so = new SerializedObject(Require<CharacterVisualStyleSO>(Output + "/" + variant.id.Replace('/', '_') + " style.asset"));
                if (so.FindProperty("form").stringValue != variant.id)
                    throw new InvalidDataException("Conflicting character form: " + variant.id);
                var scale = so.FindProperty("displayScale");
                if (scale.floatValue != 1 && scale.floatValue != 2)
                    throw new InvalidDataException("Preserve custom display scale: " + variant.id);
                scale.floatValue = 2;
                pending.Add(so);
            }
            foreach (var so in pending) Save(so);
            AssetDatabase.SaveAssets();
            Debug.Log("CHARACTER_SCALE=PASS authored display scale 2; original PPU, foot pivot and grid unchanged.");
        }

        [MenuItem("DungeonStory/World/Install Aseprite Character Content")]
        public static void InstallContent()
        {
            var manifest = JsonUtility.FromJson<Manifest>(File.ReadAllText(Art + "manifest.json"));
            if (manifest.schemaVersion != 1 || manifest.pixelsPerUnit != 128 || manifest.variants.Length != 4)
                throw new InvalidDataException("Unsupported Aseprite character manifest.");
            var pieces = manifest.pieces.ToDictionary(p => p.id, StringComparer.Ordinal);
            var items = manifest.items.ToDictionary(p => p.id, StringComparer.Ordinal);
            EnsureFolder(Output);
            // Import every supplied map with the same lossless settings; no colour conversion on index/mask data.
            foreach (var path in Directory.GetFiles(Art, "*.png", SearchOption.AllDirectories))
            {
                string normalized = path.Replace('\\', '/');
                bool color = normalized.EndsWith("/rgba.png", StringComparison.Ordinal) || normalized.Contains("/Palettes/");
                ImportTexture(normalized, color, normalized.EndsWith("/rgba.png", StringComparison.Ordinal));
            }
            var palette = Create<CharacterPaletteSO>(Output + "/Shared palette.asset", out bool newPalette);
            if (newPalette)
            {
                var so = new SerializedObject(palette);
                so.FindProperty("baseColors").objectReferenceValue = Texture(manifest.palettes.basePath);
                so.FindProperty("dyeColors").objectReferenceValue = Texture(manifest.palettes.dyePath);
                var names = so.FindProperty("dyeNames"); names.arraySize = manifest.palettes.rampNames.Length;
                for (int i = 0; i < names.arraySize; i++) names.GetArrayElementAtIndex(i).stringValue = manifest.palettes.rampNames[i];
                Save(so);
            }
            var body = Require<BodyPlanSO>("Assets/Settings/World/SandboxContent/Human body.asset");
            var species = new Dictionary<string, CharacterSpeciesSO>(StringComparer.Ordinal);
            foreach (string id in new[] { "human", "beastfolk" })
            {
                var asset = Create<CharacterSpeciesSO>(Output + "/" + id + " species.asset", out bool created);
                if (created)
                {
                    var so = new SerializedObject(asset);
                    so.FindProperty("id").stringValue = id;
                    so.FindProperty("displayName").stringValue = id == "human" ? "인간" : "수인";
                    so.FindProperty("body").objectReferenceValue = body;
                    so.FindProperty("dyeCount").intValue = manifest.palettes.rampNames.Length;
                    if (id == "beastfolk") EnableStartingDyes(so);
                    var forms = so.FindProperty("forms"); var variants = manifest.variants.Where(v => v.speciesId == id).ToArray();
                    forms.arraySize = variants.Length;
                    for (int i = 0; i < variants.Length; i++)
                    {
                        var form = forms.GetArrayElementAtIndex(i);
                        form.FindPropertyRelative("id").stringValue = variants[i].id;
                        form.FindPropertyRelative("sex").intValue = variants[i].sex == "female" ? 1 : 2;
                    }
                    Save(so);
                }
                if (asset.Id != id || !asset.Body || asset.Body.Id != body.Id) throw new InvalidDataException("Conflicting species asset: " + asset.name);
                species.Add(id, asset);
            }
            var equipment = AssetDatabase.FindAssets("t:EquipmentDefinitionSO", new[] { "Assets/Settings/World/SandboxContent/Equipment" })
                .Select(g => AssetDatabase.LoadAssetAtPath<EquipmentDefinitionSO>(AssetDatabase.GUIDToAssetPath(g))).ToDictionary(e => e.Id, StringComparer.Ordinal);
            var styles = new List<CharacterVisualStyleSO>();
            foreach (var variant in manifest.variants)
            {
                var style = Create<CharacterVisualStyleSO>(Output + "/" + variant.id.Replace('/', '_') + " style.asset", out bool created);
                styles.Add(style);
                if (!created) continue;
                var so = new SerializedObject(style);
                so.FindProperty("species").objectReferenceValue = species[variant.speciesId];
                so.FindProperty("form").stringValue = variant.id;
                so.FindProperty("palette").objectReferenceValue = palette;
                so.FindProperty("pivot").vector2Value = new Vector2(variant.pivotX, variant.pivotY);
                so.FindProperty("displayScale").floatValue = 2;
                so.FindProperty("sourceFacesLeft").boolValue = true;
                var baseLayers = so.FindProperty("body"); baseLayers.arraySize = variant.bodyPieces.Length;
                int n = 0;
                foreach (var piece in variant.bodyPieces)
                    WriteLayer(baseLayers.GetArrayElementAtIndex(n++), pieces[piece.pieceId], piece.role == "back" ? 1 : piece.role == "head" ? 6 : 3, null, null);
                ConfigureBodyShapes(baseLayers);
                var outfits = so.FindProperty("outfits"); outfits.arraySize = equipment.Count;
                int index = 0;
                foreach (var definition in equipment.Values.OrderBy(e => e.Id, StringComparer.Ordinal))
                {
                    string item = ItemForEquipment(definition.Id, variant.sex);
                    var source = Resolve(items, variant, item);
                    var outfit = outfits.GetArrayElementAtIndex(index++);
                    outfit.FindPropertyRelative("equipment").objectReferenceValue = definition;
                    var layers = outfit.FindPropertyRelative("layers"); layers.arraySize = source.layers.Length;
                    for (int i = 0; i < layers.arraySize; i++)
                    {
                        var layer = source.layers[i]; WriteLayer(layers.GetArrayElementAtIndex(i), pieces[layer.pieceId], Stage(layer.stage), layer.occlusionPath, layer.occlusionChannel);
                    }
                    WriteMask(outfit, "head", source.headMaskPath, source.headMaskChannel);
                    WriteMask(outfit, "back", source.backMaskPath, source.backMaskChannel);
                    WriteMask(outfit, "body", source.bodyMaskPath, source.bodyMaskChannel);
                }
                WriteRegions(so.FindProperty("missingRegions"));
                Save(so);
            }
            foreach (string path in new[] { "Assets/Settings/World/SandboxContent/WorldCatalog.asset", "Assets/Settings/World/Demo/DemoCatalog.asset" })
            {
                var so = new SerializedObject(Require<WorldContentCatalogSO>(path));
                Merge(so.FindProperty("species"), species.Values.Cast<UnityEngine.Object>().ToArray());
                Connect(so.FindProperty("defaultSpecies"), species["beastfolk"]);
                Connect(so.FindProperty("hostileSpecies"), species["human"]);
                Save(so);
            }
            var catalog = new SerializedObject(Require<CharacterAppearanceCatalogSO>("Assets/Scripts/World/Presentation/Resources/EquipmentAppearanceCatalog.asset"));
            Connect(catalog.FindProperty("palette"), palette);
            Merge(catalog.FindProperty("styles"), styles.Cast<UnityEngine.Object>().ToArray()); Save(catalog);
            AssetDatabase.SaveAssets();
            Debug.Log("Aseprite character content installed: 2 species, 4 forms, lossless PPU 128 layers and authored missing-part regions.");
        }

        [MenuItem("DungeonStory/World/Repair Imported Character Bindings")]
        public static void RepairImportedBindings()
        {
            var human = Require<CharacterSpeciesSO>(Output + "/human species.asset");
            var beastfolk = Require<CharacterSpeciesSO>(Output + "/beastfolk species.asset");
            var palette = Require<CharacterPaletteSO>(Output + "/Shared palette.asset");
            var pending = new List<SerializedObject>();
            foreach (var species in new[] { human, beastfolk })
                foreach (string body in new[] { "female_legacy128", "male_legacy128" })
                {
                    string form = species.Id + "/" + body;
                    var so = new SerializedObject(Require<CharacterVisualStyleSO>(Output + "/" + form.Replace('/', '_') + " style.asset"));
                    if (so.FindProperty("species").objectReferenceValue != species || so.FindProperty("form").stringValue != form ||
                        so.FindProperty("palette").objectReferenceValue != palette)
                        throw new InvalidDataException("Custom character style relationships: " + so.targetObject.name);
                    var layers = so.FindProperty("body");
                    if (layers.arraySize < 3 || layers.GetArrayElementAtIndex(0).FindPropertyRelative("stage").intValue != 1 ||
                        layers.GetArrayElementAtIndex(1).FindPropertyRelative("stage").intValue != 3 ||
                        layers.GetArrayElementAtIndex(2).FindPropertyRelative("stage").intValue != 6)
                        throw new InvalidDataException("Custom character body layer arrangement: " + so.targetObject.name);
                    if (layers.arraySize > 3)
                    {
                        SerializedProperty underwear = null;
                        var outfits = so.FindProperty("outfits");
                        for (int i = 0; i < outfits.arraySize; i++)
                        {
                            var outfit = outfits.GetArrayElementAtIndex(i);
                            if ((outfit.FindPropertyRelative("equipment").objectReferenceValue as EquipmentDefinitionSO)?.Id == "gear:underwear")
                                underwear = outfit.FindPropertyRelative("layers");
                        }
                        if (underwear == null || layers.arraySize != 3 + underwear.arraySize)
                            throw new InvalidDataException("Custom base clothing on " + so.targetObject.name);
                        for (int i = 0; i < underwear.arraySize; i++)
                            foreach (string field in new[] { "rgba", "data" })
                                if (layers.GetArrayElementAtIndex(3+i).FindPropertyRelative(field).objectReferenceValue != underwear.GetArrayElementAtIndex(i).FindPropertyRelative(field).objectReferenceValue)
                                    throw new InvalidDataException("Custom base clothing pixels on " + so.targetObject.name);
                        layers.arraySize = 3;
                    }
                    ConfigureBodyShapes(layers);
                    pending.Add(so);
                }
            foreach (string path in new[] { "Assets/Settings/World/SandboxContent/WorldCatalog.asset", "Assets/Settings/World/Demo/DemoCatalog.asset" })
            {
                var so = new SerializedObject(Require<WorldContentCatalogSO>(path));
                var normal = so.FindProperty("defaultSpecies"); var hostile = so.FindProperty("hostileSpecies");
                bool reversed = normal.objectReferenceValue == human && hostile.objectReferenceValue == beastfolk;
                bool correct = normal.objectReferenceValue == beastfolk && hostile.objectReferenceValue == human;
                if (!reversed && !correct) throw new InvalidDataException("Custom population species bindings: " + path);
                if (reversed) { normal.objectReferenceValue = beastfolk; hostile.objectReferenceValue = human; }
                pending.Add(so);
            }
            var scenario = new SerializedObject(Require<DemoScenarioSO>("Assets/Settings/World/Demo/DemoScenario.asset"));
            var starting = scenario.FindProperty("personalEquipment");
            var items = AssetDatabase.FindAssets("t:WorldItemSO", new[] { "Assets/Settings/World/SandboxContent" })
                .Select(g => AssetDatabase.LoadAssetAtPath<WorldItemSO>(AssetDatabase.GUIDToAssetPath(g)))
                .Where(x => x.Id == "equipment-item:clothing:underwear" || x.Id == "equipment-item:clothing:shirt").ToArray();
            if (items.Length != 2) throw new InvalidDataException("Missing starting underwear/shirt items.");
            Merge(starting, items.Cast<UnityEngine.Object>().ToArray());
            pending.Add(scenario);
            // Validate the complete repair before applying any pending asset changes.
            foreach (var so in pending) if (so.hasModifiedProperties) Save(so);
            AssetDatabase.SaveAssets();
            Debug.Log("Imported character bindings repaired: beastfolk residents, human hostiles, parent-bound tail and hair layers.");
        }

        private static void ConfigureBodyShapes(SerializedProperty layers)
        {
            var torso = Require<BodySlotSO>("Assets/Settings/World/SandboxContent/Human body slots/torso.asset");
            var head = Require<BodySlotSO>("Assets/Settings/World/SandboxContent/Human body slots/head.asset");
            for (int i = 0; i < layers.arraySize; i++)
            {
                var layer = layers.GetArrayElementAtIndex(i);
                int stage = layer.FindPropertyRelative("stage").intValue;
                var required = layer.FindPropertyRelative("requiredSlot");
                var keep = layer.FindPropertyRelative("keepShapeWhenOtherPartsMissing");
                BodySlotSO expected = stage == 1 ? torso : stage == 6 ? head : null;
                if (required.objectReferenceValue && required.objectReferenceValue != expected || !expected && keep.boolValue)
                    throw new InvalidDataException("Custom character layer missing-part binding: " + layer.propertyPath);
                required.objectReferenceValue = expected;
                keep.boolValue = expected != null;
            }
        }

        private static string ItemForEquipment(string id, string sex)
        {
            if (id == "gear:underwear") return sex == "female" ? "legacy_341" : "male_underwear";
            if (id == "gear:shirt") return sex == "female" ? "legacy_154" : "male_adventure_top";
            if (id == "gear:cuirass") return "equipment_A08";
            if (id == "gear:coat") return "equipment_A21";
            int index = id == "gear:longsword" ? 1 : id.StartsWith("weapon:", StringComparison.Ordinal) ? Array.IndexOf(Weapons, id.Substring(7)) : -1;
            if (index < 0) throw new InvalidDataException("No authored Aseprite mapping for equipment " + id);
            return "equipment_W" + (index + 1).ToString("D2");
        }
        private static ItemVariant Resolve(Dictionary<string, Item> items, Variant variant, string item)
        {
            // Both species deliberately share this body anatomy. Shared clothing is explicitly selected here.
            foreach (string bundle in new[] { variant.speciesId, "beastfolk" }.Distinct())
                if (items.TryGetValue(bundle + "/" + item, out var found))
                {
                    var match = found.variants.SingleOrDefault(v => v.variantId == bundle + "/" + variant.bodyId);
                    if (match != null) return match;
                }
            throw new InvalidDataException("Missing authored item/form: " + item + " / " + variant.id);
        }
        private static int Stage(string stage)
        {
            int value = Array.IndexOf(Stages, stage); if (value < 0) throw new InvalidDataException("Unknown Aseprite stage " + stage); return value;
        }
        private static void WriteLayer(SerializedProperty target, Piece source, int stage, string mask, string channel)
        {
            target.FindPropertyRelative("rgba").objectReferenceValue = Texture(source.rgbaPath);
            target.FindPropertyRelative("data").objectReferenceValue = Texture(source.dataPath);
            target.FindPropertyRelative("stage").intValue = stage;
            target.FindPropertyRelative("occlusion").objectReferenceValue = Texture(mask);
            target.FindPropertyRelative("occlusionAlpha").boolValue = Alpha(channel);
        }
        private static void WriteMask(SerializedProperty target, string name, string path, string channel)
        {
            target.FindPropertyRelative(name + "Mask").objectReferenceValue = Texture(path);
            target.FindPropertyRelative(name + "Alpha").boolValue = Alpha(channel);
        }
        private static bool Alpha(string channel)
        {
            if (string.IsNullOrEmpty(channel) || channel == "r") return false;
            if (channel == "a") return true;
            throw new InvalidDataException("Unsupported mask channel " + channel);
        }
        private static void WriteRegions(SerializedProperty regions)
        {
            // Top-left pixel coordinates. Polygons follow the shared front-facing 128px anatomy.
            // Parent arm/torso/head polygons include their visible children, so removing a parent clips clothing too.
            var shapes = new Dictionary<string, Vector2[]>
            {
                ["head"] = Polygon(30,0, 81,0, 81,38, 63,38, 63,43, 44,43, 44,38, 30,38),
                ["torso"] = Polygon(42,38, 64,38, 65,51, 62,69, 66,87, 38,87, 40,68, 43,52),
                ["arm-right"] = Polygon(41,38, 46,42, 43,54, 39,63, 39,79, 30,81, 29,66, 35,53),
                ["hand-right"] = Polygon(29,69, 39,68, 40,81, 29,83),
                ["arm-left"] = Polygon(62,38, 68,40, 70,63, 73,73, 78,80, 69,83, 64,71, 63,54),
                ["hand-left"] = Polygon(67,69, 73,70, 79,82, 69,84),
                ["leg-right"] = Polygon(36,78, 53,78, 53,100, 57,128, 36,128),
                ["leg-left"] = Polygon(53,78, 68,78, 69,128, 56,128, 53,100)
            };
            regions.arraySize = shapes.Count; int i = 0;
            foreach (var entry in shapes)
            {
                var region = regions.GetArrayElementAtIndex(i++);
                region.FindPropertyRelative("slot").objectReferenceValue = Require<BodySlotSO>("Assets/Settings/World/SandboxContent/Human body slots/" + entry.Key + ".asset");
                var points = region.FindPropertyRelative("outline"); points.arraySize = entry.Value.Length;
                for (int p = 0; p < points.arraySize; p++) points.GetArrayElementAtIndex(p).vector2Value = entry.Value[p];
            }
        }
        private static Vector2[] Polygon(params float[] coordinates)
        {
            var points = new Vector2[coordinates.Length / 2];
            for (int i = 0; i < points.Length; i++) points[i] = new Vector2(coordinates[i * 2], coordinates[i * 2 + 1]);
            return points;
        }
        private static void ImportTexture(string path, bool color, bool sprite)
        {
            if (!(AssetImporter.GetAtPath(path) is TextureImporter importer)) { AssetDatabase.ImportAsset(path); importer = AssetImporter.GetAtPath(path) as TextureImporter; }
            if (!importer) throw new InvalidDataException("Missing texture importer " + path);
            importer.textureType = sprite ? TextureImporterType.Sprite : TextureImporterType.Default;
            importer.spriteImportMode = SpriteImportMode.Single; importer.spritePixelsPerUnit = 128;
            var settings = new TextureImporterSettings(); importer.ReadTextureSettings(settings);
            settings.spriteMeshType = SpriteMeshType.FullRect; importer.SetTextureSettings(settings);
            importer.sRGBTexture = color; importer.alphaIsTransparency = false;
            importer.isReadable = true; importer.mipmapEnabled = false; importer.filterMode = FilterMode.Point;
            importer.wrapMode = TextureWrapMode.Clamp; importer.textureCompression = TextureImporterCompression.Uncompressed;
            importer.npotScale = TextureImporterNPOTScale.None; importer.maxTextureSize = 2048;
            var platform = importer.GetDefaultPlatformTextureSettings(); platform.format = TextureImporterFormat.RGBA32;
            platform.textureCompression = TextureImporterCompression.Uncompressed; importer.SetPlatformTextureSettings(platform);
            importer.SaveAndReimport();
        }
        private static Texture2D Texture(string relative)
        {
            if (string.IsNullOrEmpty(relative)) return null;
            if (Path.IsPathRooted(relative) || relative.Contains("..")) throw new InvalidDataException("Invalid manifest texture path.");
            return Require<Texture2D>(Art + relative);
        }
        private static T Require<T>(string path) where T : UnityEngine.Object => AssetDatabase.LoadAssetAtPath<T>(path) ?? throw new InvalidDataException("Missing " + typeof(T).Name + ": " + path);
        private static T Create<T>(string path, out bool created) where T : ScriptableObject
        {
            var existing = AssetDatabase.LoadMainAssetAtPath(path);
            if (existing && !(existing is T)) throw new InvalidDataException("Conflicting asset type: " + path);
            created = !existing;
            if (existing) return (T)existing;
            var asset = ScriptableObject.CreateInstance<T>(); AssetDatabase.CreateAsset(asset, path); return asset;
        }
        private static void Connect(SerializedProperty target, UnityEngine.Object value)
        {
            if (target.objectReferenceValue && target.objectReferenceValue != value) throw new InvalidDataException("Existing custom relationship: " + target.propertyPath);
            target.objectReferenceValue = value;
        }
        private static void Merge(SerializedProperty array, UnityEngine.Object[] additions)
        {
            foreach (var value in additions)
            {
                bool exists = false;
                for (int i = 0; i < array.arraySize; i++) exists |= array.GetArrayElementAtIndex(i).objectReferenceValue == value;
                if (!exists) { int index = array.arraySize; array.arraySize++; array.GetArrayElementAtIndex(index).objectReferenceValue = value; }
            }
        }
        private static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            string parent = Path.GetDirectoryName(path).Replace('\\', '/'); EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
        }
        private static void Save(SerializedObject so)
        {
            if (so.targetObject is CharacterVisualStyleSO) CharacterVisualMetadataAuthoring.UpgradeLegacy(so);
            so.ApplyModifiedPropertiesWithoutUndo(); EditorUtility.SetDirty(so.targetObject);
        }
    }
}
