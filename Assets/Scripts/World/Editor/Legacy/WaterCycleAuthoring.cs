using System;
using System.Collections.Generic;
using DungeonStory.World.Content;
using DungeonStory.World.Industry;
using DungeonStory.World.Production;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DungeonStory.World.Editor
{
    internal static class WaterCycleAuthoring
    {
        internal const string Folder = "Assets/Settings/World/WaterCycle";
        internal const string CatalogPath = "Assets/Settings/World/Demo/DemoCatalog.asset";
        private const string Shared = "Assets/Settings/World/SandboxContent/";

        [MenuItem("DungeonStory/Demo/Configure Water Cycle")]
        public static void CreateAssets() => EnsureAssets();

        internal static void EnsureAssets()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling || EditorApplication.isUpdating)
                throw new InvalidOperationException("Water cycle authoring requires an idle Editor outside Play mode.");
            if (!AssetDatabase.IsValidFolder(Folder)) AssetDatabase.CreateFolder("Assets/Settings/World", "WaterCycle");
            var catalog = Require<WorldContentCatalogSO>(CatalogPath);
            var water = Require<WorldItemSO>(Shared + "Water.asset");
            var drink = Require<WorldItemSO>(Shared + "Drinking water.asset");
            var wood = Require<WorldItemSO>(Shared + "Wood.asset");
            var raw = Ensure<WorldItemSO>("Raw water", s =>
            {
                String(s, "id", "raw-water"); String(s, "displayName", "원수");
                s.FindProperty("unitMassGrams").intValue = 1000;
                References(s.FindProperty("tags"), Require<WorldTagSO>(Shared + "Drink.asset"));
                s.FindProperty("appearance").objectReferenceValue = water.Appearance;
            });
            var trigger = Ensure<IngestionExposureTriggerSO>("Raw water ingestion", s =>
            {
                Reference(s, "item", raw); s.FindProperty("probabilityPerUnit").floatValue = .12f;
                s.FindProperty("incubationSeconds").doubleValue = 30; s.FindProperty("recoveryWork").doubleValue = 300;
            });
            var illness = Ensure<WoundIllnessSO>("Waterborne illness", s =>
            {
                String(s, "id", "illness:waterborne-infection"); String(s, "label", "수인성 감염");
                Reference(s, "affectedCapacity", Require<BodyCapacitySO>(Shared + "Intake processing.asset"));
                Reference(s, "trigger", trigger); s.FindProperty("capacityFactor").floatValue = .65f;
            });
            var collectorRecipe = Recipe("Collect raw water", "collect-raw-water", 2, Array.Empty<(WorldItemSO,int)>(), new[] { (raw, 1) }, water, 1);
            var collectorStock = Inventory("Collector stock", 16, new[] { raw }, Array.Empty<(WorldItemSO,int)>(), 8);
            var transfer = Ensure<FacilityLiquidTransferSO>("Shore intake", s =>
            {
                Reference(s, "fluid", water); s.FindProperty("sourceOffset").vector2IntValue = new Vector2Int(1, -1);
                s.FindProperty("unitsPerSecond").floatValue = 1;
            });
            // The authored collector stands on the dry bank above its water cell.
            Edit(transfer, s => s.FindProperty("sourceOffset").vector2IntValue = new Vector2Int(1, -1));
            var collector = Blueprint("Shore collector", "shore-water-collector", "물 채집대", wood, 2, true,
                collectorStock, transfer, collectorRecipe, Plan("Collect raw water plan", collectorRecipe, 4, 12, ProductionStockScope.Facility));
            var boilRecipe = Recipe("Boil drinking water", "boil-drinking-water", 6, new[] { (raw, 4), (wood, 1) }, new[] { (drink, 4) });
            var boil = Blueprint("Boiling stove", "water-boiling-stove", "물 끓임 화덕", wood, 4, true,
                Inventory("Boiling stock", 24, new[] { raw, wood, drink }, new[] { (raw, 8), (wood, 2) }), boilRecipe,
                Plan("Boil drinking water plan", boilRecipe, 4, 12, ProductionStockScope.Settlement));
            var purifyRecipe = Recipe("Purify drinking water", "purify-drinking-water", 4, new[] { (raw, 4) }, new[] { (drink, 4) });
            var power = Ensure<FacilityPowerSO>("Purifier power", s => s.FindProperty("demand").intValue = 1);
            var purifier = Blueprint("Water purifier", "water-purifier", "정수기", wood, 6, false,
                Inventory("Purifier stock", 24, new[] { raw, drink }, new[] { (raw, 8) }), power, purifyRecipe,
                Plan("Purify drinking water plan", purifyRecipe, 4, 12, ProductionStockScope.Settlement));
            var precipitation = Ensure<SurfacePrecipitationSO>("Surface precipitation", s =>
            {
                s.FindProperty("liquid").objectReferenceValue = water;
                s.FindProperty("rainUnitsPerSecond").floatValue = .05f; s.FindProperty("snowUnitsPerSecond").floatValue = .05f;
                s.FindProperty("meltTemperature").floatValue = 0; s.FindProperty("meltUnitsPerSecond").floatValue = .1f;
                s.FindProperty("snowThicknessRatio").floatValue = 5;
            });
            Edit(catalog, s =>
            {
                Append(s.FindProperty("items"), raw);
                var natural = s.FindProperty("naturalDrinkingWater");
                if (natural.objectReferenceValue && natural.objectReferenceValue != raw)
                    throw new InvalidOperationException("Demo already uses a different natural drinking-water item.");
                natural.objectReferenceValue = raw;
                if (!s.FindProperty("naturalDrinkingFluid").objectReferenceValue)
                    s.FindProperty("naturalDrinkingFluid").objectReferenceValue = water;
                foreach (var facility in new[] { collector, boil, purifier }) Append(s.FindProperty("facilities"), facility);
                // Preserve any previously authored precipitation profile.
                if (!s.FindProperty("surfacePrecipitation").objectReferenceValue) Reference(s, "surfacePrecipitation", precipitation);
            });
            ConfigureRoutine(catalog, raw);
            ConfigureBodies(catalog, illness);
            ConfigureResearch(catalog, purifier, purifyRecipe);
            // An empty allow-list already accepts all registered items. Extend only a restricted Demo warehouse.
            Edit(Require<FacilityInventorySO>("Assets/Settings/World/Demo/DemoStorageInventory.asset"), s =>
            {
                var allowed = s.FindProperty("allowedItems");
                if (allowed.arraySize > 0) Append(allowed, raw);
                // Initial warehouse stock policy feeds manual shore intake through ordinary hauling.
                // Preserve existing authored targets, including an explicit zero target.
                var targets = s.FindProperty("replenishmentTargets");
                for (int i = 0; i < targets.arraySize; i++)
                    if (targets.GetArrayElementAtIndex(i).FindPropertyRelative("item").objectReferenceValue == raw) return;
                var target = targets.GetArrayElementAtIndex(targets.arraySize++);
                target.FindPropertyRelative("item").objectReferenceValue = raw;
                target.FindPropertyRelative("units").intValue = 12;
            });
            CookingFacilityAuthoring.ConnectExisting();
            AssetDatabase.SaveAssets();
        }

        private static void ConfigureRoutine(WorldContentCatalogSO catalog, WorldItemSO raw)
        {
            ResidentRoutineSO source;
            using (var content = new SerializedObject(catalog))
                source = content.FindProperty("residentRoutine").objectReferenceValue as ResidentRoutineSO;
            if (!source) throw new InvalidOperationException("Demo water intake requires a resident routine.");
            // Clone the currently connected routine so its existing immersion response and all unrelated activities survive.
            var routine = Copy(source, Folder + "/Water cycle routine.asset");
            using var edit = new SerializedObject(routine);
            var activities = edit.FindProperty("activities");
            var drinkActivities = new Dictionary<string, ResidentActivitySO>(StringComparer.Ordinal);
            bool found = false;
            for (int i = 0; i < activities.arraySize; i++)
            {
                var activity = activities.GetArrayElementAtIndex(i).objectReferenceValue as ResidentActivitySO;
                if (!activity) continue;
                ResidentMealSO original;
                using (var data = new SerializedObject(activity)) original = data.FindProperty("action").objectReferenceValue as ResidentMealSO;
                if (!original) continue;
                using (var meal = new SerializedObject(original))
                    if (meal.FindProperty("countsAsMeal").boolValue ||
                        meal.FindProperty("foodTag").objectReferenceValue is not WorldTagSO tag || tag.Key != "#drink") continue;
                found = true;
                string suffix = activity.Id.Replace(':', '_').Replace('/', '_');
                string actionPath = Folder + "/Water action-" + suffix + ".asset";
                bool actionCreated = !AssetDatabase.LoadAssetAtPath<ResidentMealSO>(actionPath);
                var action = Copy(original, actionPath);
                if (actionCreated) Edit(action, data =>
                {
                    Reference(data, "naturalItem", raw); data.FindProperty("naturalUnits").intValue = 1;
                    data.FindProperty("naturalBelow").floatValue = .2f;
                });
                string activityPath = Folder + "/Water activity-" + suffix + ".asset";
                bool activityCreated = !AssetDatabase.LoadAssetAtPath<ResidentActivitySO>(activityPath);
                var localActivity = Copy(activity, activityPath);
                if (activityCreated) Edit(localActivity, data => Reference(data, "action", action));
                activities.GetArrayElementAtIndex(i).objectReferenceValue = localActivity;
                drinkActivities.Add(activity.Id, localActivity);
            }
            // Sustained-need responses bind by asset identity. Reconnect their Demo copies to the cloned drink activity.
            // Match the stable activity ID as well so this repairs routines created by an earlier authoring pass.
            var needs = edit.FindProperty("sustainedNeeds");
            for (int i = 0; i < needs.arraySize; i++)
            {
                var sourceNeed = needs.GetArrayElementAtIndex(i).objectReferenceValue as ResidentDistressSO;
                if (!sourceNeed) continue;
                string needId;
                ResidentActivitySO response;
                using (var data = new SerializedObject(sourceNeed))
                {
                    needId = data.FindProperty("id").stringValue;
                    response = data.FindProperty("recoveryActivity").objectReferenceValue as ResidentActivitySO;
                }
                if (!response || !drinkActivities.TryGetValue(response.Id, out var replacement) || response == replacement) continue;
                var need = Copy(sourceNeed, Folder + "/Water distress-" + needId.Replace(':', '_').Replace('/', '_') + ".asset");
                Edit(need, data => Reference(data, "recoveryActivity", replacement));
                needs.GetArrayElementAtIndex(i).objectReferenceValue = need;
            }
            if (!found) throw new InvalidOperationException("Demo routine has no drink consumption activity.");
            edit.ApplyModifiedPropertiesWithoutUndo(); AssetDatabase.SaveAssetIfDirty(routine);
            Edit(catalog, data => Reference(data, "residentRoutine", routine));
        }

        private static void ConfigureBodies(WorldContentCatalogSO catalog, WoundIllnessSO illness)
        {
            using var content = new SerializedObject(catalog);
            var bodies = content.FindProperty("bodyPlans");
            var defaultBody = content.FindProperty("defaultBody");
            for (int i = 0; i < bodies.arraySize; i++)
            {
                var source = bodies.GetArrayElementAtIndex(i).objectReferenceValue as BodyPlanSO;
                if (!source) throw new InvalidOperationException("Demo has a missing body plan.");
                bool digestive = false;
                using (var body = new SerializedObject(source))
                {
                    var capacities = body.FindProperty("capacities");
                    for (int c = 0; c < capacities.arraySize; c++)
                        if (capacities.GetArrayElementAtIndex(c).FindPropertyRelative("capacity").objectReferenceValue is BodyCapacitySO capacity &&
                            capacity.Id == "capacity:intake-processing") digestive = true;
                }
                if (!digestive) continue;
                // Keep the stable species ID and shared immutable slot definitions; isolate only the Demo health-rule list.
                string path = Folder + "/Body-" + source.Id.Replace(':', '_').Replace('/', '_') + ".asset";
                var plan = Copy(source, path);
                if (defaultBody.objectReferenceValue == source) defaultBody.objectReferenceValue = plan;
                bodies.GetArrayElementAtIndex(i).objectReferenceValue = plan;
                Edit(plan, s => Append(s.FindProperty("woundIllnesses"), illness));
            }
            content.ApplyModifiedPropertiesWithoutUndo(); AssetDatabase.SaveAssetIfDirty(catalog);
        }

        private static void ConfigureResearch(WorldContentCatalogSO catalog, FacilityBlueprintSO purifier, FacilityRecipeSO recipe)
        {
            ResearchCatalogSO source;
            using (var content = new SerializedObject(catalog)) source = content.FindProperty("research").objectReferenceValue as ResearchCatalogSO;
            if (!source) throw new InvalidOperationException("Demo water purification requires an existing research catalog.");
            var research = Copy(source, Folder + "/Water cycle research.asset");
            ResearchProjectSO prerequisite = null;
            using (var data = new SerializedObject(research))
            {
                var projects = data.FindProperty("projects");
                for (int i = 0; i < projects.arraySize; i++)
                    if (projects.GetArrayElementAtIndex(i).objectReferenceValue is ResearchProjectSO project && project.Id == "research:field-medicine")
                        prerequisite = project;
            }
            var unlock = Ensure<ResearchProjectSO>("Water purification research", s =>
            {
                String(s, "id", "research:water-purification"); String(s, "label", "정수 설비");
                s.FindProperty("requiredWork").doubleValue = 60;
                References(s.FindProperty("prerequisites"), prerequisite ? new Object[] { prerequisite } : Array.Empty<Object>());
                References(s.FindProperty("unlockedFacilities"), purifier);
                var rows = s.FindProperty("unlockedRecipes"); rows.arraySize = 1;
                Reference(rows.GetArrayElementAtIndex(0), "facility", purifier);
                Reference(rows.GetArrayElementAtIndex(0), "recipe", recipe);
            });
            Edit(research, s => Append(s.FindProperty("projects"), unlock));
            Edit(catalog, s => Reference(s, "research", research));
        }

        private static FacilityRecipeSO Recipe(string name, string key, float seconds, (WorldItemSO,int)[] inputs,
            (WorldItemSO,int)[] outputs, WorldItemSO fluid = null, int fluidUnits = 0) => Ensure<FacilityRecipeSO>(name, s =>
        {
            String(s, "recipeKey", key); s.FindProperty("seconds").floatValue = seconds;
            Amounts(s.FindProperty("inputs"), inputs); Amounts(s.FindProperty("outputs"), outputs);
            Reference(s, "fluid", fluid); s.FindProperty("fluidUnits").intValue = fluidUnits;
        });
        private static FacilityInventorySO Inventory(string name, int capacity, WorldItemSO[] allowed,
            (WorldItemSO,int)[] targets, int tank = 0) => Ensure<FacilityInventorySO>(name, s =>
        {
            s.FindProperty("capacity").intValue = capacity; s.FindProperty("fluidCapacity").intValue = tank;
            s.FindProperty("offersHauling").boolValue = true;
            References(s.FindProperty("allowedItems"), allowed); Amounts(s.FindProperty("replenishmentTargets"), targets);
        });
        private static FacilityProductionPlanSO Plan(string name, FacilityRecipeSO recipe, int start, int target,
            ProductionStockScope scope) => Ensure<FacilityProductionPlanSO>(name, s =>
        {
            Reference(s, "recipe", recipe); s.FindProperty("start").intValue = start; s.FindProperty("target").intValue = target;
            s.FindProperty("scope").enumValueIndex = (int)scope;
        });
        private static FacilityBlueprintSO Blueprint(string name, string id, string label, WorldItemSO wood, int cost,
            bool resident, params FacilityFeatureSO[] features) => Ensure<FacilityBlueprintSO>(name, s =>
        {
            String(s, "id", id); String(s, "displayName", label); String(s, "buildCategory", "급수");
            s.FindProperty("productionStaffing").enumValueIndex = resident ? 1 : 2;
            References(s.FindProperty("features"), features); Amounts(s.FindProperty("materials"), new[] { (wood, cost) });
        });
        private static void Amounts(SerializedProperty rows, (WorldItemSO item,int units)[] values)
        {
            rows.arraySize = values.Length;
            for (int i = 0; i < values.Length; i++)
            {
                var row = rows.GetArrayElementAtIndex(i);
                row.FindPropertyRelative("item").objectReferenceValue = values[i].item;
                row.FindPropertyRelative("units").intValue = values[i].units;
            }
        }
        private static void References(SerializedProperty rows, params Object[] values)
        {
            rows.arraySize = values.Length;
            for (int i = 0; i < values.Length; i++) rows.GetArrayElementAtIndex(i).objectReferenceValue = values[i];
        }
        private static void Append(SerializedProperty rows, Object value)
        {
            for (int i = 0; i < rows.arraySize; i++) if (rows.GetArrayElementAtIndex(i).objectReferenceValue == value) return;
            rows.GetArrayElementAtIndex(rows.arraySize++).objectReferenceValue = value;
        }
        private static void String(SerializedObject data, string field, string value) => data.FindProperty(field).stringValue = value;
        private static void Reference(SerializedObject data, string field, Object value) => data.FindProperty(field).objectReferenceValue = value;
        private static void Reference(SerializedProperty data, string field, Object value) => data.FindPropertyRelative(field).objectReferenceValue = value;
        private static void Edit(Object target, Action<SerializedObject> change)
        {
            using var edit = new SerializedObject(target); change(edit);
            if (edit.ApplyModifiedPropertiesWithoutUndo()) AssetDatabase.SaveAssetIfDirty(target);
        }
        private static T Ensure<T>(string name, Action<SerializedObject> configure) where T : ScriptableObject
        {
            string path = Folder + "/" + name + ".asset";
            var asset = AssetDatabase.LoadAssetAtPath<T>(path);
            if (asset) return asset;
            if (AssetDatabase.LoadMainAssetAtPath(path)) throw new InvalidOperationException("Water cycle asset has an unexpected type: " + path);
            asset = ScriptableObject.CreateInstance<T>();
            using (var edit = new SerializedObject(asset)) { configure(edit); edit.ApplyModifiedPropertiesWithoutUndo(); }
            AssetDatabase.CreateAsset(asset, path); return asset;
        }
        private static T Copy<T>(T source, string path) where T : ScriptableObject
        {
            var existing = AssetDatabase.LoadAssetAtPath<T>(path);
            if (existing) return existing;
            if (AssetDatabase.LoadMainAssetAtPath(path)) throw new InvalidOperationException("Water cycle clone has an unexpected type: " + path);
            var copy = Object.Instantiate(source); AssetDatabase.CreateAsset(copy, path); return copy;
        }
        private static T Require<T>(string path) where T : Object =>
            AssetDatabase.LoadAssetAtPath<T>(path) ?? throw new InvalidOperationException("Missing water cycle input: " + path);
    }
}
