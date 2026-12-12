using System;
using DungeonStory.World.Content;
using UnityEditor;
using UnityEngine;
namespace DungeonStory.World.Editor
{
    public static class CombatSiegeRecoveryAuthoring
    {
        public static void InstallDemoRecovery()
        {
            if(EditorApplication.isPlayingOrWillChangePlaymode||EditorApplication.isCompiling||EditorApplication.isUpdating)throw new InvalidOperationException("Recovery authoring needs an idle Editor.");
            foreach(string name in new[]{"Plank crossing","Wooden ladder"})
            {
                string path="Assets/Settings/World/Demo/CombatComposition/Siege/"+name+".asset";
                var asset=AssetDatabase.LoadAssetAtPath<SiegeActionSO>(path)??throw new InvalidOperationException("Missing recovery source: "+path);
                if(EditorUtility.IsDirty(asset))throw new InvalidOperationException("Preserving unsaved siege definition: "+path);
                using var data=new SerializedObject(asset);var recovery=data.FindProperty("recoveryMaterials");
                if(recovery.arraySize>0)continue;
                var materials=data.FindProperty("materials");if(materials.arraySize==0)throw new InvalidOperationException("Recovery needs actual construction inputs.");
                recovery.arraySize=materials.arraySize;
                for(int i=0;i<materials.arraySize;i++)
                {
                    var source=materials.GetArrayElementAtIndex(i);var target=recovery.GetArrayElementAtIndex(i);
                    int units=source.FindPropertyRelative("unitsPerCell").intValue;if(units<=0)throw new InvalidOperationException("Invalid construction input.");
                    target.FindPropertyRelative("item").objectReferenceValue=source.FindPropertyRelative("item").objectReferenceValue;
                    target.FindPropertyRelative("unitsPerCell").intValue=Math.Max(1,units/2);
                }
                data.FindProperty("recoverySecondsPerCell").doubleValue=2;
                if(data.ApplyModifiedPropertiesWithoutUndo()){EditorUtility.SetDirty(asset);AssetDatabase.SaveAssetIfDirty(asset);}
            }
        }
    }
}
