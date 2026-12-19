using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Content;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DungeonStory.World.Editor
{
    internal static class CultivationExpansionAuthoring
    {
        private const string SandboxRoot = "Assets/Settings/World/SandboxContent/";
        private const string CultFolder = SandboxRoot + "Cultivation/";
        private const string CropArtRoot = "Assets/Art/Plants/Crops/";
        private const string AnimalArtRoot = "Assets/Art/Animals/";

        private readonly struct CropSpec
        {
            public readonly string AssetPrefix;
            public readonly string CropAssetName;
            public readonly string CropId;
            public readonly string CropLabel;
            public readonly string ItemAssetName;
            public readonly string ItemId;
            public readonly string ItemLabel;
            public readonly int UnitMassGrams;
            public readonly bool IsFood;
            public readonly double PreservationSeconds;
            public readonly int HarvestUnits;
            public readonly double SproutSec;
            public readonly double GrowingSec;
            public readonly double RipeningSec;
            public readonly string RegrowStage;
            public readonly bool IsCaveCrop;
            public readonly string AtlasFile;
            public readonly Color MainColor;
            public readonly Color AccentColor;

            public CropSpec(
                string assetPrefix, string cropAssetName, string cropId, string cropLabel,
                string itemAssetName, string itemId, string itemLabel, int unitMassGrams,
                bool isFood, double preservationSeconds, int harvestUnits,
                double sproutSec, double growingSec, double ripeningSec,
                string regrowStage, bool isCaveCrop, string atlasFile,
                Color mainColor, Color accentColor)
            {
                AssetPrefix = assetPrefix;
                CropAssetName = cropAssetName;
                CropId = cropId;
                CropLabel = cropLabel;
                ItemAssetName = itemAssetName;
                ItemId = itemId;
                ItemLabel = itemLabel;
                UnitMassGrams = unitMassGrams;
                IsFood = isFood;
                PreservationSeconds = preservationSeconds;
                HarvestUnits = harvestUnits;
                SproutSec = sproutSec;
                GrowingSec = growingSec;
                RipeningSec = ripeningSec;
                RegrowStage = regrowStage;
                IsCaveCrop = isCaveCrop;
                AtlasFile = atlasFile;
                MainColor = mainColor;
                AccentColor = accentColor;
            }
        }

        private static readonly CropSpec[] NewCrops =
        {
            new CropSpec(
                "Potato", "Potato crop", "potato", "감자",
                "Potato", "food:potato", "감자", 500,
                true, 2700, 4,
                45, 70, 25,
                "", false, "potato-stages.png",
                new Color(0.89f, 0.68f, 0.38f), new Color(0.49f, 0.29f, 0.18f)),
            new CropSpec(
                "Berry", "Berry bush crop", "berry-bush", "숲 딸기",
                "Berry", "food:berry", "숲 딸기", 300,
                true, 720, 3,
                60, 90, 40,
                "growing", false, "berry-stages.png",
                new Color(0.75f, 0.35f, 0.31f), new Color(0.25f, 0.41f, 0.26f)),
            new CropSpec(
                "Cotton", "Cotton crop", "cotton", "목화",
                "Cotton", "material:cotton", "목화 솜", 250,
                false, 0, 3,
                60, 100, 40,
                "", false, "cotton-stages.png",
                new Color(0.99f, 0.95f, 0.93f), new Color(0.65f, 0.64f, 0.64f)),
            new CropSpec(
                "Herb", "Medicinal herb crop", "medicinal-herb", "약초",
                "Medicinal herb", "material:medicinal-herb", "약초", 200,
                false, 3600, 2,
                70, 110, 40,
                "", false, "herb-stages.png",
                new Color(0.52f, 0.42f, 0.66f), new Color(0.25f, 0.41f, 0.26f)),
            new CropSpec(
                "Hops", "Hops crop", "hops", "홉",
                "Hops", "crop:hops", "홉", 250,
                false, 2400, 3,
                55, 95, 35,
                "growing", false, "hops-stages.png",
                new Color(0.56f, 0.76f, 0.42f), new Color(0.25f, 0.41f, 0.26f)),
            new CropSpec(
                "Glow spore", "Glow spore crop", "glow-spore", "발광 포자",
                "Glow spore", "food:glow-spore", "발광 포자", 350,
                true, 1200, 2,
                50, 80, 30,
                "growing", true, "glow-spore-stages.png",
                new Color(0.38f, 0.62f, 0.80f), new Color(0.52f, 0.42f, 0.66f))
        };

        private static readonly (string file, int fh, int bottomPad)[] WildAnimals =
        {
            ("wild-rabbit.png", 48, 3),
            ("wild-fox.png", 56, 3),
            ("timber-wolf.png", 64, 3),
            ("wild-boar.png", 72, 3),
            ("forest-deer.png", 128, 4)
        };

        [MenuItem("DungeonStory/World/Install Crop Expansion & Wild Animal Art")]
        public static void InstallAllForBatch()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Crop expansion authoring requires Editor outside Play mode.");

            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

            // 1. Import 5 single-pose wild animal sprites (Point, Uncompressed, 64 PPU, matching residents)
            foreach (var animal in WildAnimals)
            {
                string path = AnimalArtRoot + animal.file;
                ImportSingleSprite(path, animal.fh, animal.bottomPad);
            }

            // 2. Load shared cultivation rules & tags
            var foodTag = Load<WorldTagSO>(SandboxRoot + "Food.asset");
            var harvestableTag = Load<WorldTagSO>(SandboxRoot + "Harvestable.asset");
            var rawWater = Load<WorldItemSO>("Assets/Settings/World/WaterCycle/Raw water.asset");
            var pipeWater = Load<WorldItemSO>(SandboxRoot + "Water.asset");
            var sunGrain = Load<CropDefinitionSO>(CultFolder + "Sun grain crop.asset");
            var workFormula = ReadObjectRef<CharacterPerformanceSO>(sunGrain, "workFormula");

            var temperature = Load<CropGrowthRuleSO>(CultFolder + "Crop temperature.asset");
            var sunnyLight = Load<CropGrowthRuleSO>(CultFolder + "Grain light.asset");
            var caveDark = Load<CropGrowthRuleSO>(CultFolder + "Mushroom light.asset");
            var moisture = Load<CropGrowthRuleSO>(CultFolder + "Crop moisture.asset");
            var heatDamage = Load<CropGrowthRuleSO>(CultFolder + "Crop heat damage.asset");
            var heatWaterLoss = Load<CropGrowthRuleSO>(CultFolder + "Crop heat water loss.asset");
            var dryness = Load<CropGrowthRuleSO>(CultFolder + "Crop dryness damage.asset");

            var cultivationCatalog = Load<CultivationCatalogSO>(CultFolder + "Cultivation catalog.asset");
            var soilSlots = Load<CultivationSiteSO>(CultFolder + "Soil planter slots.asset");
            var irrigatedSlots = Load<CultivationSiteSO>(CultFolder + "Irrigated planter slots.asset");
            var mushroomSlots = Load<CultivationSiteSO>(CultFolder + "Mushroom bed slots.asset");
            var soilInv = Load<FacilityInventorySO>(CultFolder + "Soil planter inventory.asset");
            var irrigatedInv = Load<FacilityInventorySO>(CultFolder + "Irrigated planter inventory.asset");
            var mushroomInv = Load<FacilityInventorySO>(CultFolder + "Mushroom bed inventory.asset");
            var kitchenPantry = Load<FacilityInventorySO>(SandboxRoot + "Kitchen pantry.asset");
            var buffetPantry = Load<FacilityInventorySO>(SandboxRoot + "Buffet pantry.asset");
            var foodDisposal = Load<FacilityDisposalSO>(CultFolder + "Food disposal acceptance.asset");

            var createdItems = new List<WorldItemSO>();
            var createdCrops = new List<CropDefinitionSO>();
            var outdoorCrops = new List<CropDefinitionSO>();
            var outdoorItems = new List<WorldItemSO>();
            var caveCrops = new List<CropDefinitionSO>();
            var caveItems = new List<WorldItemSO>();
            var foodItems = new List<WorldItemSO>();
            var perishableItems = new List<WorldItemSO>();

            string[] stageNames = { "sprout", "growing", "ripening", "ripe" };

            foreach (var spec in NewCrops)
            {
                string atlasPath = CropArtRoot + spec.AtlasFile;
                SliceSheet(atlasPath, 64, 80, 4, stageNames);
                var sprites = AssetDatabase.LoadAllAssetsAtPath(atlasPath).OfType<Sprite>().ToDictionary(s => s.name);
                foreach (string st in stageNames)
                    if (!sprites.ContainsKey(st))
                        throw new InvalidOperationException($"Missing sliced sprite '{st}' on {atlasPath}");

                var itemSymbol = UpsertSymbol(spec.ItemAssetName + " foliage", spec.MainColor, spec.AccentColor, sprites["ripe"]);
                PerishabilityProfileSO preservation = spec.PreservationSeconds > 0
                    ? UpsertPreservation(spec.ItemAssetName + " preservation", spec.PreservationSeconds)
                    : null;

                var item = UpsertItem(
                    spec.ItemAssetName,
                    spec.ItemId,
                    spec.ItemLabel,
                    spec.UnitMassGrams,
                    spec.IsFood ? foodTag : harvestableTag,
                    itemSymbol,
                    preservation);

                var stageArts = new WorldSymbolProfileSO[4];
                for (int i = 0; i < 4; i++)
                {
                    string artName = $"{spec.AssetPrefix} {stageNames[i]} art";
                    stageArts[i] = UpsertStageArt(artName, spec.MainColor, spec.AccentColor, sprites[stageNames[i]]);
                }

                var rules = new[]
                {
                    temperature,
                    spec.IsCaveCrop ? caveDark : sunnyLight,
                    moisture,
                    heatDamage,
                    heatWaterLoss,
                    dryness
                };

                var crop = UpsertCrop(spec, item, stageArts, rules, rawWater, pipeWater, workFormula);

                createdItems.Add(item);
                createdCrops.Add(crop);
                if (spec.IsCaveCrop)
                {
                    caveCrops.Add(crop);
                    caveItems.Add(item);
                }
                else
                {
                    outdoorCrops.Add(crop);
                    outdoorItems.Add(item);
                }
                if (spec.IsFood) foodItems.Add(item);
                if (preservation != null) perishableItems.Add(item);
            }

            // 3. Register crops into Cultivation catalog & planter slots
            Edit(cultivationCatalog, s => AddRefs(Required(s, "crops"), createdCrops.ToArray()));
            AddCropsToAllSlots(soilSlots, outdoorCrops);
            AddCropsToAllSlots(irrigatedSlots, outdoorCrops);
            AddCropsToAllSlots(mushroomSlots, caveCrops);

            // 4. Register harvest items into planter inventories, pantries, disposal, and World/Demo catalogs
            Edit(soilInv, s => AddRefs(Required(s, "allowedItems"), outdoorItems.ToArray()));
            Edit(irrigatedInv, s => AddRefs(Required(s, "allowedItems"), outdoorItems.ToArray()));
            Edit(mushroomInv, s => AddRefs(Required(s, "allowedItems"), caveItems.ToArray()));
            Edit(kitchenPantry, s => AddRefs(Required(s, "allowedItems"), foodItems.ToArray()));
            Edit(buffetPantry, s => AddRefs(Required(s, "allowedItems"), foodItems.ToArray()));

            Edit(foodDisposal, s =>
            {
                var accepted = Required(s, "accepted");
                foreach (var item in perishableItems)
                    AddMaterialIfMissing(accepted, item, 12);
            });

            foreach (string catalogPath in new[] { SandboxRoot + "WorldCatalog.asset", "Assets/Settings/World/Demo/DemoCatalog.asset" })
            {
                var catalog = AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>(catalogPath);
                if (!catalog) continue;
                Edit(catalog, s => AddRefs(Required(s, "items"), createdItems.ToArray()));
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

            // 5. Run WorldContentInvariantAuditor on WorldCatalog & DemoCatalog and assert zero ref/cultivation errors
            foreach (string catalogPath in new[] { SandboxRoot + "WorldCatalog.asset", "Assets/Settings/World/Demo/DemoCatalog.asset" })
            {
                var catalog = AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>(catalogPath);
                if (!catalog) continue;
                var report = WorldContentInvariantAuditor.Audit(catalog);
                Debug.Log(report.BuildTextSummary());
                var dagProof = report.Proofs.FirstOrDefault(p => p.Id == "dag_refs");
                if (dagProof != null && !dagProof.Passed)
                    throw new InvalidOperationException($"WorldContentInvariantAuditor dag_refs FAILED on {catalogPath}");
            }

            Debug.Log($"CULTIVATION_EXPANSION_BUILD=PASS crops_added={createdCrops.Count} total_catalog_crops={ReadArraySize(cultivationCatalog, "crops")} animals_sliced={WildAnimals.Length}");
        }

        [MenuItem("DungeonStory/Art/Import Emotion & Status Icons")]
        public static void ImportEmotionIconsForBatch()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Import emotion icons outside Play mode.");

            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

            const string dir = "Assets/Scripts/World/Presentation/Resources/EmotionIcons/";
            const string atlasPath = dir + "emotion-icons.png";
            AssetDatabase.ImportAsset(atlasPath, ImportAssetOptions.ForceSynchronousImport);
            var atlasImp = AssetImporter.GetAtPath(atlasPath) as TextureImporter
                ?? throw new InvalidOperationException("Missing TextureImporter for " + atlasPath);
            atlasImp.textureType = TextureImporterType.Sprite;
            atlasImp.spriteImportMode = SpriteImportMode.Multiple;
            atlasImp.spritePixelsPerUnit = 64;
            atlasImp.filterMode = FilterMode.Point;
            atlasImp.mipmapEnabled = false;
            atlasImp.textureCompression = TextureImporterCompression.Uncompressed;
            atlasImp.npotScale = TextureImporterNPOTScale.None;
            atlasImp.alphaIsTransparency = false;
            atlasImp.wrapMode = TextureWrapMode.Clamp;
            atlasImp.sRGBTexture = true;
            var atlasSettings = new TextureImporterSettings();
            atlasImp.ReadTextureSettings(atlasSettings);
            atlasSettings.spriteMeshType = SpriteMeshType.FullRect;
            atlasImp.SetTextureSettings(atlasSettings);

            // Unity rect Y=0 is bottom of texture; atlas is 80x80 (4x4 grid of 20x20, row 0 at top -> y=60)
            string[] names =
            {
                "hungry", "thirsty", "sleepy", "hotspring",
                "happy", "love", "angry", "sad",
                "alert", "fear", "combat", "corrupt",
                "complete", "medical", "filthy", "trade"
            };
            var slices = new SpriteMetaData[names.Length];
            for (int i = 0; i < names.Length; i++)
            {
                int col = i % 4;
                int rowFromTop = i / 4;
                int yBottom = (3 - rowFromTop) * 20;
                slices[i] = new SpriteMetaData
                {
                    name = names[i],
                    rect = new Rect(col * 20, yBottom, 20, 20),
                    alignment = (int)SpriteAlignment.Center,
                    pivot = new Vector2(0.5f, 0.5f)
                };
            }
#pragma warning disable 618
            atlasImp.spritesheet = slices;
#pragma warning restore 618
            atlasImp.SaveAndReimport();

            foreach (string bubble in new[] { "emotion-bubble-normal.png", "emotion-bubble-alert.png" })
            {
                ImportSingleSprite(dir + bubble, 30, 0);
            }

            AssetDatabase.SaveAssets();
            int count = AssetDatabase.LoadAllAssetsAtPath(atlasPath).OfType<Sprite>().Count();
            if (count != 16) throw new InvalidOperationException($"Expected 16 sliced emotion icons, got {count}");
            Debug.Log($"EMOTION_ICONS_IMPORT=PASS icons={count} bubbles=2");
        }

        private static void ImportSingleSprite(string assetPath, int frameH, int bottomPad)
        {
            AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceSynchronousImport);
            var importer = AssetImporter.GetAtPath(assetPath) as TextureImporter
                ?? throw new InvalidOperationException("Missing TextureImporter for " + assetPath);
            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Single;
            importer.spritePixelsPerUnit = 64;
            importer.filterMode = FilterMode.Point;
            importer.mipmapEnabled = false;
            importer.textureCompression = TextureImporterCompression.Uncompressed;
            importer.npotScale = TextureImporterNPOTScale.None;
            importer.alphaIsTransparency = false;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.sRGBTexture = true;

            var settings = new TextureImporterSettings();
            importer.ReadTextureSettings(settings);
            settings.spriteMeshType = SpriteMeshType.FullRect;
            settings.spriteAlignment = (int)SpriteAlignment.Custom;
            settings.spritePivot = new Vector2(0.5f, (float)bottomPad / frameH);
            importer.SetTextureSettings(settings);
            importer.SaveAndReimport();
        }

        private static void SliceSheet(string assetPath, int frameW, int frameH, int bottomPad, string[] names)
        {
            AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceSynchronousImport);
            var importer = AssetImporter.GetAtPath(assetPath) as TextureImporter
                ?? throw new InvalidOperationException("Missing TextureImporter for " + assetPath);
            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Multiple;
            importer.spritePixelsPerUnit = 64;
            importer.filterMode = FilterMode.Point;
            importer.mipmapEnabled = false;
            importer.textureCompression = TextureImporterCompression.Uncompressed;
            importer.npotScale = TextureImporterNPOTScale.None;
            importer.alphaIsTransparency = false;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.sRGBTexture = true;

            var settings = new TextureImporterSettings();
            importer.ReadTextureSettings(settings);
            settings.spriteMeshType = SpriteMeshType.FullRect;
            importer.SetTextureSettings(settings);

            var slices = new SpriteMetaData[names.Length];
            float pivotY = (float)bottomPad / frameH;
            for (int i = 0; i < names.Length; i++)
            {
                slices[i] = new SpriteMetaData
                {
                    name = names[i],
                    rect = new Rect(i * frameW, 0, frameW, frameH),
                    alignment = (int)SpriteAlignment.Custom,
                    pivot = new Vector2(0.5f, pivotY)
                };
            }
#pragma warning disable 618
            importer.spritesheet = slices;
#pragma warning restore 618
            importer.SaveAndReimport();
        }

        private static WorldSymbolProfileSO UpsertSymbol(string name, Color color, Color accent, Sprite sprite)
        {
            var asset = UpsertAsset<WorldSymbolProfileSO>(CultFolder + name + ".asset");
            Edit(asset, s =>
            {
                Required(s, "shape").enumValueIndex = (int)WorldSymbolShape.Foliage;
                Required(s, "color").colorValue = color;
                Required(s, "accent").colorValue = accent;
                Required(s, "groundSprite").objectReferenceValue = sprite;
                Required(s, "groundPixelsPerCell").floatValue = 64;
            });
            return asset;
        }

        private static WorldSymbolProfileSO UpsertStageArt(string name, Color color, Color accent, Sprite sprite)
        {
            var asset = UpsertAsset<WorldSymbolProfileSO>(CultFolder + name + ".asset");
            Edit(asset, s =>
            {
                Required(s, "shape").enumValueIndex = 0;
                Required(s, "color").colorValue = color;
                Required(s, "accent").colorValue = accent;
                Required(s, "groundSprite").objectReferenceValue = sprite;
                Required(s, "groundPixelsPerCell").floatValue = 64;
            });
            return asset;
        }

        private static PerishabilityProfileSO UpsertPreservation(string name, double seconds)
        {
            var asset = UpsertAsset<PerishabilityProfileSO>(CultFolder + name + ".asset");
            Edit(asset, s =>
            {
                Required(s, "id").stringValue = "preservation:" + name.ToLowerInvariant().Replace(' ', '-');
                Required(s, "lifetimeSeconds").doubleValue = seconds;
                var points = Required(s, "temperatureRates");
                var values = new[] { (-5d, 0d), (4d, 0.1d), (20d, 1d), (35d, 2d) };
                points.arraySize = values.Length;
                for (int i = 0; i < values.Length; i++)
                {
                    var row = points.GetArrayElementAtIndex(i);
                    row.FindPropertyRelative("temperature").doubleValue = values[i].Item1;
                    row.FindPropertyRelative("rate").doubleValue = values[i].Item2;
                }
            });
            return asset;
        }

        private static WorldItemSO UpsertItem(
            string name, string id, string label, int massGrams,
            WorldTagSO tag, WorldSymbolProfileSO appearance, PerishabilityProfileSO preservation)
        {
            var asset = UpsertAsset<WorldItemSO>(CultFolder + name + ".asset");
            Edit(asset, s =>
            {
                Required(s, "id").stringValue = id;
                Required(s, "displayName").stringValue = label;
                Required(s, "handling").enumValueIndex = 0;
                Required(s, "unitMassGrams").intValue = massGrams;
                if (tag != null) AddRefs(Required(s, "tags"), tag);
                Required(s, "appearance").objectReferenceValue = appearance;
                Required(s, "preservation").objectReferenceValue = preservation;
            });
            return asset;
        }

        private static CropDefinitionSO UpsertCrop(
            CropSpec spec, WorldItemSO harvestItem, WorldSymbolProfileSO[] stageArts,
            CropGrowthRuleSO[] rules, WorldItemSO rawWater, WorldItemSO pipeWater, CharacterPerformanceSO workFormula)
        {
            var asset = UpsertAsset<CropDefinitionSO>(CultFolder + spec.CropAssetName + ".asset");
            Edit(asset, s =>
            {
                Required(s, "id").stringValue = spec.CropId;
                Required(s, "displayName").stringValue = spec.CropLabel;
                Required(s, "requiredResearch").objectReferenceValue = null;
                Required(s, "seeds").arraySize = 0;

                var harvest = Required(s, "harvest");
                harvest.arraySize = 1;
                harvest.GetArrayElementAtIndex(0).FindPropertyRelative("item").objectReferenceValue = harvestItem;
                harvest.GetArrayElementAtIndex(0).FindPropertyRelative("units").intValue = spec.HarvestUnits;

                var stages = Required(s, "stages");
                stages.arraySize = 3;
                SetStage(stages.GetArrayElementAtIndex(0), "sprout", spec.SproutSec);
                SetStage(stages.GetArrayElementAtIndex(1), "growing", spec.GrowingSec);
                SetStage(stages.GetArrayElementAtIndex(2), "ripening", spec.RipeningSec);

                var rulesProp = Required(s, "growthRules");
                rulesProp.arraySize = rules.Length;
                for (int i = 0; i < rules.Length; i++)
                    rulesProp.GetArrayElementAtIndex(i).objectReferenceValue = rules[i];

                Required(s, "waterItem").objectReferenceValue = rawWater;
                Required(s, "pipeWater").objectReferenceValue = pipeWater;
                Required(s, "waterUnits").intValue = 1;
                Required(s, "waterGain").doubleValue = 0.6;
                Required(s, "waterThreshold").doubleValue = CultivationWaterAuthoring.WaterRequestThreshold;
                Required(s, "waterLossPerSecond").doubleValue = CultivationWaterAuthoring.BaseWaterLossPerSecond;
                Required(s, "sowWork").doubleValue = 3;
                Required(s, "waterWork").doubleValue = 2;
                Required(s, "harvestWork").doubleValue = 4;
                Required(s, "ripeSeconds").doubleValue = 1200;
                Required(s, "regrowStage").stringValue = spec.RegrowStage ?? "";
                Required(s, "workFormula").objectReferenceValue = workFormula;

                var visuals = Required(s, "visuals");
                string[] keys = { "sprout", "growing", "ripening", "ripe" };
                float[] sizes = { 0.25f, 0.45f, 0.65f, 0.65f };
                visuals.arraySize = 4;
                for (int i = 0; i < 4; i++)
                {
                    var row = visuals.GetArrayElementAtIndex(i);
                    row.FindPropertyRelative("stage").stringValue = keys[i];
                    row.FindPropertyRelative("appearance").objectReferenceValue = stageArts[i];
                    row.FindPropertyRelative("size").vector2Value = new Vector2(sizes[i], sizes[i]);
                }
            });
            return asset;
        }

        private static void SetStage(SerializedProperty row, string key, double seconds)
        {
            row.FindPropertyRelative("key").stringValue = key;
            row.FindPropertyRelative("seconds").doubleValue = seconds;
        }

        private static void AddCropsToAllSlots(CultivationSiteSO site, List<CropDefinitionSO> crops)
        {
            Edit(site, s =>
            {
                var slots = Required(s, "slots");
                for (int i = 0; i < slots.arraySize; i++)
                {
                    var cropList = slots.GetArrayElementAtIndex(i).FindPropertyRelative("crops");
                    AddRefs(cropList, crops.ToArray());
                }
            });
        }

        private static T Load<T>(string path) where T : Object =>
            AssetDatabase.LoadAssetAtPath<T>(path) ?? throw new InvalidOperationException("Missing asset: " + path);

        private static T UpsertAsset<T>(string path) where T : ScriptableObject
        {
            var existing = AssetDatabase.LoadAssetAtPath<T>(path);
            if (existing) return existing;
            var created = ScriptableObject.CreateInstance<T>();
            AssetDatabase.CreateAsset(created, path);
            return created;
        }

        private static T ReadObjectRef<T>(Object target, string field) where T : Object
        {
            using var s = new SerializedObject(target);
            return Required(s, field).objectReferenceValue as T;
        }

        private static int ReadArraySize(Object target, string field)
        {
            using var s = new SerializedObject(target);
            return Required(s, field).arraySize;
        }

        private static void Edit(Object target, Action<SerializedObject> apply)
        {
            using var s = new SerializedObject(target);
            apply(s);
            s.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(target);
        }

        private static SerializedProperty Required(SerializedObject s, string key) =>
            s.FindProperty(key) ?? throw new InvalidOperationException($"Missing field {s.targetObject.name}.{key}");

        private static void AddRefs(SerializedProperty list, params Object[] values)
        {
            foreach (var value in values)
            {
                if (!value) continue;
                bool found = false;
                for (int i = 0; i < list.arraySize; i++)
                {
                    if (list.GetArrayElementAtIndex(i).objectReferenceValue == value)
                    {
                        found = true;
                        break;
                    }
                }
                if (!found)
                {
                    int idx = list.arraySize++;
                    list.GetArrayElementAtIndex(idx).objectReferenceValue = value;
                }
            }
        }

        private static void AddMaterialIfMissing(SerializedProperty list, WorldItemSO item, int units)
        {
            for (int i = 0; i < list.arraySize; i++)
            {
                if (list.GetArrayElementAtIndex(i).FindPropertyRelative("item").objectReferenceValue == item)
                    return;
            }
            int idx = list.arraySize++;
            var row = list.GetArrayElementAtIndex(idx);
            row.FindPropertyRelative("item").objectReferenceValue = item;
            row.FindPropertyRelative("units").intValue = units;
        }
    }
}
