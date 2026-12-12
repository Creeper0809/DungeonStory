using System;
using DungeonStory.World.Combat;
using DungeonStory.World.Content;
using UnityEditor;
using UnityEngine;
using Object=UnityEngine.Object;
namespace DungeonStory.World.Editor
{
    public static class CombatSurfaceIceAuthoring
    {
        private const string Root="Assets/Settings/World/Demo/CombatComposition/";
        public static void InstallDemo()
        {
            if(EditorApplication.isPlayingOrWillChangePlaymode||EditorApplication.isCompiling||EditorApplication.isUpdating)
                throw new InvalidOperationException("Finish Play and import before installing surface freezing.");
            var catalog=Require<WorldContentCatalogSO>("Assets/Settings/World/Demo/DemoCatalog.asset");Clean(catalog);
            using var data=new SerializedObject(catalog);
            var original=(SurfacePrecipitationSO)Field(data,"surfacePrecipitation").objectReferenceValue;Clean(original);
            var surface=Create("Surface freezing.asset",original,edit=>
            {Field(edit,"freezingEnabled").boolValue=true;Field(edit,"freezeTemperature").floatValue=0;Field(edit,"freezeUnitsPerSecond").doubleValue=.1;Field(edit,"maximumSurfaceIceUnits").doubleValue=50;});
            var effect=Create<CombatSurfaceFreezeEffectSO>("Effects/Freeze wet surface.asset",null,edit=>
            {
                var amount=Field(edit,"amount");amount.FindPropertyRelative("constant").doubleValue=50;
                amount.FindPropertyRelative("eventScale").doubleValue=0;amount.FindPropertyRelative("consumedScale").doubleValue=0;
            });
            var tag=Require<WorldTagSO>(Root+"Tags/freeze.asset");
            var reaction=Create<CombatReactionSO>("Reactions/Freeze wet surface.asset",null,edit=>
            {
                Field(edit,"id").stringValue="combat-reaction:freeze-wet-surface";Field(edit,"eventKind").intValue=(int)CombatEventKind.StatusApplied;
                Field(edit,"eventTag").objectReferenceValue=tag;Field(edit,"priority").intValue=20;
                Field(edit,"conditions").arraySize=0;Field(edit,"costs").arraySize=0;Field(edit,"environmentCosts").arraySize=0;
                var effects=Field(edit,"effects");effects.arraySize=1;effects.GetArrayElementAtIndex(0).objectReferenceValue=effect;
                Field(edit,"radius").doubleValue=0;Field(edit,"maximumTargets").intValue=1;Field(edit,"hostileOnly").boolValue=true;
            });
            var reactions=(CombatReactionCatalogSO)Field(data,"combatReactions").objectReferenceValue;Clean(reactions);
            using(var edit=new SerializedObject(reactions))
            {
                var entries=Field(edit,"reactions");bool found=false;
                for(int i=0;i<entries.arraySize;i++)found|=entries.GetArrayElementAtIndex(i).objectReferenceValue==reaction;
                if(!found)entries.GetArrayElementAtIndex(entries.arraySize++).objectReferenceValue=reaction;Save(edit);
            }
            Field(data,"surfacePrecipitation").objectReferenceValue=surface;Save(data);
        }
        private static T Create<T>(string relative,T template,Action<SerializedObject> initialize)where T:ScriptableObject
        {
            string path=Root+relative;var existing=AssetDatabase.LoadAssetAtPath<T>(path);if(existing){Clean(existing);return existing;}
            if(AssetDatabase.LoadMainAssetAtPath(path))throw new InvalidOperationException("Occupied surface freezing asset path: "+path);
            var value=template?Object.Instantiate(template):ScriptableObject.CreateInstance<T>();
            using(var edit=new SerializedObject(value)){initialize(edit);edit.ApplyModifiedPropertiesWithoutUndo();}
            AssetDatabase.CreateAsset(value,path);return value;
        }
        private static T Require<T>(string path)where T:Object=>AssetDatabase.LoadAssetAtPath<T>(path)??throw new InvalidOperationException("Missing surface freezing input: "+path);
        private static void Clean(Object value){if(!value||EditorUtility.IsDirty(value))throw new InvalidOperationException("Preserving missing or unsaved surface freezing input.");}
        private static SerializedProperty Field(SerializedObject data,string field)=>data.FindProperty(field)??throw new InvalidOperationException("Missing surface freezing field: "+field);
        private static void Save(SerializedObject data){if(!data.ApplyModifiedPropertiesWithoutUndo())return;EditorUtility.SetDirty(data.targetObject);AssetDatabase.SaveAssetIfDirty(data.targetObject);}
    }
}
