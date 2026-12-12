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
                    if(!facility || (facility.Id!="soil-planter"&&facility.Id!="irrigated-planter"))continue;
                    row.FindPropertyRelative("cropRootOffset").vector2Value=new Vector2(0,36f/64);
                    row.FindPropertyRelative("contents").objectReferenceValue=null;count++;
                }
                if(count!=2)throw new InvalidOperationException("Missing authored cultivation art entries.");
                edit.ApplyModifiedPropertiesWithoutUndo();
            }
            AssetDatabase.SaveAssets();Debug.Log("CROP_ART=PASS four stages, base32, Point/64PPU, roots on soil, static decorative plants removed.");
        }
    }
}
