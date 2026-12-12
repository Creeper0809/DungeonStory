using System;
using DungeonStory.World.Content;
using DungeonStory.World.ResourceSites;
using UnityEditor;
using UnityEngine;
namespace DungeonStory.World.Editor
{
    internal static class NaturalTerrainFacilitiesAuthoring
    {
        internal static FacilityBlueprintSO[] EnsureAssets(string folder,WorldItemSO water,WorldItemSO ore,ResourceSiteDefinitionSO oreSite)
        {
            if(!water||!ore||!oreSite||!AssetDatabase.IsValidFolder(folder))throw new ArgumentException("Missing natural facility authoring inputs.");
            var wood=AssetDatabase.LoadAssetAtPath<WorldItemSO>("Assets/Settings/World/SandboxContent/Wood.asset");
            if(!wood)throw new ArgumentException("Missing natural facility construction material.");
            var power=Ensure<FacilityPowerSO>(folder+"/NaturalFacilityPower.asset",s=>s.FindProperty("demand").intValue=1);
            var pumpInventory=Ensure<FacilityInventorySO>(folder+"/PumpInventory.asset",s=>{s.FindProperty("capacity").intValue=0;s.FindProperty("fluidCapacity").intValue=1000;s.FindProperty("fluidOut").intValue=1;s.FindProperty("transport").enumValueIndex=(int)DungeonStory.World.Industry.TransportRole.FluidSource;});
            var pump=Ensure<FacilityLiquidTransferSO>(folder+"/PumpTransfer.asset",s=>{s.FindProperty("fluid").objectReferenceValue=water;s.FindProperty("sourceOffset").vector2IntValue=new Vector2Int(0,-1);s.FindProperty("unitsPerSecond").floatValue=40;});
            var waterproof=Ensure<FacilityImmersionConditionSO>(folder+"/WaterproofOperation.asset",s=>{s.FindProperty("maximumDepth").floatValue=1;s.FindProperty("resumeDepth").floatValue=1;});
            var ordinary=Ensure<FacilityImmersionConditionSO>(folder+"/OrdinaryOperation.asset",s=>{s.FindProperty("maximumDepth").floatValue=.2f;s.FindProperty("resumeDepth").floatValue=.1f;});
            var oreInventory=Ensure<FacilityInventorySO>(folder+"/ExtractorInventory.asset",s=>{s.FindProperty("capacity").intValue=40;s.FindProperty("offersHauling").boolValue=true;});
            using(var edit=new SerializedObject(pumpInventory))
            {
                if(edit.FindProperty("transport").enumValueIndex==(int)DungeonStory.World.Industry.TransportRole.Storage)
                    edit.FindProperty("transport").enumValueIndex=(int)DungeonStory.World.Industry.TransportRole.FluidSource;
                if(edit.FindProperty("fluidOut").intValue==15)edit.FindProperty("fluidOut").intValue=1;
                if(edit.ApplyModifiedPropertiesWithoutUndo())EditorUtility.SetDirty(pumpInventory);
            }
            using(var edit=new SerializedObject(oreInventory))
            {
                if(!edit.FindProperty("offersHauling").boolValue)edit.FindProperty("offersHauling").boolValue=true;
                if(edit.ApplyModifiedPropertiesWithoutUndo())EditorUtility.SetDirty(oreInventory);
            }
            var recipe=Ensure<FacilityRecipeSO>(folder+"/ExtractionRecipe.asset",s=>
            {
                s.FindProperty("recipeKey").stringValue="natural-extraction";s.FindProperty("seconds").floatValue=2;
                var rows=s.FindProperty("outputs");rows.arraySize=1;rows.GetArrayElementAtIndex(0).FindPropertyRelative("item").objectReferenceValue=ore;rows.GetArrayElementAtIndex(0).FindPropertyRelative("units").intValue=1;
            });
            var extraction=Ensure<FacilityExtractionSO>(folder+"/SiteExtraction.asset",s=>{s.FindProperty("site").objectReferenceValue=oreSite;s.FindProperty("recipe").objectReferenceValue=recipe;s.FindProperty("sourceOffset").vector2IntValue=new Vector2Int(0,-1);});
            FacilityBlueprintSO Blueprint(string file,string id,string label,params FacilityFeatureSO[] features)
            {
                var asset=Ensure<FacilityBlueprintSO>(folder+"/"+file,s=>
                {
                    s.FindProperty("id").stringValue=id;s.FindProperty("displayName").stringValue=label;s.FindProperty("buildCategory").stringValue="자원";
                    s.FindProperty("productionStaffing").enumValueIndex=Array.Exists(features,f=>f is FacilityExtractionSO)?2:0;
                    var rows=s.FindProperty("features");rows.arraySize=features.Length;for(int i=0;i<features.Length;i++)rows.GetArrayElementAtIndex(i).objectReferenceValue=features[i];
                });
                using var edit=new SerializedObject(asset);
                // A transfer-only pump has no production operator/recipe.
                if(!Array.Exists(features,f=>f is FacilityExtractionSO) && edit.FindProperty("productionStaffing").enumValueIndex!=0)
                { edit.FindProperty("productionStaffing").enumValueIndex=0;edit.ApplyModifiedPropertiesWithoutUndo(); }
                var materials=edit.FindProperty("materials");
                // Repair the earlier empty-cost drafts; preserve authored costs and staged construction.
                if(materials.arraySize==0 && edit.FindProperty("stages").arraySize==0)
                {
                    materials.arraySize=1;materials.GetArrayElementAtIndex(0).FindPropertyRelative("item").objectReferenceValue=wood;
                    materials.GetArrayElementAtIndex(0).FindPropertyRelative("units").intValue=2;
                    edit.ApplyModifiedPropertiesWithoutUndo();EditorUtility.SetDirty(asset);
                }
                return asset;
            }
            return new[]{Blueprint("TerrainPump.asset","demo-terrain-pump","취수 펌프",power,pumpInventory,pump,waterproof),Blueprint("SiteExtractor.asset","demo-site-extractor","광맥 추출기",power,oreInventory,extraction,ordinary)};
        }
        private static T Ensure<T>(string path,Action<SerializedObject> configure) where T:ScriptableObject
        {
            var existing=AssetDatabase.LoadAssetAtPath<T>(path);if(existing)return existing;
            var created=ScriptableObject.CreateInstance<T>();using(var data=new SerializedObject(created)){configure(data);data.ApplyModifiedPropertiesWithoutUndo();}
            AssetDatabase.CreateAsset(created,path);return created;
        }
    }
}
