using System;
using DungeonStory.World.Content;
using UnityEditor;
using UnityEngine;

namespace DungeonStory.World.Editor
{
    internal static class CarriedGoodsAuthoring
    {
        internal const string Atlas="Assets/Art/Items/CarriedGoods/carried-goods.png";
        [MenuItem("DungeonStory/Art/Import Carried Goods")]
        internal static void Install()
        {
            string[] names={"wood","ore","food","water"};var slices=new SpriteMetaData[12];
            for(int row=0;row<4;row++)for(int n=0;n<3;n++)slices[row*3+n]=new SpriteMetaData
            {name=names[row]+"-"+n,rect=new Rect(n*40,(3-row)*40,40,40),alignment=(int)SpriteAlignment.Center,pivot=new Vector2(.5f,.5f)};
            var sprites=NativePixelAtlasImporter.Import(Atlas,64,slices,preserveExistingSlices:true);
            string[] profiles={"Timber","Ore","Food","Water"};
            for(int i=0;i<profiles.Length;i++)
            {
                var profile=AssetDatabase.LoadAssetAtPath<WorldSymbolProfileSO>("Assets/Settings/World/SandboxContent/"+profiles[i]+" symbol.asset");
                if(!profile)throw new InvalidOperationException("Missing carry profile "+profiles[i]);
                using var edit=new SerializedObject(profile);var list=edit.FindProperty("carriedSprites");list.arraySize=3;
                for(int n=0;n<3;n++)list.GetArrayElementAtIndex(n).objectReferenceValue=sprites[names[i]+"-"+n];
                edit.ApplyModifiedPropertiesWithoutUndo();
                if(profile.ReadCarriedSprite(1)!=sprites[names[i]+"-0"] || profile.ReadCarriedSprite(5)!=sprites[names[i]+"-1"] || profile.ReadCarriedSprite(10)!=sprites[names[i]+"-2"] || profile.ReadCarriedSprite(0))
                    throw new InvalidOperationException("Carry quantity selection failed: "+profile.name);
            }
            AssetDatabase.SaveAssets();Debug.Log("CARRIED_ART=PASS 12 sprites, Point/64PPU, quantity selection 0/1/5/10");
        }
    }
}
