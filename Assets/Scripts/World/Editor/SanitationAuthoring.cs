using System;
using DungeonStory.World.Content;
using UnityEditor;
using UnityEngine;

namespace DungeonStory.World.Editor
{
    internal static class SanitationAuthoring
    {
        internal static void Install()
        {
            const string folder = "Assets/Settings/World/PrimitiveCare";
            if (!AssetDatabase.IsValidFolder(folder)) AssetDatabase.CreateFolder("Assets/Settings/World", "PrimitiveCare");
            string path = folder + "/Toilet wastewater.asset";
            var discharge = AssetDatabase.LoadAssetAtPath<FacilityServiceDischargeSO>(path);
            if (!discharge)
            {
                discharge = ScriptableObject.CreateInstance<FacilityServiceDischargeSO>();
                AssetDatabase.CreateAsset(discharge, path);
                using var data = new SerializedObject(discharge);
                data.FindProperty("fluid").objectReferenceValue = AssetDatabase.LoadAssetAtPath<WorldItemSO>("Assets/Settings/World/SandboxContent/Water.asset");
                data.FindProperty("units").intValue = 5;
                data.FindProperty("pollutionMass").floatValue = 8;
                data.FindProperty("outletOffset").vector2IntValue = new Vector2Int(1, 0);
                data.ApplyModifiedPropertiesWithoutUndo();
            }
            var toilet = AssetDatabase.LoadAssetAtPath<FacilityBlueprintSO>("Assets/Settings/World/SandboxContent/Toilet.asset");
            if (!toilet) throw new InvalidOperationException("Missing toilet definition.");
            using (var data = new SerializedObject(toilet))
            {
                var features = data.FindProperty("features"); bool present = false;
                for (int i = 0; i < features.arraySize; i++)
                    if (features.GetArrayElementAtIndex(i).objectReferenceValue is FacilityServiceResourcesSO) return;
                for (int i = 0; i < features.arraySize; i++) present |= features.GetArrayElementAtIndex(i).objectReferenceValue == discharge;
                if (!present) { features.arraySize++; features.GetArrayElementAtIndex(features.arraySize - 1).objectReferenceValue = discharge; }
                data.ApplyModifiedPropertiesWithoutUndo();
            }
            AssetDatabase.SaveAssets();
        }
    }
}
