using System;
using DungeonStory.World.Content;
using UnityEditor;
using UnityEngine;
using Object=UnityEngine.Object;
namespace DungeonStory.World.Editor
{
    public static class CombatTroopClothingAuthoring
    {
        private const string Shared="Assets/Settings/World/SandboxContent/";
        private const string Root="Assets/Settings/World/Demo/CombatComposition/";
        public static void InstallDemoClothing()
        {
            var shirt=Require<WorldItemSO>(Shared+"Equipment/Shirt item.asset");
            var underwear=Require<WorldItemSO>(Shared+"Equipment/Underwear item.asset");
            var garments=new Object[]{underwear,shirt};
            void Dress(string path)
            {var troop=Require<InvaderBlueprintSO>(path);using var data=new SerializedObject(troop);Append(data.FindProperty("equipment"),garments);Save(data);}
            for(int i=0;i<3;i++)Dress(Root+"Raids/Troop "+i+".asset");
            Dress(Root+"Shield/Troop.asset");
            foreach(string role in new[]{"arson","radiance","interference","capture"})Dress(Root+"Purification/"+role+" troop.asset");
            var programs=new System.Collections.Generic.List<FortRecruitmentProfileSO>();
            foreach(string rank in new[]{"basic","elite","siege"})programs.Add(Require<FortRecruitmentProfileSO>(Shared+"Campaign/Capital "+rank+" recruitment.asset"));
            foreach(string role in new[]{"arson","radiance","interference","capture"})programs.Add(Require<FortRecruitmentProfileSO>(Root+"Purification/"+role+" recruitment.asset"));
            var shield=Require<FortRecruitmentProfileSO>(Root+"Shield/Recruitment.asset");programs.Add(shield);
            foreach(var program in programs)
            {
                using var data=new SerializedObject(program);Append(data.FindProperty("additionalEquipment"),garments);
                if(program==shield)Append(data.FindProperty("additionalEquipment"),new Object[]{Require<WorldItemSO>(Root+"Shield/Item.asset")});
                Save(data);
            }
            var garrison=Require<GarrisonProfileSO>(Shared+"Campaign/Capital garrison.asset");
            using(var data=new SerializedObject(garrison))
            {var rows=data.FindProperty("units");for(int i=0;i<rows.arraySize;i++)Append(rows.GetArrayElementAtIndex(i).FindPropertyRelative("equipment"),garments);Save(data);}
        }
        private static void Append(SerializedProperty rows,Object[] values)
        {
            foreach(var value in values)
            {
                bool found=false;for(int i=0;i<rows.arraySize;i++)if(rows.GetArrayElementAtIndex(i).objectReferenceValue==value)found=true;
                if(!found)rows.GetArrayElementAtIndex(rows.arraySize++).objectReferenceValue=value;
            }
        }
        private static T Require<T>(string path) where T:Object
        {var asset=AssetDatabase.LoadAssetAtPath<T>(path);if(!asset||EditorUtility.IsDirty(asset))throw new InvalidOperationException("Preserving missing or unsaved troop clothing input: "+path);return asset;}
        private static void Save(SerializedObject data){data.ApplyModifiedPropertiesWithoutUndo();AssetDatabase.SaveAssetIfDirty(data.targetObject);}
    }
}
