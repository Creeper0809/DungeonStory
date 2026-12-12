using System;
using DungeonStory.World.Authoring;
using DungeonStory.World.Content;
using DungeonStory.World.Presentation;
using DungeonStory.World.ResourceSites;
using UnityEditor;
using UnityEngine;

namespace DungeonStory.World.Editor
{
    public static class NaturalTerrainAuthoring
    {
        public const string Folder = "Assets/Settings/World/Demo/NaturalTerrain";

        [MenuItem("DungeonStory/Demo/Configure Natural Terrain")]
        public static void CreateAssets()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling || EditorApplication.isUpdating)
                throw new InvalidOperationException("Natural terrain authoring requires an idle Editor outside Play mode.");
            if (!AssetDatabase.IsValidFolder(Folder)) AssetDatabase.CreateFolder("Assets/Settings/World/Demo", "NaturalTerrain");
            var water = Require<WorldItemSO>("Assets/Settings/World/SandboxContent/Water.asset");
            var spring = Resource("Spring", "demo-spring", water, true, 5);
            var ore = Resource("Ore site", "demo-ore", Require<WorldItemSO>("Assets/Settings/World/SandboxContent/Ore.asset"), false, 1);
            string profilePath = Folder + "/Local terrain.asset";
            var profile = AssetDatabase.LoadAssetAtPath<LocalTerrainProfileSO>(profilePath);
            if (!profile)
            {
                profile = ScriptableObject.CreateInstance<LocalTerrainProfileSO>();
                using (var edit = new SerializedObject(profile))
                {
                    edit.FindProperty("springDefinition").objectReferenceValue = spring;
                    edit.FindProperty("oreDefinition").objectReferenceValue = ore;
                    edit.FindProperty("lakeLiquid").objectReferenceValue = water;
                    var liquids = edit.FindProperty("liquidTypes"); liquids.arraySize = 1;
                    liquids.GetArrayElementAtIndex(0).objectReferenceValue = Legacy.LegacyNaturalLiquidAuthoring.EnsureWaterDefinition(water);
                    var rules = edit.FindProperty("resourceRules"); rules.arraySize = 2;
                    ResourceRule(rules.GetArrayElementAtIndex(0), "spring", "수원", spring, 3, 2, 3, 2, false, true, 16, 12, 4);
                    ResourceRule(rules.GetArrayElementAtIndex(1), "ore", "광맥", ore, 2, 1, 1, 1, true, false, 12, 10, 3);
                    edit.ApplyModifiedPropertiesWithoutUndo();
                }
                AssetDatabase.CreateAsset(profile, profilePath);
            }
            else
            {
                // Existing serialized profiles predate configurable counts. Only absent fields
                // receive the migration defaults; authored counts, including zero lakes, survive.
                string serialized = System.IO.File.ReadAllText(System.IO.Path.Combine(Application.dataPath, "..", profilePath));
                using var edit = new SerializedObject(profile);
                foreach (var field in new[] { "lakeCount", "oreCount", "springCount", "surfaceLakeCount" })
                    if (!serialized.Contains("\n  " + field + ":")) edit.FindProperty(field).intValue = field == "oreCount" ? 3 : 1;
                edit.ApplyModifiedPropertiesWithoutUndo();
            }
            Legacy.LegacyTerrainResourceAuthoring.Apply(profile);
            profile.Compile();
            SetReference(Require<GridDefinitionSO>("Assets/Settings/World/Demo/DemoGrid.asset"), "terrainGeneration", profile);
            SetReference(Require<DemoScenarioSO>("Assets/Settings/World/Demo/DemoScenario.asset"), "generatedRock",
                Require<WorldHarvestSourceSO>("Assets/Settings/World/Demo/DemoBedrock.asset"));
            var catalog = Require<WorldContentCatalogSO>("Assets/Settings/World/Demo/DemoCatalog.asset");
            var facilities = NaturalTerrainFacilitiesAuthoring.EnsureAssets(Folder,
                Require<WorldItemSO>("Assets/Settings/World/SandboxContent/Water.asset"),
                Require<WorldItemSO>("Assets/Settings/World/SandboxContent/Ore.asset"), ore);
            var depth = DepthChannel();
            using (var edit = new SerializedObject(catalog))
            {
                var channels = edit.FindProperty("channels"); bool found = false;
                for (int i = 0; i < channels.arraySize; i++) found |= channels.GetArrayElementAtIndex(i).objectReferenceValue == depth;
                if (!found) channels.GetArrayElementAtIndex(channels.arraySize++).objectReferenceValue = depth;
                var registered = edit.FindProperty("facilities");
                foreach (var facility in facilities)
                {
                    bool has = false;
                    for (int i = 0; i < registered.arraySize; i++) has |= registered.GetArrayElementAtIndex(i).objectReferenceValue == facility;
                    if (!has) registered.GetArrayElementAtIndex(registered.arraySize++).objectReferenceValue = facility;
                }
                edit.ApplyModifiedPropertiesWithoutUndo();
            }
            ImmersionContentAuthoring.ConfigureImmersion(catalog, depth, Folder);
            AssetDatabase.SaveAssets();
        }

        private static void ResourceRule(SerializedProperty row, string key, string label, ResourceSiteDefinitionSO definition,
            int frequency, int minimumY, int clearance, int edge, bool excludeStart, bool preferFloor, int patchWidth, int patchHeight, int spacing)
        {
            row.FindPropertyRelative("key").stringValue = key; row.FindPropertyRelative("label").stringValue = label;
            row.FindPropertyRelative("definition").objectReferenceValue = definition; row.FindPropertyRelative("frequency").enumValueIndex = frequency;
            row.FindPropertyRelative("minimumY").intValue = minimumY; row.FindPropertyRelative("surfaceClearance").intValue = clearance;
            row.FindPropertyRelative("edgeMargin").intValue = edge; row.FindPropertyRelative("excludeStartColumns").boolValue = excludeStart;
            row.FindPropertyRelative("preferExposedCaveFloor").boolValue = preferFloor; row.FindPropertyRelative("patchWidth").intValue = patchWidth;
            row.FindPropertyRelative("patchHeight").intValue = patchHeight; row.FindPropertyRelative("minimumSpacing").intValue = spacing;
        }

        private static EnvironmentChannelSO DepthChannel()
        {
            string path = Folder + "/Water depth.asset";
            var channel = AssetDatabase.LoadAssetAtPath<EnvironmentChannelSO>(path);
            if (channel) return channel;
            channel = ScriptableObject.CreateInstance<EnvironmentChannelSO>();
            using (var edit = new SerializedObject(channel))
            {
                edit.FindProperty("id").stringValue = DungeonStory.World.Liquids.LiquidSimulation.DepthChannel;
                edit.FindProperty("displayName").stringValue = "수심";
                edit.ApplyModifiedPropertiesWithoutUndo();
            }
            AssetDatabase.CreateAsset(channel, path);
            return channel;
        }

        private static ResourceSiteDefinitionSO Resource(string name, string id, WorldItemSO item, bool liquid, float rate)
        {
            string path = Folder + "/" + name + ".asset";
            var definition = AssetDatabase.LoadAssetAtPath<ResourceSiteDefinitionSO>(path);
            if (definition) { definition.Compile(); return definition; }
            definition = ScriptableObject.CreateInstance<ResourceSiteDefinitionSO>();
            using (var edit = new SerializedObject(definition))
            {
                edit.FindProperty("id").stringValue = id;
                edit.FindProperty("resource").objectReferenceValue = item;
                edit.FindProperty("emitsLiquid").boolValue = liquid;
                edit.FindProperty("unitsPerSecond").floatValue = rate;
                edit.FindProperty("maximumDepth").floatValue = 1;
                edit.ApplyModifiedPropertiesWithoutUndo();
            }
            AssetDatabase.CreateAsset(definition, path);
            return definition;
        }

        private static void SetReference(UnityEngine.Object target, string field, UnityEngine.Object value)
        {
            using var edit = new SerializedObject(target);
            var property = edit.FindProperty(field) ?? throw new InvalidOperationException("Missing authoring field: " + field);
            if (property.objectReferenceValue && property.objectReferenceValue != value)
                throw new InvalidOperationException("Preserving an existing different reference on " + target.name + "." + field);
            if (property.objectReferenceValue == value) return;
            Undo.RecordObject(target, "Configure natural terrain");
            property.objectReferenceValue = value;
            edit.ApplyModifiedProperties();
            EditorUtility.SetDirty(target);
        }

        private static T Require<T>(string path) where T : UnityEngine.Object =>
            AssetDatabase.LoadAssetAtPath<T>(path) ?? throw new InvalidOperationException("Missing natural terrain input: " + path);
    }
}
