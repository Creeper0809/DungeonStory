using System;
using System.IO;
using System.Linq;
using DungeonStory.World.Content;
using DungeonStory.World.Presentation;
using UnityEditor;
using UnityEngine;

namespace DungeonStory.World.Editor
{
    internal static class SlimeSpeciesAuthoring
    {
        private const string Root = "Assets/Settings/World/Slime/";
        private const string Art = "Assets/Art/Characters/Slime/";
        private const string Sources = "Assets/Art/Characters/AuthoredRevisions/SourceContracts/";
        private const string Adult = Sources + "95_슬라임과남성_팔분리_다리모음/01_인간형슬라임/";
        private const string Young = Sources + "89_일반슬라임_흑백과피부염색/";
        private static readonly string[] Forms = { "slime/young-female", "slime/young-male", "slime/adult-female", "slime/adult-male" };

        internal static void UpdateContactAppearance()
        {
            var hands = new[] { Require<Texture2D>(Art+"Hand_far.png"), Require<Texture2D>(Art+"Hand_near.png") };
            string[] garments = { "Underwear", "Shirt", "Trousers", "Shoes" };
            float[] moisture = { .8f, .65f, .6f, .3f };
            var gear = garments.Select(n => Require<EquipmentDefinitionSO>("Assets/Settings/World/SandboxContent/Equipment/"+n+".asset")).ToArray();
            foreach (string sex in new[] { "female", "male" })
            {
                using var so = new SerializedObject(Require<CharacterVisualStyleSO>(Root+"Style slime_adult-"+sex+".asset"));
                var layers = so.FindProperty("body");
                for (int i=layers.arraySize-1;i>=0;i--)
                    if (hands.Contains(layers.GetArrayElementAtIndex(i).FindPropertyRelative("rgba").objectReferenceValue as Texture2D))
                        layers.DeleteArrayElementAtIndex(i);
                var outfits=so.FindProperty("outfits");
                for(int i=0;i<outfits.arraySize;i++)
                {
                    var row=outfits.GetArrayElementAtIndex(i);
                    int index=Array.IndexOf(gear,row.FindPropertyRelative("equipment").objectReferenceValue as EquipmentDefinitionSO);
                    if(index>=0) row.FindPropertyRelative("bodyContactWetness").floatValue=moisture[index];
                }
                Save(so);
            }
            AssetDatabase.SaveAssets();
        }

        [MenuItem("DungeonStory/World/Install Slime Species")]
        public static void Install()
        {
            if (File.Exists(CurrentSpeciesAuthoring.Root + "manifest.json"))
            { CurrentSpeciesAuthoring.Install(); return; }
            var body = SlimeBodyAuthoring.EnsureBody();
            var rig = SlimeBodyAuthoring.EnsureRig();
            Directory.CreateDirectory(Art);
            WritePixels("young", Young + "Parts/slime_grayscale.png", Young + "Dye/");
            foreach (string part in new[] { "Body", "Head", "Hand_far", "Hand_near" })
                WritePixels(part, Adult + "Parts/" + part + ".png", Adult + "Dye/" + part + "/");
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            foreach (string file in Directory.GetFiles(Art, "*.png")) Import(file.Replace('\\', '/'));
            var species = Create<CharacterSpeciesSO>("Slime species", so =>
            {
                so.FindProperty("id").stringValue = "slime";
                so.FindProperty("displayName").stringValue = "슬라임";
                so.FindProperty("body").objectReferenceValue = body;
                so.FindProperty("appearanceDyeLabel").stringValue = "몸빛";
                var forms = so.FindProperty("forms"); forms.arraySize = Forms.Length;
                for (int i = 0; i < Forms.Length; i++)
                {
                    forms.GetArrayElementAtIndex(i).FindPropertyRelative("id").stringValue = Forms[i];
                    forms.GetArrayElementAtIndex(i).FindPropertyRelative("sex").intValue = i % 2 + 1;
                }
                var ages = so.FindProperty("ageForms"); ages.arraySize = 2;
                for (int i = 0; i < 2; i++)
                {
                    var row = ages.GetArrayElementAtIndex(i);
                    row.FindPropertyRelative("minimumYears").doubleValue = i * 18;
                    row.FindPropertyRelative("femaleForm").stringValue = Forms[i * 2];
                    row.FindPropertyRelative("maleForm").stringValue = Forms[i * 2 + 1];
                }
            });
            var styles = Forms.Select((form, i) => Create<CharacterVisualStyleSO>("Style " + form.Replace('/', '_'), so =>
            {
                bool adult = i >= 2;
                so.FindProperty("species").objectReferenceValue = species;
                so.FindProperty("form").stringValue = form;
                so.FindProperty("palette").objectReferenceValue = Require<CharacterPaletteSO>("Assets/Settings/World/CharacterAppearance/Shared palette.asset");
                so.FindProperty("pivot").vector2Value = new Vector2((adult ? 55.5f : 62.5f) / 128, 4f / 128);
                so.FindProperty("displayScale").floatValue = 2;
                so.FindProperty("sourceFacesLeft").boolValue = true;
                var layers = so.FindProperty("body"); layers.arraySize = adult ? 2 : 1;
                if (adult)
                {
                    Layer(layers, 0, "Body", 3, "envelope");
                    Layer(layers, 1, "Head", 6, "core");
                }
                else Layer(layers, 0, "young", 3, "envelope");
                var regions = so.FindProperty("missingRegions"); regions.arraySize = 4;
                string[] slots = { "envelope", "core", "pseudopods", "locomotor" };
                for (int n = 0; n < slots.Length; n++)
                {
                    var region = regions.GetArrayElementAtIndex(n);
                    region.FindPropertyRelative("slot").objectReferenceValue = Require<BodySlotSO>(Root + "Slot " + slots[n] + ".asset");
                    // Required layers bind these regions; they keep their full authored silhouette.
                    var points = region.FindPropertyRelative("outline"); points.arraySize = 4;
                    Vector2[] bounds = { new(0, 0), new(128, 0), new(128, 128), new(0, 128) };
                    for (int p = 0; p < 4; p++) points.GetArrayElementAtIndex(p).vector2Value = bounds[p];
                }
            })).ToArray();
            foreach (string path in new[] { "Assets/Settings/World/SandboxContent/WorldCatalog.asset", "Assets/Settings/World/Demo/DemoCatalog.asset" })
            {
                using var so = new SerializedObject(Require<WorldContentCatalogSO>(path));
                Merge(so.FindProperty("bodyPlans"), body); Merge(so.FindProperty("species"), species); Save(so);
            }
            using (var so = new SerializedObject(Require<CharacterAppearanceCatalogSO>("Assets/Scripts/World/Presentation/Resources/EquipmentAppearanceCatalog.asset")))
            {
                Merge(so.FindProperty("rigs"), rig);
                foreach (var style in styles) Merge(so.FindProperty("styles"), style);
                Save(so);
            }
            using (var so = new SerializedObject(Require<DemoScenarioSO>("Assets/Settings/World/Demo/DemoScenario.asset")))
            {
                var chosen = so.FindProperty("startingSpecies");
                if (chosen.arraySize == 0)
                {
                    chosen.arraySize = so.FindProperty("partyCount").intValue;
                    for (int i = 0; i < chosen.arraySize; i++) chosen.GetArrayElementAtIndex(i).objectReferenceValue = null;
                    chosen.GetArrayElementAtIndex(chosen.arraySize - 1).objectReferenceValue = species;
                }
                var loadouts = so.FindProperty("speciesLoadouts"); bool present = false;
                for (int i = 0; i < loadouts.arraySize; i++) present |= loadouts.GetArrayElementAtIndex(i).FindPropertyRelative("species").objectReferenceValue == species;
                if (!present)
                {
                    int i = loadouts.arraySize++; var row = loadouts.GetArrayElementAtIndex(i);
                    row.FindPropertyRelative("species").objectReferenceValue = species;
                    row.FindPropertyRelative("items").arraySize = 0; // Unfitted clothes are not granted or silently drawn.
                }
                Save(so);
            }
            AssetDatabase.SaveAssets();
            Debug.Log("Slime content: continuous gel anatomy, age 0 blob / 18 humanoid, shared body dye, one demo starting resident.");
        }

        private static void Layer(SerializedProperty rows, int index, string key, int stage, string slot)
        {
            var row = rows.GetArrayElementAtIndex(index);
            row.FindPropertyRelative("rgba").objectReferenceValue = Require<Texture2D>(Art + key + ".png");
            row.FindPropertyRelative("data").objectReferenceValue = Require<Texture2D>(Art + key + "-data.png");
            row.FindPropertyRelative("stage").intValue = stage;
            row.FindPropertyRelative("requiredSlot").objectReferenceValue = Require<BodySlotSO>(Root + "Slot " + slot + ".asset");
            row.FindPropertyRelative("keepShapeWhenOtherPartsMissing").boolValue = true;
        }
        private static void WritePixels(string key, string grayscale, string dye)
        {
            if (File.Exists(Art + key + ".png") || File.Exists(Art + key + "-data.png"))
            {
                if (!File.Exists(Art + key + ".png") || !File.Exists(Art + key + "-data.png")) throw new InvalidDataException("Incomplete slime texture pair: " + key);
                return;
            }
            var gray = Read(grayscale); var mask = Read(dye + "skin_mask.png");
            var tone = Read(dye + "tone_index.png"); var fixedColors = Read(dye + "fixed_colors.png");
            var data = new Color32[gray.Length];
            for (int i = 0; i < gray.Length; i++)
            {
                bool skin = mask[i].r != 0 && gray[i].a != 0;
                if (skin && tone[i].r > 2) throw new InvalidDataException("Invalid slime tone: " + key);
                byte alpha = gray[i].a;
                // Keep the authored grayscale as Original; the existing material-4
                // channel applies the actor's selected body dye at composition time.
                gray[i] = skin ? gray[i] : fixedColors[i]; gray[i].a = alpha;
                data[i] = new Color32(255, skin ? (byte)4 : (byte)0, skin ? tone[i].r : (byte)0, alpha);
            }
            Write(Art + key + ".png", gray); Write(Art + key + "-data.png", data);
        }
        private static Color32[] Read(string path)
        {
            var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false, true);
            try { if (!texture.LoadImage(File.ReadAllBytes(path), false)) throw new InvalidDataException(path); return texture.GetPixels32(); }
            finally { UnityEngine.Object.DestroyImmediate(texture); }
        }
        private static void Write(string path, Color32[] pixels)
        {
            var texture = new Texture2D(128, 128, TextureFormat.RGBA32, false);
            try { texture.SetPixels32(pixels); texture.Apply(); File.WriteAllBytes(path, texture.EncodeToPNG()); }
            finally { UnityEngine.Object.DestroyImmediate(texture); }
        }
        private static void Import(string path)
        {
            var importer = (TextureImporter)AssetImporter.GetAtPath(path);
            importer.textureType = TextureImporterType.Default; importer.sRGBTexture = !path.EndsWith("-data.png", StringComparison.Ordinal);
            importer.isReadable = true; importer.mipmapEnabled = false; importer.filterMode = FilterMode.Point;
            importer.textureCompression = TextureImporterCompression.Uncompressed; importer.alphaIsTransparency = false;
            importer.wrapMode = TextureWrapMode.Clamp; importer.npotScale = TextureImporterNPOTScale.None;
            importer.SaveAndReimport();
        }
        private static T Create<T>(string name, Action<SerializedObject> configure) where T : ScriptableObject
        {
            var prior = AssetDatabase.LoadAssetAtPath<T>(Root + name + ".asset"); if (prior) return prior;
            var asset = ScriptableObject.CreateInstance<T>(); AssetDatabase.CreateAsset(asset, Root + name + ".asset");
            using var so = new SerializedObject(asset); configure(so); Save(so); return asset;
        }
        private static void Save(SerializedObject so)
        {
            if (so.targetObject is CharacterVisualStyleSO) CharacterVisualMetadataAuthoring.UpgradeLegacy(so);
            so.ApplyModifiedPropertiesWithoutUndo(); EditorUtility.SetDirty(so.targetObject);
        }
        private static T Require<T>(string path) where T : UnityEngine.Object => AssetDatabase.LoadAssetAtPath<T>(path) ?? throw new InvalidDataException(path);
        private static void Merge(SerializedProperty list, UnityEngine.Object value)
        {
            for (int i = 0; i < list.arraySize; i++) if (list.GetArrayElementAtIndex(i).objectReferenceValue == value) return;
            int next = list.arraySize++; list.GetArrayElementAtIndex(next).objectReferenceValue = value;
        }
    }
}
