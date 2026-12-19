using System;
using System.IO;
using System.Linq;
using DungeonStory.World.Authoring;
using DungeonStory.World.Content;
using UnityEditor;
using UnityEngine;

namespace DungeonStory.World.Editor
{
    public static class ForestSceneryAuthoring
    {
        private const string Root="Assets/Art/Environment/ForestDetails/";

        internal static Sprite SmallStone() =>
            AssetDatabase.LoadAllAssetsAtPath(Root + "forest-details.png").OfType<Sprite>()
                .SingleOrDefault(sprite => sprite.name == "moss-stones")
            ?? throw new InvalidOperationException("Missing moss-stones sprite in forest-details.png.");

        [Serializable] private sealed class Manifest { public Slice[] sprites; }
        [Serializable] private sealed class Slice { public string name; public int x,y,width,height; }
        [MenuItem("DungeonStory/Art/Install Forest Scenery")]
        public static void Install()
        {
            if(EditorApplication.isPlayingOrWillChangePlaymode)throw new InvalidOperationException("Import forest art outside Play.");
            var manifest=JsonUtility.FromJson<Manifest>(File.ReadAllText(Root+"forest-details.json"));
            string path=Root+"forest-details.png";
            AssetDatabase.ImportAsset(path,ImportAssetOptions.ForceSynchronousImport);
            var importer=(TextureImporter)AssetImporter.GetAtPath(path);
            importer.textureType=TextureImporterType.Sprite; importer.spriteImportMode=SpriteImportMode.Multiple;
            importer.spritePixelsPerUnit=64; importer.filterMode=FilterMode.Point; importer.mipmapEnabled=false;
            importer.textureCompression=TextureImporterCompression.Uncompressed; importer.npotScale=TextureImporterNPOTScale.None;
            importer.alphaIsTransparency=false; importer.wrapMode=TextureWrapMode.Clamp; importer.sRGBTexture=true;
            importer.maxTextureSize=2048;
            var settings=new TextureImporterSettings();importer.ReadTextureSettings(settings);settings.spriteMeshType=SpriteMeshType.FullRect;importer.SetTextureSettings(settings);
#pragma warning disable 618
            importer.spritesheet=manifest.sprites.Select(s=>new SpriteMetaData{name=s.name,rect=new Rect(s.x,s.y,s.width,s.height),alignment=(int)SpriteAlignment.BottomCenter,pivot=new Vector2(.5f,0)}).ToArray();
#pragma warning restore 618
            importer.SaveAndReimport();
            var sprites=AssetDatabase.LoadAllAssetsAtPath(path).OfType<Sprite>().ToDictionary(s=>s.name);
            var tree=AssetDatabase.LoadAssetAtPath<WorldSymbolProfileSO>("Assets/Settings/World/SandboxContent/Tree symbol.asset");
            using(var edit=new SerializedObject(tree))
            {
                var variants=edit.FindProperty("groundTreeVariants");
                foreach(string name in new[]{"elder-oak","high-cedar"})
                {
                    int index=-1;
                    for(int i=0;i<variants.arraySize;i++)
                        if(variants.GetArrayElementAtIndex(i).FindPropertyRelative("trunk").objectReferenceValue==sprites[name+"-trunk"])index=i;
                    if(index<0)index=variants.arraySize++;
                    var row=variants.GetArrayElementAtIndex(index);
                    row.FindPropertyRelative("trunk").objectReferenceValue=sprites[name+"-trunk"];
                    row.FindPropertyRelative("crown").objectReferenceValue=sprites[name+"-crown"];
                }
                edit.ApplyModifiedPropertiesWithoutUndo();
            }
            int palettes=0;
            foreach(string guid in AssetDatabase.FindAssets("t:WorldSiteArtSO"))
            {
                var art=AssetDatabase.LoadAssetAtPath<WorldSiteArtSO>(AssetDatabase.GUIDToAssetPath(guid));
                if(art.NativePixelsPerCell!=64)continue;
                using var edit=new SerializedObject(art);
                Set("meadowProps",new[]{"fern","low-shrub"});Set("bankProps",new[]{"bank-reeds","fern"});
                edit.FindProperty("sceneryDensity").floatValue=.38f;
                edit.ApplyModifiedPropertiesWithoutUndo();palettes++;
                void Set(string field,string[] names)
                {var list=edit.FindProperty(field);list.arraySize=names.Length;for(int i=0;i<names.Length;i++)list.GetArrayElementAtIndex(i).objectReferenceValue=sprites[names[i]];}
            }
            if(palettes==0)throw new InvalidOperationException("No native terrain palettes to bind forest scenery.");
            // Migrate the new setting once; preserve authored zero and other counts.
            string profilePath=NaturalTerrainAuthoring.Folder+"/Local terrain.asset";
            var profile=AssetDatabase.LoadAssetAtPath<LocalTerrainProfileSO>(profilePath);
            if(!File.ReadAllText(profilePath).Contains("\n  surfaceLakeCount:"))
            {using var edit=new SerializedObject(profile);edit.FindProperty("surfaceLakeCount").intValue=1;edit.ApplyModifiedPropertiesWithoutUndo();}
            profile.Compile();AssetDatabase.SaveAssets();
            Debug.Log("FOREST_ART=PASS palettes="+palettes+" native64 tall trees2 props3; surface lake setting migrated");
        }
    }
}
