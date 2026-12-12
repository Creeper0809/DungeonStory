using System;
using System.Collections.Generic;
using System.IO;
using DungeonStory.World.Content;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DungeonStory.World.Editor.Legacy
{
    public static class LegacyWorldSiteAuthoring
    {
        private const string Root = "Assets/Settings/World/";
        private static readonly (string path, string guid, string id, bool fort)[] sites =
        {
            ("SandboxContent/East watch fortress.asset", "f475ed3b359c44d6996f3fce76aca81d", "fort:east-watch", true),
            ("SandboxContent/WorldMap/Human capital.asset", "09accf1ba597bcf43a200403cdc0ec37", "fort:human-capital", true),
            ("SandboxContent/Campaign/Supply fortress.asset", "07ebe6126d458f84ca6ad9669bfd02a0", "fort:campaign-supply", true),
            ("SandboxContent/NeighborPatrons/Moon cavern settlement.asset", "45d2fb9a1bb5868458e1b3f5ff1d8e6d", "settlement:moon-cavern", false),
            ("SandboxContent/NeighborPatrons/Ember burrow settlement.asset", "5ccca9fe1d3fceb4ab69864cb3acc547", "settlement:ember-burrow", false)
        };
        private static readonly (string path, string guid)[] maps =
        {
            ("Demo/DemoWorldMap.asset", "8cc053181e6aa144ab724e411e119d5a"),
            ("SandboxContent/WorldMap/World map generation.asset", "e93288725e663b748baa1969a75929a1")
        };

        [MenuItem("DungeonStory/World/Legacy/Migrate World Sites")]
        public static void Migrate() => Debug.Log("Legacy world sites updated: " + string.Join(", ", Apply()));

        public static string[] Apply()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Leave Play mode before world site migration.");
            var assets = new Object[sites.Length];
            var caps = new List<(Object target, string field, bool value)>();
            var mapPlans = new List<(WorldMapGenerationSO map, bool append, bool clear)>();
            for (int i = 0; i < sites.Length; i++)
            {
                var expected = sites[i];
                var asset = RequireAsset(Root + expected.path, expected.guid);
                if (expected.fort ? asset is not FortressSiteSO : asset is not WorldSettlementSO)
                    throw new InvalidOperationException("Original site type changed: " + expected.path);
                assets[i] = asset;
                using var data = new SerializedObject(asset);
                if (Field(data, "id").stringValue != expected.id)
                    throw new InvalidOperationException("Original site ID changed: " + expected.path);
                string raw = File.ReadAllText(Path.Combine(Application.dataPath, "..", Root + expected.path));
                foreach (string field in new[] { "attackTarget", "allowsCaravanOrigin", "allowsPatronHome" })
                {
                    _ = Field(data, field);
                    if (!raw.Contains("\n  " + field + ":")) caps.Add((asset, field, field == "allowsPatronHome" ? !expected.fort : expected.fort));
                }
            }
            foreach (var expected in maps)
            {
                var map = RequireAsset(Root + expected.path, expected.guid) as WorldMapGenerationSO;
                if (!map) throw new InvalidOperationException("Original world map type changed: " + expected.path);
                using var data = new SerializedObject(map);
                var placements = Field(data, "placements");
                var legacy = Field(data, "settlementPlacements");
                if (placements.arraySize != 3 && placements.arraySize != 5)
                    throw new InvalidOperationException("Original map has an unexpected placement list; migrate explicitly: " + expected.path);
                var ids = new Dictionary<string, Object>(StringComparer.Ordinal);
                for (int i = 0; i < placements.arraySize; i++)
                {
                    var row = placements.GetArrayElementAtIndex(i);
                    var site = row.FindPropertyRelative("site").objectReferenceValue;
                    if (!site) throw new InvalidOperationException("Missing mapped site: " + expected.path + "[" + i + "]");
                    using var siteData = new SerializedObject(site);
                    string id = Field(siteData, "id").stringValue;
                    if (!ids.TryAdd(id, site)) throw new InvalidOperationException("Duplicate mapped site ID: " + id);
                    int minimum = i == 1 ? 4 : 2, maximum = i == 1 ? 6 : i >= 3 ? 5 : 4;
                    if (site != assets[i] || id != sites[i].id || row.FindPropertyRelative("minDistance").intValue != minimum ||
                        row.FindPropertyRelative("maxDistance").intValue != maximum || row.FindPropertyRelative("primaryObjective").boolValue != (i == 1))
                        throw new InvalidOperationException("Original mapped site reference, ID or placement was edited: " + expected.path + "[" + i + "]");
                }
                if (legacy.arraySize != 0 && legacy.arraySize != 2)
                    throw new InvalidOperationException("Original map has an unexpected legacy settlement list: " + expected.path);
                for (int i = 0; i < legacy.arraySize; i++)
                {
                    var row = legacy.GetArrayElementAtIndex(i);
                    if (row.FindPropertyRelative("settlement").objectReferenceValue != assets[i + 3] ||
                        row.FindPropertyRelative("minDistance").intValue != 2 || row.FindPropertyRelative("maxDistance").intValue != 5)
                        throw new InvalidOperationException("Legacy settlement reference or placement was edited: " + expected.path + "[" + i + "]");
                }
                if (placements.arraySize == 3 && legacy.arraySize == 0)
                    throw new InvalidOperationException("Legacy settlements are absent; preserve this authored map or migrate explicitly: " + expected.path);
                mapPlans.Add((map, placements.arraySize == 3, legacy.arraySize != 0));
            }
            // All identities, serialized field presence and placement conflicts are checked before writing.
            var changed = new HashSet<Object>();
            foreach (var cap in caps)
            {
                using var data = new SerializedObject(cap.target);
                Field(data, cap.field).boolValue = cap.value;
                data.ApplyModifiedPropertiesWithoutUndo();
                changed.Add(cap.target); // An absent serialized false field also needs to be persisted.
            }
            foreach (var plan in mapPlans)
            {
                if (!plan.append && !plan.clear) continue;
                using var data = new SerializedObject(plan.map);
                if (plan.append)
                {
                    var placements = Field(data, "placements"); placements.arraySize = 5;
                    for (int i = 3; i < 5; i++)
                    {
                        var row = placements.GetArrayElementAtIndex(i);
                        row.FindPropertyRelative("site").objectReferenceValue = assets[i];
                        row.FindPropertyRelative("minDistance").intValue = 2;
                        row.FindPropertyRelative("maxDistance").intValue = 5;
                        row.FindPropertyRelative("primaryObjective").boolValue = false;
                    }
                }
                if (plan.clear) Field(data, "settlementPlacements").arraySize = 0;
                if (data.ApplyModifiedPropertiesWithoutUndo()) changed.Add(plan.map);
            }
            var paths = new List<string>();
            foreach (var target in changed)
            {
                EditorUtility.SetDirty(target); AssetDatabase.SaveAssetIfDirty(target);
                paths.Add(AssetDatabase.GetAssetPath(target));
            }
            paths.Sort(StringComparer.Ordinal);
            return paths.ToArray();
        }
        private static Object RequireAsset(string path, string guid)
        {
            var asset = AssetDatabase.LoadMainAssetAtPath(path);
            if (!asset || AssetDatabase.AssetPathToGUID(path) != guid)
                throw new InvalidOperationException("Original world site asset identity changed: " + path);
            return asset;
        }
        private static SerializedProperty Field(SerializedObject data, string field) => data.FindProperty(field)
            ?? throw new InvalidOperationException("Missing world site migration field: " + data.targetObject.name + "." + field);
    }
}
