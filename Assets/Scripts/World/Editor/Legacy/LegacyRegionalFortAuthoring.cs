using System;
using System.Collections.Generic;
using DungeonStory.World.Content;
using UnityEditor;
using UnityEngine;

namespace DungeonStory.World.Editor.Legacy
{
    public static class LegacyRegionalFortAuthoring
    {
        private static readonly string[] catalogs =
        {
            "Assets/Settings/World/Demo/DemoCatalog.asset",
            "Assets/Settings/World/SandboxContent/WorldCatalog.asset"
        };

        [MenuItem("DungeonStory/World/Legacy/Migrate Regional Fortress Lists")]
        public static void Migrate() => Debug.Log("Regional fortress lists updated: " + string.Join(", ", Apply()));

        public static string[] Apply()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Leave Play mode before regional fortress migration.");
            var pending = new List<WorldContentCatalogSO>();
            foreach (string path in catalogs)
            {
                var catalog = AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>(path);
                if (!catalog) throw new InvalidOperationException("Missing regional fortress catalog: " + path);
                using var data = new SerializedObject(catalog);
                var legacy = Field(data, "expeditionForts");
                if (legacy.arraySize == 0) continue;
                var map = Field(data, "worldMapGeneration").objectReferenceValue as WorldMapGenerationSO;
                if (!map) throw new InvalidOperationException("Legacy fortress list requires its authored world map: " + path);
                var registered = new Dictionary<string, FortressSiteSO>(StringComparer.Ordinal);
                using (var settings = new SerializedObject(map))
                {
                    var placements = Field(settings, "placements");
                    for (int i = 0; i < placements.arraySize; i++)
                    {
                        var site = placements.GetArrayElementAtIndex(i).FindPropertyRelative("site").objectReferenceValue as FortressSiteSO;
                        if (!site) throw new InvalidOperationException("Missing fortress placement: " + map.name + "[" + i + "]");
                        string id = site.Id;
                        if (!registered.TryAdd(id, site))
                            throw new InvalidOperationException("Duplicate or conflicting mapped fortress ID: " + id + " on " + map.name);
                    }
                }
                for (int i = 0; i < legacy.arraySize; i++)
                {
                    var site = legacy.GetArrayElementAtIndex(i).objectReferenceValue as FortressSiteSO;
                    if (!site) throw new InvalidOperationException("Missing legacy fortress: " + path + "[" + i + "]");
                    if (!registered.TryGetValue(site.Id, out var mapped) || mapped != site)
                        throw new InvalidOperationException("Legacy fortress must already be placed by the same SO and ID: " + site.name + " in " + map.name);
                }
                pending.Add(catalog);
            }
            var changed = new List<string>();
            foreach (var catalog in pending)
            {
                using var data = new SerializedObject(catalog);
                Field(data, "expeditionForts").arraySize = 0;
                if (!data.ApplyModifiedPropertiesWithoutUndo()) continue;
                EditorUtility.SetDirty(catalog);
                AssetDatabase.SaveAssetIfDirty(catalog);
                changed.Add(AssetDatabase.GetAssetPath(catalog));
            }
            return changed.ToArray();
        }
        private static SerializedProperty Field(SerializedObject data, string field) => data.FindProperty(field)
            ?? throw new InvalidOperationException("Missing regional fortress migration field: " + data.targetObject.name + "." + field);
    }
}
