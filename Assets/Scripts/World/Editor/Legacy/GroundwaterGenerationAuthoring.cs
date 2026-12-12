using System;
using DungeonStory.World.Authoring;
using DungeonStory.World.Content;
using DungeonStory.World.Industry;
using DungeonStory.World.ResourceSites;
using DungeonStory.World.Presentation;
using UnityEditor;
using UnityEngine;

namespace DungeonStory.World.Editor
{
    internal static class GroundwaterGenerationAuthoring
    {
        [MenuItem("DungeonStory/Demo/Connect pump collected water")]
        internal static void ConnectCollectedWater()
        {
            if(EditorApplication.isPlayingOrWillChangePlaymode)throw new InvalidOperationException("Author outside Play.");
            const string folder=NaturalTerrainAuthoring.Folder;
            var pump=AssetDatabase.LoadAssetAtPath<FacilityBlueprintSO>(folder+"/GroundwaterPump.asset");
            var stock=Copy<FacilityInventorySO>(folder+"/PumpInventory.asset",folder+"/GroundwaterCollectionInventory.asset");
            using(var edit=new SerializedObject(stock))
            {
                edit.FindProperty("capacity").intValue=24;
                edit.FindProperty("offersHauling").boolValue=true;
                edit.ApplyModifiedPropertiesWithoutUndo();
            }
            var recipe=AssetDatabase.LoadAssetAtPath<FacilityRecipeSO>("Assets/Settings/World/WaterCycle/Collect raw water.asset");
            var plan=AssetDatabase.LoadAssetAtPath<FacilityProductionPlanSO>("Assets/Settings/World/WaterCycle/Collect raw water plan.asset");
            if(!pump || !recipe || !plan)throw new InvalidOperationException("Missing existing groundwater production definitions.");
            using(var edit=new SerializedObject(pump))
            {
                var features=edit.FindProperty("features");
                for(int i=0;i<features.arraySize;i++)
                    if(features.GetArrayElementAtIndex(i).objectReferenceValue is FacilityInventorySO)
                        features.GetArrayElementAtIndex(i).objectReferenceValue=stock;
                foreach(var feature in new FacilityFeatureSO[]{recipe,plan})
                {
                    bool found=false;
                    for(int i=0;i<features.arraySize;i++)found|=features.GetArrayElementAtIndex(i).objectReferenceValue==feature;
                    if(!found)features.GetArrayElementAtIndex(features.arraySize++).objectReferenceValue=feature;
                }
                edit.ApplyModifiedPropertiesWithoutUndo();
            }
            AssetDatabase.SaveAssets();
        }
        [MenuItem("DungeonStory/Demo/Configure Groundwater and Generation")]
        internal static void Install()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Author outside Play.");
            const string folder = NaturalTerrainAuthoring.Folder;
            var source = AssetDatabase.LoadAssetAtPath<ResourceSiteDefinitionSO>(folder + "/Spring.asset");
            using (var edit = new SerializedObject(source))
            {
                edit.FindProperty("emitsLiquid").boolValue = false;
                edit.FindProperty("pumpOnlyLiquid").boolValue = true;
                edit.FindProperty("unitsPerSecond").floatValue = 40;
                edit.ApplyModifiedPropertiesWithoutUndo();
            }
            var terrain = AssetDatabase.LoadAssetAtPath<LocalTerrainProfileSO>(folder + "/Local terrain.asset");
            using (var edit = new SerializedObject(terrain))
            {
                edit.FindProperty("surfaceLakeFrequency").enumValueIndex=3;
                edit.FindProperty("undergroundLakeFrequency").enumValueIndex=3;
                edit.FindProperty("waterSourceFrequency").enumValueIndex=3;
                edit.FindProperty("oreFrequency").enumValueIndex=2;
                edit.FindProperty("caveFrequency").enumValueIndex=2;
                edit.FindProperty("lakeSize").enumValueIndex=1;
                edit.FindProperty("treePercent").intValue = 100;
                edit.FindProperty("resourcePercent").intValue = 100;
                edit.ApplyModifiedPropertiesWithoutUndo();
            }
            var transfer = Copy<FacilityLiquidTransferSO>(folder + "/PumpTransfer.asset", folder + "/GroundwaterTransfer.asset");
            using (var edit = new SerializedObject(transfer))
            {
                edit.FindProperty("source").enumValueIndex = (int)FacilityLiquidSource.ResourceSite;
                edit.FindProperty("resourceSite").objectReferenceValue = source;
                edit.FindProperty("sourceOffset").vector2IntValue = new Vector2Int(0, -1);
                edit.ApplyModifiedPropertiesWithoutUndo();
            }
            var pump = Copy<FacilityBlueprintSO>(folder + "/TerrainPump.asset", folder + "/GroundwaterPump.asset");
            var oldTransfer = AssetDatabase.LoadAssetAtPath<FacilityLiquidTransferSO>(folder + "/PumpTransfer.asset");
            using (var edit = new SerializedObject(pump))
            {
                edit.FindProperty("id").stringValue = "groundwater-pump";
                edit.FindProperty("displayName").stringValue = "지하수 펌프";
                var features = edit.FindProperty("features");
                for (int i = 0; i < features.arraySize; i++)
                    if (features.GetArrayElementAtIndex(i).objectReferenceValue == oldTransfer)
                        features.GetArrayElementAtIndex(i).objectReferenceValue = transfer;
                edit.ApplyModifiedPropertiesWithoutUndo();
            }
            var catalog = AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/Demo/DemoCatalog.asset");
            using (var edit = new SerializedObject(catalog))
            {
                var facilities = edit.FindProperty("facilities"); bool found = false;
                for (int i = 0; i < facilities.arraySize; i++) found |= facilities.GetArrayElementAtIndex(i).objectReferenceValue == pump;
                if (!found) facilities.GetArrayElementAtIndex(facilities.arraySize++).objectReferenceValue = pump;
                edit.ApplyModifiedPropertiesWithoutUndo();
            }
            var art = AssetDatabase.LoadAssetAtPath<ScriptableObject>("Assets/Resources/FacilityArtCatalog.asset");
            var terrainPump = AssetDatabase.LoadAssetAtPath<FacilityBlueprintSO>(folder + "/TerrainPump.asset");
            using (var edit = new SerializedObject(art))
            {
                var entries = edit.FindProperty("entries"); int original = -1; bool found = false;
                for (int i = 0; i < entries.arraySize; i++)
                {
                    var definition = entries.GetArrayElementAtIndex(i).FindPropertyRelative("definition").objectReferenceValue;
                    if (definition == terrainPump) original = i;
                    found |= definition == pump;
                }
                if (!found)
                {
                    if (original < 0) throw new InvalidOperationException("Missing existing pump artwork.");
                    entries.InsertArrayElementAtIndex(original);
                    entries.GetArrayElementAtIndex(original).FindPropertyRelative("definition").objectReferenceValue = pump;
                    edit.ApplyModifiedPropertiesWithoutUndo();
                }
            }
            // One-time content migration: runtime placement reads this explicit content group.
            foreach (string guid in AssetDatabase.FindAssets("t:WorldHarvestSourceSO", new[] { "Assets/Settings/World" }))
            {
                var harvest = AssetDatabase.LoadAssetAtPath<WorldHarvestSourceSO>(AssetDatabase.GUIDToAssetPath(guid));
                if (!harvest.Appearance || harvest.Appearance.Shape != WorldSymbolShape.Tree) continue;
                using var edit = new SerializedObject(harvest);
                edit.FindProperty("generationGroup").enumValueIndex = (int)HarvestGenerationGroup.Tree;
                edit.ApplyModifiedPropertiesWithoutUndo();
            }
            terrain.Compile(); AssetDatabase.SaveAssets();
        }

        private static T Copy<T>(string from, string to) where T : ScriptableObject
        {
            var result = AssetDatabase.LoadAssetAtPath<T>(to);
            if (result) return result;
            if (!AssetDatabase.CopyAsset(from,to)) throw new InvalidOperationException("Cannot create " + to);
            return AssetDatabase.LoadAssetAtPath<T>(to);
        }
    }
}
