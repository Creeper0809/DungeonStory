using System;
using System.Collections.Generic;
using DungeonStory.World.Content;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DungeonStory.World.Editor
{
    internal static class PersonalCareContentAuthoring
    {
        private const string Root = "Assets/Settings/World/PersonalCare";
        private const string Shared = "Assets/Settings/World/SandboxContent/";
        internal static void Ensure()
        {
            if (!AssetDatabase.IsValidFolder(Root)) AssetDatabase.CreateFolder("Assets/Settings/World", "PersonalCare");
            var wood = Load<WorldItemSO>(Shared + "Wood.asset");
            var splint = Asset<WorldItemSO>("Splint", d => { Text(d,"id","item:splint"); Text(d,"displayName","부목"); d.FindProperty("unitMassGrams").intValue=250; });
            var keepsake = Asset<WorldItemSO>("Bedside keepsake", d => { Text(d,"id","item:bedside-keepsake"); Text(d,"displayName","작은 목각 인형"); d.FindProperty("unitMassGrams").intValue=150; });
            var fit = Asset<SplintEffectSO>("Fit splint effect", d => d.FindProperty("splint").objectReferenceValue=splint);
            var remove = Asset<SplintEffectSO>("Remove splint effect", d => d.FindProperty("remove").boolValue=true);
            var fitting = Operation("Fit splint", "treatment:fit-splint", "부목 고정", fit);
            var removal = Operation("Remove splint", "treatment:remove-splint", "부목 제거", remove);
            var splintRecipe = Recipe("Splint recipe","splint",wood,splint);
            var keepsakeRecipe = Recipe("Keepsake recipe","bedside-keepsake",wood,keepsake);
            var tag = Asset<WorldTagSO>("Bedside keepsake tag", d=>Text(d,"id","#bedside-keepsake"));
            var stock = Asset<FacilityInventorySO>("Bedside storage", d=>
            { d.FindProperty("capacity").intValue=4; d.FindProperty("offersHauling").boolValue=true; Refs(d.FindProperty("allowedItems"),keepsake); });
            var single = Furnishing("Single bedside furnishing",1,keepsake,tag);
            var shared = Furnishing("Shared bedside furnishing",2,keepsake,tag);
            foreach(string file in new[]{Shared+"WorldCatalog.asset","Assets/Settings/World/Demo/DemoCatalog.asset"})
            {
                var catalog=Load<WorldContentCatalogSO>(file);
                using var data=new SerializedObject(catalog);
                Append(data.FindProperty("tags"),tag);
                Append(data.FindProperty("items"),splint); Append(data.FindProperty("items"),keepsake);
                Append(data.FindProperty("surgeries"),fitting); Append(data.FindProperty("surgeries"),removal);
                var bodies=data.FindProperty("bodyPlans"); var parts=new HashSet<Object>();
                for(int i=0;i<bodies.arraySize;i++)
                {
                    using var body=new SerializedObject(bodies.GetArrayElementAtIndex(i).objectReferenceValue);
                    var slots=body.FindProperty("slots");
                    for(int j=0;j<slots.arraySize;j++)
                    {
                        var slot=slots.GetArrayElementAtIndex(j).objectReferenceValue as BodySlotSO;
                        if(!slot)throw new InvalidOperationException("Missing body slot.");
                        // Author the existing limb definitions; runtime eligibility comes exclusively from BodyPartSO.
                        if(!(slot.Id.StartsWith("arm:",StringComparison.Ordinal)||slot.Id.StartsWith("hand:",StringComparison.Ordinal)||
                             slot.Id.StartsWith("leg:",StringComparison.Ordinal)||slot.Id.StartsWith("foot:",StringComparison.Ordinal)))continue;
                        using var entry=new SerializedObject(slot);
                        var part=entry.FindProperty("part").objectReferenceValue;
                        if(!parts.Add(part))continue;
                        using var edit=new SerializedObject(part);
                        edit.FindProperty("splintSupport").doubleValue=.5; edit.ApplyModifiedPropertiesWithoutUndo();
                    }
                }
                var facilities=data.FindProperty("facilities");
                for(int i=0;i<facilities.arraySize;i++)
                {
                    var facility=facilities.GetArrayElementAtIndex(i).objectReferenceValue as FacilityBlueprintSO;
                    if(!facility)throw new InvalidOperationException("Missing facility.");
                    using var edit=new SerializedObject(facility); var features=edit.FindProperty("features");
                    if(facility.Id=="bed"||facility.Id=="double-bed")
                    { Append(features,stock); Append(features,facility.Id=="double-bed"?shared:single); }
                    if(facility.Id=="quest:furnishing-bench")
                    { Append(features,splintRecipe); Append(features,keepsakeRecipe); }
                    edit.ApplyModifiedPropertiesWithoutUndo();
                }
                data.ApplyModifiedPropertiesWithoutUndo();
            }
            var cabinet=Load<FacilityInventorySO>("Assets/Settings/World/HealthExpansion/Medicine cabinet inventory.asset");
            using(var edit=new SerializedObject(cabinet))
            { var allowed=edit.FindProperty("allowedItems"); if(allowed.arraySize>0)Append(allowed,splint); edit.ApplyModifiedPropertiesWithoutUndo(); }
            using(var art=new SerializedObject(Load<ScriptableObject>("Assets/Resources/FacilityArtCatalog.asset")))
            {
                var entries=art.FindProperty("entries");
                for(int i=0;i<entries.arraySize;i++)
                {
                    var row=entries.GetArrayElementAtIndex(i);
                    if(row.FindPropertyRelative("definition").objectReferenceValue is FacilityBlueprintSO bed && (bed.Id=="bed"||bed.Id=="double-bed"))
                        row.FindPropertyRelative("detailOrigin").vector2Value=new Vector2(-.65f,1.45f);
                }
                art.ApplyModifiedPropertiesWithoutUndo();
            }
            AssetDatabase.SaveAssets();
        }
        private static FacilityFurnishingSO Furnishing(string name,int count,WorldItemSO item,WorldTagSO tag)=>Asset<FacilityFurnishingSO>(name,d=>
        {
            var rows=d.FindProperty("attachmentSlots");rows.arraySize=count;
            for(int i=0;i<count;i++)
            { var row=rows.GetArrayElementAtIndex(i);row.FindPropertyRelative("id").stringValue="keepsake-"+(i+1);
              Refs(row.FindPropertyRelative("allowedItems"),item); Refs(row.FindPropertyRelative("tags"),tag); }
        });
        private static SurgerySO Operation(string name,string id,string label,SurgeryEffectSO effect)=>Asset<SurgerySO>(name,d=>
        { Text(d,"id",id);Text(d,"displayName",label);d.FindProperty("effect").objectReferenceValue=effect;
          d.FindProperty("workSeconds").doubleValue=3;d.FindProperty("baseSuccess").doubleValue=1; });
        private static FacilityRecipeSO Recipe(string name,string key,WorldItemSO input,WorldItemSO output)=>Asset<FacilityRecipeSO>(name,d=>
        { Text(d,"recipeKey",key);d.FindProperty("seconds").floatValue=3;Amount(d.FindProperty("inputs"),input);Amount(d.FindProperty("outputs"),output); });
        private static void Amount(SerializedProperty rows,WorldItemSO item)
        { rows.arraySize=1;var row=rows.GetArrayElementAtIndex(0);row.FindPropertyRelative("item").objectReferenceValue=item;row.FindPropertyRelative("units").intValue=1; }
        private static T Load<T>(string path) where T:Object =>AssetDatabase.LoadAssetAtPath<T>(path)??throw new InvalidOperationException("Missing "+path);
        private static T Asset<T>(string name,Action<SerializedObject> configure)where T:ScriptableObject
        {
            string path=Root+"/"+name+".asset";var existing=AssetDatabase.LoadMainAssetAtPath(path);
            if(existing)return existing as T??throw new InvalidOperationException("Wrong asset type: "+path);
            var result=ScriptableObject.CreateInstance<T>();result.name=name;
            using var data=new SerializedObject(result);configure(data);data.ApplyModifiedPropertiesWithoutUndo();AssetDatabase.CreateAsset(result,path);return result;
        }
        private static void Text(SerializedObject d,string key,string value)=>d.FindProperty(key).stringValue=value;
        private static void Refs(SerializedProperty list,params Object[] values)
        {list.arraySize=values.Length;for(int i=0;i<values.Length;i++)list.GetArrayElementAtIndex(i).objectReferenceValue=values[i];}
        private static void Append(SerializedProperty list,Object value)
        {for(int i=0;i<list.arraySize;i++)if(list.GetArrayElementAtIndex(i).objectReferenceValue==value)return;list.GetArrayElementAtIndex(list.arraySize++).objectReferenceValue=value;}
    }
}
