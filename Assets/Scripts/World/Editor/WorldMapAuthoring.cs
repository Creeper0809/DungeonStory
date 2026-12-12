using System;
using System.IO;
using DungeonStory.World.Content;
using UnityEditor;
using UnityEngine;

namespace DungeonStory.World.Editor
{
    public static class WorldMapAuthoring
    {
        private const string Content = "Assets/Settings/World/SandboxContent/";
        private const string Folder = Content + "WorldMap";

        public static void ConfigureForBatch()
        {
            string output = System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_REMEDIATION_OUTPUT");
            if (!Application.isBatchMode || string.IsNullOrWhiteSpace(output))
                throw new InvalidOperationException("An isolated batch with an explicit QA output directory is required.");
            string evidence = Path.GetFullPath(output);
            string qaRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "../Artifacts/QA")) + Path.DirectorySeparatorChar;
            if (!evidence.StartsWith(qaRoot, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("World map authoring evidence must be under Artifacts/QA.");
            var catalog = Require<WorldContentCatalogSO>(Content + "WorldCatalog.asset");
            var east = Require<FortressSiteSO>(Content + "East watch fortress.asset");
            if (!AssetDatabase.IsValidFolder(Folder)) AssetDatabase.CreateFolder(Content.TrimEnd('/'), "WorldMap");
            var terrains = new[] {
                Terrain("Plains", "terrain:plains", "평원", 50, 1, true, new Color32(108, 139, 78, 255)),
                Terrain("Forest", "terrain:forest", "숲", 25, 1.6f, true, new Color32(50, 94, 64, 255)),
                Terrain("Hills", "terrain:hills", "구릉", 17, 2, true, new Color32(148, 127, 87, 255)),
                Terrain("Mountains", "terrain:mountains", "산맥", 8, 3, false, new Color32(106, 112, 119, 255))
            };
            string capitalPath = Folder + "/Human capital.asset";
            var capital = AssetDatabase.LoadAssetAtPath<FortressSiteSO>(capitalPath);
            if (!capital)
            {
                // Starter content deliberately shares the authored East watch layout.
                if (!AssetDatabase.CopyAsset(AssetDatabase.GetAssetPath(east), capitalPath))
                    throw new InvalidOperationException("Could not copy the starter fortress layout for the human capital.");
                capital = Require<FortressSiteSO>(capitalPath);
                using var initial = new SerializedObject(capital);
                initial.FindProperty("attackTarget").boolValue = true;
                initial.FindProperty("allowsCaravanOrigin").boolValue = true;
                initial.FindProperty("allowsPatronHome").boolValue = false;
                initial.ApplyModifiedPropertiesWithoutUndo();
            }
            using (var data = new SerializedObject(capital))
            {
                data.FindProperty("id").stringValue = "fort:human-capital";
                data.FindProperty("label").stringValue = "인간 주성";
                data.ApplyModifiedPropertiesWithoutUndo();
            }
            var generation = LoadOrCreate<WorldMapGenerationSO>(Folder + "/World map generation.asset");
            using (var data = new SerializedObject(generation))
            {
                data.FindProperty("radius").intValue = 8;
                data.FindProperty("goalRadius").intValue = 6;
                data.FindProperty("secondsPerStep").floatValue = 6;
                var list = data.FindProperty("terrains");
                list.arraySize = terrains.Length;
                for (int i = 0; i < terrains.Length; i++) list.GetArrayElementAtIndex(i).objectReferenceValue = terrains[i];
                data.FindProperty("connectionTerrain").objectReferenceValue = terrains[0];
                var placements = data.FindProperty("placements");
                placements.arraySize = 2;
                SetPlacement(placements.GetArrayElementAtIndex(0), east, 2, 4, false);
                SetPlacement(placements.GetArrayElementAtIndex(1), capital, 4, 6, true);
                data.ApplyModifiedPropertiesWithoutUndo();
            }
            using (var data = new SerializedObject(catalog))
            {
                var property = data.FindProperty("worldMapGeneration") ??
                    throw new InvalidOperationException("Catalog worldMapGeneration field is required.");
                property.objectReferenceValue = generation;
                data.ApplyModifiedPropertiesWithoutUndo();
            }
            InformationAuthoring.Configure(catalog);
            AssetDatabase.SaveAssets();
            EditorApplication.ExecuteMenuItem("DungeonStory/Content/Append New Published Identities");
            Directory.CreateDirectory(evidence);
            File.WriteAllText(Path.Combine(evidence, "world-map-authoring.txt"),
                "WORLD_MAP_AUTHORING=PASS\nGeneration=" + AssetDatabase.GetAssetPath(generation) +
                "\nTerrains=4\nEastWatchDistance=2..4\nCapitalDistance=4..6\nCapitalPrimaryObjective=true\n" +
                "CapitalLayout=East watch starter copy\nLegacyExpeditionForts=unchanged\n");
            Debug.Log("WORLD_MAP_AUTHORING=PASS " + evidence);
        }

        private static HexTerrainSO Terrain(string fileName, string id, string label, int weight,
            float moveCost, bool passable, Color tint)
        {
            var terrain = LoadOrCreate<HexTerrainSO>(Folder + "/" + fileName + ".asset");
            using var data = new SerializedObject(terrain);
            data.FindProperty("id").stringValue = id;
            data.FindProperty("label").stringValue = label;
            data.FindProperty("weight").intValue = weight;
            data.FindProperty("moveCost").floatValue = moveCost;
            data.FindProperty("passable").boolValue = passable;
            data.FindProperty("tint").colorValue = tint;
            data.ApplyModifiedPropertiesWithoutUndo();
            return terrain;
        }

        private static void SetPlacement(SerializedProperty row, FortressSiteSO site, int min, int max, bool primary)
        {
            row.FindPropertyRelative("site").objectReferenceValue = site;
            row.FindPropertyRelative("minDistance").intValue = min;
            row.FindPropertyRelative("maxDistance").intValue = max;
            row.FindPropertyRelative("primaryObjective").boolValue = primary;
        }

        private static T LoadOrCreate<T>(string path) where T : ScriptableObject
        {
            var asset = AssetDatabase.LoadAssetAtPath<T>(path);
            if (asset) return asset;
            if (!string.IsNullOrEmpty(AssetDatabase.AssetPathToGUID(path)))
                throw new InvalidOperationException("Unexpected asset type at " + path);
            asset = ScriptableObject.CreateInstance<T>();
            AssetDatabase.CreateAsset(asset, path);
            return asset;
        }

        private static T Require<T>(string path) where T : UnityEngine.Object =>
            AssetDatabase.LoadAssetAtPath<T>(path) ?? throw new InvalidOperationException("Missing asset: " + path);
    }
}
