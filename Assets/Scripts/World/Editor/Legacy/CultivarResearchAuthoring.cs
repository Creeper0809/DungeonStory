using System;
using DungeonStory.World.Content;
using DungeonStory.World.Trade;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DungeonStory.World.Editor
{
    public static class CultivarResearchAuthoring
    {
        private const string Root = "Assets/Settings/World/SandboxContent/";
        [MenuItem("DungeonStory/World/Author Cultivar Research")]
        public static void Apply()
        {
            var sample = Load<WorldItemSO>("Cultivation/Mushroom spores");
            Edit(sample, s => s.FindProperty("displayName").stringValue = "동굴버섯 표본");
            var grain = Load<CropDefinitionSO>("Cultivation/Sun grain crop");
            Edit(grain, s =>
            {
                s.FindProperty("seeds").arraySize = 0;
                s.FindProperty("requiredResearch").objectReferenceValue = null;
                var harvest = s.FindProperty("harvest");
                for (int i = harvest.arraySize - 1; i >= 0; i--)
                    if ((harvest.GetArrayElementAtIndex(i).FindPropertyRelative("item").objectReferenceValue as WorldItemSO)?.Id == "seed:grain")
                        harvest.DeleteArrayElementAtIndex(i);
            });
            const string path = Root + "Cultivation/Cave mushroom research.asset";
            var project = AssetDatabase.LoadAssetAtPath<ResearchProjectSO>(path);
            if (!project)
            {
                project = ScriptableObject.CreateInstance<ResearchProjectSO>();
                AssetDatabase.CreateAsset(project, path);
                Edit(project, s =>
                {
                    s.FindProperty("id").stringValue = "cultivar:cave-mushroom";
                    s.FindProperty("label").stringValue = "동굴버섯 재배";
                    s.FindProperty("requiredWork").doubleValue = 60;
                    var samples = s.FindProperty("samples"); samples.arraySize = 1;
                    var row = samples.GetArrayElementAtIndex(0);
                    row.FindPropertyRelative("item").objectReferenceValue = sample;
                    row.FindPropertyRelative("units").intValue = 1;
                });
            }
            Edit(Load<CropDefinitionSO>("Cultivation/Cave mushroom crop"), s =>
            {
                s.FindProperty("seeds").arraySize = 0;
                s.FindProperty("requiredResearch").objectReferenceValue = project;
            });
            foreach (string catalogPath in new[] { Root + "WorldCatalog.asset", "Assets/Settings/World/Demo/DemoCatalog.asset" })
            {
                var catalog = AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>(catalogPath);
                if (!catalog) throw new InvalidOperationException("Missing catalog " + catalogPath);
                using var c = new SerializedObject(catalog);
                var research = c.FindProperty("research").objectReferenceValue;
                if (!research) throw new InvalidOperationException("Missing research catalog " + catalogPath);
                Edit(research, s => Add(s.FindProperty("projects"), project));
                var traders = c.FindProperty("caravans");
                if (traders.arraySize == 0) throw new InvalidOperationException("No cultivar supplier in " + catalogPath);
                // This authoring choice chooses one supplier; runtime accepts any merchant carrying this item.
                Edit(traders.GetArrayElementAtIndex(0).objectReferenceValue, s =>
                {
                    var offers = s.FindProperty("offers");
                    for (int i = 0; i < offers.arraySize; i++)
                    {
                        var row = offers.GetArrayElementAtIndex(i);
                        if (row.FindPropertyRelative("item").objectReferenceValue == sample &&
                            row.FindPropertyRelative("direction").enumValueIndex == (int)TradeDirection.Buy) return;
                    }
                    var offer = offers.GetArrayElementAtIndex(offers.arraySize++);
                    offer.FindPropertyRelative("item").objectReferenceValue = sample;
                    offer.FindPropertyRelative("direction").enumValueIndex = (int)TradeDirection.Buy;
                    offer.FindPropertyRelative("units").intValue = 2;
                    offer.FindPropertyRelative("unitPrice").intValue = 20;
                });
            }
            AssetDatabase.SaveAssets();
            Debug.Log("CULTIVAR_CONTENT=PASS basic grain seedless; traded mushroom sample -> research -> permanent cultivation.");
        }
        private static T Load<T>(string name) where T : Object => AssetDatabase.LoadAssetAtPath<T>(Root + name + ".asset")
            ?? throw new InvalidOperationException("Missing cultivar content " + name);
        private static void Edit(Object value, Action<SerializedObject> apply)
        { using var s = new SerializedObject(value); apply(s); s.ApplyModifiedPropertiesWithoutUndo(); EditorUtility.SetDirty(value); }
        private static void Add(SerializedProperty list, Object value)
        {
            for (int i = 0; i < list.arraySize; i++) if (list.GetArrayElementAtIndex(i).objectReferenceValue == value) return;
            list.GetArrayElementAtIndex(list.arraySize++).objectReferenceValue = value;
        }
    }
}
