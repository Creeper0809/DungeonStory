using System;
using System.IO;
using System.Linq;
using DungeonStory.World.Content;
using DungeonStory.World.Presentation;
using UnityEditor;
using UnityEngine;

namespace DungeonStory.World.Editor
{
    internal static class WorksiteVisualAuthoring
    {
        private const string Folder="Assets/Settings/World/WorksiteVisuals/";
        [MenuItem("DungeonStory/Art/Install Worksite Materials")]
        internal static void Install()
        {
            const string atlas="Assets/Art/Items/Workpieces/workpieces.png";
            Directory.CreateDirectory(Folder);AssetDatabase.Refresh();
            string[] kinds={"sword","vase","cloth","material"};var slices=new SpriteMetaData[16];
            for(int row=0;row<3;row++)for(int stage=0;stage<4;stage++)
                slices[row*4+stage]=new SpriteMetaData{name=kinds[row]+"-"+stage,rect=new Rect(stage*40,(3-row)*40,40,40),alignment=(int)SpriteAlignment.Center,pivot=new Vector2(.5f,.5f)};
            for(int stage=0;stage<4;stage++)
                slices[12+stage]=new SpriteMetaData{name="material-"+stage,rect=new Rect(stage*40,0,40,40),alignment=(int)SpriteAlignment.Center,pivot=new Vector2(.5f,.5f)};
            var sprites=Import(atlas,slices);
            var frameSlices=new[]{Slice("post",new Rect(0,0,8,48),true),Slice("beam",new Rect(16,2,64,6),false),
                Slice("platform",new Rect(16,16,64,8),false),Slice("foot",new Rect(0,8,16,6),true),Slice("stockpile-base",new Rect(96,0,96,96),true)};
            var siteSprites=Import("Assets/Art/Items/Workpieces/worksite-frames.png",frameSlices);
            var construction=AssetDatabase.LoadAssetAtPath<ScriptableObject>(Folder+"Construction materials.asset");
            if(!construction){construction=ScriptableObject.CreateInstance("DungeonStory.World.Presentation.ConstructionMaterialStyleSO");AssetDatabase.CreateAsset(construction,Folder+"Construction materials.asset");}
            using(var layout=new SerializedObject(construction))
            {
                if(!layout.FindProperty("wrappedMaterial").objectReferenceValue)layout.FindProperty("wrappedMaterial").objectReferenceValue=sprites["material-3"];
                foreach(string part in new[]{"post","beam","platform","foot"})
                    if(!layout.FindProperty(part).objectReferenceValue)layout.FindProperty(part).objectReferenceValue=siteSprites[part];
                if(!layout.FindProperty("stockpileBase").objectReferenceValue)layout.FindProperty("stockpileBase").objectReferenceValue=siteSprites["stockpile-base"];
                layout.ApplyModifiedPropertiesWithoutUndo();
            }
            var stone=AssetDatabase.LoadAssetAtPath<WorldSymbolProfileSO>("Assets/Settings/World/SandboxContent/Stone symbol.asset");
            using(var stoneData=new SerializedObject(stone))
            {
                var carried=stoneData.FindProperty("carriedSprites");
                if(carried.arraySize==0)
                {
                    carried.arraySize=3;
                    for(int n=0;n<3;n++)carried.GetArrayElementAtIndex(n).objectReferenceValue=sprites["material-"+n];
                    stoneData.ApplyModifiedPropertiesWithoutUndo();
                }
            }
            var catalog=AssetDatabase.LoadAssetAtPath<ScriptableObject>("Assets/Resources/FacilityArtCatalog.asset");
            using var edit=new SerializedObject(catalog);
            if(!edit.FindProperty("constructionMaterials").objectReferenceValue)edit.FindProperty("constructionMaterials").objectReferenceValue=construction;
            Add("blacksmith-workbench","Outfitting/Forge longsword.asset","sword",1.65f);
            Add("quest:furnishing-bench","Quests/Shape table vase.asset","vase",1.25f);
            Add("quest:furnishing-bench","Quests/Weave red tablecloth.asset","cloth",1.25f);
            PopulateConstructionBounds(edit);
            edit.ApplyModifiedPropertiesWithoutUndo();AssetDatabase.SaveAssets();
            Debug.Log("WORKSITE_ART=PASS stage profiles, item carry appearances, common delivered-material layout");

            void Add(string id,string recipePath,string kind,float y)
            {
                var recipe=AssetDatabase.LoadAssetAtPath<FacilityRecipeSO>("Assets/Settings/World/SandboxContent/"+recipePath);
                var profile=AssetDatabase.LoadAssetAtPath<ScriptableObject>(Folder+kind+" workpiece.asset");
                if(!profile)
                {
                    profile=ScriptableObject.CreateInstance("DungeonStory.World.Presentation.WorkpieceVisualSO");AssetDatabase.CreateAsset(profile,Folder+kind+" workpiece.asset");
                    using var data=new SerializedObject(profile);
                    data.FindProperty("recipe").objectReferenceValue=recipe;
                    data.FindProperty("finished").objectReferenceValue=sprites[kind+"-3"];
                    data.FindProperty("offset").vector2Value=new Vector2(-.25f,0);
                    data.FindProperty("outputOffset").vector2Value=new Vector2(.55f,0);
                    var stages=data.FindProperty("stages");stages.arraySize=3;
                    for(int i=0;i<3;i++){var stage=stages.GetArrayElementAtIndex(i);stage.FindPropertyRelative("progress").floatValue=i/3f;stage.FindPropertyRelative("sprite").objectReferenceValue=sprites[kind+"-"+i];}
                    data.ApplyModifiedPropertiesWithoutUndo();
                }
                using(var placement=new SerializedObject(profile))
                {
                    float contact=kind=="sword"?-.09375f:-.03125f;
                    var active=placement.FindProperty("offset");var ready=placement.FindProperty("outputOffset");
                    if(active.vector2Value.y==0)active.vector2Value=new Vector2(active.vector2Value.x,contact);
                    if(ready.vector2Value.y==0)ready.vector2Value=new Vector2(ready.vector2Value.x,contact);
                    placement.ApplyModifiedPropertiesWithoutUndo();
                }
                var entries=edit.FindProperty("entries");bool found=false;
                for(int i=0;i<entries.arraySize;i++)
                {
                    var entry=entries.GetArrayElementAtIndex(i);
                    if(((FacilityBlueprintSO)entry.FindPropertyRelative("definition").objectReferenceValue).Id!=id)continue;
                    found=true;var rows=entry.FindPropertyRelative("workpieces");
                    bool linked=false;for(int n=0;n<rows.arraySize;n++)linked|=rows.GetArrayElementAtIndex(n).objectReferenceValue==profile;
                    if(!linked){rows.arraySize++;rows.GetArrayElementAtIndex(rows.arraySize-1).objectReferenceValue=profile;entry.FindPropertyRelative("detailOrigin").vector2Value=new Vector2(0,y);}
                    else if(Mathf.Abs(entry.FindPropertyRelative("detailOrigin").vector2Value.y-1.98f)<.001f)
                        entry.FindPropertyRelative("detailOrigin").vector2Value=new Vector2(0,y);
                }
                if(!found)throw new InvalidOperationException("Missing workbench art: "+id);
                using var recipeData=new SerializedObject(recipe);
                var item=(WorldItemSO)recipeData.FindProperty("outputs").GetArrayElementAtIndex(0).FindPropertyRelative("item").objectReferenceValue;
                string symbolPath=Folder+kind+" item.asset";
                var symbol=AssetDatabase.LoadAssetAtPath<WorldSymbolProfileSO>(symbolPath);
                if(!symbol)
                {
                    symbol=item.Appearance?UnityEngine.Object.Instantiate(item.Appearance):ScriptableObject.CreateInstance<WorldSymbolProfileSO>();
                    AssetDatabase.CreateAsset(symbol,symbolPath);
                    using var symbolData=new SerializedObject(symbol);
                    var carried=symbolData.FindProperty("carriedSprites");carried.arraySize=1;carried.GetArrayElementAtIndex(0).objectReferenceValue=sprites[kind+"-3"];
                    symbolData.ApplyModifiedPropertiesWithoutUndo();
                    using var itemData=new SerializedObject(item);itemData.FindProperty("appearance").objectReferenceValue=symbol;itemData.ApplyModifiedPropertiesWithoutUndo();
                }
            }
        }
        private static SpriteMetaData Slice(string name,Rect rect,bool centered)=>new SpriteMetaData
        {name=name,rect=rect,alignment=(int)(centered?SpriteAlignment.BottomCenter:SpriteAlignment.BottomLeft),pivot=new Vector2(centered ? .5f : 0,0)};
        private static void PopulateConstructionBounds(SerializedObject catalog)
        {
            var textures=new System.Collections.Generic.Dictionary<string,(Color32[] pixels,int width)>();
            var entries=catalog.FindProperty("entries");
            for(int i=0;i<entries.arraySize;i++)
            {
                var entry=entries.GetArrayElementAtIndex(i);
                var height=entry.FindPropertyRelative("constructionHeight");var width=entry.FindPropertyRelative("constructionWidth");
                if(height.floatValue>0 && width.floatValue>0)continue;
                var floor=entry.FindPropertyRelative("floorPixel").vector2Value;
                float pixelsPerCell=entry.FindPropertyRelative("pixelsPerCell").floatValue;
                int top=0,left=int.MaxValue,right=0;
                foreach(string layer in new[]{"body","foreground"})
                {
                    var sprite=(Sprite)entry.FindPropertyRelative(layer).objectReferenceValue;
                    if(!sprite)continue;
                    string path=AssetDatabase.GetAssetPath(sprite.texture);
                    if(!textures.TryGetValue(path,out var data))
                    {
                        var texture=new Texture2D(2,2,TextureFormat.RGBA32,false);
                        try
                        {
                            if(!ImageConversion.LoadImage(texture,File.ReadAllBytes(path)))throw new InvalidOperationException("Cannot read facility artwork: "+path);
                            data=(texture.GetPixels32(),texture.width);textures.Add(path,data);
                        }
                        finally{UnityEngine.Object.DestroyImmediate(texture);}
                    }
                    var rect=sprite.rect;
                    for(int y=0;y<(int)rect.height;y++)for(int x=0;x<(int)rect.width;x++)
                        if(data.pixels[((int)rect.y+y)*data.width+(int)rect.x+x].a>0)
                        {top=Math.Max(top,y+1);left=Math.Min(left,x);right=Math.Max(right,x+1);}
                }
                if(height.floatValue==0)height.floatValue=Mathf.Max(0,(top-floor.y)/pixelsPerCell);
                if(width.floatValue==0 && left<int.MaxValue)width.floatValue=(right-left)/pixelsPerCell;
            }
        }
        private static System.Collections.Generic.Dictionary<string,Sprite> Import(string atlas,SpriteMetaData[] slices)
        {
            var importer=(TextureImporter)AssetImporter.GetAtPath(atlas);
            importer.textureType=TextureImporterType.Sprite;importer.spriteImportMode=SpriteImportMode.Multiple;
            importer.spritePixelsPerUnit=64;importer.filterMode=FilterMode.Point;importer.mipmapEnabled=false;
            importer.textureCompression=TextureImporterCompression.Uncompressed;importer.npotScale=TextureImporterNPOTScale.None;
            importer.alphaIsTransparency=false;importer.wrapMode=TextureWrapMode.Clamp;
            var settings=new TextureImporterSettings();importer.ReadTextureSettings(settings);settings.spriteMeshType=SpriteMeshType.FullRect;importer.SetTextureSettings(settings);
#pragma warning disable 618
            importer.spritesheet=slices;
#pragma warning restore 618
            importer.SaveAndReimport();
            return AssetDatabase.LoadAllAssetsAtPath(atlas).OfType<Sprite>().ToDictionary(s=>s.name);
        }
    }
}
