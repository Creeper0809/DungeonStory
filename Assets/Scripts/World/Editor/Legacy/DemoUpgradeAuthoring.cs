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
    // Explicit, narrow migration; never calls the legacy full-content installers.
    public static class DemoUpgradeAuthoring
    {
        private const string Demo = "Assets/Settings/World/Demo/";
        private const string Root = Demo + "CoreResearch/";
        private const string Shared = "Assets/Settings/World/SandboxContent/";

        [MenuItem("DungeonStory/Demo/Install Medieval Upgrade")]
        public static void Install()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling || EditorApplication.isUpdating)
                throw new InvalidOperationException("Finish Play, compilation and import before authoring the demo upgrade.");
            if (Application.isBatchMode && System.Environment.GetEnvironmentVariable("DUNGEONSTORY_DEMO_LABELS_ONLY") == "1")
            {
                UpdateLevelLabels();
                return;
            }
            var catalog = Need<WorldContentCatalogSO>(Demo + "DemoCatalog.asset");
            var research = Need<ResearchCatalogSO>(Root + "Demo research.asset");
            var iron = Need<ResearchProjectSO>(Root + "iron.asset");
            var ironStage = Need<ResearchStageSO>(Root + "Iron stage.asset");
            var progression = Need<ResearchProgressionSO>(Root + "Core progression.asset");
            var scenario = Need<DemoScenarioSO>(Demo + "DemoScenario.asset");
            var smith = Need<FacilityBlueprintSO>(Demo + "CombatComposition/Weapons/Blacksmith workbench.asset");
            var inventory = Need<FacilityInventorySO>(Demo + "CombatComposition/Weapons/Blacksmith inventory.asset");
            var ingot = Need<WorldItemSO>(Shared + "Ingot.asset");
            var stone = Need<WorldItemSO>(Shared + "Dressed stone.asset");
            var coreTag = Need<WorldTagSO>(Root + "Core station tag.asset");
            using var catalogData = new SerializedObject(catalog);
            using var researchData = new SerializedObject(research);
            using var scenarioData = new SerializedObject(scenario);
            Property(scenarioData, "demoCompletionStage");
            Property(scenarioData, "demoCoreId");
            var projects = Read<ResearchProjectSO>(Property(researchData, "projects"));
            string[] foundations = { "shelter", "hearth", "trade", "defense", "archive", "iron" };
            foreach (var key in foundations)
                if (projects.Count(p => p.Id == "research:core-" + key) != 1)
                    throw new InvalidOperationException("Demo research is missing a unique core project: " + key);
            if (projects.Select(p => p.Id).Distinct(StringComparer.Ordinal).Count() != projects.Length ||
                projects.Length < 11)
                throw new InvalidOperationException("Expected the base demo research catalog.");
            var facilities = Read<FacilityBlueprintSO>(Property(catalogData, "facilities"));
            var registered = facilities.ToDictionary(f => f.Id, StringComparer.Ordinal);
            if (!registered.TryGetValue(smith.Id, out var currentSmith))
                throw new InvalidOperationException("Demo catalog has no blacksmith workbench to repair.");
            registered[smith.Id] = smith;
            var coreProjects = foundations.Select(key => Need<ResearchProjectSO>(Root + key + ".asset")).ToArray();
            foreach (var asset in new Object[] { catalog, research, ironStage, progression, scenario, smith, inventory }.Concat(coreProjects))
                if (EditorUtility.IsDirty(asset)) throw new InvalidOperationException("Preserve unsaved edits before installing: " + AssetDatabase.GetAssetPath(asset));
            // Check every reference before changing existing content. Demo-owned projects may still name Sandbox counterparts.
            foreach (var project in coreProjects)
            {
                using var data = new SerializedObject(project);
                foreach (var facility in Read<FacilityBlueprintSO>(Property(data, "unlockedFacilities"))) Resolve(facility, registered);
                var recipes = Property(data, "unlockedRecipes");
                for (int i = 0; i < recipes.arraySize; i++)
                    Resolve((FacilityBlueprintSO)recipes.GetArrayElementAtIndex(i).FindPropertyRelative("facility").objectReferenceValue, registered);
            }
            CheckPath<WorldItemSO>(Root + "Dungeon stone plate.asset");
            CheckPath<FacilityRecipeSO>(Root + "Assemble dungeon stone plate.asset");
            CheckPath<ResearchProjectSO>(Root + "medieval.asset");
            CheckPath<ResearchStageSO>(Root + "Medieval stage.asset");
            CheckIdentity(Root + "Dungeon stone plate.asset", "id", "dungeon-stone-plate");
            CheckIdentity(Root + "Assemble dungeon stone plate.asset", "recipeKey", "assemble-dungeon-stone-plate");
            CheckIdentity(Root + "medieval.asset", "id", "research:core-medieval");
            CheckIdentity(Root + "Medieval stage.asset", "id", "stage:medieval");
            foreach (var project in projects.Where(p => p.Id == "research:core-medieval"))
                if (AssetDatabase.GetAssetPath(project) != Root + "medieval.asset")
                    throw new InvalidOperationException("A different medieval upgrade is already registered.");
            foreach (var item in Read<WorldItemSO>(Property(catalogData, "items")))
                if (item.Id == "dungeon-stone-plate" && AssetDatabase.GetAssetPath(item) != Root + "Dungeon stone plate.asset")
                    throw new InvalidOperationException("A different dungeon stone plate is already registered.");
            if (ingot.Id != "ingot" || stone.Id != "dressed-stone" || iron.Id != "research:core-iron" || ironStage.Id != "stage:iron")
                throw new InvalidOperationException("Unexpected identity on the demo upgrade inputs.");

            var plate = CreateOnce<WorldItemSO>(Root + "Dungeon stone plate.asset", data =>
            {
                Property(data, "id").stringValue = "dungeon-stone-plate";
                Property(data, "displayName").stringValue = "던전석 보강판";
                Property(data, "handling").enumValueIndex = (int)WorldItemHandling.Counted;
                Property(data, "unitMassGrams").intValue = 3000;
                Property(data, "appearance").objectReferenceValue = ingot.Appearance;
            });
            if (plate.Id != "dungeon-stone-plate") throw new InvalidOperationException("Unexpected plate item identity.");
            var recipe = CreateOnce<FacilityRecipeSO>(Root + "Assemble dungeon stone plate.asset", data =>
            {
                Property(data, "recipeKey").stringValue = "assemble-dungeon-stone-plate";
                Property(data, "seconds").doubleValue = 8;
                SetAmounts(Property(data, "inputs"), (ingot, 2), (stone, 1));
                SetAmounts(Property(data, "outputs"), (plate, 1));
            });
            var medieval = CreateOnce<ResearchProjectSO>(Root + "medieval.asset", data =>
            {
                Property(data, "id").stringValue = "research:core-medieval";
                Property(data, "label").stringValue = "던전석 Lv.3 업그레이드";
                Property(data, "requiredWork").doubleValue = 120;
                SetRefs(Property(data, "prerequisites"), iron);
                SetRefs(Property(data, "stationTags"), coreTag);
                Property(data, "materialSubmission").enumValueIndex = (int)ResearchMaterialSubmission.AtStation;
                SetAmounts(Property(data, "samples"), (plate, 8));
            });
            var medievalStage = CreateOnce<ResearchStageSO>(Root + "Medieval stage.asset", data =>
            {
                Property(data, "id").stringValue = "stage:medieval";
                Property(data, "label").stringValue = "던전석 Lv.3";
                Property(data, "previous").objectReferenceValue = ironStage;
                Property(data, "entryProject").objectReferenceValue = medieval;
            });
            if (medieval.Id != "research:core-medieval" || medievalStage.Id != "stage:medieval")
                throw new InvalidOperationException("Unexpected medieval upgrade identity.");

            // Only the demo-specific workbench is extended. Existing recipes and authored targets remain intact.
            Edit(smith, data => Append(Property(data, "features"), recipe));
            Edit(inventory, data =>
            {
                Append(Property(data, "allowedItems"), stone, plate);
                EnsureTarget(Property(data, "replenishmentTargets"), stone, 4);
            });
            foreach (var project in coreProjects)
                Edit(project, data =>
                {
                    var unlocks = Property(data, "unlockedFacilities");
                    for (int i = 0; i < unlocks.arraySize; i++)
                        unlocks.GetArrayElementAtIndex(i).objectReferenceValue = Resolve((FacilityBlueprintSO)unlocks.GetArrayElementAtIndex(i).objectReferenceValue, registered);
                    var recipes = Property(data, "unlockedRecipes");
                    for (int i = 0; i < recipes.arraySize; i++)
                    {
                        var facility = recipes.GetArrayElementAtIndex(i).FindPropertyRelative("facility");
                        facility.objectReferenceValue = Resolve((FacilityBlueprintSO)facility.objectReferenceValue, registered);
                    }
                });
            Edit(iron, data => AppendRecipe(Property(data, "unlockedRecipes"), smith, recipe));
            Edit(ironStage, data => Append(Property(data, "projects"), medieval));
            Edit(progression, data => Append(Property(data, "stages"), medievalStage));
            Append(Property(researchData, "projects"), medieval);
            Property(researchData, "progression").objectReferenceValue = progression;
            Save(researchData);
            var facilityList = Property(catalogData, "facilities");
            for (int i = 0; i < facilityList.arraySize; i++)
                if (facilityList.GetArrayElementAtIndex(i).objectReferenceValue == currentSmith)
                    facilityList.GetArrayElementAtIndex(i).objectReferenceValue = smith;
            Append(Property(catalogData, "items"), ingot, stone, plate);
            Append(Property(catalogData, "tags"), coreTag);
            Property(catalogData, "research").objectReferenceValue = research;
            Save(catalogData);
            Property(scenarioData, "demoCompletionStage").objectReferenceValue = medievalStage;
            Property(scenarioData, "demoCoreId").stringValue = "demo-dungeon-stone";
            Save(scenarioData);
            InstallStageUpgradeFeature();
            UpdateLevelLabels();
            if (!EditorApplication.ExecuteMenuItem("DungeonStory/Content/Append New Published Identities"))
                throw new InvalidOperationException("Could not register new content identities.");
            Debug.Log("Demo upgrade installed: plate assembly and Lv.3 entry connected.");
        }

        [MenuItem("DungeonStory/Demo/Install Stonecutting and Upgrade Studies")]
        public static void InstallStonework()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling || EditorApplication.isUpdating)
                throw new InvalidOperationException("Finish Play, compilation and import before authoring stonework.");
            var catalog = Need<WorldContentCatalogSO>(Demo + "DemoCatalog.asset");
            var research = Need<ResearchCatalogSO>(Root + "Demo research.asset");
            var first = Need<ResearchStageSO>(Root + "Primitive stage.asset");
            var second = Need<ResearchStageSO>(Root + "Iron stage.asset");
            var tag = Need<WorldTagSO>(Root + "Core station tag.asset");
            var wood = Need<WorldItemSO>(Shared + "Wood.asset");
            var stone = Need<WorldItemSO>(Shared + "Stone.asset");
            var cut = Need<WorldItemSO>(Shared + "Dressed stone.asset");
            var art = Need<ScriptableObject>("Assets/Resources/FacilityArtCatalog.asset");
            var wheel = Need<FacilityBlueprintSO>("Assets/Settings/World/VisualOverhaulDecor/decor_grindstone.asset");
            var foundations = new[] { "shelter", "hearth", "trade", "defense", "archive" }
                .Select(key => Need<ResearchProjectSO>(Root + key + ".asset")).ToArray();
            var iron = Need<ResearchProjectSO>(Root + "iron.asset");
            var final = Need<ResearchProjectSO>(Root + "medieval.asset");
            const string cutterPath = Root + "Stonecutter.asset", inventoryPath = Root + "Stonecutter inventory.asset",
                recipePath = Root + "Cut stone.asset", foundationPath = Root + "Upgrade foundation.asset",
                reinforcementPath = Root + "Upgrade reinforcement.asset";
            CheckPath<FacilityBlueprintSO>(cutterPath);
            CheckPath<FacilityInventorySO>(inventoryPath);
            CheckPath<FacilityRecipeSO>(recipePath);
            CheckPath<ResearchProjectSO>(foundationPath);
            CheckPath<ResearchProjectSO>(reinforcementPath);
            CheckIdentity(cutterPath, "id", "stonecutter");
            CheckIdentity(recipePath, "recipeKey", "cut-stone");
            CheckIdentity(foundationPath, "id", "research:core-upgrade-foundation");
            CheckIdentity(reinforcementPath, "id", "research:core-upgrade-reinforcement");
            foreach (var target in new Object[] { catalog, research, first, second, art, iron, final }.Concat(foundations))
                if (EditorUtility.IsDirty(target)) throw new InvalidOperationException("Preserve unsaved edits: " + target.name);
            using var artData = new SerializedObject(art);
            var entries = Property(artData, "entries");
            int wheelIndex = Enumerable.Range(0, entries.arraySize).Single(i =>
                entries.GetArrayElementAtIndex(i).FindPropertyRelative("definition").objectReferenceValue == wheel);
            using var researchData = new SerializedObject(research);
            var projects = Read<ResearchProjectSO>(Property(researchData, "projects"));
            if (foundations.Concat(new[] { iron, final }).Any(p => !projects.Contains(p)))
                throw new InvalidOperationException("Install the base demo upgrades before adding stonework.");
            var recipe = CreateOnce<FacilityRecipeSO>(recipePath, data =>
            {
                Property(data, "recipeKey").stringValue = "cut-stone";
                Property(data, "seconds").doubleValue = 8;
                SetAmounts(Property(data, "inputs"), (stone, 2));
                SetAmounts(Property(data, "outputs"), (cut, 2));
            });
            var stock = CreateOnce<FacilityInventorySO>(inventoryPath, data =>
            {
                Property(data, "capacity").intValue = 32;
                Property(data, "offersHauling").boolValue = true;
                SetRefs(Property(data, "allowedItems"), stone, cut);
                SetAmounts(Property(data, "replenishmentTargets"), (stone, 4));
            });
            var cutter = CreateOnce<FacilityBlueprintSO>(cutterPath, data =>
            {
                Property(data, "id").stringValue = "stonecutter";
                Property(data, "displayName").stringValue = "석재절단기";
                Property(data, "buildCategory").stringValue = "생산";
                Property(data, "buildSeconds").floatValue = 6;
                var cells = Property(data, "cells");
                cells.arraySize = 4;
                for (int i = 0; i < 4; i++) cells.GetArrayElementAtIndex(i).vector2IntValue = new Vector2Int(i % 2, i / 2);
                SetAmounts(Property(data, "materials"), (wood, 6), (stone, 4));
                SetRefs(Property(data, "features"), stock, recipe);
                Property(data, "productionStaffing").enumValueIndex = 1; // Resident
            });
            Edit(catalog, data => Append(Property(data, "facilities"), cutter));
            if (!Enumerable.Range(0, entries.arraySize).Any(i =>
                entries.GetArrayElementAtIndex(i).FindPropertyRelative("definition").objectReferenceValue == cutter))
            {
                entries.InsertArrayElementAtIndex(wheelIndex);
                var row = entries.GetArrayElementAtIndex(wheelIndex);
                row.FindPropertyRelative("definition").objectReferenceValue = cutter;
                row.FindPropertyRelative("pixelsPerCell").floatValue = 32;
                row.FindPropertyRelative("constructionWidth").floatValue = 2;
                row.FindPropertyRelative("constructionHeight").floatValue = 2;
                row.FindPropertyRelative("contactShadowSize").vector2Value = new Vector2(1.7f, .16f);
                Save(artData);
            }
            Edit(foundations[0], data => Append(Property(data, "unlockedFacilities"), cutter));
            var basicWork = new[] { 60, 165, 165, 225, 285 };
            var previousWork = new[] { 30, 45, 45, 60, 60 };
            for (int i = 0; i < foundations.Length; i++)
                Edit(foundations[i], data =>
                {
                    var amount = Property(data, "requiredWork");
                    if (amount.doubleValue == previousWork[i]) amount.doubleValue = basicWork[i];
                });

            Study(first, foundationPath, "research:core-upgrade-foundation", "던전석 Lv.2 업그레이드 연구", 1050, foundations, iron);
            Study(second, reinforcementPath, "research:core-upgrade-reinforcement", "던전석 Lv.3 업그레이드 연구", 1200, new[] { iron }, final);
            Save(researchData);
            Debug.Log("Installed demo stonecutter, resident stone cutting, upgrade studies and legacy upgrade terms.");

            void Study(ResearchStageSO stage, string path, string id, string label, int work,
                ResearchProjectSO[] prerequisites, ResearchProjectSO upgrade)
            {
                var study = CreateOnce<ResearchProjectSO>(path, data =>
                {
                    Property(data, "id").stringValue = id;
                    Property(data, "label").stringValue = label;
                    Property(data, "requiredWork").doubleValue = work;
                    SetRefs(Property(data, "prerequisites"), prerequisites);
                    SetRefs(Property(data, "stationTags"), tag);
                });
                Append(Property(researchData, "projects"), study);
                Edit(stage, data => Append(Property(data, "projects"), study));
                Edit(upgrade, data =>
                {
                    var prior = Property(data, "legacyRequiredWork");
                    if (prior.doubleValue > 0) return;
                    var required = Property(data, "requiredWork");
                    var parents = Property(data, "prerequisites");
                    var rows = Property(data, "samples");
                    var materials = Enumerable.Range(0, rows.arraySize).Select(i => rows.GetArrayElementAtIndex(i))
                        .Select(row => ((WorldItemSO)row.FindPropertyRelative("item").objectReferenceValue,
                            row.FindPropertyRelative("units").intValue)).ToArray();
                    SetRefs(Property(data, "legacyPrerequisites"), Read<ResearchProjectSO>(parents));
                    SetAmounts(Property(data, "legacySamples"), materials);
                    prior.doubleValue = required.doubleValue;
                    required.doubleValue = 30;
                    Append(parents, study);
                    if (upgrade == iron)
                    {
                        int index = Array.FindIndex(materials, row => row.Item1 == stone);
                        if (index < 0) throw new InvalidOperationException("Missing original stone requirement.");
                        materials[index] = (cut, 24);
                        SetAmounts(rows, materials);
                    }
                });
            }
        }

        // Preserve existing references, material costs and save identities during a labels-only upgrade.
        private static void UpdateLevelLabels()
        {
            var entries = new (Object asset, string key, string label)[]
            {
                (Need<ResearchStageSO>(Root + "Primitive stage.asset"), "stage:primitive", "던전석 Lv.1"),
                (Need<ResearchStageSO>(Root + "Iron stage.asset"), "stage:iron", "던전석 Lv.2"),
                (Need<ResearchStageSO>(Root + "Medieval stage.asset"), "stage:medieval", "던전석 Lv.3"),
                (Need<ResearchProjectSO>(Root + "iron.asset"), "research:core-iron", "던전석 Lv.2 업그레이드"),
                (Need<ResearchProjectSO>(Root + "medieval.asset"), "research:core-medieval", "던전석 Lv.3 업그레이드")
            };
            foreach (var (asset, key, _) in entries)
            {
                using var data = new SerializedObject(asset);
                if (EditorUtility.IsDirty(asset) || Property(data, "id").stringValue != key ||
                    Property(data, "label").propertyType != SerializedPropertyType.String)
                    throw new InvalidOperationException("Check the level definition before updating " + key);
            }
            foreach (var (asset, _, label) in entries)
            {
                using var data = new SerializedObject(asset);
                Property(data, "label").stringValue = label;
                Save(data);
            }
            Debug.Log("Updated demo level labels without changing stage or project identities.");
        }

        [MenuItem("DungeonStory/Demo/Install Stage Upgrade Feature")]
        public static void InstallStageUpgradeFeature()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling || EditorApplication.isUpdating)
                throw new InvalidOperationException("Finish Play, compilation and import before authoring a stage upgrade feature.");
            var core = Need<FacilityBlueprintSO>(Demo + "DemoDungeonStone.asset");
            if (EditorUtility.IsDirty(core)) throw new InvalidOperationException("Preserve unsaved edits before installing: " + AssetDatabase.GetAssetPath(core));
            using var data = new SerializedObject(core);
            var features = Property(data, "features");
            var selected = Read<FacilityFeatureSO>(features);
            var upgrades = selected.OfType<FacilityUpgradeSO>().ToArray();
            if (upgrades.Length > 1) throw new InvalidOperationException("The demo core already has conflicting stage upgrade features.");
            var stations = selected.OfType<FacilityResearchStationSO>().ToArray();
            if (stations.Length != 1) throw new InvalidOperationException("The demo core requires one existing research work station for upgrades.");
            using (var station = new SerializedObject(stations[0]))
            {
                double rate = Property(station, "workRate").doubleValue;
                if (!double.IsFinite(rate) || rate <= 0) throw new InvalidOperationException("The demo core has no valid research work rate.");
            }
            // Reuse an already attached author-owned feature, including a custom path.
            if (upgrades.Length == 1) return;
            const string path = Root + "Stage upgrade.asset";
            CheckPath<FacilityUpgradeSO>(path);
            var feature = CreateOnce<FacilityUpgradeSO>(path, _ => { });
            Append(features, feature);
            Save(data);
        }

        private static T Need<T>(string path) where T : Object => AssetDatabase.LoadAssetAtPath<T>(path)
            ?? throw new InvalidOperationException("Missing " + typeof(T).Name + ": " + path);
        private static void CheckPath<T>(string path) where T : Object
        {
            var existing = AssetDatabase.LoadMainAssetAtPath(path);
            if (existing && existing is not T) throw new InvalidOperationException("Conflicting asset type: " + path);
            if (existing && EditorUtility.IsDirty(existing)) throw new InvalidOperationException("Preserve unsaved edits before installing: " + path);
        }
        private static void CheckIdentity(string path, string field, string expected)
        {
            var existing = AssetDatabase.LoadMainAssetAtPath(path);
            if (!existing) return;
            using var data = new SerializedObject(existing);
            if (Property(data, field).stringValue != expected) throw new InvalidOperationException("Conflicting authored identity: " + path);
        }
        private static T CreateOnce<T>(string path, Action<SerializedObject> initialize) where T : ScriptableObject
        {
            var existing = AssetDatabase.LoadAssetAtPath<T>(path);
            if (existing) return existing;
            var created = ScriptableObject.CreateInstance<T>();
            try
            {
                using (var data = new SerializedObject(created)) { initialize(data); data.ApplyModifiedPropertiesWithoutUndo(); }
                AssetDatabase.CreateAsset(created, path);
                AssetDatabase.SaveAssetIfDirty(created);
                return created;
            }
            catch { if (!AssetDatabase.Contains(created)) Object.DestroyImmediate(created); throw; }
        }
        private static SerializedProperty Property(SerializedObject data, string key) => data.FindProperty(key)
            ?? throw new InvalidOperationException("Missing serialized field " + key + " on " + data.targetObject.name);
        private static T[] Read<T>(SerializedProperty array) where T : Object
        {
            var result = new T[array.arraySize];
            for (int i = 0; i < result.Length; i++) result[i] = array.GetArrayElementAtIndex(i).objectReferenceValue as T
                ?? throw new InvalidOperationException("Missing " + typeof(T).Name + " in " + array.propertyPath);
            return result;
        }
        private static FacilityBlueprintSO Resolve(FacilityBlueprintSO source, Dictionary<string, FacilityBlueprintSO> registered) =>
            source && registered.TryGetValue(source.Id, out var found) ? found : throw new InvalidOperationException("Unregistered demo research facility: " + source);
        private static void SetRefs(SerializedProperty array, params Object[] objects)
        {
            array.arraySize = objects.Length;
            for (int i = 0; i < objects.Length; i++) array.GetArrayElementAtIndex(i).objectReferenceValue = objects[i];
        }
        private static void Append(SerializedProperty array, params Object[] objects)
        {
            foreach (var item in objects)
            {
                bool found = false;
                for (int i = 0; i < array.arraySize; i++) found |= array.GetArrayElementAtIndex(i).objectReferenceValue == item;
                if (!found) array.GetArrayElementAtIndex(array.arraySize++).objectReferenceValue = item;
            }
        }
        private static void SetAmounts(SerializedProperty array, params (WorldItemSO item, int units)[] amounts)
        {
            array.arraySize = amounts.Length;
            for (int i = 0; i < amounts.Length; i++)
            {
                var row = array.GetArrayElementAtIndex(i);
                row.FindPropertyRelative("item").objectReferenceValue = amounts[i].item;
                row.FindPropertyRelative("units").intValue = amounts[i].units;
            }
        }
        private static void EnsureTarget(SerializedProperty array, WorldItemSO item, int units)
        {
            for (int i = 0; i < array.arraySize; i++)
                if (array.GetArrayElementAtIndex(i).FindPropertyRelative("item").objectReferenceValue == item) return;
            var row = array.GetArrayElementAtIndex(array.arraySize++);
            row.FindPropertyRelative("item").objectReferenceValue = item;
            row.FindPropertyRelative("units").intValue = units;
        }
        private static void AppendRecipe(SerializedProperty array, FacilityBlueprintSO facility, FacilityRecipeSO recipe)
        {
            for (int i = 0; i < array.arraySize; i++)
                if (array.GetArrayElementAtIndex(i).FindPropertyRelative("facility").objectReferenceValue == facility &&
                    array.GetArrayElementAtIndex(i).FindPropertyRelative("recipe").objectReferenceValue == recipe) return;
            var row = array.GetArrayElementAtIndex(array.arraySize++);
            row.FindPropertyRelative("facility").objectReferenceValue = facility;
            row.FindPropertyRelative("recipe").objectReferenceValue = recipe;
        }
        private static void Edit(Object target, Action<SerializedObject> edit)
        { using var data = new SerializedObject(target); edit(data); Save(data); }
        private static void Save(SerializedObject data)
        { if (data.ApplyModifiedPropertiesWithoutUndo()) AssetDatabase.SaveAssetIfDirty(data.targetObject); }
    }
}
