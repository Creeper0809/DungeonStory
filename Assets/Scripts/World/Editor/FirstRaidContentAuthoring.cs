using System;
using DungeonStory.World.Content;
using UnityEditor;
using UnityEngine;

namespace DungeonStory.World.Editor
{
    public static class FirstRaidContentAuthoring
    {
        [MenuItem("DungeonStory/Demo/Require Readiness For First Raid")]
        public static void RequireReadinessForDemoFirstRaid()
        {
            EnsureDemoFirstRaidContent();
            var policy = AssetDatabase.LoadAssetAtPath<FirstRaidSO>("Assets/Settings/World/Demo/DemoFirstRaid.asset");
            if (!policy) throw new InvalidOperationException("Missing Demo first raid policy.");
            using var data = new SerializedObject(policy);
            data.FindProperty("maximumPeaceSeconds").doubleValue = 0;
            data.ApplyModifiedPropertiesWithoutUndo();
            AssetDatabase.SaveAssetIfDirty(policy);
        }

        [MenuItem("DungeonStory/Demo/Configure First Raid Readiness")]
        public static void EnsureDemoFirstRaidContent()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Leave Play before authoring first raid readiness.");
            const string folder = "Assets/Settings/World/Demo/";
            var catalog = AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>(folder + "DemoCatalog.asset");
            if (!catalog) throw new InvalidOperationException("Create the demo catalog before configuring its first raid.");
            using var catalogEdit = new SerializedObject(catalog);
            var scenario = catalogEdit.FindProperty("campaignScenario").objectReferenceValue as CampaignScenarioSO;
            if (!scenario || !AssetDatabase.GetAssetPath(scenario).StartsWith(folder, StringComparison.Ordinal))
                throw new InvalidOperationException("The demo catalog must reference a demo-owned campaign scenario.");
            using var scenarioEdit = new SerializedObject(scenario);
            var reference = scenarioEdit.FindProperty("firstRaid");
            // Re-running setup preserves the author's selected policy and all tuned values.
            if (reference.objectReferenceValue) return;
            const string path = folder + "DemoFirstRaid.asset";
            var definition = AssetDatabase.LoadAssetAtPath<FirstRaidSO>(path);
            if (!definition)
            {
                definition = ScriptableObject.CreateInstance<FirstRaidSO>();
                AssetDatabase.CreateAsset(definition, path);
            }
            reference.objectReferenceValue = definition;
            scenarioEdit.ApplyModifiedPropertiesWithoutUndo();
            AssetDatabase.SaveAssets();
        }
    }
}
