using System;
using UnityEditor;
using UnityEngine;

namespace DungeonStory.World.Editor
{
    internal static class TorchVfxAuthoring
    {
        private const string Atlas="Assets/Art/Environment/TorchFlame/torch-flame.png";
        private const string Folder="Assets/Settings/World/Demo/CaveTorch/";
        [MenuItem("DungeonStory/Demo/Connect Torch VFX")]
        internal static void Install()
        {
            if(EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling || EditorApplication.isUpdating)
                throw new InvalidOperationException("Torch VFX authoring requires idle Editor.");
            AssetDatabase.ImportAsset(Atlas,ImportAssetOptions.ForceSynchronousImport);
            var importer=(TextureImporter)AssetImporter.GetAtPath(Atlas);
            importer.textureType=TextureImporterType.Sprite;importer.spritePixelsPerUnit=64;
            importer.filterMode=FilterMode.Point;importer.mipmapEnabled=false;
            importer.textureCompression=TextureImporterCompression.Uncompressed;importer.alphaIsTransparency=true;
            importer.SaveAndReimport();
            var texture=AssetDatabase.LoadAssetAtPath<Texture2D>(Atlas);
            Sprite Slice(string name,Rect rect,Vector2 pivot)
            {
                string path=Folder+name+".asset";var sprite=AssetDatabase.LoadAssetAtPath<Sprite>(path);
                if(sprite)return sprite;
                sprite=Sprite.Create(texture,rect,pivot,64,0,SpriteMeshType.FullRect);sprite.name=name;
                AssetDatabase.CreateAsset(sprite,path);return sprite;
            }
            string profilePath=Folder+"Torch flame VFX.asset";
            var profile=AssetDatabase.LoadAssetAtPath<ScriptableObject>(profilePath);
            if(!profile)
            {
                profile=ScriptableObject.CreateInstance("DungeonStory.World.Presentation.FacilityFlameStyleSO");
                using var edit=new SerializedObject(profile);var frames=edit.FindProperty("frames");frames.arraySize=12;
                for(int i=0;i<12;i++)frames.GetArrayElementAtIndex(i).objectReferenceValue=Slice("Flame frame "+i,new Rect(i*32,32,32,32),new Vector2(.5f,0));
                edit.FindProperty("glow").objectReferenceValue=Slice("Flame glow",new Rect(448,0,64,64),new Vector2(.5f,.5f));
                edit.ApplyModifiedPropertiesWithoutUndo();AssetDatabase.CreateAsset(profile,profilePath);
            }
            var catalog=AssetDatabase.LoadAssetAtPath<ScriptableObject>("Assets/Resources/FacilityArtCatalog.asset");
            var torch=AssetDatabase.LoadAssetAtPath<ScriptableObject>(Folder+"Cave torch.asset");
            using(var edit=new SerializedObject(catalog))
            {
                var entries=edit.FindProperty("entries");bool found=false;
                for(int i=0;i<entries.arraySize;i++)
                {
                    var row=entries.GetArrayElementAtIndex(i);
                    if(row.FindPropertyRelative("definition").objectReferenceValue!=torch)continue;
                    var slot=row.FindPropertyRelative("flame");
                    if(!slot.objectReferenceValue)slot.objectReferenceValue=profile;
                    found=true;break;
                }
                if(!found)throw new InvalidOperationException("Cave torch appearance is missing.");
                edit.ApplyModifiedPropertiesWithoutUndo();EditorUtility.SetDirty(catalog);
            }
            AssetDatabase.SaveAssets();
        }
    }
}
