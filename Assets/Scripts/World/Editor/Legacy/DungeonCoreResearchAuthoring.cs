using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Authoring;
using DungeonStory.World.Content;
using DungeonStory.World.Presentation;
using DungeonStory.World.Research;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DungeonStory.World.Editor
{
    public static class DungeonCoreResearchAuthoring
    {
        private const string Demo = "Assets/Settings/World/Demo/";
        private const string Root = Demo + "CoreResearch/";
        private const string Shared = "Assets/Settings/World/SandboxContent/";

        public static void RepairWarehouseLabel()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Leave Play before editing research labels.");
            using var data = new SerializedObject(Need<WorldContentCatalogSO>(Demo + "DemoCatalog.asset"));
            SetWarehouseLabel(Read<FacilityBlueprintSO>(data.FindProperty("facilities")).Single(value => value.Id == "warehouse"));
        }

        private static void SetWarehouseLabel(FacilityBlueprintSO facility)
        {
            if (EditorUtility.IsDirty(facility)) throw new InvalidOperationException("Unsaved warehouse definition.");
            using var warehouse = new SerializedObject(facility);
            var label = warehouse.FindProperty("displayName");
            if (!string.IsNullOrWhiteSpace(label.stringValue) && !label.stringValue.Contains("FacilityBlueprintSO", StringComparison.Ordinal)) return;
            label.stringValue = "창고";
            if (warehouse.ApplyModifiedPropertiesWithoutUndo()) AssetDatabase.SaveAssetIfDirty(facility);
        }

        [MenuItem("DungeonStory/Demo/Install Core Research Progression")]
        public static void Install()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Leave Play before authoring research.");
            if (!AssetDatabase.IsValidFolder(Root.TrimEnd('/'))) AssetDatabase.CreateFolder(Demo.TrimEnd('/'), "CoreResearch");
            var catalog = Need<WorldContentCatalogSO>(Demo + "DemoCatalog.asset");
            var core = Need<FacilityBlueprintSO>(Demo + "DemoDungeonStone.asset");
            using var catalogData = new SerializedObject(catalog);
            var installed = AssetDatabase.LoadAssetAtPath<ResearchCatalogSO>(Root + "Demo research.asset");
            if (installed && catalogData.FindProperty("research").objectReferenceValue == installed)
            {
                RepairStationTagRegistration();
                Debug.Log("Core research is already installed; preserving authored projects, stages and supply settings.");
                return;
            }
            var facilities = Read<FacilityBlueprintSO>(catalogData.FindProperty("facilities"));
            FacilityBlueprintSO Facility(string id) => facilities.Single(value => value.Id == id);
            SetWarehouseLabel(Facility("warehouse"));
            var coreTag = New<WorldTagSO>("Core station tag", edit => edit.FindProperty("id").stringValue = "#research:core");
            var labTag = New<WorldTagSO>("Laboratory station tag", edit => edit.FindProperty("id").stringValue = "#research:laboratory");
            Append(catalogData.FindProperty("tags"), coreTag, labTag);
            var coreStation = New<FacilityResearchStationSO>("Core station", edit => SetRefs(edit.FindProperty("tags"), coreTag));
            using (var data = new SerializedObject(core))
            { Append(data.FindProperty("features"), coreStation); data.ApplyModifiedPropertiesWithoutUndo(); }

            // Existing project definitions retain their prerequisites/unlocks. The role is common to every laboratory.
            foreach (string guid in AssetDatabase.FindAssets("t:FacilityResearchStationSO", new[] { "Assets/Settings/World" }))
            {
                var station = Need<FacilityResearchStationSO>(AssetDatabase.GUIDToAssetPath(guid));
                if (station == coreStation) continue;
                using var edit = new SerializedObject(station);
                if (edit.FindProperty("tags").arraySize == 0) { SetRefs(edit.FindProperty("tags"), labTag); edit.ApplyModifiedPropertiesWithoutUndo(); }
            }

            var basic = new ResearchProjectSO[6];
            string[] names = { "거처와 비축", "잿불과 경작", "문턱과 거래", "빗장과 무구", "금서의 서고", "던전석 Lv.2 업그레이드" };
            string[] keys = { "shelter", "hearth", "trade", "defense", "archive", "iron" };
            double[] work = { 30, 45, 45, 60, 60, 120 };
            for (int i = 0; i < basic.Length; i++)
            {
                int index = i;
                basic[i] = New<ResearchProjectSO>(keys[i], edit =>
                {
                    edit.FindProperty("id").stringValue = "research:core-" + keys[index];
                    edit.FindProperty("label").stringValue = names[index];
                    edit.FindProperty("requiredWork").doubleValue = work[index];
                    SetRefs(edit.FindProperty("stationTags"), coreTag);
                });
            }
            void Configure(int index, ResearchProjectSO[] prerequisites, params string[] unlocks)
            {
                using var edit = new SerializedObject(basic[index]);
                SetRefs(edit.FindProperty("prerequisites"), prerequisites);
                SetRefs(edit.FindProperty("unlockedFacilities"), unlocks.Select(Facility).Cast<Object>().ToArray());
                edit.ApplyModifiedPropertiesWithoutUndo();
            }
            Configure(0, Array.Empty<ResearchProjectSO>(), "bed", "double-bed", "demo-start-storage", "warehouse", "toilet", "washbasin", "quest:furnishing-bench", "cave-torch");
            Configure(1, new[] { basic[0] }, "soil-planter", "mushroom-bed", "restaurant-kitchen", "water-boiling-stove", "drinking-tank");
            Configure(2, new[] { basic[0] }, "shop-shelf", "shop-checkout", "commons-table", "demo-commons-table", "buffet-counter", "tailoring-workbench");
            Configure(3, new[] { basic[0] }, "blacksmith-workbench", "trap:stone-frame", "entry-trap", "medical-bed", "prison-workshop");
            Configure(4, new[] { basic[1], basic[2], basic[3] }, "research-bench");
            Configure(5, basic.Take(5).ToArray(), "smelting-kiln", "staffed-smelting-kiln", "demo-site-extractor", "groundwater-pump", "watch-turret");
            using (var upgrade = new SerializedObject(basic[5]))
            {
                var recipes = upgrade.FindProperty("unlockedRecipes"); recipes.arraySize = 2;
                string[] recipeNames = { "Forge longsword", "Forge cuirass" };
                for (int i = 0; i < recipes.arraySize; i++)
                {
                    var row = recipes.GetArrayElementAtIndex(i);
                    row.FindPropertyRelative("facility").objectReferenceValue = Facility("blacksmith-workbench");
                    row.FindPropertyRelative("recipe").objectReferenceValue = Need<FacilityRecipeSO>(Shared + "Outfitting/" + recipeNames[i] + ".asset");
                }
                var fragment = InstallFragment(catalogData);
                var items = new[] { Need<WorldItemSO>(Shared + "Wood.asset"), Need<WorldItemSO>(Shared + "Stone.asset"), Need<WorldItemSO>(Shared + "Ore.asset"), fragment };
                int[] units = { 12, 12, 8, 1 };
                var samples = upgrade.FindProperty("samples"); samples.arraySize = items.Length;
                for (int i = 0; i < items.Length; i++)
                { var row = samples.GetArrayElementAtIndex(i); row.FindPropertyRelative("item").objectReferenceValue = items[i]; row.FindPropertyRelative("units").intValue = units[i]; }
                upgrade.FindProperty("materialSubmission").enumValueIndex = (int)ResearchMaterialSubmission.AtStation;
                upgrade.ApplyModifiedPropertiesWithoutUndo();
            }

            var existing = Need<ResearchCatalogSO>("Assets/Settings/World/WaterCycle/Water cycle research.asset");
            using var original = new SerializedObject(existing);
            var advanced = Read<ResearchProjectSO>(original.FindProperty("projects"));
            foreach (var project in advanced)
            {
                using var edit = new SerializedObject(project);
                if (edit.FindProperty("stationTags").arraySize != 0) continue;
                SetRefs(edit.FindProperty("stationTags"), labTag);
                edit.ApplyModifiedPropertiesWithoutUndo();
                AssetDatabase.SaveAssetIfDirty(project);
            }
            var primitive = New<ResearchStageSO>("Primitive stage", edit =>
            { edit.FindProperty("id").stringValue = "stage:primitive"; edit.FindProperty("label").stringValue = "던전석 Lv.1"; SetRefs(edit.FindProperty("projects"), basic); });
            var iron = New<ResearchStageSO>("Iron stage", edit =>
            {
                edit.FindProperty("id").stringValue = "stage:iron"; edit.FindProperty("label").stringValue = "던전석 Lv.2";
                edit.FindProperty("previous").objectReferenceValue = primitive; edit.FindProperty("entryProject").objectReferenceValue = basic[5];
                SetRefs(edit.FindProperty("projects"), advanced);
            });
            var progression = New<ResearchProgressionSO>("Core progression", edit =>
            { edit.FindProperty("start").objectReferenceValue = primitive; SetRefs(edit.FindProperty("stages"), primitive, iron); });
            var research = New<ResearchCatalogSO>("Demo research", edit =>
            {
                SetRefs(edit.FindProperty("projects"), basic.Concat(advanced).Cast<Object>().ToArray());
                edit.FindProperty("workRateFormula").objectReferenceValue = original.FindProperty("workRateFormula").objectReferenceValue;
                edit.FindProperty("progression").objectReferenceValue = progression;
            });
            catalogData.FindProperty("research").objectReferenceValue = research;
            catalogData.ApplyModifiedPropertiesWithoutUndo();
            RepairStationTagRegistration();
            AssetDatabase.SaveAssets();
            Debug.Log("Core research authored: five foundations, physical iron submission, two data-authored stages.");
        }

        internal static void RepairStationTagRegistration()
        {
            var core = Need<WorldTagSO>(Root + "Core station tag.asset");
            var laboratory = Need<WorldTagSO>(Root + "Laboratory station tag.asset");
            if (core.Key != "#research:core" || laboratory.Key != "#research:laboratory")
                throw new InvalidOperationException("Core research station tags have unexpected identities.");
            foreach (var path in new[] { Demo + "DemoCatalog.asset", Shared + "WorldCatalog.asset" })
            {
                var catalog = Need<WorldContentCatalogSO>(path);
                using var data = new SerializedObject(catalog);
                Append(data.FindProperty("tags"), core, laboratory);
                if (data.ApplyModifiedPropertiesWithoutUndo()) AssetDatabase.SaveAssetIfDirty(catalog);
            }
        }

        private static WorldItemSO InstallFragment(SerializedObject catalog)
        {
            var ore = Need<WorldItemSO>(Shared + "Ore.asset");
            var item = New<WorldItemSO>("Core fragment", edit =>
            {
                edit.FindProperty("id").stringValue = "item:ancient-core-fragment"; edit.FindProperty("displayName").stringValue = "암반 핵 파편";
                edit.FindProperty("unitMassGrams").intValue = 500; edit.FindProperty("appearance").objectReferenceValue = ore.Appearance;
            });
            Append(catalog.FindProperty("items"), item);
            var source = New<WorldHarvestSourceSO>("Core fragment source", edit =>
            {
                edit.FindProperty("id").stringValue = "harvest:ancient-core-fragment"; edit.FindProperty("displayName").stringValue = "암반 핵 파편";
                edit.FindProperty("item").objectReferenceValue = item; edit.FindProperty("yieldUnits").intValue = 1;
                edit.FindProperty("workSeconds").floatValue = 8; edit.FindProperty("appearance").objectReferenceValue = ore.Appearance;
                using var vein = new SerializedObject(Need<WorldHarvestSourceSO>(Demo + "DemoOreVein.asset"));
                edit.FindProperty("workSpeed").objectReferenceValue = vein.FindProperty("workSpeed").objectReferenceValue;
            });
            Append(catalog.FindProperty("harvestSources"), source);
            var distribution = New<UndergroundHarvestProfileSO>("Core fragment distribution", edit =>
            {
                edit.FindProperty("source").objectReferenceValue = source; edit.FindProperty("unitsPerNode").intValue = 2;
                edit.FindProperty("maximumClusters").intValue = 3; edit.FindProperty("nodesPerCluster").intValue = 1;
            });
            using (var scenario = new SerializedObject(Need<DemoScenarioSO>(Demo + "DemoScenario.asset")))
            { Append(scenario.FindProperty("undergroundHarvests"), distribution); scenario.ApplyModifiedPropertiesWithoutUndo(); }
            var looseOre = New<WorldHarvestSourceSO>("Loose iron ore", edit =>
            {
                edit.FindProperty("id").stringValue = "harvest:loose-iron-ore"; edit.FindProperty("displayName").stringValue = "철광석 노두";
                edit.FindProperty("item").objectReferenceValue = ore; edit.FindProperty("yieldUnits").intValue = 2;
                edit.FindProperty("workSeconds").floatValue = 3; edit.FindProperty("appearance").objectReferenceValue = ore.Appearance;
                using var vein = new SerializedObject(Need<WorldHarvestSourceSO>(Demo + "DemoOreVein.asset"));
                edit.FindProperty("workSpeed").objectReferenceValue = vein.FindProperty("workSpeed").objectReferenceValue;
            });
            Append(catalog.FindProperty("harvestSources"), looseOre);
            var oreDistribution = New<UndergroundHarvestProfileSO>("Loose iron ore distribution", StartingTerrainAuthoring.ConfigureIronVeins);
            using (var scenario = new SerializedObject(Need<DemoScenarioSO>(Demo + "DemoScenario.asset")))
            { Append(scenario.FindProperty("undergroundHarvests"), oreDistribution); scenario.ApplyModifiedPropertiesWithoutUndo(); }
            var caravan = Copy<TradeCaravanSO>(Shared + "Ore traders.asset", "Core progression caravan");
            using (var edit = new SerializedObject(caravan))
            {
                edit.FindProperty("id").stringValue = "caravan:core-progression";
                var offers = edit.FindProperty("offers"); bool found = false;
                for (int i = 0; i < offers.arraySize; i++) found |= offers.GetArrayElementAtIndex(i).FindPropertyRelative("item").objectReferenceValue == item;
                if (!found)
                {
                    var row = offers.GetArrayElementAtIndex(offers.arraySize++);
                    row.FindPropertyRelative("item").objectReferenceValue = item; row.FindPropertyRelative("direction").enumValueIndex = 0;
                    row.FindPropertyRelative("units").intValue = 3; row.FindPropertyRelative("unitPrice").intValue = 30;
                }
                edit.ApplyModifiedPropertiesWithoutUndo();
            }
            var caravans = catalog.FindProperty("caravans");
            for (int i = 0; i < caravans.arraySize; i++)
                if (caravans.GetArrayElementAtIndex(i).objectReferenceValue is TradeCaravanSO selected && selected.Id == "caravan:ore-traders") caravans.GetArrayElementAtIndex(i).objectReferenceValue = caravan;
            var routes = catalog.FindProperty("caravanRoutes");
            for (int i = 0; i < routes.arraySize; i++)
            {
                var original = (CaravanRouteSO)routes.GetArrayElementAtIndex(i).objectReferenceValue;
                using var data = new SerializedObject(original);
                if (data.FindProperty("caravan").objectReferenceValue is not TradeCaravanSO selected || selected.Id != "caravan:ore-traders") continue;
                var route = Copy<CaravanRouteSO>(AssetDatabase.GetAssetPath(original), "Core caravan route " + i);
                using var edit = new SerializedObject(route); edit.FindProperty("caravan").objectReferenceValue = caravan; edit.ApplyModifiedPropertiesWithoutUndo();
                routes.GetArrayElementAtIndex(i).objectReferenceValue = route;
            }
            return item;
        }
        private static T Need<T>(string path) where T : Object => AssetDatabase.LoadAssetAtPath<T>(path) ?? throw new InvalidOperationException("Missing content: " + path);
        private static T Copy<T>(string source, string name) where T : Object
        {
            string path = Root + name + ".asset";
            if (!AssetDatabase.LoadAssetAtPath<T>(path) && !AssetDatabase.CopyAsset(source, path)) throw new InvalidOperationException("Cannot copy " + source);
            return Need<T>(path);
        }
        private static T New<T>(string name, Action<SerializedObject> configure) where T : ScriptableObject
        {
            string path = Root + name + ".asset";
            var asset = AssetDatabase.LoadAssetAtPath<T>(path);
            if (asset) return asset;
            asset = ScriptableObject.CreateInstance<T>(); AssetDatabase.CreateAsset(asset, path);
            using var data = new SerializedObject(asset); configure(data); data.ApplyModifiedPropertiesWithoutUndo(); return asset;
        }
        private static T[] Read<T>(SerializedProperty rows) where T : Object
        { var result = new T[rows.arraySize]; for (int i = 0; i < result.Length; i++) result[i] = (T)rows.GetArrayElementAtIndex(i).objectReferenceValue; return result; }
        private static void SetRefs(SerializedProperty rows, params Object[] values)
        { rows.arraySize = values.Length; for (int i = 0; i < values.Length; i++) rows.GetArrayElementAtIndex(i).objectReferenceValue = values[i]; }
        private static void Append(SerializedProperty rows, params Object[] values)
        {
            foreach (var value in values)
            { bool found = false; for (int i = 0; i < rows.arraySize; i++) found |= rows.GetArrayElementAtIndex(i).objectReferenceValue == value; if (!found) rows.GetArrayElementAtIndex(rows.arraySize++).objectReferenceValue = value; }
        }
    }
}
