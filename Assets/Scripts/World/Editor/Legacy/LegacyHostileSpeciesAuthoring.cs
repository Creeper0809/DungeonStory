using System;
using System.Collections.Generic;
using DungeonStory.World.Content;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DungeonStory.World.Editor.Legacy
{
    public static class LegacyHostileSpeciesAuthoring
    {
        [MenuItem("DungeonStory/World/Legacy/Migrate Hostile Species")]
        public static void Migrate()
        {
            RequireEditMode();
            var plans = new List<Migration>();
            var shared = new Dictionary<(Object target, string field), CharacterSpeciesSO>();
            foreach (string path in new[] { "Assets/Settings/World/Demo/DemoCatalog.asset", "Assets/Settings/World/SandboxContent/WorldCatalog.asset" })
            {
                var catalog = AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>(path);
                if (!catalog) throw new InvalidOperationException("Missing species migration catalog: " + path);
                var plan = new Migration(catalog);
                plan.Prepare(shared);
                plans.Add(plan);
            }
            var changed = new SortedSet<string>(StringComparer.Ordinal);
            foreach (var plan in plans) foreach (string path in plan.Commit()) changed.Add(path);
            Debug.Log("Legacy hostile species updated: " + string.Join(", ", changed));
        }

        public static string[] Apply(WorldContentCatalogSO catalog)
        {
            RequireEditMode();
            if (!catalog) throw new ArgumentNullException(nameof(catalog));
            var plan = new Migration(catalog);
            plan.Prepare(new Dictionary<(Object target, string field), CharacterSpeciesSO>());
            return plan.Commit();
        }

        private sealed class Migration
        {
            private readonly WorldContentCatalogSO catalog;
            private readonly HashSet<CharacterSpeciesSO> registered = new();
            private readonly HashSet<Object> visited = new();
            private readonly List<(Object target, string field, CharacterSpeciesSO species)> writes = new();
            private CharacterSpeciesSO origin;
            private Dictionary<(Object target, string field), CharacterSpeciesSO> shared;
            internal Migration(WorldContentCatalogSO catalog) { this.catalog = catalog; }

            internal void Prepare(Dictionary<(Object target, string field), CharacterSpeciesSO> shared)
            {
                this.shared = shared;
                RequireAsset(catalog);
                var ids = new Dictionary<string, CharacterSpeciesSO>(StringComparer.Ordinal);
                foreach (var species in References<CharacterSpeciesSO>(catalog, "species"))
                {
                    if (!registered.Add(species) || ids.ContainsKey(species.Id))
                        throw new InvalidOperationException("Duplicate species reference or ID in " + catalog.name + ": " + species.Id);
                    ids.Add(species.Id, species);
                }
                using (var data = new SerializedObject(catalog))
                    origin = Field(data, "hostileSpecies").objectReferenceValue as CharacterSpeciesSO;
                if (!origin || !registered.Contains(origin))
                    throw new InvalidOperationException("Legacy hostile species must be registered by SO identity: " + catalog.name);
                foreach (var invader in References<InvaderBlueprintSO>(catalog, "invaders"))
                    if (visited.Add(invader)) Bind(invader, "species");
                var forts = new HashSet<FortressSiteSO>(References<FortressSiteSO>(catalog, "expeditionForts"));
                using (var data = new SerializedObject(catalog))
                {
                    var map = Field(data, "worldMapGeneration").objectReferenceValue as WorldMapGenerationSO;
                    if (map)
                    {
                        using var settings = new SerializedObject(map);
                        var placements = Field(settings, "placements");
                        for (int i = 0; i < placements.arraySize; i++)
                        {
                            var site = placements.GetArrayElementAtIndex(i).FindPropertyRelative("site").objectReferenceValue as FortressSiteSO;
                            if (!site) throw new InvalidOperationException("Missing world map fortress: " + map.name + "[" + i + "]");
                            forts.Add(site);
                        }
                    }
                }
                foreach (var fort in forts) VisitFort(fort);
            }

            private void VisitFort(FortressSiteSO fort)
            {
                using var data = new SerializedObject(fort);
                var garrison = Field(data, "garrisonProfile").objectReferenceValue as GarrisonProfileSO;
                bool hasUnits = false;
                if (garrison)
                {
                    using (var profile = new SerializedObject(garrison)) hasUnits = Field(profile, "units").arraySize > 0;
                    if (visited.Add(garrison))
                    {
                        using var settings = new SerializedObject(garrison);
                        var units = Field(settings, "units");
                        for (int i = 0; i < units.arraySize; i++)
                        {
                            var unit = units.GetArrayElementAtIndex(i);
                            Bind(garrison, unit.propertyPath + ".species");
                            var recruitment = unit.FindPropertyRelative("recruitment").objectReferenceValue as FortRecruitmentProfileSO;
                            if (recruitment) VisitRecruitment(recruitment);
                        }
                    }
                }
                if (!hasUnits)
                {
                    var entrances = Field(data, "entrances");
                    bool guards = false;
                    for (int i = 0; i < entrances.arraySize; i++)
                        guards |= entrances.GetArrayElementAtIndex(i).FindPropertyRelative("guardStrength").floatValue > 0;
                    if (guards) Bind(fort, "guardSpecies");
                }
                var primary = Field(data, "recruitmentProfile").objectReferenceValue as FortRecruitmentProfileSO;
                if (primary) VisitRecruitment(primary);
                foreach (var recruitment in References<FortRecruitmentProfileSO>(fort, "recruitmentProfiles")) VisitRecruitment(recruitment);
                foreach (var route in References<FortSupplyRouteSO>(fort, "supplyRoutes"))
                    if (visited.Add(route)) Bind(route, "escortSpecies");
            }
            private void VisitRecruitment(FortRecruitmentProfileSO profile)
            {
                if (visited.Add(profile)) Bind(profile, "species");
            }
            private void Bind(Object target, string field)
            {
                using var data = new SerializedObject(target);
                var reference = Field(data, field).objectReferenceValue;
                if (reference && (reference is not CharacterSpeciesSO species || !registered.Contains(species)))
                    throw new InvalidOperationException("Unregistered producer species in " + catalog.name + ": " + target.name + "." + field);
                var desired = reference ? (CharacterSpeciesSO)reference : origin;
                var key = (target, field);
                if (shared.TryGetValue(key, out var prior) && prior != desired)
                    throw new InvalidOperationException("Shared producer requires conflicting species: " + target.name + "." + field);
                shared[key] = desired;
                if (reference) return;
                RequireAsset(target);
                writes.Add((target, field, desired));
            }

            internal string[] Commit()
            {
                var changed = new HashSet<Object>();
                foreach (var write in writes)
                {
                    using var data = new SerializedObject(write.target);
                    Field(data, write.field).objectReferenceValue = write.species;
                    if (data.ApplyModifiedPropertiesWithoutUndo()) changed.Add(write.target);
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
            var property = Field(data, field);
            var result = new List<T>();
            for (int i = 0; i < property.arraySize; i++)
            {
                if (property.GetArrayElementAtIndex(i).objectReferenceValue is not T value)
                    throw new InvalidOperationException("Missing or invalid species migration reference: " + target.name + "." + field + "[" + i + "]");
                result.Add(value);
            }
            return result;
        }
        private static SerializedProperty Field(SerializedObject data, string field) => data.FindProperty(field)
            ?? throw new InvalidOperationException("Missing species migration field: " + data.targetObject.name + "." + field);
        private static void RequireAsset(Object target)
        {
            if (string.IsNullOrEmpty(AssetDatabase.GetAssetPath(target))) throw new InvalidOperationException("Species migration requires persistent assets: " + target.name);
        }
        private static void RequireEditMode()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Leave Play mode before species migration.");
        }
    }
}
