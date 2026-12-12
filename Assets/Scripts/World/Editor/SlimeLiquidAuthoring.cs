using UnityEditor;
using UnityEngine;
using DungeonStory.World.Presentation;
using DungeonStory.World.Content;

namespace DungeonStory.World.Editor
{
    internal static class SlimeLiquidAuthoring
    {
        internal static void Install()
        {
            const string root="Assets/Settings/World/Slime/";
            var solid=AssetDatabase.LoadAssetAtPath<FoodDigestionVisualSO>(root+"Solid food digestion.asset");
            if(!solid)
            {
                solid=ScriptableObject.CreateInstance<FoodDigestionVisualSO>();
                AssetDatabase.CreateAsset(solid,root+"Solid food digestion.asset");
            }
            var stew=AssetDatabase.LoadAssetAtPath<FoodDigestionVisualSO>(root+"Stew digestion.asset");
            if(!stew)
            {
                stew=ScriptableObject.CreateInstance<FoodDigestionVisualSO>();
                using var settings=new SerializedObject(stew);
                settings.FindProperty("seconds").floatValue=14;
                settings.FindProperty("fragments").intValue=8;
                settings.FindProperty("fragmentPixels").floatValue=1.2f;
                settings.FindProperty("primary").colorValue=new Color(.8f,.4f,.19f);
                settings.FindProperty("secondary").colorValue=new Color(.68f,.58f,.32f);
                settings.ApplyModifiedPropertiesWithoutUndo();
                AssetDatabase.CreateAsset(stew,root+"Stew digestion.asset");
            }
            foreach(var age in new[]{"young","adult"}) foreach(var sex in new[]{"female","male"})
            {
                string path=root+age+" digestion.asset";
                var digestion=AssetDatabase.LoadAssetAtPath<CharacterDigestionStyleSO>(path);
                if(!digestion)
                {
                    digestion=ScriptableObject.CreateInstance<CharacterDigestionStyleSO>();
                    using var settings=new SerializedObject(digestion);
                    settings.FindProperty("region").vector4Value=age=="adult" ? new Vector4(54,70,6,5) : new Vector4(62,23,12,8);
                    settings.ApplyModifiedPropertiesWithoutUndo();AssetDatabase.CreateAsset(digestion,path);
                }
                EnsureFoodBindings(digestion,solid,stew);
                var asset=AssetDatabase.LoadAssetAtPath<CharacterVisualStyleSO>(
                    "Assets/Settings/World/Slime/Style slime_"+age+"-"+sex+".asset");
                if(!asset)throw new System.InvalidOperationException("Missing slime style: "+age+"/"+sex);
                using var so=new SerializedObject(asset);
                so.FindProperty("bodyOpacity").floatValue=.9f;
                so.FindProperty("liquidStrength").floatValue=.9f;
                so.FindProperty("liquidFlowSpeed").floatValue=.8f;
                so.FindProperty("liquidBubbles").floatValue=.55f;
                so.FindProperty("digestion").objectReferenceValue=digestion;
                so.ApplyModifiedPropertiesWithoutUndo(); EditorUtility.SetDirty(asset);
            }
            AssetDatabase.SaveAssets();
        }

        private static void EnsureFoodBindings(CharacterDigestionStyleSO digestion,FoodDigestionVisualSO solid,FoodDigestionVisualSO stew)
        {
            using var settings=new SerializedObject(digestion);
            var foods=settings.FindProperty("foods");
            string[] items={"PreservedFood","Ration plate","Stew","Cultivation/Cave mushroom",
                "Cultivation/Grain ration","Cultivation/Grain","Cultivation/Mushroom stew"};
            for(int i=0;i<items.Length;i++)
            {
                var item=AssetDatabase.LoadAssetAtPath<WorldItemSO>("Assets/Settings/World/SandboxContent/"+items[i]+".asset");
                if(!item)throw new System.InvalidOperationException("Missing digestion food "+items[i]);
                bool present=false;
                for(int j=0;j<foods.arraySize;j++)present|=foods.GetArrayElementAtIndex(j).FindPropertyRelative("item").objectReferenceValue==item;
                if(present)continue; // Preserve authored appearance choices.
                var row=foods.GetArrayElementAtIndex(foods.arraySize++);
                row.FindPropertyRelative("item").objectReferenceValue=item;
                row.FindPropertyRelative("visual").objectReferenceValue=i==2||i==6?stew:solid;
            }
            if(settings.ApplyModifiedPropertiesWithoutUndo())EditorUtility.SetDirty(digestion);
        }
    }
}
