using System;
using System.Collections.Generic;
using DungeonStory.World.Content;
using DungeonStory.World.Research;
using UnityEditor;
using UnityEngine;

namespace DungeonStory.World.Editor.Legacy
{
    public static class LegacyResearchMaterialAuthoring
    {
        [MenuItem("DungeonStory/World/Legacy/Migrate Research Materials")]
        public static void Migrate() => Debug.Log("Research materials updated: " + string.Join(", ", Apply()));

        public static string[] Apply()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling || EditorApplication.isUpdating)
                throw new InvalidOperationException("Research migration requires an idle Editor.");
            var plans = new Dictionary<ResearchProjectSO, (WorldItemSO item, int units)>();
            foreach (var source in new[]
            {
                (path: "Assets/Settings/World/Demo/DemoCatalog.asset", guid: "290e54813741ac142a86ce74a16259fa"),
                (path: "Assets/Settings/World/SandboxContent/WorldCatalog.asset", guid: "f9de6b6d6e9ab8842b5e2c2261a9869a")
            })
            {
                var catalog = AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>(source.path);
                if (!catalog || AssetDatabase.AssetPathToGUID(source.path) != source.guid)
                    throw new InvalidOperationException("Original research catalog changed: " + source.path);
                using var data = new SerializedObject(catalog);
                var registered = new Dictionary<string, WorldItemSO>(StringComparer.Ordinal);
                var items = Field(data, "items");
                for (int i = 0; i < items.arraySize; i++)
                {
                    var item = items.GetArrayElementAtIndex(i).objectReferenceValue as WorldItemSO;
                    if (!item || !registered.TryAdd(item.Id, item)) throw new InvalidOperationException("Invalid catalog item identity: " + catalog.name);
                }
                void Validate(WorldItemSO item, int units)
                {
                    if (!item || !registered.TryGetValue(item.Id, out var actual) || actual != item)
                        throw new InvalidOperationException("Unregistered research sample in " + catalog.name);
                    _ = new ResearchMaterialRequirement(item.Id, item.DisplayName, units);
                }
                var research = Field(data, "research").objectReferenceValue as ResearchCatalogSO;
                if (!research) throw new InvalidOperationException("Missing research catalog: " + catalog.name);
                using var researchData = new SerializedObject(research);
                var projects = Field(researchData, "projects");
                var ids = new HashSet<string>(StringComparer.Ordinal);
                for (int i = 0; i < projects.arraySize; i++)
                {
                    var project = projects.GetArrayElementAtIndex(i).objectReferenceValue as ResearchProjectSO;
                    if (!project || !ids.Add(project.Id)) throw new InvalidOperationException("Missing or duplicate research project: " + research.name);
                    using var edit = new SerializedObject(project);
                    var samples = Field(edit, "samples");
                    var sampleIds = new HashSet<string>(StringComparer.Ordinal);
                    for (int j = 0; j < samples.arraySize; j++)
                    {
                        var row = samples.GetArrayElementAtIndex(j);
                        var item = row.FindPropertyRelative("item").objectReferenceValue as WorldItemSO;
                        Validate(item, row.FindPropertyRelative("units").intValue);
                        if (!sampleIds.Add(item.Id)) throw new InvalidOperationException("Duplicate research sample: " + project.name);
                    }
                    var legacy = Field(edit, "sample").objectReferenceValue as WorldItemSO;
                    if (!legacy) continue;
                    int units = Field(edit, "sampleCount").intValue;
                    Validate(legacy, units);
                    if (samples.arraySize != 0 && (samples.arraySize != 1 ||
                        samples.GetArrayElementAtIndex(0).FindPropertyRelative("item").objectReferenceValue != legacy ||
                        samples.GetArrayElementAtIndex(0).FindPropertyRelative("units").intValue != units))
                        throw new InvalidOperationException("Authored research samples conflict with legacy input: " + project.name);
                    if (plans.TryGetValue(project, out var prior) && (prior.item != legacy || prior.units != units))
                        throw new InvalidOperationException("Shared research migration conflict: " + project.name);
                    plans[project] = (legacy, units);
                }
            }
            var changed = new SortedSet<string>(StringComparer.Ordinal);
            foreach (var plan in plans)
            {
                using var edit = new SerializedObject(plan.Key);
                var samples = Field(edit, "samples"); samples.arraySize = 1;
                var row = samples.GetArrayElementAtIndex(0);
                row.FindPropertyRelative("item").objectReferenceValue = plan.Value.item;
                row.FindPropertyRelative("units").intValue = plan.Value.units;
                Field(edit, "sample").objectReferenceValue = null;
                Field(edit, "sampleCount").intValue = 0;
                if (!edit.ApplyModifiedPropertiesWithoutUndo()) continue;
                EditorUtility.SetDirty(plan.Key);
                AssetDatabase.SaveAssetIfDirty(plan.Key);
                changed.Add(AssetDatabase.GetAssetPath(plan.Key));
            }
            var result = new string[changed.Count]; changed.CopyTo(result); return result;
        }
        private static SerializedProperty Field(SerializedObject data, string name) => data.FindProperty(name)
            ?? throw new InvalidOperationException("Missing research authoring field: " + data.targetObject.name + "/" + name);
    }
}
