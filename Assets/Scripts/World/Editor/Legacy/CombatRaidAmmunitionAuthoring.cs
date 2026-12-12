using System;
using System.Collections.Generic;
using DungeonStory.World.Content;
using UnityEditor;
using UnityEngine;
using Object=UnityEngine.Object;
namespace DungeonStory.World.Editor
{
    public static class CombatRaidAmmunitionAuthoring
    {
        private const string Root="Assets/Settings/World/Demo/CombatComposition/";
        public static void InstallDemo()
        {
            if(EditorApplication.isPlayingOrWillChangePlaymode||EditorApplication.isCompiling||EditorApplication.isUpdating)throw new InvalidOperationException("Ammunition authoring requires an idle Editor.");
            var catalog=Require<WorldContentCatalogSO>("Assets/Settings/World/Demo/DemoCatalog.asset");
            var source=Require<RaidSourceSO>(Root+"Raids/Capital source.asset");
            var economy=Require<FortEconomyProfileSO>("Assets/Settings/World/SandboxContent/Campaign/Capital economy.asset");
            RaiderSupplySO supplies;EquipmentCatalogSO equipment;
            using(var data=new SerializedObject(source))supplies=(RaiderSupplySO)data.FindProperty("supplies").objectReferenceValue;
            using(var data=new SerializedObject(catalog))equipment=(EquipmentCatalogSO)data.FindProperty("equipment").objectReferenceValue;
            if(!supplies||!equipment)throw new InvalidOperationException("Actual raid supply and equipment catalogs must be installed first.");
            Clean(supplies);Clean(economy);
            using var provisions=new SerializedObject(supplies);using var depot=new SerializedObject(economy);
            var rows=provisions.FindProperty("provisions");var initial=depot.FindProperty("initialStock");
            for(int role=1;role<=2;role++)
            {
                var troop=Require<InvaderBlueprintSO>(Root+"Raids/Troop "+role+".asset");
                var program=Require<FortRecruitmentProfileSO>("Assets/Settings/World/SandboxContent/Campaign/Capital "+(role==1?"elite":"siege")+" recruitment.asset");
                bool gunFound=false;
                foreach(var worn in References<WorldItemSO>(troop,"equipment"))
                foreach(var definition in References<EquipmentDefinitionSO>(equipment,"definitions"))
                {
                    if(definition.Item!=worn)continue;
                    foreach(var feature in References<EquipmentFeatureSO>(definition,"features"))
                    {
                        if(feature is not WeaponSpecSO weapon)continue;
                        using var data=new SerializedObject(weapon);
                        if(data.FindProperty("magazineCapacity").intValue==0)continue;
                        var ammunition=data.FindProperty("ammunition");
                        if(ammunition.arraySize==0)throw new InvalidOperationException("Projectile weapon has no authored ammunition: "+weapon.name);
                        var round=(AmmunitionSpecSO)ammunition.GetArrayElementAtIndex(0).objectReferenceValue;
                        using var ammo=new SerializedObject(round);var item=(WorldItemSO)ammo.FindProperty("item").objectReferenceValue;
                        if(!item)throw new InvalidOperationException("Ammunition must select its actual item: "+round.name);
                        using(var value=new SerializedObject(item))if(value.FindProperty("handling").enumValueIndex!=0)throw new InvalidOperationException("Raid ammunition must use actual counted stock.");
                        AppendProvision(rows,troop,item,12);AppendInitial(initial,item,24);gunFound=true;
                    }
                }
                if(!gunFound)throw new InvalidOperationException("Expected an actual projectile weapon in the selected raid loadout: "+troop.name);
                long grams=0;
                foreach(var worn in References<WorldItemSO>(troop,"equipment"))grams=checked(grams+Mass(worn));
                for(int i=0;i<rows.arraySize;i++)
                {
                    var row=rows.GetArrayElementAtIndex(i);if(row.FindPropertyRelative("invader").objectReferenceValue!=troop)continue;
                    grams=checked(grams+(long)Mass((WorldItemSO)row.FindPropertyRelative("item").objectReferenceValue)*row.FindPropertyRelative("unitsPerMember").intValue);
                }
                using var recruitment=new SerializedObject(program);long capacity=(long)recruitment.FindProperty("equipmentCapacity").intValue*1000;
                if(grams>capacity)throw new InvalidOperationException("Authored raid equipment and supplies exceed the actual recruitment bag: "+troop.name+" / "+grams+"g > "+capacity+"g. Existing quantities were preserved.");
                Debug.Log("Finite raid loadout mass "+troop.name+": "+grams+"g / "+capacity+"g.");
            }
            // Keep the original depot capacity too: counted food/supplies and
            // finite recruitment equipment occupy this same physical store.
            var capital=Require<FortressSiteSO>("Assets/Settings/World/SandboxContent/WorldMap/Human capital.asset");
            using(var fort=new SerializedObject(capital))
            {
                long units=fort.FindProperty("startingRations").intValue;
                for(int i=0;i<initial.arraySize;i++)units=checked(units+initial.GetArrayElementAtIndex(i).FindPropertyRelative("units").intValue);
                var programs=new HashSet<FortRecruitmentProfileSO>();
                var legacy=fort.FindProperty("recruitmentProfile").objectReferenceValue as FortRecruitmentProfileSO;if(legacy)programs.Add(legacy);
                foreach(var program in References<FortRecruitmentProfileSO>(capital,"recruitmentProfiles"))if(program)programs.Add(program);
                foreach(var program in programs)
                {using var data=new SerializedObject(program);units=checked(units+(long)data.FindProperty("initialWeapons").intValue*(1+data.FindProperty("additionalEquipment").arraySize));}
                if(units>depot.FindProperty("capacity").intValue)throw new InvalidOperationException("Finite recruitment gear, food and ammunition exceed the authored Capital depot capacity: "+units);
                Debug.Log("Finite Capital initial depot occupancy "+units+" / "+depot.FindProperty("capacity").intValue+" units.");
            }
            Save(provisions);Save(depot);
        }
        private static void AppendProvision(SerializedProperty rows,Object troop,Object item,int units)
        {
            for(int i=0;i<rows.arraySize;i++){var row=rows.GetArrayElementAtIndex(i);if(row.FindPropertyRelative("invader").objectReferenceValue==troop&&row.FindPropertyRelative("item").objectReferenceValue==item)return;}
            var added=rows.GetArrayElementAtIndex(rows.arraySize++);added.FindPropertyRelative("invader").objectReferenceValue=troop;added.FindPropertyRelative("item").objectReferenceValue=item;added.FindPropertyRelative("unitsPerMember").intValue=units;
        }
        private static void AppendInitial(SerializedProperty rows,Object item,int units)
        {
            for(int i=0;i<rows.arraySize;i++)if(rows.GetArrayElementAtIndex(i).FindPropertyRelative("item").objectReferenceValue==item)return;
            var added=rows.GetArrayElementAtIndex(rows.arraySize++);added.FindPropertyRelative("item").objectReferenceValue=item;added.FindPropertyRelative("units").intValue=units;
        }
        private static int Mass(WorldItemSO item){using var data=new SerializedObject(item);return data.FindProperty("unitMassGrams").intValue;}
        private static T[] References<T>(Object owner,string field)where T:Object
        {using var data=new SerializedObject(owner);var rows=data.FindProperty(field);var values=new T[rows.arraySize];for(int i=0;i<values.Length;i++)values[i]=(T)rows.GetArrayElementAtIndex(i).objectReferenceValue;return values;}
        private static T Require<T>(string path)where T:Object{var value=AssetDatabase.LoadAssetAtPath<T>(path);if(!value)throw new InvalidOperationException("Missing ammunition authoring input: "+path);Clean(value);return value;}
        private static void Clean(Object value){if(EditorUtility.IsDirty(value))throw new InvalidOperationException("Preserving unsaved ammunition authoring input: "+AssetDatabase.GetAssetPath(value));}
        private static void Save(SerializedObject data){data.ApplyModifiedPropertiesWithoutUndo();AssetDatabase.SaveAssetIfDirty(data.targetObject);}
    }
}
