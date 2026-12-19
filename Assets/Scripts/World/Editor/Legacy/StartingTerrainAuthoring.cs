using System;
using DungeonStory.World.TerrainGeneration;
using UnityEditor;
using UnityEngine;

namespace DungeonStory.World.Editor
{
    public static class StartingTerrainAuthoring
    {
        public static void Install()
        {
            if (!Application.isBatchMode || EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Install starting terrain in an isolated edit batch.");
            var scenario = Open("DemoScenario.asset");
            var terrain = Open("NaturalTerrain/Local terrain.asset");
            scenario.FindProperty("initialLandMargin").intValue = 2;
            terrain.FindProperty("guaranteeStartingLandmarks").boolValue = true;

            var rules = terrain.FindProperty("resourceRules");
            var pump = Rule("spring");
            var deposit = Rule("ore");
            pump.FindPropertyRelative("startingPlacement").intValue = (int)StartingResourcePlacement.NearSettlement;
            deposit.FindPropertyRelative("startingPlacement").intValue = (int)StartingResourcePlacement.CaveEntrance;
            deposit.FindPropertyRelative("preferExposedCaveFloor").boolValue = true;

            var veins = Open("CoreResearch/Loose iron ore distribution.asset");
            if (!veins.FindProperty("veinSite").objectReferenceValue)
                ConfigureIronVeins(veins);

            foreach (var data in new[] { terrain, scenario, veins })
                if (data.ApplyModifiedPropertiesWithoutUndo()) AssetDatabase.SaveAssetIfDirty(data.targetObject);

            SerializedProperty Rule(string key)
            {
                SerializedProperty match = null;
                for (int i = 0; i < rules.arraySize; i++)
                {
                    var row = rules.GetArrayElementAtIndex(i);
                    if (row.FindPropertyRelative("key").stringValue != key) continue;
                    if (match != null) throw new InvalidOperationException("Duplicate resource rule " + key);
                    match = row;
                }
                return match ?? throw new InvalidOperationException("Missing resource rule " + key);
            }
        }

        // Keep the existing profile GUID and the old loose harvest definition for prior saves.
        internal static void ConfigureIronVeins(SerializedObject profile)
        {
            profile.FindProperty("source").objectReferenceValue = Open("DemoOreVein.asset").targetObject;
            profile.FindProperty("veinSite").objectReferenceValue = Open("NaturalTerrain/Ore site.asset").targetObject;
            profile.FindProperty("minimumVeinSize").intValue = 3;
            profile.FindProperty("nodesPerCluster").intValue = 6;
            profile.FindProperty("clusterRadius").intValue = 3;
        }

        private static SerializedObject Open(string relative)
        {
            var asset = AssetDatabase.LoadAssetAtPath<ScriptableObject>("Assets/Settings/World/Demo/" + relative);
            if (!asset || EditorUtility.IsDirty(asset))
                throw new InvalidOperationException("Missing or unsaved demo asset: " + relative);
            return new SerializedObject(asset);
        }
    }
}
