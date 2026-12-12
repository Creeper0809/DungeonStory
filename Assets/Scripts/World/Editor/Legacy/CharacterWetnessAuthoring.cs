using DungeonStory.World.Content;
using DungeonStory.World.Presentation;
using UnityEditor;
using UnityEngine;

namespace DungeonStory.World.Editor
{
    internal static class CharacterWetnessAuthoring
    {
        [MenuItem("DungeonStory/Art/Refine Wet Water Details")]
        internal static void RefineWaterDetails()
        {
            Install();
            using var edit=new SerializedObject(AssetDatabase.LoadAssetAtPath<CharacterWetnessSO>("Assets/Settings/World/CharacterAppearance/Rain wetness.asset"));
            edit.FindProperty("skinTint").colorValue=new Color(.98f,.99f,1,1);
            edit.FindProperty("fabricTint").colorValue=new Color(.94f,.96f,.98f,1);
            edit.FindProperty("hairTint").colorValue=new Color(.94f,.96f,.98f,1);
            edit.FindProperty("highlights").vector3Value=new Vector3(.6f,.4f,.55f);
            edit.ApplyModifiedPropertiesWithoutUndo();
            foreach(string guid in AssetDatabase.FindAssets("t:CharacterVisualStyleSO",new[]{"Assets/Settings/World"}))
            {
                using var style=new SerializedObject(AssetDatabase.LoadAssetAtPath<CharacterVisualStyleSO>(AssetDatabase.GUIDToAssetPath(guid)));
                var rows=style.FindProperty("outfits");
                for(int i=0;i<rows.arraySize;i++)
                {
                    var row=rows.GetArrayElementAtIndex(i);
                    if((row.FindPropertyRelative("equipment").objectReferenceValue as EquipmentDefinitionSO)?.Id=="gear:shirt")
                        row.FindPropertyRelative("wetTransmission").floatValue=.2f;
                }
                style.ApplyModifiedPropertiesWithoutUndo();
            }
            AssetDatabase.SaveAssets();
        }
        [MenuItem("DungeonStory/Art/Connect Character Wetness")]
        internal static void Install()
        {
            const string path="Assets/Settings/World/CharacterAppearance/Rain wetness.asset";
            var profile=AssetDatabase.LoadAssetAtPath<CharacterWetnessSO>(path);
            bool first=!profile;
            if(first) {profile=ScriptableObject.CreateInstance<CharacterWetnessSO>();AssetDatabase.CreateAsset(profile,path);}
            foreach(string guid in AssetDatabase.FindAssets("t:CharacterVisualStyleSO",new[]{"Assets/Settings/World"}))
            {
                var style=AssetDatabase.LoadAssetAtPath<CharacterVisualStyleSO>(AssetDatabase.GUIDToAssetPath(guid));
                using var edit=new SerializedObject(style);
                if(!edit.FindProperty("wetness").objectReferenceValue) edit.FindProperty("wetness").objectReferenceValue=profile;
                if(first)
                {
                    var outfits=edit.FindProperty("outfits");
                    for(int i=0;i<outfits.arraySize;i++)
                    {
                        var row=outfits.GetArrayElementAtIndex(i);
                        var equipment=row.FindPropertyRelative("equipment").objectReferenceValue as EquipmentDefinitionSO;
                        if(equipment && equipment.Id=="gear:shirt") row.FindPropertyRelative("wetTransmission").floatValue=.35f;
                    }
                }
                edit.ApplyModifiedPropertiesWithoutUndo();
            }
            AssetDatabase.SaveAssets();
        }
    }
}
