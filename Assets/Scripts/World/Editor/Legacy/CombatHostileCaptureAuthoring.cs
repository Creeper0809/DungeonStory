using System;
using System.Linq;
using DungeonStory.World.Content;
using UnityEditor;
using UnityEngine;
using Object=UnityEngine.Object;
namespace DungeonStory.World.Editor
{
    public static class CombatHostileCaptureAuthoring
    {
        private const string Root="Assets/Settings/World/Demo/CombatComposition/";
        public const string CaptivePartyPath=Root+"Capture/Resident captive party.asset";
        public const string CapturePolicyPath=Root+"Capture/Physical capture.asset";
        public const string CaptureTroopPath=Root+"Purification/capture troop.asset";
        private const string EncounterPolicyPath=Root+"Capture/Resident captive encounters.asset";
        private const string EncounterSettingsPath=Root+"Capture/Encounter settings.asset";
        [MenuItem("DungeonStory/Demo/Install Physical Hostile Capture")]
        public static void InstallDemo()
        {
            if(EditorApplication.isPlayingOrWillChangePlaymode||EditorApplication.isCompiling||EditorApplication.isUpdating)
                throw new InvalidOperationException("Finish Play and import before installing hostile capture.");
            var catalog=Require<WorldContentCatalogSO>("Assets/Settings/World/Demo/DemoCatalog.asset");
            var troop=Require<InvaderBlueprintSO>(CaptureTroopPath);
            using var catalogData=new SerializedObject(catalog);
            var template=(TravelPartySO)Field(catalogData,"expeditionTravel").objectReferenceValue;Clean(template);
            Clean(catalog);Clean(troop);
            CheckReference(Field(catalogData,"capturedResidentTravel"),CaptivePartyPath);
            using(var troopData=new SerializedObject(troop))CheckReference(Field(troopData,"capture"),CapturePolicyPath);
            var policy=Create<HostileCaptureSO>(CapturePolicyPath,null,data=>
            {Field(data,"searchRadiusCells").doubleValue=20;Field(data,"maximumCarryMassKilograms").doubleValue=160;});
            var party=Create(CaptivePartyPath,template,data=>
            {Field(data,"id").stringValue="combat-travel:captured-residents";Field(data,"label").stringValue="생포된 주민";Field(data,"playerControlled").boolValue=false;});
            RegisterEncounters(catalogData,template,party);
            using(var edit=new SerializedObject(troop)){Field(edit,"capture").objectReferenceValue=policy;Save(edit);}
            Field(catalogData,"capturedResidentTravel").objectReferenceValue=party;
            var parties=Field(catalogData,"travelParties");
            if(!Enumerable.Range(0,parties.arraySize).Any(i=>parties.GetArrayElementAtIndex(i).objectReferenceValue==party))
                parties.GetArrayElementAtIndex(parties.arraySize++).objectReferenceValue=party;
            Save(catalogData);
            var impact=Require<CombatDamageEffectSO>(Root+"Effects/Capture nonlethal impact.asset");Clean(impact);
            using(var edit=new SerializedObject(impact))
            {
                var amount=Field(edit,"amount");var constant=amount.FindPropertyRelative("constant");
                // Migrate only this installer's original fractional-HP input. Custom authored values remain intact.
                if(constant.doubleValue==.04 && amount.FindPropertyRelative("eventScale").doubleValue==0 && amount.FindPropertyRelative("consumedScale").doubleValue==0)
                {constant.doubleValue=20;Save(edit);}
            }
            Debug.Log("Connected the existing nonlethal capture troop to physical resident transport and a registered allied captive travel definition.");
        }
        private static void RegisterEncounters(SerializedObject catalog,TravelPartySO template,TravelPartySO party)
        {
            var source=(EncounterSettingsSO)Field(catalog,"encounters").objectReferenceValue;Clean(source);
            EncounterPartyPolicySO templatePolicy=null;
            using(var sourceData=new SerializedObject(source))
            {
                var policies=Field(sourceData,"policies");
                for(int i=0;i<policies.arraySize;i++)
                {
                    var candidate=(EncounterPartyPolicySO)policies.GetArrayElementAtIndex(i).objectReferenceValue;Clean(candidate);
                    using var candidateData=new SerializedObject(candidate);
                    if(Field(candidateData,"party").objectReferenceValue==template){templatePolicy=candidate;break;}
                }
            }
            if(!templatePolicy)throw new InvalidOperationException("Missing expedition encounter policy for captive travel authoring.");
            var captivePolicy=Create(EncounterPolicyPath,templatePolicy,data=>Field(data,"party").objectReferenceValue=party);
            using(var policyData=new SerializedObject(captivePolicy))
                if(Field(policyData,"party").objectReferenceValue!=party)throw new InvalidOperationException("Preserving custom captive encounter policy party.");
            var settings=Create(EncounterSettingsPath,source,_=>{});
            using(var settingsData=new SerializedObject(settings))
            {
                var policies=Field(settingsData,"policies");
                if(!Enumerable.Range(0,policies.arraySize).Any(i=>policies.GetArrayElementAtIndex(i).objectReferenceValue==captivePolicy))
                    policies.GetArrayElementAtIndex(policies.arraySize++).objectReferenceValue=captivePolicy;
                Save(settingsData);
            }
            Field(catalog,"encounters").objectReferenceValue=settings;
        }
        private static void CheckReference(SerializedProperty field,string path)
        {if(field.objectReferenceValue && AssetDatabase.GetAssetPath(field.objectReferenceValue)!=path)throw new InvalidOperationException("Preserving custom capture reference: "+field.propertyPath);}
        private static T Require<T>(string path)where T:Object=>AssetDatabase.LoadAssetAtPath<T>(path)??throw new InvalidOperationException("Missing capture input: "+path);
        private static void Clean(Object value){if(!value||EditorUtility.IsDirty(value))throw new InvalidOperationException("Preserving missing or unsaved capture input.");}
        private static T Create<T>(string path,T template,Action<SerializedObject> initialize)where T:ScriptableObject
        {
            var existing=AssetDatabase.LoadAssetAtPath<T>(path);if(existing){Clean(existing);return existing;}
            if(AssetDatabase.LoadMainAssetAtPath(path))throw new InvalidOperationException("Occupied capture asset path: "+path);
            var value=template?Object.Instantiate(template):ScriptableObject.CreateInstance<T>();
            using(var data=new SerializedObject(value)){initialize(data);data.ApplyModifiedPropertiesWithoutUndo();}
            Folder(path.Substring(0,path.LastIndexOf('/')));AssetDatabase.CreateAsset(value,path);return value;
        }
        private static void Folder(string path){if(AssetDatabase.IsValidFolder(path))return;int cut=path.LastIndexOf('/');Folder(path.Substring(0,cut));AssetDatabase.CreateFolder(path.Substring(0,cut),path.Substring(cut+1));}
        private static SerializedProperty Field(SerializedObject value,string field)=>value.FindProperty(field)??throw new InvalidOperationException("Missing capture field: "+field);
        private static void Save(SerializedObject value){if(!value.ApplyModifiedPropertiesWithoutUndo())return;EditorUtility.SetDirty(value.targetObject);AssetDatabase.SaveAssetIfDirty(value.targetObject);}
    }
}
