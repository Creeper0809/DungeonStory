using System;
using DungeonStory.World.Content;
using UnityEditor;
using UnityEngine;
namespace DungeonStory.World.Editor
{
    public static class CombatRaidSupplyAuthoring
    {
        private const string Root="Assets/Settings/World/Demo/CombatComposition/";
        [MenuItem("DungeonStory/Demo/Install Finite Raid Supplies")]
        public static void InstallDemoSupplies()
        {
            if(EditorApplication.isPlayingOrWillChangePlaymode||EditorApplication.isCompiling||EditorApplication.isUpdating)throw new InvalidOperationException("Finish Editor activity before raid supply authoring.");
            var source=Require<RaidSourceSO>(Root+"Raids/Capital source.asset");
            var engineer=Require<InvaderBlueprintSO>(Root+"Raids/Troop 2.asset");
            var wood=Require<WorldItemSO>("Assets/Settings/World/SandboxContent/Wood.asset");
            var economy=Require<FortEconomyProfileSO>("Assets/Settings/World/SandboxContent/Campaign/Capital economy.asset");
            const string path=Root+"Siege/Finite engineer supplies.asset";
            using(var data=new SerializedObject(source))
            {var current=Field(data,"supplies").objectReferenceValue;if(current && AssetDatabase.GetAssetPath(current)!=path)throw new InvalidOperationException("Preserving a custom raid supply policy.");}
            var supplies=AssetDatabase.LoadAssetAtPath<RaiderSupplySO>(path);
            if(!supplies)
            {
                if(AssetDatabase.LoadMainAssetAtPath(path))throw new InvalidOperationException("Conflicting supply asset type.");
                Folder(path.Substring(0,path.LastIndexOf('/')));
                supplies=ScriptableObject.CreateInstance<RaiderSupplySO>();
                using(var data=new SerializedObject(supplies))
                {
                    var rows=Field(data,"provisions");rows.arraySize=1;var row=rows.GetArrayElementAtIndex(0);
                    row.FindPropertyRelative("invader").objectReferenceValue=engineer;row.FindPropertyRelative("item").objectReferenceValue=wood;row.FindPropertyRelative("unitsPerMember").intValue=12;
                    data.ApplyModifiedPropertiesWithoutUndo();
                }
                AssetDatabase.CreateAsset(supplies,path);
            }
            else Clean(supplies);
            // Authored finite new-game stock. No minimum-stock refill or load-time
            // grant is introduced, and an existing amount is never overwritten.
            using(var data=new SerializedObject(economy))
            {
                var rows=Field(data,"initialStock");bool present=false;
                for(int i=0;i<rows.arraySize;i++)if(rows.GetArrayElementAtIndex(i).FindPropertyRelative("item").objectReferenceValue==wood)present=true;
                if(!present){int i=rows.arraySize++;var row=rows.GetArrayElementAtIndex(i);row.FindPropertyRelative("item").objectReferenceValue=wood;row.FindPropertyRelative("units").intValue=24;Save(data);}
            }
            using(var data=new SerializedObject(source)){Field(data,"supplies").objectReferenceValue=supplies;Save(data);}
            Debug.Log("Installed finite engineer supply relation: 12 carried wood per engineer; 24 initial Capital wood. Existing tuned values preserved.");
        }
        private static T Require<T>(string path) where T:UnityEngine.Object
        {var value=AssetDatabase.LoadAssetAtPath<T>(path)??throw new InvalidOperationException("Missing raid supply input: "+path);Clean(value);return value;}
        private static void Clean(UnityEngine.Object value){if(EditorUtility.IsDirty(value))throw new InvalidOperationException("Preserving unsaved input: "+AssetDatabase.GetAssetPath(value));}
        private static SerializedProperty Field(SerializedObject data,string field)=>data.FindProperty(field)??throw new InvalidOperationException("Missing raid supply field: "+field);
        private static void Save(SerializedObject data){if(!data.ApplyModifiedPropertiesWithoutUndo())return;EditorUtility.SetDirty(data.targetObject);AssetDatabase.SaveAssetIfDirty(data.targetObject);}
        private static void Folder(string path){if(AssetDatabase.IsValidFolder(path))return;int i=path.LastIndexOf('/');Folder(path.Substring(0,i));AssetDatabase.CreateFolder(path.Substring(0,i),path.Substring(i+1));}
    }
}
