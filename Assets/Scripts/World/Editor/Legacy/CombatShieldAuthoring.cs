using System;
using System.Linq;
using DungeonStory.World.Content;
using UnityEditor;
using UnityEngine;
using Object=UnityEngine.Object;
namespace DungeonStory.World.Editor
{
    public static class CombatShieldAuthoring
    {
        private const string Root="Assets/Settings/World/Demo/CombatComposition/";
        private const string Shared="Assets/Settings/World/SandboxContent/";
        [MenuItem("DungeonStory/Demo/Install Directional Shield Formation")]
        public static void InstallDemoShields()
        {
            if(EditorApplication.isPlayingOrWillChangePlaymode||EditorApplication.isCompiling||EditorApplication.isUpdating)throw new InvalidOperationException("Shield authoring requires an idle Editor.");
            var catalog=Require<WorldContentCatalogSO>("Assets/Settings/World/Demo/DemoCatalog.asset");
            var sandbox=Require<WorldContentCatalogSO>(Shared+"WorldCatalog.asset");
            var sword=Require<EquipmentDefinitionSO>(Shared+"Equipment/Longsword.asset");
            var basic=Require<FortRecruitmentProfileSO>(Shared+"Campaign/Capital basic recruitment.asset");
            var siege=Require<FortRecruitmentProfileSO>(Shared+"Campaign/Capital siege recruitment.asset");
            var garrison=Require<GarrisonProfileSO>(Shared+"Campaign/Capital garrison.asset");
            var fort=Require<FortressSiteSO>(Shared+"WorldMap/Human capital.asset");
            var engineer=Require<InvaderBlueprintSO>(Root+"Raids/Troop 2.asset");
            var template=Require<InvaderBlueprintSO>(Shared+"Scout invader.asset");
            var shield=Asset<WorldItemSO>("Shield/Item.asset",data=>{Text(data,"id","equipment:directional-shield");Text(data,"displayName","방패");Field(data,"handling").intValue=(int)WorldItemHandling.Individual;Field(data,"unitMassGrams").intValue=6000;});
            var feature=Asset<EquipmentShieldSO>("Shield/Coverage.asset",data=>{Number(data,"arcDegrees",120);Number(data,"minimumDistance",0);Number(data,"maximumDistance",32);Number(data,"maximumImpact",60);Number(data,"wearPerImpact",.002);});
            var equipment=Clone(sword,"Shield/Equipment.asset",data=>
            {
                Text(data,"id","combat-gear:directional-shield");Text(data,"label","방패");Field(data,"item").objectReferenceValue=shield;
                var values=Field(data,"features");var retained=Enumerable.Range(0,values.arraySize).Select(i=>values.GetArrayElementAtIndex(i).objectReferenceValue).Where(value=>value is not WeaponSpecSO && value is not EquipmentPersonalWeaponFeatureSO).ToList();retained.Add(feature);References(values,retained.ToArray());
                Field(data,"occupiesMounts").boolValue=true;
            });
            CombatEquipmentArtAuthoring.RegisterShield(sword,equipment);
            var program=Clone(basic,"Shield/Recruitment.asset",data=>{Text(data,"id","combat-recruitment:shield");Field(data,"initialWeapons").intValue=0;Field(data,"manpower").intValue=0;Field(data,"targetGarrison").intValue=2;});
            using var basicData=new SerializedObject(basic);var species=Field(basicData,"species").objectReferenceValue;string post=Field(basicData,"postEntryId").stringValue;
            var troop=Clone(template,"Shield/Troop.asset",data=>{Text(data,"id","combat-invader:shield");Field(data,"humanTraining").objectReferenceValue=null;Field(data,"species").objectReferenceValue=species;References(Field(data,"equipment"),new Object[]{sword.Item,shield});});
            foreach(var target in new[]{catalog,sandbox})
            {
                using(var edit=new SerializedObject(target)){Append(Field(edit,"items"),shield);if(target==catalog)Append(Field(edit,"invaders"),troop);Save(edit);}
                using var data=new SerializedObject(target);var gear=Field(data,"equipment").objectReferenceValue;Clean(gear);
                using var editGear=new SerializedObject(gear);Append(Field(editGear,"definitions"),equipment);Save(editGear);
            }
            using(var edit=new SerializedObject(fort)){Append(Field(edit,"recruitmentProfiles"),program);Save(edit);}
            using(var edit=new SerializedObject(garrison))
            {
                AddUnit(Field(edit,"units"),"combat-unit:shield",post,2,program,species,new Object[]{sword.Item,shield});
                using var engineerData=new SerializedObject(engineer);using var siegeData=new SerializedObject(siege);
                var gear=Field(engineerData,"equipment");var carried=Enumerable.Range(0,gear.arraySize).Select(i=>gear.GetArrayElementAtIndex(i).objectReferenceValue).ToArray();
                AddUnit(Field(edit,"units"),"combat-unit:engineer",Field(siegeData,"postEntryId").stringValue,1,siege,Field(siegeData,"species").objectReferenceValue,carried);Save(edit);
            }
            foreach(var path in new[]{"Raids/Roster 1.asset","Raids/Roster 2.asset"})
            {
                var roster=Require<RaidRosterSO>(Root+path);using var edit=new SerializedObject(roster);var entries=Field(edit,"entries");AddTroop(entries,troop,program);AddTroop(entries,engineer,siege);Save(edit);
            }
            Debug.Log("Installed actual directional shield equipment, two finite shield guards and one initial engineer. Held shield artwork uses the existing W02 palette on the actual 128px equipment canvas.");
        }
        private static void AddTroop(SerializedProperty entries,InvaderBlueprintSO troop,FortRecruitmentProfileSO program)
        {for(int i=0;i<entries.arraySize;i++)if(entries.GetArrayElementAtIndex(i).FindPropertyRelative("invader").objectReferenceValue==troop)return;int index=entries.arraySize++;var row=entries.GetArrayElementAtIndex(index);row.FindPropertyRelative("invader").objectReferenceValue=troop;row.FindPropertyRelative("count").intValue=1;row.FindPropertyRelative("recruitment").objectReferenceValue=program;}
        private static void AddUnit(SerializedProperty units,string id,string post,int count,Object program,Object species,Object[] gear)
        {for(int i=0;i<units.arraySize;i++)if(units.GetArrayElementAtIndex(i).FindPropertyRelative("id").stringValue==id)return;int index=units.arraySize++;var row=units.GetArrayElementAtIndex(index);row.FindPropertyRelative("id").stringValue=id;row.FindPropertyRelative("postEntryId").stringValue=post;row.FindPropertyRelative("count").intValue=count;row.FindPropertyRelative("equipmentCapacity").intValue=25;row.FindPropertyRelative("recruitment").objectReferenceValue=program;row.FindPropertyRelative("species").objectReferenceValue=species;References(row.FindPropertyRelative("equipment"),gear);}
        private static void References(SerializedProperty field,Object[] values){field.arraySize=values.Length;for(int i=0;i<values.Length;i++)field.GetArrayElementAtIndex(i).objectReferenceValue=values[i];}
        private static void Append(SerializedProperty field,Object value){for(int i=0;i<field.arraySize;i++)if(field.GetArrayElementAtIndex(i).objectReferenceValue==value)return;int index=field.arraySize++;field.GetArrayElementAtIndex(index).objectReferenceValue=value;}
        private static T Require<T>(string path) where T:Object{var value=AssetDatabase.LoadAssetAtPath<T>(path)??throw new InvalidOperationException("Missing shield input "+path);Clean(value);return value;}
        private static T Asset<T>(string relative,Action<SerializedObject> initialize) where T:ScriptableObject=>Create<T>(null,relative,initialize);
        private static T Clone<T>(T template,string relative,Action<SerializedObject> initialize) where T:ScriptableObject=>Create(template,relative,initialize);
        private static T Create<T>(T template,string relative,Action<SerializedObject> initialize) where T:ScriptableObject
        {string path=Root+relative;var found=AssetDatabase.LoadAssetAtPath<T>(path);if(found){Clean(found);return found;}if(AssetDatabase.LoadMainAssetAtPath(path))throw new InvalidOperationException("Conflicting shield asset "+path);var value=template?Object.Instantiate(template):ScriptableObject.CreateInstance<T>();using(var data=new SerializedObject(value)){initialize(data);data.ApplyModifiedPropertiesWithoutUndo();}Folder(path.Substring(0,path.LastIndexOf('/')));AssetDatabase.CreateAsset(value,path);return value;}
        private static void Folder(string path){if(AssetDatabase.IsValidFolder(path))return;int i=path.LastIndexOf('/');Folder(path.Substring(0,i));AssetDatabase.CreateFolder(path.Substring(0,i),path.Substring(i+1));}
        private static void Clean(Object value){if(!value||EditorUtility.IsDirty(value))throw new InvalidOperationException("Preserving missing or unsaved shield input.");}
        private static SerializedProperty Field(SerializedObject data,string field)=>data.FindProperty(field)??throw new InvalidOperationException("Missing shield field "+field);
        private static void Number(SerializedObject data,string field,double number)=>Field(data,field).doubleValue=number;
        private static void Text(SerializedObject data,string field,string value)=>Field(data,field).stringValue=value;
        private static void Save(SerializedObject data){if(!data.ApplyModifiedPropertiesWithoutUndo())return;EditorUtility.SetDirty(data.targetObject);AssetDatabase.SaveAssetIfDirty(data.targetObject);}
    }
}
