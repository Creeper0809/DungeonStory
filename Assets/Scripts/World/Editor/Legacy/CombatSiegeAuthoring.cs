using System;
using System.Linq;
using DungeonStory.World.Content;
using UnityEditor;
using UnityEngine;
using Object=UnityEngine.Object;
namespace DungeonStory.World.Editor
{
    public static class CombatSiegeAuthoring
    {
        private const string Root="Assets/Settings/World/Demo/CombatComposition/Siege/";
        public static void InstallDemoSiege(WorldContentCatalogSO catalog)
        {
            if(EditorApplication.isPlayingOrWillChangePlaymode||EditorApplication.isCompiling||EditorApplication.isUpdating)
                throw new InvalidOperationException("Siege authoring requires an idle Editor.");
            Clean(catalog);
            var floor=Require<BoundaryConstructionSO>("Assets/Settings/World/Demo/BoundaryConstruction/stone-floor.asset");
            var wood=Require<WorldItemSO>("Assets/Settings/World/SandboxContent/Wood.asset");
            var source=Require<WorldHarvestSourceSO>("Assets/Settings/World/Demo/DemoBedrock.asset");
            var engineer=Require<InvaderBlueprintSO>("Assets/Settings/World/Demo/CombatComposition/Raids/Troop 2.asset");
            RequireMember(catalog,"boundaryConstruction",floor);RequireMember(catalog,"items",wood);
            RequireMember(catalog,"harvestSources",source);RequireMember(catalog,"invaders",engineer);
            using(var original=new SerializedObject(source))if(!Field(original,"excavatesTerrain").boolValue)throw new InvalidOperationException("Demo bedrock is not an excavation source.");
            using(var original=new SerializedObject(engineer))
            {
                var current=Field(original,"siege").objectReferenceValue;
                if(current&&AssetDatabase.GetAssetPath(current)!=Root+"Engineer policy.asset"&&AssetDatabase.GetAssetPath(current)!=Root+"Engineer cost policy.asset")throw new InvalidOperationException("Preserving a custom siege policy on "+engineer.name);
            }
            var stage=Asset<ConstructionStageSO>("Plank construction stage.asset",data=>
            {
                Field(data,"id").stringValue="construction-stage:combat-plank";Field(data,"seconds").floatValue=5;
                var materials=Field(data,"materials");materials.arraySize=1;materials.GetArrayElementAtIndex(0).FindPropertyRelative("item").objectReferenceValue=wood;
                materials.GetArrayElementAtIndex(0).FindPropertyRelative("units").intValue=2;Field(data,"requiredSkills").arraySize=0;
            });
            var deck=Clone(floor,"Plank deck boundary.asset",data=>
            {
                Field(data,"id").stringValue="boundary:combat-plank-deck";Field(data,"displayName").stringValue="임시 판자 다리";
                var stages=Field(data,"stages");stages.arraySize=1;stages.GetArrayElementAtIndex(0).objectReferenceValue=stage;
            });
            var plank=Asset<SiegePlankSO>("Plank crossing.asset",data=>{Base(data,"siege:plank-crossing",wood,4,5,100,2);Field(data,"deck").objectReferenceValue=deck;});
            var climb=Asset<SiegeClimbSO>("Wooden ladder.asset",data=>{Base(data,"siege:wooden-ladder",wood,6,6,75,2);Field(data,"traversalCentisecondsPerCell").intValue=120;});
            var excavate=Asset<SiegeExcavationSO>("Bedrock excavation.asset",data=>{Base(data,"siege:bedrock-excavation",null,1,2,100,0);Field(data,"source").objectReferenceValue=source;});
            var policy=Asset<SiegePlanPolicySO>("Engineer cost policy.asset",data=>
            {
                var actions=Field(data,"actions");actions.arraySize=3;actions.GetArrayElementAtIndex(0).objectReferenceValue=plank;
                actions.GetArrayElementAtIndex(1).objectReferenceValue=climb;actions.GetArrayElementAtIndex(2).objectReferenceValue=excavate;
                Field(data,"preferOpenRoutes").boolValue=false;Field(data,"travelWeight").doubleValue=1;Field(data,"workWeight").doubleValue=1;Field(data,"materialWeight").doubleValue=1;
            });
            // This explicit Demo authoring command enables the requested shared engineering role.
            // Runtime and save loading never modify these authoring choices.
            using(var edit=new SerializedObject(policy))
            {Field(edit,"acceptExternalSupplies").boolValue=true;Field(edit,"supplyOtherSites").boolValue=true;Save(edit);}
            using(var edit=new SerializedObject(catalog))
            {
                var boundaries=Field(edit,"boundaryConstruction");bool present=false;
                for(int i=0;i<boundaries.arraySize;i++)if(boundaries.GetArrayElementAtIndex(i).objectReferenceValue==deck)present=true;
                if(!present){int index=boundaries.arraySize++;boundaries.GetArrayElementAtIndex(index).objectReferenceValue=deck;Save(edit);}
            }
            using(var edit=new SerializedObject(engineer)){Field(edit,"siege").objectReferenceValue=policy;Save(edit);}
        }
        private static void Base(SerializedObject data,string id,WorldItemSO material,int length,double seconds,double hitPoints,int units)
        {
            Field(data,"id").stringValue=id;Field(data,"requiredTool").objectReferenceValue=null;
            Field(data,"maximumLength").intValue=length;Field(data,"secondsPerCell").doubleValue=seconds;Field(data,"hitPoints").doubleValue=hitPoints;
            var rows=Field(data,"materials");rows.arraySize=material?1:0;
            if(material){rows.GetArrayElementAtIndex(0).FindPropertyRelative("item").objectReferenceValue=material;rows.GetArrayElementAtIndex(0).FindPropertyRelative("unitsPerCell").intValue=units;}
        }
        private static void RequireMember(Object owner,string field,Object value)
        {
            using var data=new SerializedObject(owner);var rows=Field(data,field);
            for(int i=0;i<rows.arraySize;i++)if(rows.GetArrayElementAtIndex(i).objectReferenceValue==value)return;
            throw new InvalidOperationException("Missing registered siege input "+field+": "+value.name);
        }
        private static T Require<T>(string path) where T:Object
        {var value=AssetDatabase.LoadAssetAtPath<T>(path)??throw new InvalidOperationException("Missing siege input: "+path);Clean(value);return value;}
        private static void Clean(Object value)
        {if(!value||EditorUtility.IsDirty(value))throw new InvalidOperationException("Preserving missing or unsaved siege input: "+(value?value.name:"<missing>"));}
        private static T Asset<T>(string relative,Action<SerializedObject> initialize) where T:ScriptableObject=>Create<T>(null,relative,initialize);
        private static T Clone<T>(T template,string relative,Action<SerializedObject> initialize) where T:ScriptableObject=>Create(template,relative,initialize);
        private static T Create<T>(T template,string relative,Action<SerializedObject> initialize) where T:ScriptableObject
        {
            string path=Root+relative;var existing=AssetDatabase.LoadAssetAtPath<T>(path);
            if(existing){Clean(existing);return existing;}
            if(AssetDatabase.LoadMainAssetAtPath(path))throw new InvalidOperationException("Conflicting siege asset: "+path);
            var value=template?Object.Instantiate(template):ScriptableObject.CreateInstance<T>();
            using(var edit=new SerializedObject(value)){initialize(edit);edit.ApplyModifiedPropertiesWithoutUndo();}
            Folder(path.Substring(0,path.LastIndexOf('/')));AssetDatabase.CreateAsset(value,path);return value;
        }
        private static void Folder(string path)
        {if(AssetDatabase.IsValidFolder(path))return;int split=path.LastIndexOf('/');Folder(path.Substring(0,split));AssetDatabase.CreateFolder(path.Substring(0,split),path.Substring(split+1));}
        private static SerializedProperty Field(SerializedObject data,string name)=>data.FindProperty(name)??throw new InvalidOperationException("Missing siege field: "+name);
        private static void Save(SerializedObject data)
        {if(!data.ApplyModifiedPropertiesWithoutUndo())return;EditorUtility.SetDirty(data.targetObject);AssetDatabase.SaveAssetIfDirty(data.targetObject);}
    }
}
