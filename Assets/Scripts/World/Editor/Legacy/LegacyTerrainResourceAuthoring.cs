using System;
using DungeonStory.World.Authoring;
using DungeonStory.World.Content;
using DungeonStory.World.ResourceSites;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DungeonStory.World.Editor.Legacy
{
    public static class LegacyTerrainResourceAuthoring
    {
        private const string ProfilePath = "Assets/Settings/World/Demo/NaturalTerrain/Local terrain.asset";

        [MenuItem("DungeonStory/World/Legacy/Migrate Terrain Resources")]
        public static void Migrate()
        {
            var profile = AssetDatabase.LoadAssetAtPath<LocalTerrainProfileSO>(ProfilePath);
            if (!profile) throw new InvalidOperationException("Missing terrain migration profile: " + ProfilePath);
            Debug.Log("Legacy terrain resources updated: " + string.Join(", ", Apply(profile)));
        }

        public static string[] Apply(LocalTerrainProfileSO profile)
        {
            if (!profile || EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Terrain migration requires a profile asset and Edit mode.");
            string path = AssetDatabase.GetAssetPath(profile);
            if (string.IsNullOrEmpty(path)) throw new InvalidOperationException("Terrain migration requires a persistent profile.");
            string serialized = System.IO.File.ReadAllText(System.IO.Path.Combine(Application.dataPath, "..", path));
            bool hasRulesField = serialized.Contains("\n  resourceRules:");
            bool hasLiquidField = serialized.Contains("\n  lakeLiquid:");
            bool addRules, addLiquid;
            ResourceSiteDefinitionSO spring = null, ore = null;
            WorldItemSO liquid = null;
            int springFrequency = 0, oreFrequency = 0;
            using (var data = new SerializedObject(profile))
            {
                addRules = !hasRulesField && Field(data, "resourceRules").arraySize == 0;
                var authoredLiquid = Field(data, "lakeLiquid").objectReferenceValue;
                addLiquid = !hasLiquidField && !authoredLiquid;
                if (hasLiquidField && !authoredLiquid)
                    throw new InvalidOperationException("Assign the authored lake liquid explicitly: " + profile.name);
                if (addRules || addLiquid)
                {
                    spring = Field(data, "springDefinition").objectReferenceValue as ResourceSiteDefinitionSO;
                    if (!spring) throw new InvalidOperationException("Missing legacy spring definition: " + profile.name);
                    var definition = spring.Compile();
                    if (!definition.EmitsLiquid && !definition.PumpOnlyLiquid)
                        throw new InvalidOperationException("Legacy spring must provide liquid: " + spring.name);
                }
                if (addLiquid)
                {
                    using var source = new SerializedObject(spring);
                    liquid = Field(source, "resource").objectReferenceValue as WorldItemSO;
                    if (!liquid) throw new InvalidOperationException("Missing typed spring resource: " + spring.name);
                }
                if (addRules)
                {
                    ore = Field(data, "oreDefinition").objectReferenceValue as ResourceSiteDefinitionSO;
                    if (!ore) throw new InvalidOperationException("Missing legacy ore definition: " + profile.name);
                    var definition = ore.Compile();
                    if (definition.EmitsLiquid || definition.PumpOnlyLiquid)
                        throw new InvalidOperationException("Legacy ore must provide a solid resource: " + ore.name);
                    springFrequency = Field(data, "waterSourceFrequency").enumValueIndex;
                    oreFrequency = Field(data, "oreFrequency").enumValueIndex;
                    if ((uint)springFrequency > 3 || (uint)oreFrequency > 3)
                        throw new InvalidOperationException("Invalid legacy resource generation frequency: " + profile.name);
                }
            }
            // Compile the complete candidate before changing any persistent asset.
            var candidate = Object.Instantiate(profile);
            try
            {
                using (var data = new SerializedObject(candidate))
                {
                    Configure(data, addRules, addLiquid, spring, ore, liquid, springFrequency, oreFrequency);
                    data.ApplyModifiedPropertiesWithoutUndo();
                }
                candidate.Compile();
            }
            finally { Object.DestroyImmediate(candidate); }
            if (!addRules && !addLiquid) return Array.Empty<string>();
            using (var data = new SerializedObject(profile))
            {
                Configure(data, addRules, addLiquid, spring, ore, liquid, springFrequency, oreFrequency);
                if (!data.ApplyModifiedPropertiesWithoutUndo()) return Array.Empty<string>();
            }
            EditorUtility.SetDirty(profile);
            AssetDatabase.SaveAssetIfDirty(profile);
            return new[] { path };
        }

        private static void Configure(SerializedObject data, bool rules, bool lake,
            ResourceSiteDefinitionSO spring, ResourceSiteDefinitionSO ore, WorldItemSO liquid,
            int springFrequency, int oreFrequency)
        {
            if (lake) Field(data, "lakeLiquid").objectReferenceValue = liquid;
            if (!rules) return;
            var list = Field(data, "resourceRules");
            list.arraySize = 2;
            Rule(list.GetArrayElementAtIndex(0), "spring", "수원", spring, springFrequency, 2, 3, 2, false, true, 16, 12, 4);
            Rule(list.GetArrayElementAtIndex(1), "ore", "광맥", ore, oreFrequency, 1, 1, 1, true, false, 12, 10, 3);
        }
        private static void Rule(SerializedProperty row, string key, string label,
            ResourceSiteDefinitionSO definition, int frequency, int minimumY, int clearance, int edge,
            bool excludeStart, bool preferCave, int patchWidth, int patchHeight, int spacing)
        {
            row.FindPropertyRelative("key").stringValue = key;
            row.FindPropertyRelative("label").stringValue = label;
            row.FindPropertyRelative("definition").objectReferenceValue = definition;
            row.FindPropertyRelative("frequency").enumValueIndex = frequency;
            row.FindPropertyRelative("minimumY").intValue = minimumY;
            row.FindPropertyRelative("surfaceClearance").intValue = clearance;
            row.FindPropertyRelative("edgeMargin").intValue = edge;
            row.FindPropertyRelative("excludeStartColumns").boolValue = excludeStart;
            row.FindPropertyRelative("preferExposedCaveFloor").boolValue = preferCave;
            row.FindPropertyRelative("patchWidth").intValue = patchWidth;
            row.FindPropertyRelative("patchHeight").intValue = patchHeight;
            row.FindPropertyRelative("minimumSpacing").intValue = spacing;
        }
        private static SerializedProperty Field(SerializedObject data, string field) => data.FindProperty(field)
            ?? throw new InvalidOperationException("Missing terrain migration field: " + data.targetObject.name + "." + field);
    }
}
