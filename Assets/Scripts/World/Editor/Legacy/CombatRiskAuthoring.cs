using System;
using DungeonStory.World.Content;
using UnityEditor;
using UnityEngine;
namespace DungeonStory.World.Editor
{
    public static class CombatRiskAuthoring
    {
        public static void InstallDemo()
        {
            if(EditorApplication.isPlayingOrWillChangePlaymode||EditorApplication.isCompiling||EditorApplication.isUpdating)throw new InvalidOperationException("Risk authoring requires an idle Editor.");
            const string root="Assets/Settings/World/Demo/CombatComposition/";
            const string path=root+"Raids/Personal observed risk.asset";
            var policy=AssetDatabase.LoadAssetAtPath<RaidRiskPolicySO>(path);
            if(!policy)
            {
                policy=ScriptableObject.CreateInstance<RaidRiskPolicySO>();
                using var values=new SerializedObject(policy);
                values.FindProperty("observationRange").doubleValue=8;
                values.FindProperty("memorySeconds").doubleValue=120;
                values.FindProperty("weight").doubleValue=1;
                values.FindProperty("trapCentiseconds").intValue=1000;
                values.FindProperty("blockadeCentiseconds").intValue=200;
                values.ApplyModifiedPropertiesWithoutUndo();AssetDatabase.CreateAsset(policy,path);
            }
            foreach(string guid in AssetDatabase.FindAssets("t:InvaderBlueprintSO",new[]{root}))
            {
                var troop=AssetDatabase.LoadAssetAtPath<InvaderBlueprintSO>(AssetDatabase.GUIDToAssetPath(guid));
                if(EditorUtility.IsDirty(troop))throw new InvalidOperationException("Preserving unsaved troop risk policy: "+troop.name);
                using var data=new SerializedObject(troop);var field=data.FindProperty("risk");
                if(field.objectReferenceValue)continue;
                field.objectReferenceValue=policy;data.ApplyModifiedPropertiesWithoutUndo();AssetDatabase.SaveAssetIfDirty(troop);
            }
        }
    }
}
