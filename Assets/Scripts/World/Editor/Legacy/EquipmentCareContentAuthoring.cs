using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Content;
using DungeonStory.World.Equipment;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;
using static DungeonStory.World.Editor.WorldPassageAssetSetup;

namespace DungeonStory.World.Editor
{
    public static class EquipmentCareContentAuthoring
    {
        private const string Root = WorldContentAssetSetup.Folder;
        private const string Folder = "Outfitting/Equipment care/";
        private const string Migrated = "DungeonStory-EquipmentCare-v1";

        public static void Install()
        {
            if (!AssetDatabase.IsValidFolder(Root + "/Outfitting/Equipment care"))
                AssetDatabase.CreateFolder(Root + "/Outfitting", "Equipment care");
            var sandbox = Load<WorldContentCatalogSO>("WorldCatalog");
            var demo = Require<WorldContentCatalogSO>("Assets/Settings/World/Demo/DemoCatalog.asset");
            var catalog = Load<EquipmentCatalogSO>("Equipment/Equipment catalog");
            var smith = Load<FacilityBlueprintSO>("Outfitting/Blacksmith workbench");
            var tailor = Load<FacilityBlueprintSO>("Outfitting/Tailoring workbench");
            var smithStock = Load<FacilityInventorySO>("Outfitting/Blacksmith stock");
            var tailorStock = Load<FacilityInventorySO>("Outfitting/Tailoring stock");
            var ore = Load<WorldItemSO>("Ore");
            var ingot = Load<WorldItemSO>("Ingot");
            var cloth = Load<WorldItemSO>("Equipment/Weapons/Item material_cloth");
            var cuirass = Gear("Cuirass");
            var coat = Gear("Coat");
            var sword = Gear("Longsword");
            var head = Load<BodyAttachmentKindSO>("Equipment/Attachment head");
            var headwear = Layer("Headwear", "gear-layer:headwear", "머리", 35);
            var accessory = Layer("Accessory", "gear-layer:accessory", "장신구", 40);
            var cap = HeadGear("Cloth cap", "cloth-cap", "천 모자", 180, head, headwear,
                Load<EquipmentThermalFeatureSO>("Equipment/Light insulation"));
            var helmet = HeadGear("Iron helmet", "iron-helmet", "철 투구", 1800, head, headwear,
                Load<EquipmentArmorFeatureSO>("Equipment/Cuirass protection"));
            var charm = HeadGear("Ember charm", "ember-charm", "불씨 부적", 80, Load<BodyAttachmentKindSO>("Equipment/Attachment torso"), accessory,
                Create<EquipmentFireProtectionSO>("Charm fire protection", d => d.FindProperty("resistance").floatValue = .05f));
            foreach (var gear in new[] { cap, helmet, charm })
                Add(catalog, "definitions", gear);

            var textiles = new[] { Gear("Underwear"), Gear("Shirt"), Gear("Trousers"), Gear("Shoes"), coat, cap };
            var linen = Lifecycle("Soft fabric", 15, 0);
            var workwear = Lifecycle("Work clothing", 20, 0);
            var outerwear = Lifecycle("Outerwear", 25, 0);
            foreach (var gear in textiles)
            {
                var wear = gear == textiles[0] ? linen : gear == coat ? outerwear : workwear;
                AddLifecycle(gear, wear, false);
                Add(tailorStock, "allowedItems", gear.Item, cloth);
                if (gear == coat) AddService(tailor, gear, cloth, false);
                else AddService(tailor, gear, cloth, true);
            }
            AddLifecycle(charm, Lifecycle("Jewelry", 0, 0), false);
            AddLifecycle(cuirass, Lifecycle("Heavy armor", 0, .2), true);
            AddLifecycle(helmet, Lifecycle("Helmet", 0, .04), true);
            ConfigureComfort(Lifecycle("Heavy armor", 0, .2), .15, .25, .025, .3);
            ConfigureComfort(Lifecycle("Helmet", 0, .04), .03, .08, .01, .1);
            var weaponWear = Lifecycle("Weapons", 0, .05);
            var armaments = new List<EquipmentDefinitionSO> { cuirass, helmet };
            using (var data = new SerializedObject(catalog))
                foreach (var gear in AssetsIn<EquipmentDefinitionSO>(data.FindProperty("definitions")))
                {
                    using var def = new SerializedObject(gear);
                    if (!AssetsIn<EquipmentFeatureSO>(def.FindProperty("features")).Any(f =>
                        f is WeaponSpecSO || f is EquipmentPersonalWeaponFeatureSO)) continue;
                    armaments.Add(gear);
                    AddLifecycle(gear, weaponWear, true);
                }
            foreach (var gear in armaments)
            {
                Add(smithStock, "allowedItems", gear.Item, ore);
                AddService(smith, gear, ore, false);
            }
            Recipe("Sew cap", "cap", cap, tailor, tailorStock, cloth, 1);
            Recipe("Sew trousers", "trousers", Gear("Trousers"), tailor, tailorStock, cloth, 2);
            Recipe("Sew shoes", "shoes", Gear("Shoes"), tailor, tailorStock, cloth, 1);
            Recipe("Forge helmet", "helmet", helmet, smith, smithStock, ingot, 2);
            Recipe("Forge charm", "charm", charm, smith, smithStock, ingot, 1);
            InstallClothingRefills(tailor, textiles);

            var basics = new[] { Gear("Underwear"), Gear("Shirt"), Gear("Trousers"), Gear("Shoes") };
            foreach (var name in new[] { "Workwear policy", "Melee guard policy" })
                MigratePolicy(Load<EquipmentPolicySO>("Outfitting/" + name), basics, coat, cap, new[] { sword, cuirass, helmet });

            var template = Require<FacilityBlueprintSO>("Assets/Settings/World/Demo/DemoStorage.asset");
            var rack = Rack(template, armaments, new[] { sword, cuirass, helmet });
            foreach (var world in new[] { sandbox, demo })
            {
                Add(world, "facilities", rack);
                Add(world, "items", armaments.Concat(textiles).Append(charm).Select(g => (Object)g.Item).ToArray());
                Add(world, "items", ore, ingot, cloth);
            }
            Add(Require<ResearchProjectSO>("Assets/Settings/World/Demo/CoreResearch/defense.asset"), "unlockedFacilities", rack);
            Add(Load<ResearchProjectSO>("Defense engineering research"), "unlockedFacilities", rack);
            InstallStorageArt(template, rack);
            UnifiedUnderwearAuthoring.Install();
            EquipmentHeadwearAppearanceAuthoring.Install();
            catalog.CompilePolicies();
        }

        private static T Load<T>(string relative) where T : ScriptableObject => Require<T>(Root + "/" + relative + ".asset");
        private static EquipmentDefinitionSO Gear(string file) => Load<EquipmentDefinitionSO>("Equipment/" + file);
        private static T Create<T>(string file, Action<SerializedObject> initialize) where T : ScriptableObject =>
            WorldContentAssetSetup.Asset<T>(Folder + file, initialize);
        private static IEnumerable<T> AssetsIn<T>(SerializedProperty array) where T : Object
        {
            for (int i = 0; i < array.arraySize; i++)
                if (array.GetArrayElementAtIndex(i).objectReferenceValue is T asset) yield return asset;
        }
        private static void Change(Object asset, Action<SerializedObject> edit)
        {
            using var data = new SerializedObject(asset);
            edit(data);
            if (data.ApplyModifiedPropertiesWithoutUndo()) AssetDatabase.SaveAssetIfDirty(asset);
        }
        private static void Add(Object asset, string field, params Object[] values) =>
            Change(asset, d => { foreach (var value in values) Append(d.FindProperty(field), value); });
        private static EquipmentWearLayerSO Layer(string name, string id, string label, int order) =>
            Create<EquipmentWearLayerSO>(name + " layer", d =>
            {
                d.FindProperty("id").stringValue = id;
                d.FindProperty("label").stringValue = label;
                d.FindProperty("order").intValue = order;
                d.FindProperty("capacity").intValue = 1;
            });
        private static EquipmentDefinitionSO HeadGear(string file, string key, string label, int grams, BodyAttachmentKindSO head,
            EquipmentWearLayerSO layer, EquipmentFeatureSO feature)
        {
            var item = Create<WorldItemSO>(file + " item", d =>
            {
                d.FindProperty("id").stringValue = "equipment-item:" + key;
                d.FindProperty("displayName").stringValue = label;
                d.FindProperty("handling").intValue = (int)WorldItemHandling.Individual;
                d.FindProperty("unitMassGrams").intValue = grams;
                d.FindProperty("appearance").objectReferenceValue = Require<WorldSymbolProfileSO>("Assets/Settings/World/WorldProps/Equipment bundle.asset");
            });
            return Create<EquipmentDefinitionSO>(file, d =>
            {
                d.FindProperty("id").stringValue = "gear:" + key;
                d.FindProperty("label").stringValue = label;
                d.FindProperty("layer").objectReferenceValue = layer;
                d.FindProperty("item").objectReferenceValue = item;
                var mounts = d.FindProperty("mounts");
                mounts.arraySize = 1;
                var mount = mounts.GetArrayElementAtIndex(0);
                mount.FindPropertyRelative("kind").objectReferenceValue = head;
                mount.FindPropertyRelative("count").intValue = 1;
                Append(d.FindProperty("protectionKinds"), head);
                Append(d.FindProperty("features"), feature);
            });
        }
        private static EquipmentLifecycleFeatureSO Lifecycle(string file, int days, double burden) =>
            Create<EquipmentLifecycleFeatureSO>(file + " lifecycle", d =>
            {
                d.FindProperty("lifetimeDays").doubleValue = days;
                d.FindProperty("daySeconds").doubleValue = 600;
                d.FindProperty("encumbrance").doubleValue = burden;
            });
        private static void ConfigureComfort(EquipmentLifecycleFeatureSO feature, double reception, double sleep, double heatPerDegree, double maximumHeat)
        {
            const string marker = "DungeonStory-EquipmentComfort-v1";
            var labels = AssetDatabase.GetLabels(feature);
            if (labels.Contains(marker)) return;
            var recovery = Load<PerformanceReferenceSO>("Performance/performance_work_rest_sleep-recovery");
            Change(feature, data =>
            {
                data.FindProperty("receptionPenalty").doubleValue = reception;
                data.FindProperty("sleepRecovery").objectReferenceValue = recovery;
                data.FindProperty("sleepPenalty").doubleValue = sleep;
                data.FindProperty("heatAbove").doubleValue = 28;
                data.FindProperty("heatPenaltyPerDegree").doubleValue = heatPerDegree;
                data.FindProperty("maximumHeatPenalty").doubleValue = maximumHeat;
            });
            AssetDatabase.SetLabels(feature, labels.Append(marker).ToArray());
            AssetDatabase.SaveAssetIfDirty(feature);
        }
        private static void AddLifecycle(EquipmentDefinitionSO definition, EquipmentLifecycleFeatureSO lifecycle, bool combat)
        {
            Change(definition, d =>
            {
                var features = d.FindProperty("features");
                if (AssetsIn<EquipmentLifecycleFeatureSO>(features).Any()) return;
                Append(features, lifecycle);
                if (combat) d.FindProperty("wearSeconds").floatValue = 2.5f;
            });
        }
        private static void Recipe(string file, string key, EquipmentDefinitionSO gear, FacilityBlueprintSO station,
            FacilityInventorySO stock, WorldItemSO material, int units)
        {
            var recipe = Create<FacilityRecipeSO>(file, d =>
            {
                d.FindProperty("recipeKey").stringValue = "outfitting:" + key;
                d.FindProperty("seconds").floatValue = 5;
                WorldContentAssetSetup.Amounts(d, "inputs", (material, units));
                WorldContentAssetSetup.Amounts(d, "outputs", (gear.Item, 1));
            });
            Add(stock, "allowedItems", material, gear.Item);
            Add(station, "features", recipe);
        }
        private static void AddService(FacilityBlueprintSO station, EquipmentDefinitionSO gear, WorldItemSO material, bool dismantle)
        {
            string key = (dismantle ? "recycle:" : "repair:") + gear.Item.Id;
            var rule = Create<FacilityItemServiceSO>(key.Replace(':', '_').Replace('/', '_'), d =>
            {
                d.FindProperty("id").stringValue = "outfitting:" + key;
                d.FindProperty("item").objectReferenceValue = gear.Item;
                d.FindProperty("dismantle").boolValue = dismantle;
                d.FindProperty("belowCondition").doubleValue = .5;
                d.FindProperty("restoredCondition").doubleValue = 1;
                d.FindProperty("seconds").doubleValue = 20;
                WorldContentAssetSetup.Amounts(d, dismantle ? "outputs" : "inputs", (material, 1));
            });
            Add(station, "features", rule);
        }
        private static void InstallClothingRefills(FacilityBlueprintSO station, IEnumerable<EquipmentDefinitionSO> garments)
        {
            const string migration = "EquipmentClothingRefills-v1";
            if (AssetDatabase.GetLabels(station).Contains(migration)) return;
            using var definition = new SerializedObject(station);
            var features = definition.FindProperty("features");
            var recipes = AssetsIn<FacilityRecipeSO>(features).ToArray();
            var plans = AssetsIn<FacilityProductionPlanSO>(features).ToArray();
            foreach (var garment in garments)
            {
                bool existing = plans.Any(plan =>
                {
                    using var data = new SerializedObject(plan);
                    return data.FindProperty("recipe").objectReferenceValue is FacilityRecipeSO recipe && Produces(recipe, garment.Item);
                });
                if (existing) continue;
                var selected = recipes.FirstOrDefault(recipe => Produces(recipe, garment.Item));
                if (!selected) throw new InvalidOperationException("No tailoring recipe for clothing reserve: " + garment.Label);
                var plan = Create<FacilityProductionPlanSO>("Reserve " + garment.name, data =>
                {
                    data.FindProperty("recipe").objectReferenceValue = selected;
                    data.FindProperty("start").intValue = 0;
                    data.FindProperty("target").intValue = 1;
                    data.FindProperty("scope").enumValueIndex = (int)DungeonStory.World.Production.ProductionStockScope.Settlement;
                });
                Add(station, "features", plan);
            }
            AssetDatabase.SetLabels(station, AssetDatabase.GetLabels(station).Append(migration).ToArray());
        }
        private static bool Produces(FacilityRecipeSO recipe, WorldItemSO item)
        {
            using var data = new SerializedObject(recipe);
            foreach (var output in AssetsInAmounts(data.FindProperty("outputs"))) if (output == item) return true;
            return false;
        }
        private static IEnumerable<Object> AssetsInAmounts(SerializedProperty amounts)
        {
            for (int i = 0; i < amounts.arraySize; i++)
                yield return amounts.GetArrayElementAtIndex(i).FindPropertyRelative("item").objectReferenceValue;
        }
        private static void MigratePolicy(EquipmentPolicySO policy, IEnumerable<EquipmentDefinitionSO> basics,
            EquipmentDefinitionSO coat, EquipmentDefinitionSO cap, IEnumerable<EquipmentDefinitionSO> combat)
        {
            var labels = AssetDatabase.GetLabels(policy);
            if (labels.Contains(Migrated)) return;
            Change(policy, d =>
            {
                d.FindProperty("minimumCondition").floatValue = .5f;
                var rules = d.FindProperty("rules");
                foreach (var gear in basics) Rule(rules, gear, EquipmentDuty.Any);
                Rule(rules, coat, EquipmentDuty.Any, cold: true);
                Rule(rules, cap, EquipmentDuty.Peace);
                foreach (var gear in combat) Rule(rules, gear, EquipmentDuty.War);
            });
            AssetDatabase.SetLabels(policy, labels.Append(Migrated).ToArray());
        }
        private static void Rule(SerializedProperty rules, EquipmentDefinitionSO gear, EquipmentDuty duty, bool cold = false)
        {
            SerializedProperty row = null;
            for (int i = 0; i < rules.arraySize; i++)
            {
                var candidate = rules.GetArrayElementAtIndex(i);
                if (AssetsIn<EquipmentDefinitionSO>(candidate.FindPropertyRelative("choices")).Contains(gear)) { row = candidate; break; }
            }
            if (row == null)
            {
                int i = rules.arraySize++;
                row = rules.GetArrayElementAtIndex(i);
                row.FindPropertyRelative("label").stringValue = gear.Label;
                var choices = row.FindPropertyRelative("choices");
                choices.arraySize = 1;
                choices.GetArrayElementAtIndex(0).objectReferenceValue = gear;
            }
            else if (row.FindPropertyRelative("duty").intValue != 0 || row.FindPropertyRelative("hasMinimumTemperature").boolValue ||
                     row.FindPropertyRelative("hasMaximumTemperature").boolValue) return;
            row.FindPropertyRelative("duty").intValue = (int)duty;
            row.FindPropertyRelative("hasMinimumTemperature").boolValue = false;
            row.FindPropertyRelative("hasMaximumTemperature").boolValue = cold;
            row.FindPropertyRelative("maximumTemperature").floatValue = cold ? 5 : 0;
        }
        private static FacilityBlueprintSO Rack(FacilityBlueprintSO template, List<EquipmentDefinitionSO> equipment,
            IReadOnlyList<EquipmentDefinitionSO> required)
        {
            var storage = Create<FacilityInventorySO>("Rack inventory", d =>
            {
                d.FindProperty("capacity").intValue = 20;
                d.FindProperty("offersHauling").boolValue = true;
            });
            const string returnMigration = "EquipmentReturnPriority-v1";
            if (!AssetDatabase.GetLabels(storage).Contains(returnMigration))
            {
                Change(storage, d => d.FindProperty("equipmentReturnPriority").intValue = 1);
                AssetDatabase.SetLabels(storage, AssetDatabase.GetLabels(storage).Append(returnMigration).ToArray());
            }
            Add(storage, "allowedItems", equipment.Select(gear => (Object)gear.Item).ToArray());
            const string stockMigration = "EquipmentRackEssentialStock-v1";
            if (!AssetDatabase.GetLabels(storage).Contains(stockMigration))
            {
                Change(storage, data =>
                {
                    var targets = data.FindProperty("replenishmentTargets");
                    if (targets == null || !targets.isArray) throw new InvalidOperationException("Missing rack replenishment targets.");
                    var existing = new HashSet<Object>();
                    int requested = 0;
                    for (int i = 0; i < targets.arraySize; i++)
                    {
                        var row = targets.GetArrayElementAtIndex(i);
                        var item = row.FindPropertyRelative("item").objectReferenceValue;
                        int units = row.FindPropertyRelative("units").intValue;
                        if (!item || !existing.Add(item) || units < 0) throw new InvalidOperationException("Invalid existing rack replenishment target.");
                        requested = checked(requested + units);
                    }
                    foreach (var gear in required)
                    {
                        if (!gear || !gear.Item) throw new InvalidOperationException("Missing required armament item.");
                        if (!existing.Add(gear.Item)) continue; // Preserve the user's quantity, including an explicit zero.
                        requested = checked(requested + 1);
                        if (requested > data.FindProperty("capacity").intValue)
                            throw new InvalidOperationException("Existing rack targets leave no room for its essential armaments.");
                        var row = targets.GetArrayElementAtIndex(targets.arraySize++);
                        row.FindPropertyRelative("item").objectReferenceValue = gear.Item;
                        row.FindPropertyRelative("units").intValue = 1;
                    }
                });
                AssetDatabase.SetLabels(storage, AssetDatabase.GetLabels(storage).Append(stockMigration).ToArray());
                AssetDatabase.SaveAssetIfDirty(storage);
            }
            string path = Root + "/" + Folder + "Equipment rack.asset";
            var existing = AssetDatabase.LoadMainAssetAtPath(path);
            if (existing) return existing as FacilityBlueprintSO ?? throw new InvalidOperationException("Expected equipment rack blueprint: " + path);
            var rack = Object.Instantiate(template);
            try
            {
                rack.name = "Equipment rack";
                using var d = new SerializedObject(rack);
                d.FindProperty("id").stringValue = "equipment-rack";
                d.FindProperty("displayName").stringValue = "무구 거치대";
                var cells = d.FindProperty("cells");
                cells.arraySize = 9;
                for (int i = 0; i < cells.arraySize; i++) cells.GetArrayElementAtIndex(i).vector2IntValue = new Vector2Int(i % 3, i / 3);
                var features = d.FindProperty("features");
                for (int i = 0; i < features.arraySize; i++)
                    if (features.GetArrayElementAtIndex(i).objectReferenceValue is FacilityInventorySO)
                        features.GetArrayElementAtIndex(i).objectReferenceValue = storage;
                d.ApplyModifiedPropertiesWithoutUndo();
                AssetDatabase.CreateAsset(rack, path);
                return rack;
            }
            catch { if (!AssetDatabase.Contains(rack)) Object.DestroyImmediate(rack); throw; }
        }
        private static void InstallStorageArt(FacilityBlueprintSO template, FacilityBlueprintSO rack)
        {
            var catalog = Require<ScriptableObject>("Assets/Resources/FacilityArtCatalog.asset");
            Change(catalog, d =>
            {
                var entries = d.FindProperty("entries");
                int source = -1;
                for (int i = 0; i < entries.arraySize; i++)
                {
                    var def = entries.GetArrayElementAtIndex(i).FindPropertyRelative("definition").objectReferenceValue;
                    if (def == rack) return;
                    if (def == template) source = i;
                }
                if (source < 0) throw new InvalidOperationException("Missing storage facility artwork.");
                var style = entries.GetArrayElementAtIndex(source).boxedValue;
                int next = entries.arraySize++;
                var row = entries.GetArrayElementAtIndex(next);
                row.boxedValue = style;
                row.FindPropertyRelative("definition").objectReferenceValue = rack;
            });
        }
    }
}
