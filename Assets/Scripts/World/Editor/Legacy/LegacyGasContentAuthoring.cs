using System;
using System.Collections.Generic;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DungeonStory.World.Editor.Legacy
{
    // Explicit migration of retired gas defaults and their existing emission relationships.
    public static class LegacyGasContentAuthoring
    {
        [MenuItem("DungeonStory/World/Legacy/Migrate Gas Content")]
        public static void Migrate()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Leave Play mode before gas migration.");
            var paths = new HashSet<string>(StringComparer.Ordinal);
            var migrations = new List<Migration>();
            var sharedLinks = new Dictionary<Object, EnvironmentChannelSO>();
            foreach (string path in new[] { "Assets/Settings/World/Demo/DemoCatalog.asset", "Assets/Settings/World/SandboxContent/WorldCatalog.asset" })
            {
                var catalog = AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>(path);
                if (!catalog) throw new InvalidOperationException("Missing gas migration catalog: " + path);
                var migration = new Migration(catalog);
                migration.Prepare();
                migration.ValidateSharedLinks(sharedLinks);
                migrations.Add(migration);
            }
            foreach (var migration in migrations)
                foreach (string changed in migration.Commit()) paths.Add(changed);
            Debug.Log("Legacy gas content updated: " + string.Join(", ", paths));
        }

        public static string[] Apply(WorldContentCatalogSO catalog)
        {
            if (!catalog || EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Gas migration requires a catalog asset and Edit mode.");
            var migration = new Migration(catalog);
            migration.Prepare();
            return migration.Commit();
        }

        private sealed class Migration
        {
            private readonly WorldContentCatalogSO catalog;
            private readonly HashSet<EnvironmentChannelSO> registered = new();
            private readonly List<EnvironmentChannelSO> enable = new();
            private readonly List<(Object target, string field, EnvironmentChannelSO channel)> links = new();
            private readonly HashSet<Object> inspected = new();
            private EnvironmentChannelSO smoke;

            internal Migration(WorldContentCatalogSO catalog) { this.catalog = catalog; }
            internal void Prepare()
            {
                RequireAsset(catalog);
                var ids = new HashSet<string>(StringComparer.Ordinal);
                foreach (var channel in References<EnvironmentChannelSO>(catalog, "channels"))
                {
                    if (!ids.Add(channel.Id)) throw new InvalidOperationException("Duplicate gas migration channel: " + channel.Id);
                    using var data = new SerializedObject(channel);
                    bool isGas = Field(data, "registerGas").boolValue;
                    bool legacy = channel.Id == EnvironmentChannels.Smoke || channel.Id == EnvironmentChannels.ToxicGas;
                    if (!isGas && legacy)
                    {
                        RequireAsset(channel);
                        foreach (string field in new[] { "diffusion", "airQualityPenalty", "halfLifeSeconds", "displayName", "overlay" }) _ = Field(data, field);
                        enable.Add(channel);
                    }
                    if (isGas || legacy) registered.Add(channel);
                    if (channel.Id == EnvironmentChannels.Smoke) smoke = channel;
                }
                foreach (var facility in References<FacilityBlueprintSO>(catalog, "facilities"))
                    foreach (var feature in References<FacilityFeatureSO>(facility, "features"))
                        if (feature is FacilityCombustibleSO combustible)
                        {
                            using var data = new SerializedObject(combustible);
                            var material = Field(data, "material").objectReferenceValue as CombustionProfileSO;
                            if (!material) throw new InvalidOperationException("Missing combustion material: " + combustible.name);
                            Emission(material, "smokePerFuel", "gasChannel");
                        }
                using var content = new SerializedObject(catalog);
                var equipment = Field(content, "equipment").objectReferenceValue as EquipmentCatalogSO;
                if (!equipment) return;
                foreach (var ammunition in References<AmmunitionSpecSO>(equipment, "ammunition"))
                    Emission(ammunition, "airborneExposure", "airborneGas");
                foreach (var definition in References<EquipmentDefinitionSO>(equipment, "definitions"))
                    foreach (var feature in References<EquipmentFeatureSO>(definition, "features"))
                        if (feature is WeaponSpecSO weapon)
                        {
                            Emission(weapon, "smokeExposure", "dischargeGas");
                            foreach (var ammunition in References<AmmunitionSpecSO>(weapon, "ammunition"))
                                Emission(ammunition, "airborneExposure", "airborneGas");
                        }
            }

            private void Emission(Object target, string amountField, string channelField)
            {
                if (!inspected.Add(target)) return;
                using var data = new SerializedObject(target);
                double amount = Field(data, amountField).doubleValue;
                if (!double.IsFinite(amount) || amount < 0)
                    throw new InvalidOperationException("Invalid gas emission amount: " + target.name + "." + amountField);
                var reference = Field(data, channelField).objectReferenceValue;
                if (reference)
                {
                    if (reference is not EnvironmentChannelSO channel || !registered.Contains(channel))
                        throw new InvalidOperationException("Emission gas must reference a gas registered in " + catalog.name + ": " + target.name + "." + channelField);
                    return;
                }
                if (amount == 0) return;
                if (!smoke || !registered.Contains(smoke))
                    throw new InvalidOperationException("Missing registered Smoke gas for " + target.name + "." + channelField);
                RequireAsset(target);
                links.Add((target, channelField, smoke));
            }

            internal void ValidateSharedLinks(Dictionary<Object, EnvironmentChannelSO> shared)
            {
                foreach (var link in links)
                {
                    if (shared.TryGetValue(link.target, out var channel) && channel != link.channel)
                        throw new InvalidOperationException("Shared emission asset requires conflicting catalog gas references: " + link.target.name);
                    shared[link.target] = link.channel;
                }
            }

            internal string[] Commit()
            {
                var changed = new HashSet<Object>();
                foreach (var channel in enable)
                {
                    using var data = new SerializedObject(channel);
                    bool isSmoke = channel.Id == EnvironmentChannels.Smoke;
                    Field(data, "registerGas").boolValue = true;
                    Field(data, "diffusion").floatValue = isSmoke ? .35f : .2f;
                    Field(data, "airQualityPenalty").floatValue = isSmoke ? 1 : 2;
                    Field(data, "halfLifeSeconds").floatValue = GasDefinition.DefaultHalfLifeSeconds;
                    Field(data, "displayName").stringValue = isSmoke ? "연기" : "유독가스";
                    Field(data, "overlay").colorValue = isSmoke ? (Color)new Color32(191, 204, 217, 255) : (Color)new Color32(102, 255, 51, 255);
                    if (data.ApplyModifiedPropertiesWithoutUndo()) changed.Add(channel);
                }
                foreach (var link in links)
                {
                    using var data = new SerializedObject(link.target);
                    Field(data, link.field).objectReferenceValue = link.channel;
                    if (data.ApplyModifiedPropertiesWithoutUndo()) changed.Add(link.target);
                }
                var paths = new List<string>();
                foreach (var target in changed)
                {
                    EditorUtility.SetDirty(target);
                    AssetDatabase.SaveAssetIfDirty(target);
                    paths.Add(AssetDatabase.GetAssetPath(target));
                }
                paths.Sort(StringComparer.Ordinal);
                return paths.ToArray();
            }
        }

        private static List<T> References<T>(Object target, string field) where T : Object
        {
            using var data = new SerializedObject(target);
            var list = Field(data, field);
            var result = new List<T>();
            for (int i = 0; i < list.arraySize; i++)
            {
                if (list.GetArrayElementAtIndex(i).objectReferenceValue is not T value)
                    throw new InvalidOperationException("Missing or invalid reference: " + target.name + "." + field + "[" + i + "]");
                result.Add(value);
            }
            return result;
        }
        private static SerializedProperty Field(SerializedObject data, string field) => data.FindProperty(field)
            ?? throw new InvalidOperationException("Missing gas migration field: " + data.targetObject.name + "." + field);
        private static void RequireAsset(Object target)
        {
            if (string.IsNullOrEmpty(AssetDatabase.GetAssetPath(target)))
                throw new InvalidOperationException("Gas migration requires persistent assets: " + target.name);
        }
    }
}
