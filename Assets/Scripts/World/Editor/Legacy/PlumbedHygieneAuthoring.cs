using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Content;
using DungeonStory.World.Industry;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DungeonStory.World.Editor
{
    internal static class PlumbedHygieneAuthoring
    {
        private const string Root = "Assets/Settings/World/PlumbedHygiene/";
        private const string Shared = "Assets/Settings/World/SandboxContent/";

        [MenuItem("DungeonStory/Demo/Install Plumbed and Primitive Hygiene")]
        internal static void Install()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling || EditorApplication.isUpdating)
                throw new InvalidOperationException("Hygiene authoring requires an idle Editor outside Play mode.");
            if (!AssetDatabase.IsValidFolder(Root.TrimEnd('/')))
                AssetDatabase.CreateFolder("Assets/Settings/World", "PlumbedHygiene");
            var water = Need<WorldItemSO>(Shared + "Water.asset");
            var wood = Need<WorldItemSO>(Shared + "Wood.asset");
            var drinking = Need<WorldItemSO>(Shared + "Drinking water.asset");
            var sludge = Need<WorldItemSO>("Assets/Settings/World/Sewage/Captured sludge.asset");
            var feces = Make<WorldItemSO>("Raw feces", s => {
                s.FindProperty("id").stringValue = "raw-feces"; 
                s.FindProperty("displayName").stringValue = "수거 오물";
                s.FindProperty("unitMassGrams").intValue = 1000;
            });
            var compost = Make<WorldItemSO>("Compost", s => {
                s.FindProperty("id").stringValue = "compost"; s.FindProperty("displayName").stringValue = "퇴비";
                s.FindProperty("unitMassGrams").intValue = 500;
            });
            // Counted refuse remains usable stock. Disposal would destroy it on delivery.
            var odor = Make<EnvironmentChannelSO>("Sewage odor", s => {
                s.FindProperty("id").stringValue = "gas:sewage-odor";
                s.FindProperty("displayName").stringValue = "분뇨 악취";
                s.FindProperty("registerGas").boolValue = true;
                s.FindProperty("diffusion").floatValue = .25f;
                s.FindProperty("airQualityPenalty").floatValue = .5f;
                s.FindProperty("halfLifeSeconds").floatValue = 30;
                s.FindProperty("overlay").colorValue = new Color(.39f,.43f,.2f,.45f);
            });
            WorldStockExposureSO Exposure(string name, WorldItemSO item) => Make<WorldStockExposureSO>(name, s => {
                s.FindProperty("item").objectReferenceValue = item; s.FindProperty("channel").objectReferenceValue = odor;
                s.FindProperty("gasPerUnitPerSecond").doubleValue = .02;
                s.FindProperty("pollutionPerUnitPerSecond").doubleValue = .005;
            });
            var exposures = new[] { Exposure("Raw feces exposure", feces), Exposure("Sludge exposure", sludge) };
            var latrine = Need<FacilityBlueprintSO>(Shared + "Toilet.asset");
            var basin = Need<FacilityBlueprintSO>(Shared + "Washbasin.asset");
            var shower = Need<FacilityBlueprintSO>("Assets/Settings/World/Hygiene/Shower.asset");
            var flush = Need<FacilityBlueprintSO>("Assets/Settings/World/Sewage/Flush toilet.asset");
            var tub = Clone("Wash tub", basin);
            var wasteBin = Clone("Sealed waste bin", latrine);
            var composter = Clone("Compost bin", latrine);
            var containment = Make<FacilityStockContainmentSO>("Sealed containment", s => s.FindProperty("exposureFactor").doubleValue = 0);
            var export = Make<FacilityStockExportSO>("Latrine emptying threshold", s => {
                s.FindProperty("item").objectReferenceValue = feces; s.FindProperty("startFillFraction").doubleValue = .8;
            });
            var collected = Make<FacilityServiceResourcesSO>("Collect latrine waste", s => {
                s.FindProperty("product").objectReferenceValue = feces; s.FindProperty("productUnits").intValue = 1;
                s.FindProperty("units").intValue = 0;
            });
            var latrineSeats = Features(latrine).OfType<FacilitySeatsSO>().Single();
            var handSeats = Features(basin).OfType<FacilitySeatsSO>().Single();
            Configure(latrine, "toilet", "재래식 변소", 1, wood, 3,
                Stock("Latrine stock", 20, 0, true, new[] { feces }), latrineSeats, collected, export);
            Configure(tub, "wash-tub", "세면통", 1, wood, 2,
                Stock("Wash tub stock", 8, 0, true, new[] { drinking }, (drinking,4)), handSeats);
            Configure(wasteBin, "sealed-waste-bin", "밀폐 오물통", 1, wood, 4,
                Stock("Waste bin stock", 40, 0, true, new[] { feces, sludge }, (feces,40)), containment);
            var rawRecipe = Recipe("Feces compost", "compost-from-feces", feces, wood, compost);
            var sludgeRecipe = Recipe("Sludge compost", "compost-from-sludge", sludge, wood, compost);
            var plan = Make<FacilityProductionPlanSO>("Composting plan", s => {
                s.FindProperty("recipe").objectReferenceValue = rawRecipe;
                s.FindProperty("start").intValue = 4; s.FindProperty("target").intValue = 8;
            });
            var compostStock=Stock("Compost stock",40,0,true,new[]{feces,sludge,wood,compost},(feces,4),(sludge,4),(wood,1));
            using(var stock=new SerializedObject(compostStock)) {
                stock.FindProperty("transport").enumValueIndex=(int)TransportRole.None;stock.ApplyModifiedPropertiesWithoutUndo();
            }
            Configure(composter,"compost-bin","퇴비장",2,wood,6,compostStock,rawRecipe,sludgeRecipe,plan);
            using (var data = new SerializedObject(composter)) {
                data.FindProperty("productionStaffing").enumValueIndex = 1; data.ApplyModifiedPropertiesWithoutUndo();
            }
            Pipe(basin, 1, .5); Pipe(shower, 5, 1); Pipe(flush, 5, 8);

            var catalogs = new[] { Need<WorldContentCatalogSO>("Assets/Settings/World/Demo/DemoCatalog.asset"), Need<WorldContentCatalogSO>(Shared + "WorldCatalog.asset") };
            foreach (var catalog in catalogs) {
                using var data = new SerializedObject(catalog);
                Append(data.FindProperty("items"), feces, compost);
                Append(data.FindProperty("channels"), odor);
                Append(data.FindProperty("stockExposure"), exposures);
                Append(data.FindProperty("facilities"), tub, wasteBin, composter);
                data.ApplyModifiedPropertiesWithoutUndo();
            }
            FertilizedGrain(compost);
            // Shelter remains the early manual route; piped fixtures follow iron-working.
            var shelter = Need<ResearchProjectSO>("Assets/Settings/World/Demo/CoreResearch/shelter.asset");
            var iron = Need<ResearchProjectSO>("Assets/Settings/World/Demo/CoreResearch/iron.asset");
            using (var s = new SerializedObject(shelter)) {
                Remove(s.FindProperty("unlockedFacilities"), basin, shower, flush);
                Append(s.FindProperty("unlockedFacilities"), tub, latrine, wasteBin, composter); s.ApplyModifiedPropertiesWithoutUndo();
            }
            using (var s = new SerializedObject(iron)) {
                Append(s.FindProperty("unlockedFacilities"), basin, shower, flush); s.ApplyModifiedPropertiesWithoutUndo();
            }
            ApplyArt(new[] { tub, latrine, wasteBin, composter }, new[] { "wash-tub", "pit-latrine", "sealed-waste-bin", "compost-bin" }, basin, shower, flush);
            BindWasteArtwork(feces,sludge,compost);
            RepairServiceContracts();
            AssetDatabase.SaveAssets();
            Debug.Log("PLUMBED_HYGIENE_AUTHORING=PASS piped supply/waste + primitive collection + containment + compost/crop material");
        }

        [MenuItem("DungeonStory/Demo/Repair Hygiene Service Contracts")]
        public static void RepairServiceContracts()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling || EditorApplication.isUpdating)
                throw new InvalidOperationException("Hygiene contract authoring requires an idle Editor outside Play mode.");
            DungeonCoreResearchAuthoring.RepairStationTagRegistration();
            var latrine = Need<FacilityInventorySO>(Root + "Latrine stock.asset");
            var water = Need<WorldItemSO>(Shared + "Water.asset");
            var drinking = Need<WorldItemSO>(Shared + "Drinking water.asset");
            var uses = new[] { Need<ResidentFacilityUseSO>(Shared + "Washbasin use.asset"),
                Need<ResidentFacilityUseSO>("Assets/Settings/World/Hygiene/Handwash use.asset") };
            var catalogs = new[] { Need<WorldContentCatalogSO>(Shared + "WorldCatalog.asset"),
                Need<WorldContentCatalogSO>("Assets/Settings/World/Demo/DemoCatalog.asset") };
            var washing = Make<WorldTagSO>("Washing water tag", data => data.FindProperty("id").stringValue = "#washing-water");
            foreach (var item in new[] { water, drinking })
            {
                using var data = new SerializedObject(item);
                Append(data.FindProperty("tags"), washing); data.ApplyModifiedPropertiesWithoutUndo();
            }
            foreach (var use in uses)
            {
                using var data = new SerializedObject(use);
                data.FindProperty("supplyTag").objectReferenceValue = washing; data.ApplyModifiedPropertiesWithoutUndo();
            }
            foreach (var catalog in catalogs)
            {
                using var data = new SerializedObject(catalog);
                Append(data.FindProperty("tags"), washing); data.ApplyModifiedPropertiesWithoutUndo();
            }
            using (var data = new SerializedObject(latrine))
            {
                data.FindProperty("transport").enumValueIndex = (int)TransportRole.None;
                data.FindProperty("offersHauling").boolValue = true;
                data.ApplyModifiedPropertiesWithoutUndo();
            }
            AssetDatabase.SaveAssets();
            Debug.Log("HYGIENE_SERVICE_CONTRACTS=PASS");
        }

        private static void BindWasteArtwork(WorldItemSO feces,WorldItemSO sludge,WorldItemSO compost)
        {
            WorldSymbolProfileSO Symbol(string name,string art)
            {
                var sprite=NativePixelAtlasImporter.Import("Assets/Art/Environment/PrimitiveHygiene/"+art+".png",64,
                    new[]{new SpriteMetaData{name=art,rect=new Rect(0,0,32,32),alignment=(int)SpriteAlignment.BottomCenter,pivot=new Vector2(.5f,0)}})[art];
                return Make<WorldSymbolProfileSO>(name,s=>{
                    s.FindProperty("shape").enumValueIndex=(int)WorldSymbolShape.Bucket;
                    s.FindProperty("groundSprite").objectReferenceValue=sprite;
                    Refs(s.FindProperty("carriedSprites"),sprite);
                    s.FindProperty("cargoUnitsAtFull").intValue=4;
                    s.FindProperty("groundHeight").floatValue=.5f;
                    s.FindProperty("groundPixelsPerCell").floatValue=64;
                });
            }
            var waste=Symbol("Sealed waste cargo","waste-pail");var fertilizer=Symbol("Compost cargo","compost-sack");
            foreach(var item in new[]{feces,sludge,compost}) {
                using var s=new SerializedObject(item);s.FindProperty("appearance").objectReferenceValue=item==compost?fertilizer:waste;s.ApplyModifiedPropertiesWithoutUndo();
            }
        }
        private static void Pipe(FacilityBlueprintSO target, int units, double pollution)
        {
            var water = Need<WorldItemSO>(Shared + "Water.asset");
            var supply = Make<FacilityReservoirSO>(target.Id + " supply", s => {
                s.FindProperty("reservoirKey").stringValue = "supply"; s.FindProperty("displayName").stringValue = "급수";
                s.FindProperty("capacity").intValue = 20; s.FindProperty("fluidIn").intValue = (int)FacilityPortSides.Rear;
                Refs(s.FindProperty("fluids"), water); s.FindProperty("limitPollution").boolValue = true;
                s.FindProperty("maximumPollutionConcentration").doubleValue = 0;
            });
            var service = Make<FacilityServiceResourcesSO>(target.Id + " service water", s => {
                s.FindProperty("fluid").objectReferenceValue = water; s.FindProperty("units").intValue = units;
                s.FindProperty("inputTank").objectReferenceValue = supply; s.FindProperty("outputTank").objectReferenceValue = null;
                s.FindProperty("addedPollution").doubleValue = pollution;
            });
            var inventory = Stock(target.Id + " pipe stock", 0, 20, false, Array.Empty<WorldItemSO>());
            using (var s = new SerializedObject(inventory)) {
                s.FindProperty("transport").enumValueIndex = (int)TransportRole.FluidSource;
                s.FindProperty("fluidOut").intValue = (int)FacilityPortSides.Forward; s.ApplyModifiedPropertiesWithoutUndo();
            }
            var filter = Make<FacilityFluidIntakeSO>(target.Id + " wastewater filter", s => Refs(s.FindProperty("fluids"), water));
            var features = Features(target).Where(f => f is not FacilityInventorySO && f is not FacilityServiceDischargeSO &&
                f is not FacilityServiceResourcesSO && f is not FacilityReservoirSO && f is not FacilityFluidIntakeSO).ToList();
            features.AddRange(new FacilityFeatureSO[] { inventory, supply, service, filter });
            using var data = new SerializedObject(target);
            Refs(data.FindProperty("features"), features.Cast<Object>().ToArray());
            var cells=data.FindProperty("cells");cells.arraySize=1;cells.GetArrayElementAtIndex(0).vector2IntValue=Vector2Int.zero;
            data.ApplyModifiedPropertiesWithoutUndo();
        }
        private static FacilityInventorySO Stock(string name, int capacity, int fluidCapacity, bool haul, WorldItemSO[] items, params (WorldItemSO item,int units)[] goals) =>
            Make<FacilityInventorySO>(name, s => {
                s.FindProperty("capacity").intValue = capacity; s.FindProperty("fluidCapacity").intValue = fluidCapacity;
                s.FindProperty("offersHauling").boolValue = haul; Refs(s.FindProperty("allowedItems"), items);
                Amounts(s.FindProperty("replenishmentTargets"), goals);
            });
        private static FacilityRecipeSO Recipe(string name,string key,WorldItemSO raw,WorldItemSO wood,WorldItemSO compost) =>
            Make<FacilityRecipeSO>(name,s => {
                s.FindProperty("recipeKey").stringValue = key; s.FindProperty("seconds").floatValue = 60;
                Amounts(s.FindProperty("inputs"), (raw,4),(wood,1)); Amounts(s.FindProperty("outputs"), (compost,2));
            });
        private static void Configure(FacilityBlueprintSO target,string id,string label,int width,WorldItemSO wood,int units,params FacilityFeatureSO[] features)
        {
            using var data = new SerializedObject(target);
            data.FindProperty("id").stringValue = id; data.FindProperty("displayName").stringValue = label;
            var cells = data.FindProperty("cells"); cells.arraySize = width;
            for (int i=0;i<width;i++) cells.GetArrayElementAtIndex(i).vector2IntValue = new Vector2Int(i,0);
            Refs(data.FindProperty("features"), features); Amounts(data.FindProperty("materials"), (wood,units));
            data.FindProperty("productionStaffing").enumValueIndex = 0; data.ApplyModifiedPropertiesWithoutUndo();
        }
        private static void FertilizedGrain(WorldItemSO compost)
        {
            var original = Need<CropDefinitionSO>(Shared + "Cultivation/Sun grain crop.asset");
            var crop = Clone("Fertilized grain", original);
            using (var s = new SerializedObject(crop)) {
                s.FindProperty("id").stringValue = "sun-grain-compost"; s.FindProperty("displayName").stringValue = "곡물 (퇴비 재배)";
                Amounts(s.FindProperty("seeds"), (compost,1));
                using var source = new SerializedObject(original);
                var stages = s.FindProperty("stages"); var originalStages = source.FindProperty("stages");
                for (int i=0;i<stages.arraySize;i++) stages.GetArrayElementAtIndex(i).FindPropertyRelative("seconds").doubleValue =
                    originalStages.GetArrayElementAtIndex(i).FindPropertyRelative("seconds").doubleValue * .8;
                s.ApplyModifiedPropertiesWithoutUndo();
            }
            var catalog = Need<CultivationCatalogSO>(Shared + "Cultivation/Cultivation catalog.asset");
            using (var s = new SerializedObject(catalog)) { Append(s.FindProperty("crops"),crop); s.ApplyModifiedPropertiesWithoutUndo(); }
            foreach (string guid in AssetDatabase.FindAssets("t:CultivationSiteSO",new[]{Shared+"Cultivation"})) {
                using var s = new SerializedObject(AssetDatabase.LoadMainAssetAtPath(AssetDatabase.GUIDToAssetPath(guid)));
                var slots = s.FindProperty("slots");
                for(int i=0;i<slots.arraySize;i++) {
                    var crops = slots.GetArrayElementAtIndex(i).FindPropertyRelative("crops");
                    if (Read(crops).Contains(original)) {
                        Append(crops,crop);
                        var facility=s.FindProperty("facility").objectReferenceValue as FacilityBlueprintSO;
                        foreach(var inventory in Features(facility).OfType<FacilityInventorySO>()) {
                            using var stock=new SerializedObject(inventory); var allowed=stock.FindProperty("allowedItems");
                            if(allowed.arraySize>0) Append(allowed,compost); stock.ApplyModifiedPropertiesWithoutUndo();
                        }
                    }
                }
                s.ApplyModifiedPropertiesWithoutUndo();
            }
        }
        private static void ApplyArt(FacilityBlueprintSO[] primitive,string[] keys,params FacilityBlueprintSO[] piped)
        {
            var sprites = new Sprite[keys.Length];
            for(int i=0;i<keys.Length;i++) {
                int width = keys[i]=="compost-bin"?128:64;
                sprites[i] = NativePixelAtlasImporter.Import("Assets/Art/Environment/PrimitiveHygiene/"+keys[i]+".png",64,
                    new[]{new SpriteMetaData{name=keys[i],rect=new Rect(0,0,width,64),alignment=(int)SpriteAlignment.BottomCenter,pivot=new Vector2(.5f,0)}})[keys[i]];
            }
            var flushSprite=NativePixelAtlasImporter.Import("Assets/Art/Environment/CompactHygiene/toilet.png",64,
                new[]{new SpriteMetaData{name="toilet",rect=new Rect(0,0,64,64),alignment=(int)SpriteAlignment.BottomCenter,pivot=new Vector2(.5f,0)}})["toilet"];
            foreach(string guid in AssetDatabase.FindAssets("t:FacilityArtCatalogSO")) {
                using var s = new SerializedObject(AssetDatabase.LoadMainAssetAtPath(AssetDatabase.GUIDToAssetPath(guid)));
                var rows = s.FindProperty("entries");
                if(!ReadDefinitions(rows).Contains(primitive[1])) continue;
                for(int j=0;j<primitive.Length;j++) {
                    int index=ReadDefinitions(rows).FindIndex(f=>f==primitive[j]);
                    if(index<0) { index=rows.arraySize++; }
                    var row=rows.GetArrayElementAtIndex(index);
                    row.FindPropertyRelative("definition").objectReferenceValue=primitive[j];
                    row.FindPropertyRelative("body").objectReferenceValue=sprites[j];
                    foreach(string field in new[]{"contents","activity","foreground","occupiedForeground"}) row.FindPropertyRelative(field).objectReferenceValue=null;
                    row.FindPropertyRelative("pixelsPerCell").floatValue=64;
                    row.FindPropertyRelative("floorPixel").vector2Value=new Vector2(j==3?64:32,0);
                    row.FindPropertyRelative("mountOffset").vector2Value=Vector2.zero;
                    row.FindPropertyRelative("activitySource").enumValueIndex=0;
                    row.FindPropertyRelative("constructionWidth").floatValue=j==3?2:1;
                    row.FindPropertyRelative("constructionHeight").floatValue=1;
                    row.FindPropertyRelative("showStoredItems").boolValue=false;
                    row.FindPropertyRelative("anchors").arraySize=0; row.FindPropertyRelative("workpieces").arraySize=0;
                    row.FindPropertyRelative("flame").objectReferenceValue=null; row.FindPropertyRelative("clipOccupantBelowSurface").boolValue=false;
                    row.FindPropertyRelative("contactShadowSize").vector2Value=new Vector2(j==3?1.6f:.65f,.1f);
                }
                for(int i=0;i<rows.arraySize;i++) {
                    var row=rows.GetArrayElementAtIndex(i); var definition=row.FindPropertyRelative("definition").objectReferenceValue as FacilityBlueprintSO;
                    if(definition==piped[piped.Length-1]) {
                        row.FindPropertyRelative("body").objectReferenceValue=flushSprite;
                        foreach(string field in new[]{"contents","activity","foreground","occupiedForeground"})row.FindPropertyRelative(field).objectReferenceValue=null;
                        row.FindPropertyRelative("pixelsPerCell").floatValue=64;row.FindPropertyRelative("floorPixel").vector2Value=new Vector2(32,0);
                        row.FindPropertyRelative("mountOffset").vector2Value=Vector2.zero;
                        row.FindPropertyRelative("constructionWidth").floatValue=1;row.FindPropertyRelative("constructionHeight").floatValue=1;
                    }
                    if(definition && (definition.Id=="dungeon-stone" || piped.Contains(definition)))
                        row.FindPropertyRelative("showStoredItems").boolValue=false;
                }
                s.ApplyModifiedPropertiesWithoutUndo();
            }
        }
        private static List<FacilityBlueprintSO> ReadDefinitions(SerializedProperty rows)
        { var list=new List<FacilityBlueprintSO>(); for(int i=0;i<rows.arraySize;i++)list.Add(rows.GetArrayElementAtIndex(i).FindPropertyRelative("definition").objectReferenceValue as FacilityBlueprintSO);return list; }
        private static FacilityFeatureSO[] Features(FacilityBlueprintSO facility)
        { using var data = new SerializedObject(facility); return Read(data.FindProperty("features")).Cast<FacilityFeatureSO>().ToArray(); }
        private static T Make<T>(string name,Action<SerializedObject> write) where T:ScriptableObject
        { var value=AssetDatabase.LoadAssetAtPath<T>(Root+name+".asset");if(!value){value=ScriptableObject.CreateInstance<T>();AssetDatabase.CreateAsset(value,Root+name+".asset");}using var data=new SerializedObject(value);write(data);data.ApplyModifiedPropertiesWithoutUndo();return value; }
        private static T Clone<T>(string name,T source) where T:ScriptableObject
        { var value=AssetDatabase.LoadAssetAtPath<T>(Root+name+".asset");if(!value){value=Object.Instantiate(source);value.name=name;AssetDatabase.CreateAsset(value,Root+name+".asset");}return value; }
        private static T Need<T>(string path) where T:Object => AssetDatabase.LoadAssetAtPath<T>(path) ?? throw new InvalidOperationException("Missing hygiene content: "+path);
        private static List<Object> Read(SerializedProperty array)
        { var list=new List<Object>();for(int i=0;i<array.arraySize;i++)list.Add(array.GetArrayElementAtIndex(i).objectReferenceValue);return list; }
        private static void Refs(SerializedProperty array,params Object[] values)
        { array.arraySize=values.Length;for(int i=0;i<values.Length;i++)array.GetArrayElementAtIndex(i).objectReferenceValue=values[i]; }
        private static void Append(SerializedProperty array,params Object[] values) => Refs(array,Read(array).Concat(values).Distinct().ToArray());
        private static void Remove(SerializedProperty array,params Object[] values) => Refs(array,Read(array).Where(v=>!values.Contains(v)).ToArray());
        private static void Amounts(SerializedProperty array,params (WorldItemSO item,int units)[] values)
        { array.arraySize=values.Length;for(int i=0;i<values.Length;i++){var row=array.GetArrayElementAtIndex(i);row.FindPropertyRelative("item").objectReferenceValue=values[i].item;row.FindPropertyRelative("units").intValue=values[i].units;} }
    }
}
