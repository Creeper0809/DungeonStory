using System;
using System.IO;
using System.Linq;
using DungeonStory.World.Content;
using DungeonStory.World.Presentation;
using UnityEditor;
using UnityEngine;

namespace DungeonStory.World.Editor
{
    // Rebinds existing identities to authored body/clothing parts. No runtime species branches.
    internal static class CurrentCharacterBodyAuthoring
    {
        private const string Art = "Assets/Art/Characters/CurrentBodies/";
        private const string Styles = "Assets/Settings/World/CharacterAppearance/";
        private const string Equipment = "Assets/Settings/World/SandboxContent/Equipment/";
        private const string Slots = "Assets/Settings/World/SandboxContent/Human body slots/";
        private const string Source = "Z:/01_Project/01_Aseprite/작업물_모음/";

        [MenuItem("DungeonStory/Art/Connect Current Character Bodies")]
        public static void Install()
        {
            if (File.Exists(CurrentSpeciesAuthoring.Root + "manifest.json"))
            { CurrentSpeciesAuthoring.Install(); return; }
            Directory.CreateDirectory(Art);
            foreach (string sex in new[] { "female", "male" })
            {
                string parts = Source + (sex == "female" ? "94_기본체형_다리모음_발유지/Parts/" : "96_남성_어깨와옷윤곽/01_남성_기본/Parts/");
                foreach (string part in new[] { "Body", "Hand_far", "Hand_near", "Top", "Pants", "Shoes" })
                {
                    string target = Art + sex + "-" + part + ".png";
                    File.Copy(parts + part + ".png", target, true);
                    var pixels = ReadPng(target);
                    int material = part is "Top" or "Pants" ? 1 : part == "Shoes" ? 3 : 0;
                    var colors = pixels.Where(p => p.a > 0).Distinct().OrderBy(p => Luminance(p)).ToArray();
                    var data = new Color32[pixels.Length];
                    for (int i = 0; i < data.Length; i++)
                    {
                        int rank = Array.IndexOf(colors, pixels[i]);
                        // Keep authored dark outlines fixed; dyed fills use the shared three-tone LUT.
                        bool fill = material > 0 && pixels[i].a > 0 && Luminance(pixels[i]) > 55;
                        int tone = colors.Length < 2 ? 1 : Math.Min(2, Math.Max(0, rank * 3 / colors.Length));
                        data[i] = new Color32(255, (byte)(fill ? material : 0), (byte)tone, pixels[i].a);
                    }
                    WritePng(target.Replace(".png", "-data.png"), data);
                }
            }
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            foreach (string path in Directory.GetFiles(Art, "*.png")) Import(path.Replace('\\', '/'));
            var pants = Garment("Trousers", "trousers", "바지", 21, 450);
            var shoes = Garment("Shoes", "shoes", "신발", 22, 500);
            var shirt = Require<EquipmentDefinitionSO>(Equipment + "Shirt.asset");
            foreach (string species in new[] { "human", "beastfolk" })
                foreach (string sex in new[] { "female", "male" })
                {
                    using var so = new SerializedObject(Require<CharacterVisualStyleSO>(Styles + species + "_" + sex + "_legacy128 style.asset"));
                    var body = so.FindProperty("body");
                    // Existing species-specific head/tail and their palette contracts remain intact.
                    int torso = -1;
                    for (int i = 0; i < body.arraySize; i++)
                        if (body.GetArrayElementAtIndex(i).FindPropertyRelative("stage").intValue == 3) { torso = i; break; }
                    if (torso < 0) throw new InvalidDataException("Missing original body on " + so.targetObject.name);
                    SetLayer(body.GetArrayElementAtIndex(torso), sex, "Body", 3, null, false);
                    RemoveHand(body, sex, "Hand_far");
                    RemoveHand(body, sex, "Hand_near");
                    Outfit(so.FindProperty("outfits"), shirt, sex, "Top");
                    Outfit(so.FindProperty("outfits"), pants, sex, "Pants");
                    Outfit(so.FindProperty("outfits"), shoes, sex, "Shoes");
                    so.FindProperty("pivot").vector2Value = new Vector2(55.5f / 128, 4f / 128);
                    so.FindProperty("displayScale").floatValue = 2;
                    Save(so);
                }
            using (var so = new SerializedObject(Require<EquipmentCatalogSO>(Equipment + "Equipment catalog.asset")))
            { Merge(so.FindProperty("definitions"), pants); Merge(so.FindProperty("definitions"), shoes); Save(so); }
            using (var so = new SerializedObject(Require<CharacterAppearanceCatalogSO>("Assets/Scripts/World/Presentation/Resources/EquipmentAppearanceCatalog.asset")))
            {
                var rigs = so.FindProperty("rigs");
                for (int i = 0; i < rigs.arraySize; i++)
                {
                    var rig = (CharacterRenderRigSO)rigs.GetArrayElementAtIndex(i).objectReferenceValue;
                    foreach (var pair in new[] { (pants, "Pants"), (shoes, "Shoes") })
                    {
                        var art = Create<EquipmentAppearanceSO>("Appearance/Current " + pair.Item2 + " " + rig.name, edit =>
                        {
                            edit.FindProperty("equipment").objectReferenceValue = pair.Item1;
                            edit.FindProperty("rig").objectReferenceValue = rig;
                            var pieces = edit.FindProperty("pieces"); pieces.arraySize = 1;
                            var piece = pieces.GetArrayElementAtIndex(0);
                            piece.FindPropertyRelative("sprite").objectReferenceValue = Require<Sprite>(Art + "female-" + pair.Item2 + ".png");
                            piece.FindPropertyRelative("scale").vector2Value = Vector2.one;
                            piece.FindPropertyRelative("mountIndex").intValue = 0;
                        });
                        Merge(so.FindProperty("appearances"), art);
                    }
                }
                Save(so);
            }
            foreach (string path in new[] { "Assets/Settings/World/SandboxContent/WorldCatalog.asset", "Assets/Settings/World/Demo/DemoCatalog.asset" })
            {
                using var so = new SerializedObject(Require<WorldContentCatalogSO>(path));
                Merge(so.FindProperty("items"), pants.Item); Merge(so.FindProperty("items"), shoes.Item); Save(so);
            }
            using (var so = new SerializedObject(Require<DemoScenarioSO>("Assets/Settings/World/Demo/DemoScenario.asset")))
            { Merge(so.FindProperty("personalEquipment"), pants.Item); Merge(so.FindProperty("personalEquipment"), shoes.Item); Save(so); }
            AssetDatabase.SaveAssets();
        }

        private static EquipmentDefinitionSO Garment(string name, string id, string label, int order, int mass)
        {
            var item = Create<WorldItemSO>(name + " item", so =>
            {
                so.FindProperty("id").stringValue = "equipment-item:clothing:" + id;
                so.FindProperty("displayName").stringValue = label;
                so.FindProperty("handling").intValue = 1; so.FindProperty("unitMassGrams").intValue = mass;
            });
            var layer = Create<EquipmentWearLayerSO>("Layer " + id, so =>
            {
                so.FindProperty("id").stringValue = "gear-layer:" + id;
                so.FindProperty("label").stringValue = label;
                so.FindProperty("order").intValue = order; so.FindProperty("capacity").intValue = 1;
            });
            return Create<EquipmentDefinitionSO>(name, so =>
            {
                so.FindProperty("id").stringValue = "gear:" + id; so.FindProperty("label").stringValue = label;
                so.FindProperty("item").objectReferenceValue = item; so.FindProperty("layer").objectReferenceValue = layer;
                var mounts = so.FindProperty("mounts"); mounts.arraySize = 1;
                var mount = mounts.GetArrayElementAtIndex(0);
                mount.FindPropertyRelative("kind").objectReferenceValue = Require<BodyAttachmentKindSO>(Equipment + "Attachment leg.asset");
                mount.FindPropertyRelative("count").intValue = 1; mount.FindPropertyRelative("minimumFunction").floatValue = 0;
            });
        }
        private static void RemoveHand(SerializedProperty layers, string sex, string part)
        {
            var texture = Require<Texture2D>(Art + sex + "-" + part + ".png");
            for (int i = layers.arraySize - 1; i >= 0; i--)
                if (layers.GetArrayElementAtIndex(i).FindPropertyRelative("rgba").objectReferenceValue == texture)
                    layers.DeleteArrayElementAtIndex(i);
        }
        private static void SetLayer(SerializedProperty row, string sex, string part, int stage, string slot, bool keep)
        {
            row.FindPropertyRelative("rgba").objectReferenceValue = Require<Texture2D>(Art + sex + "-" + part + ".png");
            row.FindPropertyRelative("data").objectReferenceValue = Require<Texture2D>(Art + sex + "-" + part + "-data.png");
            row.FindPropertyRelative("occlusion").objectReferenceValue = null;
            row.FindPropertyRelative("occlusionAlpha").boolValue = false;
            row.FindPropertyRelative("stage").intValue = stage;
            row.FindPropertyRelative("requiredSlot").objectReferenceValue = slot == null ? null : Require<BodySlotSO>(Slots + slot + ".asset");
            row.FindPropertyRelative("keepShapeWhenOtherPartsMissing").boolValue = keep;
        }
        private static void Outfit(SerializedProperty list, EquipmentDefinitionSO equipment, string sex, string part)
        {
            int index = -1;
            for (int i = 0; i < list.arraySize; i++) if (list.GetArrayElementAtIndex(i).FindPropertyRelative("equipment").objectReferenceValue == equipment) index = i;
            if (index < 0) index = list.arraySize++;
            var row = list.GetArrayElementAtIndex(index);
            row.FindPropertyRelative("equipment").objectReferenceValue = equipment;
            row.FindPropertyRelative("clipping").intValue = 1;
            foreach (string key in new[] { "head", "back", "body" }) row.FindPropertyRelative(key + "Mask").objectReferenceValue = null;
            var layers = row.FindPropertyRelative("layers"); layers.arraySize = 1;
            SetLayer(layers.GetArrayElementAtIndex(0), sex, part, 4, null, false);
        }
        private static T Create<T>(string name, Action<SerializedObject> configure) where T : ScriptableObject
        {
            string path = Equipment + name + ".asset";
            var existing = AssetDatabase.LoadAssetAtPath<T>(path); if (existing) return existing;
            var asset = ScriptableObject.CreateInstance<T>();
            using var so = new SerializedObject(asset); configure(so); so.ApplyModifiedPropertiesWithoutUndo();
            AssetDatabase.CreateAsset(asset, path); return asset;
        }
        private static T Require<T>(string path) where T : UnityEngine.Object => AssetDatabase.LoadAssetAtPath<T>(path) ?? throw new InvalidDataException(path);
        private static void Save(SerializedObject so)
        {
            if (so.targetObject is CharacterVisualStyleSO) CharacterVisualMetadataAuthoring.UpgradeLegacy(so);
            so.ApplyModifiedPropertiesWithoutUndo(); EditorUtility.SetDirty(so.targetObject);
        }
        private static void Merge(SerializedProperty rows, UnityEngine.Object item)
        { for (int i = 0; i < rows.arraySize; i++) if (rows.GetArrayElementAtIndex(i).objectReferenceValue == item) return; int n = rows.arraySize++; rows.GetArrayElementAtIndex(n).objectReferenceValue = item; }
        private static float Luminance(Color32 c) => c.r * .2126f + c.g * .7152f + c.b * .0722f;
        private static Color32[] ReadPng(string path)
        {
            var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            try { if (!texture.LoadImage(File.ReadAllBytes(path)) || texture.width != 128 || texture.height != 128) throw new InvalidDataException(path); return texture.GetPixels32(); }
            finally { UnityEngine.Object.DestroyImmediate(texture); }
        }
        private static void WritePng(string path, Color32[] pixels)
        {
            var texture = new Texture2D(128, 128, TextureFormat.RGBA32, false);
            try { texture.SetPixels32(pixels); texture.Apply(); File.WriteAllBytes(path, texture.EncodeToPNG()); }
            finally { UnityEngine.Object.DestroyImmediate(texture); }
        }
        private static void Import(string path)
        {
            var importer = (TextureImporter)AssetImporter.GetAtPath(path);
            importer.textureType = path.EndsWith("-data.png", StringComparison.Ordinal) ? TextureImporterType.Default : TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Single; importer.spritePixelsPerUnit = 128;
            importer.isReadable = true;
            importer.sRGBTexture = !path.EndsWith("-data.png", StringComparison.Ordinal); importer.mipmapEnabled = false;
            importer.filterMode = FilterMode.Point; importer.textureCompression = TextureImporterCompression.Uncompressed;
            importer.alphaIsTransparency = false; importer.wrapMode = TextureWrapMode.Clamp;
            importer.SaveAndReimport();
        }
    }
}
