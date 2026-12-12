using System;
using System.Collections.Generic;
using DungeonStory.World.Content;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DungeonStory.World.Editor
{
    public static class CultivationContentAuthoring
    {
        private const string Root = "Assets/Settings/World/SandboxContent/";
        private const string Folder = Root + "Cultivation/";
        private static readonly (double value, double scale)[] SeasonalHeat =
            { (-10, .02), (0, .005), (10, -.003), (25, -.003), (32, -.003), (35, 0), (40, .002), (45, .02) };
        private static readonly (double value, double scale)[] SeasonalEvaporation =
            { (0, 0), (25, 0), (35, .00025), (45, .006) };

        [MenuItem("DungeonStory/World/Balance Default Crop Summer Exposure")]
        public static void BalanceDefaultSummerExposure()
        {
            // Ordinary summer is 28 +/- 4 C. Reserve positive stress for hotter weather;
            // one watering must still last through the normal overnight work break.
            MigrateCurve("Crop heat damage", new[] { (-10d, .02), (0d, .005), (10d, -.003), (25d, -.003), (35d, .02), (45d, .05) }, SeasonalHeat);
            MigrateCurve("Crop heat water loss", new[] { (0d, 0d), (25d, 0d), (35d, .003), (45d, .006) }, SeasonalEvaporation);
        }

        private static void MigrateCurve(string name, (double value, double scale)[] original, (double value, double scale)[] replacement)
        {
            var asset = AssetDatabase.LoadAssetAtPath<ChannelGrowthRuleSO>(Folder + name + ".asset");
            if (!asset) throw new InvalidOperationException("Missing crop rule: " + name);
            using var data = new SerializedObject(asset);
            var points = Required(data, "points");
            if (points.arraySize != original.Length) return;
            for (int i = 0; i < original.Length; i++)
            {
                var row = points.GetArrayElementAtIndex(i);
                if (Math.Abs(row.FindPropertyRelative("value").doubleValue - original[i].value) > 1e-7 ||
                    Math.Abs(row.FindPropertyRelative("scale").doubleValue - original[i].scale) > 1e-7) return;
            }
            points.arraySize = replacement.Length;
            for (int i = 0; i < replacement.Length; i++)
            {
                var row = points.GetArrayElementAtIndex(i);
                row.FindPropertyRelative("value").doubleValue = replacement[i].value;
                row.FindPropertyRelative("scale").doubleValue = replacement[i].scale;
            }
            data.ApplyModifiedPropertiesWithoutUndo();
            AssetDatabase.SaveAssetIfDirty(asset);
        }

        [MenuItem("DungeonStory/World/Extend Default Harvest Window")]
        public static void ExtendDefaultHarvestWindow()
        {
            foreach (var name in new[] { "Sun grain crop", "Cave mushroom crop" })
            {
                var crop = AssetDatabase.LoadAssetAtPath<CropDefinitionSO>(Folder + name + ".asset");
                if (!crop) throw new InvalidOperationException("Missing crop: " + name);
                using var data = new SerializedObject(crop);
                var window = Required(data, "ripeSeconds");
                // Migrate the original short default; keep any individually authored replacement.
                if (Math.Abs(window.doubleValue - 120) > .001) continue;
                window.doubleValue = 1200;
                data.ApplyModifiedPropertiesWithoutUndo();
                AssetDatabase.SaveAssetIfDirty(crop);
            }
        }

        [MenuItem("DungeonStory/World/Balance Grain Meal Ingredients")]
        public static void BalanceGrainMealIngredients()
        {
            var recipe = AssetDatabase.LoadAssetAtPath<FacilityRecipeSO>(Folder + "Grain ration recipe.asset");
            var grain = AssetDatabase.LoadAssetAtPath<WorldItemSO>(Folder + "Grain.asset");
            if (!recipe || !grain) throw new InvalidOperationException("Missing grain meal content.");
            using var data = new SerializedObject(recipe);
            var inputs = Required(data, "inputs");
            for (int i = 0; i < inputs.arraySize; i++)
            {
                var row = inputs.GetArrayElementAtIndex(i);
                if (row.FindPropertyRelative("item").objectReferenceValue != grain) continue;
                // One 500g grain stack plus cooking water makes one plated meal.
                // Keep custom recipes; only migrate the original three-stack ingredient default.
                var units = row.FindPropertyRelative("units");
                if (units.intValue == 3) units.intValue = 1;
                data.ApplyModifiedPropertiesWithoutUndo();
                AssetDatabase.SaveAssetIfDirty(recipe);
                return;
            }
            throw new InvalidOperationException("Grain meal is missing its grain ingredient.");
        }

        [MenuItem("DungeonStory/World/Author Cultivation Content")]
        public static void ApplyForBatch()
        {
            if (!AssetDatabase.IsValidFolder(Folder.TrimEnd('/'))) AssetDatabase.CreateFolder(Root.TrimEnd('/'), "Cultivation");
            var catalog = Load<WorldContentCatalogSO>("WorldCatalog");
            var water = Load<WorldItemSO>("Water");
            var wood = Load<WorldItemSO>("Wood");
            var foodTag = Load<WorldTagSO>("Food");
            var green = Symbol("Green foliage", new Color(.22f, .65f, .3f), new Color(.1f, .35f, .15f));
            var gold = Symbol("Golden foliage", new Color(.85f, .68f, .2f), new Color(.45f, .3f, .08f));
            var teal = Symbol("Teal foliage", new Color(.2f, .7f, .65f), new Color(.08f, .35f, .32f));
            var spores = Item("Mushroom spores", "seed:mushroom-spores", "동굴 버섯 포자", 100, null, teal, null);
            var seed = Item("Grain seeds", "seed:grain", "곡물 씨앗", 100, null, gold, null);
            var mushroom = Item("Cave mushroom", "food:cave-mushroom", "동굴 버섯", 500, foodTag, teal, Profile("Mushroom preservation", 900));
            var grain = Item("Grain", "food:grain", "곡물", 500, foodTag, gold, Profile("Grain preservation", 1800));
            AttachIfMissing(Load<WorldItemSO>("Stew"), "Stew preservation", 600);
            AttachIfMissing(Load<WorldItemSO>("PreservedFood"), "Preserved food preservation", 3600);
            CharacterPerformanceSO formula = null;
            using (var c = new SerializedObject(catalog))
            {
                var formulas = Required(c, "characterPerformance");
                for (int i = 0; i < formulas.arraySize; i++)
                {
                    if (formulas.GetArrayElementAtIndex(i).objectReferenceValue is not CharacterPerformanceSO candidate || !candidate.IsWorkSpeed || candidate.RequiresSkillContext) continue;
                    if (formula == null || candidate.name.IndexOf("harvest", StringComparison.OrdinalIgnoreCase) >= 0) formula = candidate;
                }
                AddRefs(Required(c, "items"), spores, seed, mushroom, grain);
                c.ApplyModifiedPropertiesWithoutUndo();
            }
            if (formula == null) Debug.LogWarning("CULTIVATION_CONTENT: no registered context-free work-speed formula; crop work uses the explicit default rate.");
            var temperature = Curve("Crop temperature", Load<EnvironmentChannelSO>("RoomHeat"), (0, 0), (10, 1), (25, 1), (40, 0));
            var dark = Curve("Mushroom light", Load<EnvironmentChannelSO>("RoomLight"), (0, 1), (20, 1), (80, 0), (100, 0));
            var sunny = Curve("Grain light", Load<EnvironmentChannelSO>("RoomLight"), (0, 0), (20, 0), (70, 1), (100, 1));
            var moisture = Asset<MoistureGrowthRuleSO>("Crop moisture");
            Edit(moisture, s => { Number(s, "minimum", 0); Number(s, "optimum", .5); });
            var heatDamage = Curve("Crop heat damage", Load<EnvironmentChannelSO>("RoomHeat"), SeasonalHeat);
            Edit(heatDamage, s => Required(s, "effect").enumValueIndex = (int)Cultivation.CropGrowthEffect.Stress);
            var evaporation = Curve("Crop heat water loss", Load<EnvironmentChannelSO>("RoomHeat"), SeasonalEvaporation);
            Edit(evaporation, s => Required(s, "effect").enumValueIndex = (int)Cultivation.CropGrowthEffect.WaterLoss);
            var dryness = Asset<MoistureGrowthRuleSO>("Crop dryness damage");
            Edit(dryness, s => { Number(s, "minimum", 0); Number(s, "optimum", .25); Number(s, "strength", .004);
                Required(s, "invert").boolValue = true; Required(s, "effect").enumValueIndex = (int)Cultivation.CropGrowthEffect.Stress; });
            var fungi = Crop("Cave mushroom crop", "cave-mushroom", "동굴 버섯", spores,
                new[] { (mushroom, 2) }, new[] { ("sprout", 60d), ("growing", 90d) },
                new CropGrowthRuleSO[] { temperature, dark, moisture, heatDamage, evaporation, dryness }, water, formula, "growing", teal, green);
            var cereal = Crop("Sun grain crop", "sun-grain", "햇빛 곡물", seed,
                new[] { (grain, 3), (seed, 1) }, new[] { ("sprout", 60d), ("growing", 90d), ("ripening", 30d) },
                new CropGrowthRuleSO[] { temperature, sunny, moisture, heatDamage, evaporation, dryness }, water, formula, null, green, gold);
            var bed = Planter("Mushroom bed", "mushroom-bed", wood, spores, water, new[] { mushroom }, false);
            var soil = Planter("Soil planter", "soil-planter", wood, seed, water, new[] { grain }, false);
            var irrigated = Planter("Irrigated planter", "irrigated-planter", wood, seed, water, new[] { grain }, true);
            var bedSite = Site("Mushroom bed slots", bed, fungi, false);
            var soilSite = Site("Soil planter slots", soil, cereal, false, true);
            var irrigatedSite = Site("Irrigated planter slots", irrigated, cereal, true);
            AddCooking(catalog, mushroom, grain, water, foodTag);
            var cooler = Cooler(wood);
            var disposal = Disposal(catalog, wood);
            using (var c = new SerializedObject(catalog))
            {
                AddRefs(Required(c, "facilities"), bed, soil, irrigated, cooler, disposal);
                var link = Required(c, "cultivation");
                var cultivation = link.objectReferenceValue as CultivationCatalogSO;
                if (cultivation == null) { cultivation = Asset<CultivationCatalogSO>("Cultivation catalog"); link.objectReferenceValue = cultivation; }
                Edit(cultivation, s => { AddRefs(Required(s, "crops"), fungi, cereal); AddRefs(Required(s, "sites"), bedSite, soilSite, irrigatedSite); });
                c.ApplyModifiedPropertiesWithoutUndo();
            }
            CultivarResearchAuthoring.Apply();
            CultivationWaterAuthoring.ApplyNaturalWaterForBatch();
            CropStageArtAuthoring.Install();
            AssetDatabase.SaveAssets();
            Debug.Log("CULTIVATION_CONTENT: authored 4 items, 2 crops, 3 planters, room-cooler and food-disposal; catalog references preserved.");
        }

        private static T Load<T>(string name) where T : Object => AssetDatabase.LoadAssetAtPath<T>(Root + name + ".asset")
            ?? throw new InvalidOperationException("Missing required content: " + Root + name + ".asset");
        private static T Asset<T>(string name) where T : ScriptableObject
        {
            string path = Folder + name + ".asset";
            var asset = AssetDatabase.LoadAssetAtPath<T>(path);
            if (asset != null) return asset;
            if (AssetDatabase.LoadMainAssetAtPath(path) != null) throw new InvalidOperationException("Content asset has an unexpected type: " + path);
            asset = ScriptableObject.CreateInstance<T>(); AssetDatabase.CreateAsset(asset, path); return asset;
        }
        private static void Edit(Object target, Action<SerializedObject> edit)
        { using var s = new SerializedObject(target); edit(s); s.ApplyModifiedPropertiesWithoutUndo(); EditorUtility.SetDirty(target); }
        private static SerializedProperty Required(SerializedObject s, string key) => s.FindProperty(key)
            ?? throw new InvalidOperationException("Missing authored field " + s.targetObject.name + "." + key);
        private static void Number(SerializedObject s, string key, double value) => Required(s, key).doubleValue = value;
        private static void Text(SerializedObject s, string key, string value) => Required(s, key).stringValue = value ?? "";
        private static void Refs(SerializedProperty list, params Object[] values)
        { list.arraySize = values.Length; for (int i = 0; i < values.Length; i++) list.GetArrayElementAtIndex(i).objectReferenceValue = values[i]; }
        private static void AddRefs(SerializedProperty list, params Object[] values)
        {
            foreach (var value in values)
            {
                bool found = false;
                for (int i = 0; i < list.arraySize; i++) if (list.GetArrayElementAtIndex(i).objectReferenceValue == value) { found = true; break; }
                if (!found) { int at = list.arraySize++; list.GetArrayElementAtIndex(at).objectReferenceValue = value; }
            }
        }
        private static void Materials(SerializedProperty list, params (WorldItemSO item, int units)[] values)
        {
            list.arraySize = values.Length;
            for (int i = 0; i < values.Length; i++)
            {
                var row = list.GetArrayElementAtIndex(i); row.FindPropertyRelative("item").objectReferenceValue = values[i].item;
                row.FindPropertyRelative("units").intValue = values[i].units;
            }
        }
        private static WorldSymbolProfileSO Symbol(string name, Color color, Color accent)
        {
            var asset = Asset<WorldSymbolProfileSO>(name);
            Edit(asset, s => { Required(s, "shape").enumValueIndex = (int)WorldSymbolShape.Foliage; Required(s, "color").colorValue = color; Required(s, "accent").colorValue = accent; });
            return asset;
        }
        private static PerishabilityProfileSO Profile(string name, double seconds)
        {
            var asset = Asset<PerishabilityProfileSO>(name);
            Edit(asset, s =>
            {
                Text(s, "id", "preservation:" + name.ToLowerInvariant().Replace(' ', '-')); Number(s, "lifetimeSeconds", seconds);
                var points = Required(s, "temperatureRates"); var values = new[] { (-5d, 0d), (4d, .1d), (20d, 1d), (35d, 2d) };
                points.arraySize = values.Length;
                for (int i = 0; i < values.Length; i++)
                { var row = points.GetArrayElementAtIndex(i); row.FindPropertyRelative("temperature").doubleValue = values[i].Item1; row.FindPropertyRelative("rate").doubleValue = values[i].Item2; }
            }); return asset;
        }
        private static void AttachIfMissing(WorldItemSO item, string name, double seconds)
        {
            if (item.Preservation != null) return;
            var profile = Profile(name, seconds); Edit(item, s => Required(s, "preservation").objectReferenceValue = profile);
        }
        private static WorldItemSO Item(string name, string id, string label, int mass, WorldTagSO food,
            WorldSymbolProfileSO appearance, PerishabilityProfileSO preservation)
        {
            var asset = Asset<WorldItemSO>(name);
            Edit(asset, s =>
            {
                Text(s, "id", id); Text(s, "displayName", label); Required(s, "handling").enumValueIndex = 0;
                Required(s, "unitMassGrams").intValue = mass;
                if (food != null) AddRefs(Required(s, "tags"), food);
                Required(s, "appearance").objectReferenceValue = appearance;
                if (Required(s, "preservation").objectReferenceValue == null) Required(s, "preservation").objectReferenceValue = preservation;
            }); return asset;
        }
        private static ChannelGrowthRuleSO Curve(string name, EnvironmentChannelSO channel, params (double value, double scale)[] values)
        {
            var asset = Asset<ChannelGrowthRuleSO>(name);
            Edit(asset, s =>
            {
                Required(s, "channel").objectReferenceValue = channel; var points = Required(s, "points"); points.arraySize = values.Length;
                for (int i = 0; i < values.Length; i++)
                { var row = points.GetArrayElementAtIndex(i); row.FindPropertyRelative("value").doubleValue = values[i].value; row.FindPropertyRelative("scale").doubleValue = values[i].scale; }
            }); return asset;
        }
        private static CropDefinitionSO Crop(string name, string id, string label, WorldItemSO seed,
            (WorldItemSO, int)[] harvest, (string key, double seconds)[] stages, CropGrowthRuleSO[] rules,
            WorldItemSO water, CharacterPerformanceSO formula, string regrow, WorldSymbolProfileSO early, WorldSymbolProfileSO mature)
        {
            var asset = Asset<CropDefinitionSO>(name);
            Edit(asset, s =>
            {
                Text(s, "id", id); Text(s, "displayName", label); Materials(Required(s, "seeds"), (seed, 1)); Materials(Required(s, "harvest"), harvest);
                var list = Required(s, "stages"); list.arraySize = stages.Length;
                for (int i = 0; i < stages.Length; i++)
                { var row = list.GetArrayElementAtIndex(i); row.FindPropertyRelative("key").stringValue = stages[i].key; row.FindPropertyRelative("seconds").doubleValue = stages[i].seconds; }
                Refs(Required(s, "growthRules"), rules); Required(s, "waterItem").objectReferenceValue = water;
                Required(s, "waterUnits").intValue = 1; Number(s, "waterGain", .6);
                Number(s, "waterThreshold", CultivationWaterAuthoring.WaterRequestThreshold);
                Number(s, "waterLossPerSecond", CultivationWaterAuthoring.BaseWaterLossPerSecond);
                Number(s, "sowWork", 3); Number(s, "waterWork", 2); Number(s, "harvestWork", 4); Number(s, "ripeSeconds", 1200);
                Text(s, "regrowStage", regrow); Required(s, "workFormula").objectReferenceValue = formula;
                var visuals = Required(s, "visuals"); visuals.arraySize = stages.Length + 1;
                for (int i = 0; i < visuals.arraySize; i++)
                {
                    var row = visuals.GetArrayElementAtIndex(i); row.FindPropertyRelative("stage").stringValue = i < stages.Length ? stages[i].key : "ripe";
                    row.FindPropertyRelative("appearance").objectReferenceValue = i == 0 ? early : mature;
                    float size = i == 0 ? .25f : i == 1 ? .45f : .65f;
                    row.FindPropertyRelative("size").vector2Value = new Vector2(size, size);
                }
            }); return asset;
        }
        private static FacilityBlueprintSO Blueprint(string name, string id, int width, WorldItemSO wood, params FacilityFeatureSO[] features)
        {
            var asset = Asset<FacilityBlueprintSO>(name);
            Edit(asset, s =>
            {
                Text(s, "id", id); var cells = Required(s, "cells"); cells.arraySize = width;
                for (int i = 0; i < width; i++) cells.GetArrayElementAtIndex(i).vector2IntValue = new Vector2Int(i, 0);
                Required(s, "buildSeconds").floatValue = 3; Materials(Required(s, "materials"), (wood, 3));
                AddRefs(Required(s, "features"), features);
            }); return asset;
        }
        private static FacilityBlueprintSO Planter(string name, string id, WorldItemSO wood, WorldItemSO seed,
            WorldItemSO water, WorldItemSO[] harvest, bool pipe)
        {
            var inventory = Asset<FacilityInventorySO>(name + " inventory");
            Edit(inventory, s =>
            {
                Required(s, "capacity").intValue = 24; Required(s, "offersHauling").boolValue = true;
                Required(s, "transport").intValue = (int)DungeonStory.World.Industry.TransportRole.None;
                Required(s, "fluidCapacity").intValue = pipe ? 12 : 0; Required(s, "fluidIn").intValue = pipe ? (int)FacilityPortSides.All : 0;
                AddRefs(Required(s, "allowedItems"), seed, water); AddRefs(Required(s, "allowedItems"), harvest);
            }); return Blueprint(name, id, 3, wood, inventory);
        }
        private static CultivationSiteSO Site(string name, FacilityBlueprintSO facility, CropDefinitionSO crop, bool pipe, bool ground = false)
        {
            var asset = Asset<CultivationSiteSO>(name);
            Edit(asset, s =>
            {
                Required(s, "facility").objectReferenceValue = facility; Required(s, "usesPipeWater").boolValue = pipe; Required(s, "autoWater").boolValue = pipe;
                Required(s, "harvestOnGround").boolValue = ground;
                var slots = Required(s, "slots"); slots.arraySize = 3;
                for (int i = 0; i < 3; i++)
                { var row = slots.GetArrayElementAtIndex(i); row.FindPropertyRelative("key").stringValue = "slot-" + (i + 1); row.FindPropertyRelative("offset").vector2IntValue = new Vector2Int(i, 0); AddRefs(row.FindPropertyRelative("crops"), crop); }
            }); return asset;
        }
        private static void AddCooking(WorldContentCatalogSO catalog, WorldItemSO mushroom, WorldItemSO grain, WorldItemSO water, WorldTagSO foodTag)
        {
            var cookedMushroom = Item("Mushroom stew", "food:mushroom-stew", "버섯 스튜", 1000, foodTag, Load<WorldItemSO>("Stew").Appearance, Profile("Mushroom stew preservation", 600));
            var cookedGrain = Item("Grain ration", "food:grain-ration", "곡물 식사", 1000, foodTag, Load<WorldItemSO>("PreservedFood").Appearance, Profile("Grain ration preservation", 3600));
            Edit(catalog, s => AddRefs(Required(s, "items"), cookedMushroom, cookedGrain));
            var stew = Recipe("Mushroom stew recipe", "cultivation-mushroom-stew", mushroom, 2, water, cookedMushroom, 5);
            var ration = Recipe("Grain ration recipe", "cultivation-grain-ration", grain, 1, water, cookedGrain, 6);
            var orderedStew = Menu("Mushroom stew menu", "cultivation-mushroom-stew", stew, 4);
            var orderedRation = Menu("Grain ration menu", "cultivation-grain-ration", ration, 3);
            var buffetStew = Menu("Buffet mushroom stew menu", "buffet-cultivation-mushroom-stew", stew, 4);
            var buffetRation = Menu("Buffet grain ration menu", "buffet-cultivation-grain-ration", ration, 3);
            Edit(Load<FacilityKitchenSO>("Kitchen menus"), s => AddRefs(Required(s, "menus"), orderedStew, orderedRation));
            Edit(Load<FacilityKitchenSO>("Buffet menus"), s =>
            {
                var rows = Required(s, "servingTargets");
                foreach (var menu in new[] { buffetStew, buffetRation })
                {
                    bool found = false;
                    for (int i = 0; i < rows.arraySize; i++) if (rows.GetArrayElementAtIndex(i).FindPropertyRelative("menu").objectReferenceValue == menu) found = true;
                    if (found) continue;
                    int index = rows.arraySize; rows.arraySize++;
                    rows.GetArrayElementAtIndex(index).FindPropertyRelative("menu").objectReferenceValue = menu;
                    rows.GetArrayElementAtIndex(index).FindPropertyRelative("portions").intValue = 1;
                }
            });
            foreach (string pantry in new[] { "Kitchen pantry", "Buffet pantry" })
                Edit(Load<FacilityInventorySO>(pantry), s => AddRefs(Required(s, "allowedItems"), mushroom, grain, water, cookedMushroom, cookedGrain));
        }
        private static FacilityRecipeSO Recipe(string name, string key, WorldItemSO raw, int units, WorldItemSO water, WorldItemSO output, int seconds)
        {
            var asset = Asset<FacilityRecipeSO>(name);
            Edit(asset, s => { Text(s, "recipeKey", key); Number(s, "seconds", seconds);
                Materials(Required(s, "inputs"), (raw, units), (water, 1)); Materials(Required(s, "outputs"), (output, 1)); });
            return asset;
        }
        private static DiningMenuSO Menu(string name, string key, FacilityRecipeSO recipe, int price)
        {
            var asset = Asset<DiningMenuSO>(name);
            Edit(asset, s => { Text(s, "id", key); Required(s, "recipe").objectReferenceValue = recipe; Required(s, "price").intValue = price; Number(s, "eatSeconds", 3); });
            return asset;
        }
        private static FacilityBlueprintSO Cooler(WorldItemSO wood)
        {
            var thermal = Asset<ThermalControlSO>("Room cooler thermal");
            Edit(thermal, s =>
            {
                Number(s, "minimumTarget", -10); Number(s, "maximumTarget", 20); Number(s, "defaultTarget", 4); Number(s, "restartMargin", 1);
                Number(s, "coolingPerSecond", 20); Number(s, "operatingHeatPerSecond", 5); Required(s, "powerDemand").intValue = 40;
                Required(s, "intake").vector2IntValue = new Vector2Int(-1, 0); Required(s, "exhaust").vector2IntValue = new Vector2Int(1, 0);
            });
            var power = Asset<FacilityPowerSO>("Room cooler power");
            Edit(power, s => { Required(s, "ports").intValue = (int)FacilityPortSides.All; Required(s, "demand").intValue = 0; });
            return Blueprint("Room cooler", "room-cooler", 1, wood, thermal, power);
        }
        private static FacilityBlueprintSO Disposal(WorldContentCatalogSO catalog, WorldItemSO wood)
        {
            var items = new List<(WorldItemSO, int)>();
            using (var c = new SerializedObject(catalog))
            {
                var rows = Required(c, "items");
                for (int i = 0; i < rows.arraySize; i++)
                    if (rows.GetArrayElementAtIndex(i).objectReferenceValue is WorldItemSO item && item.Preservation != null && !items.Exists(row => row.Item1 == item)) items.Add((item, 12));
            }
            var inventory = Asset<FacilityInventorySO>("Food disposal inventory");
            Edit(inventory, s => { Required(s, "capacity").intValue = 24; });
            var disposal = Asset<FacilityDisposalSO>("Food disposal acceptance");
            Edit(disposal, s => Materials(Required(s, "accepted"), items.ToArray()));
            return Blueprint("Food disposal", "food-disposal", 1, wood, inventory, disposal);
        }
    }
}
