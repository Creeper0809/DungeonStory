using System;
using System.IO;
using System.Linq;
using DungeonStory.World.Authoring;
using DungeonStory.World.Content;
using DungeonStory.World.Presentation;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DungeonStory.World.Editor
{
    public static class DemoFieldEquipmentAuthoring
    {
        private const string Demo = "Assets/Settings/World/Demo/";
        private const string Folder = Demo + "FieldEquipment";
        private const string LadderPath = Folder + "/Field ladder.asset";
        private const string RopePath = Folder + "/Field rope.asset";
        private const string LadderRecipePath = Folder + "/Make field ladder.asset";
        private const string RopeRecipePath = Folder + "/Make field rope.asset";
        private const string BenchPath = Folder + "/Field equipment workbench.asset";

        [MenuItem("DungeonStory/Demo/Install Field Equipment")]
        public static void Install()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling || EditorApplication.isUpdating)
                throw new InvalidOperationException("Finish Play, compilation and import before authoring field equipment.");
            var catalog = Need<WorldContentCatalogSO>(Demo + "DemoCatalog.asset");
            var scenario = Need<DemoScenarioSO>(Demo + "DemoScenario.asset");
            var shelter = Need<ResearchProjectSO>(Demo + "CoreResearch/shelter.asset");
            var wood = Need<WorldItemSO>("Assets/Settings/World/SandboxContent/Wood.asset");
            var straw = Need<WorldItemSO>("Assets/Settings/World/SandboxContent/GrassStraw.asset");
            using var catalogData = new SerializedObject(catalog);
            using var scenarioData = new SerializedObject(scenario);
            using var shelterData = new SerializedObject(shelter);
            var facilities = Read<FacilityBlueprintSO>(Property(catalogData, "facilities"));
            var bench = facilities.SingleOrDefault(value => value.Id == "quest:furnishing-bench")
                ?? throw new InvalidOperationException("Demo is missing its early furnishing workbench.");
            foreach (var target in new Object[] { catalog, scenario, shelter, bench })
                if (EditorUtility.IsDirty(target)) throw new InvalidOperationException("Preserve unsaved edits: " + AssetDatabase.GetAssetPath(target));
            if (wood.Id != "wood" || straw.Id != "resource:grass-straw")
                throw new InvalidOperationException("Unexpected field-equipment material identities.");
            var items = Read<WorldItemSO>(Property(catalogData, "items"));
            if (!items.Contains(wood) || !items.Contains(straw)) throw new InvalidOperationException("Wood and grass/straw must already be registered in Demo.");
            if (!Read<FacilityBlueprintSO>(Property(shelterData, "unlockedFacilities")).Any(value => value.Id == bench.Id))
                throw new InvalidOperationException("The furnishing workbench is not unlocked by the early shelter research.");
            using (var data = new SerializedObject(bench))
            {
                var features = Read<FacilityFeatureSO>(Property(data, "features"));
                var inventory = features.OfType<FacilityInventorySO>().SingleOrDefault()
                    ?? throw new InvalidOperationException("The furnishing workbench needs one ordinary production inventory.");
                using var stock = new SerializedObject(inventory);
                if (Property(stock, "capacity").intValue < 4 || Property(stock, "allowedItems").arraySize != 0)
                    throw new InvalidOperationException("The existing workbench inventory must accept the field equipment and its raw materials.");
                foreach (var recipe in features.OfType<FacilityRecipeSO>())
                {
                    using var recipeData = new SerializedObject(recipe);
                    string key = Property(recipeData, "recipeKey").stringValue;
                    if (key == "make-field-ladder" && AssetDatabase.GetAssetPath(recipe) != LadderRecipePath ||
                        key == "make-field-rope" && AssetDatabase.GetAssetPath(recipe) != RopeRecipePath)
                        throw new InvalidOperationException("Conflicting field-equipment recipe: " + recipe.name);
                }
            }
            CheckPath<WorldItemSO>(LadderPath); CheckPath<WorldItemSO>(RopePath);
            CheckPath<FacilityRecipeSO>(LadderRecipePath); CheckPath<FacilityRecipeSO>(RopeRecipePath);
            CheckPath<FacilityBlueprintSO>(BenchPath);
            CheckItem(LadderPath, "field-ladder", 3000); CheckItem(RopePath, "field-rope", 1000);
            CheckRecipe(LadderRecipePath, "make-field-ladder", wood.Id, 3, "field-ladder");
            CheckRecipe(RopeRecipePath, "make-field-rope", straw.Id, 4, "field-rope");
            foreach (var item in items)
                if (item.Id == "field-ladder" && AssetDatabase.GetAssetPath(item) != LadderPath ||
                    item.Id == "field-rope" && AssetDatabase.GetAssetPath(item) != RopePath)
                    throw new InvalidOperationException("A different field-equipment item is already registered: " + item.Id);
            var existingBench = AssetDatabase.LoadAssetAtPath<FacilityBlueprintSO>(BenchPath);
            if (existingBench && existingBench.Id != bench.Id) throw new InvalidOperationException("Conflicting Demo workbench identity.");
            var placements = Property(scenarioData, "facilities");
            string coreId = Property(scenarioData, "demoCoreId").stringValue;
            SerializedProperty coreStock = null;
            for (int i = 0; i < placements.arraySize; i++)
            {
                var row = placements.GetArrayElementAtIndex(i);
                if (row.FindPropertyRelative("id").stringValue != coreId) continue;
                if (coreStock != null) throw new InvalidOperationException("Duplicate starting dungeon stone.");
                coreStock = row.FindPropertyRelative("stock");
            }
            if (coreStock == null) throw new InvalidOperationException("Missing starting dungeon-stone stock.");
            CheckStartingStock(coreStock, "field-ladder", LadderPath);
            CheckStartingStock(coreStock, "field-rope", RopePath);
            if (!AssetDatabase.IsValidFolder(Folder))
            {
                if (File.Exists(Folder) || Directory.Exists(Folder) || File.Exists(Folder + ".meta"))
                    throw new InvalidOperationException("Field-equipment folder conflicts with existing files.");
                AssetDatabase.CreateFolder(Demo.TrimEnd('/'), "FieldEquipment");
            }

            var ladder = CreateItem(LadderPath, "field-ladder", "이동식 사다리", 3000, wood.Appearance);
            var rope = CreateItem(RopePath, "field-rope", "밧줄", 1000, straw.Appearance);
            var ladderRecipe = CreateRecipe(LadderRecipePath, "make-field-ladder", wood, 3, ladder, 6);
            var ropeRecipe = CreateRecipe(RopeRecipePath, "make-field-rope", straw, 4, rope, 4);
            if (!existingBench)
            {
                existingBench = Object.Instantiate(bench);
                existingBench.name = "Field equipment workbench";
                AssetDatabase.CreateAsset(existingBench, BenchPath);
                AssetDatabase.SaveAssetIfDirty(existingBench);
            }
            Edit(existingBench, data => Append(Property(data, "features"), ladderRecipe, ropeRecipe));
            var registered = Property(catalogData, "facilities");
            for (int i = 0; i < registered.arraySize; i++)
                if (((FacilityBlueprintSO)registered.GetArrayElementAtIndex(i).objectReferenceValue).Id == bench.Id)
                    registered.GetArrayElementAtIndex(i).objectReferenceValue = existingBench;
            Append(Property(catalogData, "items"), ladder, rope);
            Save(catalogData);
            var unlocks = Property(shelterData, "unlockedFacilities");
            for (int i = 0; i < unlocks.arraySize; i++)
                if (((FacilityBlueprintSO)unlocks.GetArrayElementAtIndex(i).objectReferenceValue).Id == bench.Id)
                    unlocks.GetArrayElementAtIndex(i).objectReferenceValue = existingBench;
            Save(shelterData);
            AddStartingStock(coreStock, ladder); AddStartingStock(coreStock, rope); Save(scenarioData);
            ConfigureFieldWork(ladder, rope);
        }

        private static WorldItemSO CreateItem(string path, string id, string label, int grams, WorldSymbolProfileSO appearance)
            => CreateOnce<WorldItemSO>(path, data =>
            {
                Property(data, "id").stringValue = id; Property(data, "displayName").stringValue = label;
                Property(data, "handling").enumValueIndex = (int)WorldItemHandling.Counted;
                Property(data, "unitMassGrams").intValue = grams;
                Property(data, "appearance").objectReferenceValue = appearance;
                Property(data, "preservation").objectReferenceValue = null;
            });
        private static FacilityRecipeSO CreateRecipe(string path, string key, WorldItemSO input, int units, WorldItemSO output, double seconds)
            => CreateOnce<FacilityRecipeSO>(path, data =>
            {
                Property(data, "recipeKey").stringValue = key; Property(data, "seconds").doubleValue = seconds;
                SetAmount(Property(data, "inputs"), input, units); SetAmount(Property(data, "outputs"), output, 1);
            });
        private static void CheckItem(string path, string id, int grams)
        {
            var item = AssetDatabase.LoadAssetAtPath<WorldItemSO>(path); if (!item) return;
            using var data = new SerializedObject(item);
            if (item.Id != id || Property(data, "handling").enumValueIndex != (int)WorldItemHandling.Counted ||
                Property(data, "unitMassGrams").intValue != grams || item.Preservation)
                throw new InvalidOperationException("Conflicting authored field item: " + path);
        }
        private static void CheckRecipe(string path, string key, string input, int units, string output)
        {
            var recipe = AssetDatabase.LoadAssetAtPath<FacilityRecipeSO>(path); if (!recipe) return;
            using var data = new SerializedObject(recipe);
            bool Amount(SerializedProperty rows, string id, int count) => rows.arraySize == 1 &&
                rows.GetArrayElementAtIndex(0).FindPropertyRelative("item").objectReferenceValue is WorldItemSO item && item.Id == id &&
                rows.GetArrayElementAtIndex(0).FindPropertyRelative("units").intValue == count;
            if (Property(data, "recipeKey").stringValue != key || !Amount(Property(data, "inputs"), input, units) ||
                !Amount(Property(data, "outputs"), output, 1)) throw new InvalidOperationException("Conflicting authored field recipe: " + path);
        }
        private static void ConfigureFieldWork(WorldItemSO ladder, WorldItemSO rope)
        {
            var ration = Need<WorldItemSO>("Assets/Settings/World/SandboxContent/Ration plate.asset");
            var water = Need<WorldItemSO>("Assets/Settings/World/SandboxContent/Drinking water.asset");
            Edit(Need<WorldContentCatalogSO>(Demo + "DemoCatalog.asset"), data =>
            {
                var tools = Property(data, "fieldAccess");
                void Add(WorldItemSO item, bool descent, int reach, int cost, float seconds)
                {
                    for (int i = 0; i < tools.arraySize; i++)
                        if (tools.GetArrayElementAtIndex(i).FindPropertyRelative("item").objectReferenceValue == item) return;
                    int index = tools.arraySize++;
                    var row = tools.GetArrayElementAtIndex(index);
                    row.FindPropertyRelative("item").objectReferenceValue = item;
                    row.FindPropertyRelative("descend").boolValue = descent;
                    row.FindPropertyRelative("reach").intValue = reach;
                    row.FindPropertyRelative("costPerCell").intValue = cost;
                    row.FindPropertyRelative("setupSeconds").floatValue = seconds;
                }
                Add(ladder, false, 6, 140, 3);
                Add(rope, true, 10, 170, 2);
                Append(Property(data, "fieldProvisions"), ration, water);
            });
            Debug.Log("Field equipment registered in demo catalog and new game loadout.");
        }

        private static void CheckStartingStock(SerializedProperty rows, string id, string path)
        {
            int found = 0;
            for (int i = 0; i < rows.arraySize; i++)
            {
                var row = rows.GetArrayElementAtIndex(i);
                var item = row.FindPropertyRelative("item").objectReferenceValue as WorldItemSO;
                if (!item) throw new InvalidOperationException("Missing starting stock item.");
                if (item.Id != id) continue;
                if (++found > 1 || AssetDatabase.GetAssetPath(item) != path || row.FindPropertyRelative("count").intValue != 1)
                    throw new InvalidOperationException("Preserve conflicting starting equipment stock: " + id);
            }
        }
        private static void AddStartingStock(SerializedProperty rows, WorldItemSO item)
        {
            for (int i = 0; i < rows.arraySize; i++)
                if (rows.GetArrayElementAtIndex(i).FindPropertyRelative("item").objectReferenceValue == item) return;
            var row = rows.GetArrayElementAtIndex(rows.arraySize++);
            row.FindPropertyRelative("item").objectReferenceValue = item; row.FindPropertyRelative("count").intValue = 1;
        }
        private static void SetAmount(SerializedProperty rows, WorldItemSO item, int units)
        {
            rows.arraySize = 1; var row = rows.GetArrayElementAtIndex(0);
            row.FindPropertyRelative("item").objectReferenceValue = item; row.FindPropertyRelative("units").intValue = units;
        }
        private static void Append(SerializedProperty rows, params Object[] values)
        {
            foreach (var value in values)
            {
                bool present = false;
                for (int i = 0; i < rows.arraySize; i++) if (rows.GetArrayElementAtIndex(i).objectReferenceValue == value) { present = true; break; }
                if (!present) rows.GetArrayElementAtIndex(rows.arraySize++).objectReferenceValue = value;
            }
        }
        private static T Need<T>(string path) where T : Object => AssetDatabase.LoadAssetAtPath<T>(path)
            ?? throw new InvalidOperationException("Missing " + typeof(T).Name + ": " + path);
        private static SerializedProperty Property(SerializedObject data, string name) => data.FindProperty(name)
            ?? throw new InvalidOperationException("Missing field " + name + " on " + data.targetObject.name);
        private static T[] Read<T>(SerializedProperty rows) where T : Object
        {
            var result = new T[rows.arraySize];
            for (int i = 0; i < result.Length; i++) result[i] = rows.GetArrayElementAtIndex(i).objectReferenceValue as T
                ?? throw new InvalidOperationException("Missing " + typeof(T).Name + " in " + rows.propertyPath);
            return result;
        }
        private static void CheckPath<T>(string path) where T : Object
        {
            var asset = AssetDatabase.LoadMainAssetAtPath(path);
            if (asset && asset is not T || !asset && (File.Exists(path) || File.Exists(path + ".meta")))
                throw new InvalidOperationException("Conflicting asset path: " + path);
            if (asset && EditorUtility.IsDirty(asset)) throw new InvalidOperationException("Preserve unsaved edits: " + path);
        }
        private static T CreateOnce<T>(string path, Action<SerializedObject> configure) where T : ScriptableObject
        {
            var existing = AssetDatabase.LoadAssetAtPath<T>(path); if (existing) return existing;
            var created = ScriptableObject.CreateInstance<T>();
            try
            {
                using (var data = new SerializedObject(created)) { configure(data); data.ApplyModifiedPropertiesWithoutUndo(); }
                AssetDatabase.CreateAsset(created, path); AssetDatabase.SaveAssetIfDirty(created); return created;
            }
            catch { if (!AssetDatabase.Contains(created)) Object.DestroyImmediate(created); throw; }
        }
        private static void Edit(Object target, Action<SerializedObject> edit)
        { using var data = new SerializedObject(target); edit(data); Save(data); }
        private static void Save(SerializedObject data)
        { if (data.ApplyModifiedPropertiesWithoutUndo()) AssetDatabase.SaveAssetIfDirty(data.targetObject); }
    }
}
