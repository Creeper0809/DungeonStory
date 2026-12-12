using System;
using DungeonStory.World.Authoring;
using DungeonStory.World.Presentation;
using UnityEditor;
using UnityEngine;

namespace DungeonStory.World.Editor
{
    internal static class WorldWeaponEffectsAssetSetup
    {
        internal static void EnsureAssets()
        {
            const string path = "Assets/Settings/World/SandboxContent/Equipment/Appearance/Weapon effects.asset";
            var effects = AssetDatabase.LoadAssetAtPath<WeaponEffectsSO>(path);
            if (AssetDatabase.LoadMainAssetAtPath(path) != null && effects == null)
                throw new InvalidOperationException("Unexpected weapon effect asset: " + path);
            if (effects == null)
            {
                effects = ScriptableObject.CreateInstance<WeaponEffectsSO>();
                effects.name = "Weapon effects";
                AssetDatabase.CreateAsset(effects, path);
            }
            var definition = AssetDatabase.LoadAssetAtPath<GridDefinitionSO>(WorldContentAssetSetup.GridAsset)
                ?? throw new InvalidOperationException("Missing grid definition.");
            using var data = new SerializedObject(definition);
            var field = data.FindProperty("weaponEffects") ?? throw new InvalidOperationException("Missing weapon effect connection.");
            if (field.objectReferenceValue == null) field.objectReferenceValue = effects;
            if (data.ApplyModifiedPropertiesWithoutUndo()) AssetDatabase.SaveAssetIfDirty(definition);
            AssetDatabase.SaveAssetIfDirty(effects);
            if (!EditorApplication.ExecuteMenuItem("DungeonStory/Content/Append New Published Identities"))
                throw new InvalidOperationException("Content identity registration menu was not found.");
        }
    }
}
