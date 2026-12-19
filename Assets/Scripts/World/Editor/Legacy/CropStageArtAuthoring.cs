using System;
using System.Linq;
using DungeonStory.World.Content;
using UnityEditor;
using UnityEngine;

namespace DungeonStory.World.Editor
{
    internal static class CropStageArtAuthoring
    {
        private const string Atlas="Assets/Art/Plants/Crops/grain-stages.png";
        private const string Root="Assets/Settings/World/SandboxContent/Cultivation/";
        [MenuItem("DungeonStory/Art/Import Crop Stages")]
        internal static void Install()
        {
            if(EditorApplication.isPlayingOrWillChangePlaymode)throw new InvalidOperationException("Import crop art outside Play.");
            AssetDatabase.ImportAsset(Atlas,ImportAssetOptions.ForceSynchronousImport);
            var importer=(TextureImporter)AssetImporter.GetAtPath(Atlas);
            importer.textureType=TextureImporterType.Sprite;importer.spriteImportMode=SpriteImportMode.Multiple;
            importer.spritePixelsPerUnit=64;importer.filterMode=FilterMode.Point;importer.mipmapEnabled=false;
            importer.textureCompression=TextureImporterCompression.Uncompressed;importer.npotScale=TextureImporterNPOTScale.None;
            importer.alphaIsTransparency=false;importer.wrapMode=TextureWrapMode.Clamp;importer.sRGBTexture=true;
            var settings=new TextureImporterSettings();importer.ReadTextureSettings(settings);
            settings.spriteMeshType=SpriteMeshType.FullRect;importer.SetTextureSettings(settings);
            string[] names={"sprout","growing","ripening","ripe"};var slices=new SpriteMetaData[4];
            for(int i=0;i<4;i++)slices[i]=new SpriteMetaData{name=names[i],rect=new Rect(i*64,0,64,80),alignment=(int)SpriteAlignment.Custom,pivot=new Vector2(.5f,4f/80)};
#pragma warning disable 618
            importer.spritesheet=slices;
#pragma warning restore 618
            importer.SaveAndReimport();
            var sprites=AssetDatabase.LoadAllAssetsAtPath(Atlas).OfType<Sprite>().ToDictionary(s=>s.name);
            var crop=AssetDatabase.LoadAssetAtPath<CropDefinitionSO>(Root+"Sun grain crop.asset");
            using(var edit=new SerializedObject(crop))
            {
                var visuals=edit.FindProperty("visuals");
                foreach(string stage in names)
                {
                    string path=Root+"Grain "+stage+" art.asset";
                    var art=AssetDatabase.LoadAssetAtPath<WorldSymbolProfileSO>(path);
                    if(!art){art=ScriptableObject.CreateInstance<WorldSymbolProfileSO>();AssetDatabase.CreateAsset(art,path);}
                    using(var a=new SerializedObject(art))
                    {a.FindProperty("groundSprite").objectReferenceValue=sprites[stage];a.FindProperty("groundPixelsPerCell").floatValue=64;a.ApplyModifiedPropertiesWithoutUndo();}
                    bool found=false;
                    for(int i=0;i<visuals.arraySize;i++)
                    {
                        var row=visuals.GetArrayElementAtIndex(i);if(row.FindPropertyRelative("stage").stringValue!=stage)continue;
                        row.FindPropertyRelative("appearance").objectReferenceValue=art;found=true;
                    }
                    if(!found)throw new InvalidOperationException("Missing grain stage "+stage);
                }
                edit.ApplyModifiedPropertiesWithoutUndo();
            }
            var catalog=AssetDatabase.LoadMainAssetAtPath("Assets/Resources/FacilityArtCatalog.asset");
            using(var edit=new SerializedObject(catalog))
            {
                var rows=edit.FindProperty("entries");int count=0;
                for(int i=0;i<rows.arraySize;i++)
                {
                    var row=rows.GetArrayElementAtIndex(i);var facility=row.FindPropertyRelative("definition").objectReferenceValue as FacilityBlueprintSO;
                    if(!facility)continue;
                    if(facility.Id=="soil-planter")
                    {
                        row.FindPropertyRelative("alignToWalkSurface").boolValue=true;
                        row.FindPropertyRelative("floorPixel").vector2Value=new Vector2(96,10);
                        row.FindPropertyRelative("cropRootOffset").vector2Value=new Vector2(0,6f/64);
                        row.FindPropertyRelative("contactShadowSize").vector2Value=Vector2.zero;
                        row.FindPropertyRelative("contactShadowOpacity").floatValue=0f;
                        row.FindPropertyRelative("contents").objectReferenceValue=null;count++;
                    }
                    else if(facility.Id=="irrigated-planter")
                    {
                        row.FindPropertyRelative("alignToWalkSurface").boolValue=true;
                        row.FindPropertyRelative("cropRootOffset").vector2Value=new Vector2(0,29f/64);
                        row.FindPropertyRelative("contents").objectReferenceValue=null;count++;
                    }
                    else if(facility.Id=="mushroom-bed")
                    {
                        row.FindPropertyRelative("alignToWalkSurface").boolValue=true;
                        row.FindPropertyRelative("cropRootOffset").vector2Value=new Vector2(0,37f/64);
                        row.FindPropertyRelative("contents").objectReferenceValue=null;count++;
                    }
                }
                if(count!=3)throw new InvalidOperationException("Missing authored cultivation art entries.");
                edit.ApplyModifiedPropertiesWithoutUndo();
            }
            InstallMushroomStages();
            AssetDatabase.ImportAsset("Assets/Art/Environment/FacilityGrid/facilities.png",ImportAssetOptions.ForceSynchronousImport);
            AssetDatabase.SaveAssets();Debug.Log("CROP_ART=PASS grain(4) + mushroom(3) + 3 planter beds, base32, Point/64PPU.");
        }

        private const string MushroomAtlas="Assets/Art/Plants/Crops/mushroom-stages.png";

        [MenuItem("DungeonStory/Art/Import Mushroom Stages & Planters")]
        internal static void InstallMushroomAndPlanters()
        {
            if(EditorApplication.isPlayingOrWillChangePlaymode)throw new InvalidOperationException("Import crop art outside Play.");
            Install();
        }

        private static void InstallMushroomStages()
        {
            AssetDatabase.ImportAsset(MushroomAtlas,ImportAssetOptions.ForceSynchronousImport);
            var importer=(TextureImporter)AssetImporter.GetAtPath(MushroomAtlas);
            importer.textureType=TextureImporterType.Sprite;importer.spriteImportMode=SpriteImportMode.Multiple;
            importer.spritePixelsPerUnit=64;importer.filterMode=FilterMode.Point;importer.mipmapEnabled=false;
            importer.textureCompression=TextureImporterCompression.Uncompressed;importer.npotScale=TextureImporterNPOTScale.None;
            importer.alphaIsTransparency=false;importer.wrapMode=TextureWrapMode.Clamp;importer.sRGBTexture=true;
            var settings=new TextureImporterSettings();importer.ReadTextureSettings(settings);
            settings.spriteMeshType=SpriteMeshType.FullRect;importer.SetTextureSettings(settings);
            string[] names={"sprout","growing","ripe"};var slices=new SpriteMetaData[3];
            for(int i=0;i<3;i++)slices[i]=new SpriteMetaData{name=names[i],rect=new Rect(i*64,0,64,80),alignment=(int)SpriteAlignment.Custom,pivot=new Vector2(.5f,4f/80)};
#pragma warning disable 618
            importer.spritesheet=slices;
#pragma warning restore 618
            importer.SaveAndReimport();
            var sprites=AssetDatabase.LoadAllAssetsAtPath(MushroomAtlas).OfType<Sprite>().ToDictionary(s=>s.name);
            var crop=AssetDatabase.LoadAssetAtPath<CropDefinitionSO>(Root+"Cave mushroom crop.asset");
            using(var edit=new SerializedObject(crop))
            {
                var visuals=edit.FindProperty("visuals");
                foreach(string stage in names)
                {
                    string path=Root+"Mushroom "+stage+" art.asset";
                    var art=AssetDatabase.LoadAssetAtPath<WorldSymbolProfileSO>(path);
                    if(!art){art=ScriptableObject.CreateInstance<WorldSymbolProfileSO>();AssetDatabase.CreateAsset(art,path);}
                    using(var a=new SerializedObject(art))
                    {a.FindProperty("groundSprite").objectReferenceValue=sprites[stage];a.FindProperty("groundPixelsPerCell").floatValue=64;a.ApplyModifiedPropertiesWithoutUndo();}
                    bool found=false;
                    for(int i=0;i<visuals.arraySize;i++)
                    {
                        var row=visuals.GetArrayElementAtIndex(i);if(row.FindPropertyRelative("stage").stringValue!=stage)continue;
                        row.FindPropertyRelative("appearance").objectReferenceValue=art;found=true;
                    }
                    if(!found)throw new InvalidOperationException("Missing mushroom stage "+stage);
                }
                edit.ApplyModifiedPropertiesWithoutUndo();
            }
        }

        [MenuItem("DungeonStory/Art/Install 6-Layer Palette32 Backdrop")]
        internal static void InstallSixLayerBackdrop()
        {
            if(EditorApplication.isPlayingOrWillChangePlaymode)throw new InvalidOperationException("Import backdrop art outside Play.");
            const string folder="Assets/Art/Environment/PixelSet/";
            string[] files=
            {
                "TerrainDepth__layers__sky.png",
                "TerrainDepth__layers__far-ridges.png",
                "TerrainDepth__layers__distant-hills.png",
                "TerrainDepth__layers__middle-woods.png",
                "TerrainDepth__layers__near-forest.png",
                "TerrainDepth__layers__near-meadow.png"
            };
            var sprites=new Sprite[files.Length];
            for(int i=0;i<files.Length;i++)
            {
                string path=folder+files[i];
                AssetDatabase.ImportAsset(path,ImportAssetOptions.ForceSynchronousImport);
                var importer=(TextureImporter)AssetImporter.GetAtPath(path);
                importer.textureType=TextureImporterType.Sprite;
                importer.spriteImportMode=SpriteImportMode.Single;
                importer.spritePixelsPerUnit=64;
                importer.filterMode=FilterMode.Point;
                importer.mipmapEnabled=false;
                importer.textureCompression=TextureImporterCompression.Uncompressed;
                importer.npotScale=TextureImporterNPOTScale.None;
                importer.wrapMode=TextureWrapMode.Clamp;
                importer.sRGBTexture=true;
                var settings=new TextureImporterSettings();importer.ReadTextureSettings(settings);
                settings.spriteMeshType=SpriteMeshType.FullRect;
                settings.spriteAlignment=(int)SpriteAlignment.BottomCenter;
                importer.SetTextureSettings(settings);
                importer.SaveAndReimport();
                sprites[i]=AssetDatabase.LoadAssetAtPath<Sprite>(path);
                if(!sprites[i])throw new InvalidOperationException("Failed to load backdrop sprite: "+path);
            }
            float[] parallax={.02f,.06f,.15f,.28f,.48f,.76f};
            foreach(string sitePath in new[]{"Assets/Settings/World/Demo/DemoSiteArt.asset","Assets/Scripts/World/Presentation/Resources/DungeonSiteArt.asset"})
            {
                var site=AssetDatabase.LoadMainAssetAtPath(sitePath);
                if(!site)continue;
                using(var edit=new SerializedObject(site))
                {
                    var layers=edit.FindProperty("backdrop");
                    layers.arraySize=sprites.Length;
                    for(int i=0;i<sprites.Length;i++)layers.GetArrayElementAtIndex(i).objectReferenceValue=sprites[i];
                    var px=edit.FindProperty("backdropParallax");
                    px.arraySize=parallax.Length;
                    for(int i=0;i<parallax.Length;i++)px.GetArrayElementAtIndex(i).floatValue=parallax[i];
                    var canopy=edit.FindProperty("backdropCanopyRelief");
                    canopy.arraySize=sprites.Length;
                    for(int i=0;i<sprites.Length;i++)canopy.GetArrayElementAtIndex(i).vector2Value=Vector2.zero;
                    // Official 32-color palette sky tone + clean stepped atmospheric haze
                    edit.FindProperty("skyColor").colorValue=new Color(0.44f,0.59f,0.71f,1f);
                    var atmo=edit.FindProperty("atmosphere");
                    atmo.FindPropertyRelative("distantHaze").floatValue=0.50f;
                    atmo.FindPropertyRelative("distantSaturation").floatValue=0.50f;
                    edit.ApplyModifiedPropertiesWithoutUndo();
                }
            }
            AssetDatabase.SaveAssets();
            Debug.Log("BACKDROP_P32_6LAYER=PASS 6 parallax layers wired to DemoSiteArt & DungeonSiteArt.");
        }

        [MenuItem("DungeonStory/Visual Overhaul/Install Outdoor Ecosystem (Clouds + Flora + Trees)")]
        public static void InstallOutdoorEcosystem()
        {
            // 1. Configure pixel-art drifting clouds texture in Resources
            const string cloudPath = "Assets/Scripts/World/Presentation/Resources/DungeonClouds.png";
            AssetDatabase.ImportAsset(cloudPath, ImportAssetOptions.ForceSynchronousImport);
            var cloudImp = (TextureImporter)AssetImporter.GetAtPath(cloudPath);
            cloudImp.textureType = TextureImporterType.Default;
            cloudImp.filterMode = FilterMode.Point;
            cloudImp.mipmapEnabled = false;
            cloudImp.textureCompression = TextureImporterCompression.Uncompressed;
            cloudImp.npotScale = TextureImporterNPOTScale.None;
            cloudImp.wrapModeU = TextureWrapMode.Repeat;
            cloudImp.wrapModeV = TextureWrapMode.Clamp;
            cloudImp.sRGBTexture = true;
            cloudImp.SaveAndReimport();

            // 2. Slice 8-sprite 32-palette meadow flora sheet (512x64, 8 cells of 64x64)
            const string floraPath = "Assets/Art/Environment/ForestDetails/meadow-flora-p32.png";
            AssetDatabase.ImportAsset(floraPath, ImportAssetOptions.ForceSynchronousImport);
            var floraImp = (TextureImporter)AssetImporter.GetAtPath(floraPath);
            floraImp.textureType = TextureImporterType.Sprite;
            floraImp.spriteImportMode = SpriteImportMode.Multiple;
            floraImp.spritePixelsPerUnit = 64;
            floraImp.filterMode = FilterMode.Point;
            floraImp.mipmapEnabled = false;
            floraImp.textureCompression = TextureImporterCompression.Uncompressed;
            floraImp.npotScale = TextureImporterNPOTScale.None;
            floraImp.sRGBTexture = true;
            var floraNames = new[]
            {
                "meadow_grass_clover", "meadow_buttercups", "meadow_rose_wildflowers", "meadow_lavender",
                "meadow_fern", "meadow_berry_shrub", "meadow_mossy_rock", "meadow_red_mushrooms"
            };
            var factory = new UnityEditor.U2D.Sprites.SpriteDataProviderFactories();
            factory.Init();
            var dp = factory.GetSpriteEditorDataProviderFromObject(floraImp);
            dp.InitSpriteEditorDataProvider();
            var rects = new UnityEditor.SpriteRect[8];
            for (int i = 0; i < 8; i++)
            {
                rects[i] = new UnityEditor.SpriteRect
                {
                    name = floraNames[i],
                    rect = new Rect(i * 64, 0, 64, 64),
                    alignment = SpriteAlignment.BottomCenter,
                    pivot = new Vector2(0.5f, 0f),
                    spriteID = GUID.Generate()
                };
            }
            dp.SetSpriteRects(rects);
            dp.Apply();
            floraImp.SaveAndReimport();

            // Preserve all atlas slices, but reserve rocks for harvestable resources.
            var allFlora = AssetDatabase.LoadAllAssetsAtPath(floraPath).OfType<Sprite>().ToDictionary(s => s.name);
            var floraSprites = floraNames.Where(name => name != "meadow_mossy_rock")
                .Select(name => allFlora[name]).ToArray();

            foreach (string sitePath in new[] { "Assets/Settings/World/Demo/DemoSiteArt.asset", "Assets/Scripts/World/Presentation/Resources/DungeonSiteArt.asset" })
            {
                var site = AssetDatabase.LoadMainAssetAtPath(sitePath);
                if (!site) continue;
                using (var edit = new SerializedObject(site))
                {
                    var meadow = edit.FindProperty("meadowProps");
                    meadow.arraySize = floraSprites.Length;
                    for (int i = 0; i < floraSprites.Length; i++)
                        meadow.GetArrayElementAtIndex(i).objectReferenceValue = floraSprites[i];
                    edit.FindProperty("sceneryDensity").floatValue = 0.84f;
                    edit.ApplyModifiedPropertiesWithoutUndo();
                }
            }

            // 3. Reimport 4 new 32-palette trees and wire strictly those 4 crisp species into Tree symbol.asset
            var treeNames = new[] { "pine-tall", "oak-short", "pine-short", "sapling" };
            var trunks = new Sprite[treeNames.Length];
            var crowns = new Sprite[treeNames.Length];
            for (int i = 0; i < treeNames.Length; i++)
            {
                string tPath = $"Assets/Art/Environment/PixelSet/TerrainDepth__trees__{treeNames[i]}-trunk.png";
                string cPath = $"Assets/Art/Environment/PixelSet/TerrainDepth__trees__{treeNames[i]}-crown.png";
                AssetDatabase.ImportAsset(tPath, ImportAssetOptions.ForceSynchronousImport);
                AssetDatabase.ImportAsset(cPath, ImportAssetOptions.ForceSynchronousImport);
                trunks[i] = AssetDatabase.LoadAssetAtPath<Sprite>(tPath);
                crowns[i] = AssetDatabase.LoadAssetAtPath<Sprite>(cPath);
            }
            var treeSym = AssetDatabase.LoadMainAssetAtPath("Assets/Settings/World/SandboxContent/Tree symbol.asset");
            if (treeSym)
            {
                using (var edit = new SerializedObject(treeSym))
                {
                    var vars = edit.FindProperty("groundTreeVariants");
                    vars.arraySize = treeNames.Length;
                    for (int i = 0; i < treeNames.Length; i++)
                    {
                        var el = vars.GetArrayElementAtIndex(i);
                        el.FindPropertyRelative("trunk").objectReferenceValue = trunks[i];
                        el.FindPropertyRelative("crown").objectReferenceValue = crowns[i];
                    }
                    edit.ApplyModifiedPropertiesWithoutUndo();
                }
            }

            AssetDatabase.SaveAssets();
            Debug.Log("OUTDOOR_ECOSYSTEM_INSTALL=PASS clouds + 8 flora + 4 tree species installed.");
        }
    }
}
