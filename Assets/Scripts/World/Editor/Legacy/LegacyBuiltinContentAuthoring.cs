using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Industry;
using DungeonStory.World.Spatial;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DungeonStory.World.Editor.Legacy
{
    // Explicit migration of retired built-in defaults. Normal runtime never invokes this tool.
    public static class LegacyBuiltinContentAuthoring
    {
        [MenuItem("DungeonStory/World/Legacy/Migrate Builtin Content")]
        public static void Migrate()
        {
            var updated = new List<string>();
            foreach (string path in new[] { "Assets/Settings/World/Demo/DemoCatalog.asset", "Assets/Settings/World/SandboxContent/WorldCatalog.asset" })
            {
                var catalog = AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>(path);
                if (!catalog) throw new InvalidOperationException("Missing catalog: " + path);
                updated.AddRange(Apply(catalog));
            }
            AssetDatabase.SaveAssets();
            Debug.Log("Legacy builtin content updated: " + string.Join(", ", updated));
        }

        public static string[] Apply(WorldContentCatalogSO catalog)
        {
            if (!catalog || EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Legacy migration requires a catalog asset and Edit mode.");
            return new Migration(catalog).Run();
        }

        private sealed class Migration
        {
            private readonly WorldContentCatalogSO catalog;
            private readonly Dictionary<string, WorldItemSO> items;
            private readonly List<WorldTagSO> tags;
            private readonly List<EnvironmentChannelSO> channels;
            private readonly List<FacilityBlueprintSO> facilities;
            private readonly List<WorldHarvestSourceSO> harvestSources;
            private readonly HashSet<Object> created = new();
            private readonly List<string> updated = new();
            private readonly string folder;
            private readonly int originalCount;
            private string scope;

            internal Migration(WorldContentCatalogSO catalog)
            {
                this.catalog = catalog;
                string path = AssetDatabase.GetAssetPath(catalog);
                string guid = AssetDatabase.AssetPathToGUID(path);
                if (string.IsNullOrEmpty(guid)) throw new InvalidOperationException("Catalog must be a persistent asset.");
                folder = System.IO.Path.GetDirectoryName(path).Replace('\\', '/') + "/LegacyRegisteredContent/" + guid;
                items = Read<WorldItemSO>("items").ToDictionary(v => v.Id, StringComparer.Ordinal);
                tags = Read<WorldTagSO>("tags"); channels = Read<EnvironmentChannelSO>("channels");
                facilities = Read<FacilityBlueprintSO>("facilities"); harvestSources = Read<WorldHarvestSourceSO>("harvestSources");
                RequireUnique(tags.Select(v => v.Key)); RequireUnique(channels.Select(v => v.Id));
                RequireUnique(facilities.Select(v => v.Id)); RequireUnique(harvestSources.Select(v => v.Id));
                originalCount = items.Count + tags.Count + facilities.Count + harvestSources.Count;
            }
            private List<T> Read<T>(string field) where T : Object
            {
                using var edit = new SerializedObject(catalog);
                var list = edit.FindProperty(field); var values = new List<T>();
                for (int i = 0; i < list.arraySize; i++)
                {
                    if (list.GetArrayElementAtIndex(i).objectReferenceValue is not T value)
                        throw new InvalidOperationException("Missing catalog reference: " + field + "[" + i + "]");
                    values.Add(value);
                }
                return values;
            }
            private static void RequireUnique(IEnumerable<string> ids)
            {
                var seen = new HashSet<string>(StringComparer.Ordinal);
                foreach (var id in ids) if (!seen.Add(id)) throw new InvalidOperationException("Duplicate catalog ID: " + id);
            }
            private void EnsureFolder(string path)
            {
                if (AssetDatabase.IsValidFolder(path)) return;
                string parent = System.IO.Path.GetDirectoryName(path).Replace('\\', '/');
                EnsureFolder(parent); AssetDatabase.CreateFolder(parent, System.IO.Path.GetFileName(path));
            }
            private T New<T>(string name) where T : ScriptableObject
            {
                EnsureFolder(folder);
                string path = folder + "/" + scope + "-" + typeof(T).Name + "-" + name.Replace('#', '_').Replace(':', '_') + ".asset";
                var existing = AssetDatabase.LoadMainAssetAtPath(path);
                if (existing) return existing as T ?? throw new InvalidOperationException("Legacy asset type conflict: " + path);
                var value = ScriptableObject.CreateInstance<T>(); value.name = name;
                AssetDatabase.CreateAsset(value, path); created.Add(value); updated.Add(path); return value;
            }
            private void Edit(Object target, Action<SerializedObject> edit)
            {
                if (!created.Contains(target)) return;
                using var data = new SerializedObject(target); edit(data); data.ApplyModifiedPropertiesWithoutUndo(); EditorUtility.SetDirty(target);
            }
            private void Missing(string id, Action create)
            {
                if (facilities.Any(f => f.Id == id)) return;
                scope = id; create();
            }
            private void References<T>(SerializedProperty list, IEnumerable<T> values) where T : Object
            {
                var rows = values.ToArray(); list.arraySize = rows.Length;
                for (int i = 0; i < rows.Length; i++) list.GetArrayElementAtIndex(i).objectReferenceValue = rows[i];
            }
            private void Amounts(SerializedProperty list, params (WorldItemSO item, int units)[] rows)
            {
                list.arraySize = rows.Length;
                for (int i = 0; i < rows.Length; i++)
                {
                    var row = list.GetArrayElementAtIndex(i);
                    row.FindPropertyRelative("item").objectReferenceValue = rows[i].item;
                    row.FindPropertyRelative("units").intValue = rows[i].units;
                }
            }
            private void Item(string id, string tag = null)
            {
                if (items.ContainsKey(id)) return;
                scope = id;
                WorldTagSO label = null;
                if (tag != null)
                {
                    label = tags.Find(value => value.Key == tag);
                    if (!label) { label = New<WorldTagSO>(tag); Edit(label, d => d.FindProperty("id").stringValue = tag); tags.Add(label); }
                }
                var item = New<WorldItemSO>(id);
                Edit(item, d => { d.FindProperty("id").stringValue = id; d.FindProperty("unitMassGrams").intValue = 1000;
                    References(d.FindProperty("tags"), label ? new[] { label } : Array.Empty<WorldTagSO>()); });
                if (item.Id != id) throw new InvalidOperationException("Existing legacy item has a conflicting ID: " + item.name);
                items.Add(id, item);
            }
            private FacilityPowerSO Power(int generation = 0, int demand = 0)
            {
                var feature = New<FacilityPowerSO>("power");
                Edit(feature, d => { d.FindProperty("generation").intValue = generation; d.FindProperty("demand").intValue = demand; });
                return feature;
            }
            private FacilityEmissionSO Emission(string channel, float strength)
            {
                var definition = channels.Single(value => value.Id == channel);
                var feature = New<FacilityEmissionSO>("emission " + channel);
                Edit(feature, d => { d.FindProperty("channel").objectReferenceValue = definition; d.FindProperty("strength").floatValue = strength;
                    d.FindProperty("trigger").enumValueIndex = (int)FacilityEmissionTrigger.Powered; });
                return feature;
            }
            private void Facility(string id, TransportRole role = TransportRole.None, int capacity = 0, int fluidCapacity = 0,
                int beltIn = 0, int beltOut = 0, int fluidIn = 0, int fluidOut = 0,
                OccupancyLayer layer = OccupancyLayer.Structure, int seats = 0, bool diningService = false, params FacilityFeatureSO[] extra)
            {
                var inventory = New<FacilityInventorySO>(id + " inventory");
                Edit(inventory, d =>
                {
                    d.FindProperty("transport").enumValueIndex = (int)role;
                    d.FindProperty("capacity").intValue = capacity; d.FindProperty("fluidCapacity").intValue = fluidCapacity;
                    d.FindProperty("offersHauling").boolValue = role == TransportRole.Storage && seats == 0;
                    if (role == TransportRole.Ejector) d.FindProperty("initialDispatchItem").objectReferenceValue = items["ore"];
                    d.FindProperty("beltIn").intValue = beltIn; d.FindProperty("beltOut").intValue = beltOut;
                    d.FindProperty("fluidIn").intValue = fluidIn; d.FindProperty("fluidOut").intValue = fluidOut;
                });
                var features = new List<FacilityFeatureSO> { inventory }; features.AddRange(extra);
                if (seats > 0)
                {
                    var feature = New<FacilitySeatsSO>(id + " seats"); Edit(feature, d => { d.FindProperty("count").intValue = seats; References(d.FindProperty("mealTags"), new[] { tags.Single(t => t.Key == "#food") }); }); features.Add(feature);
                }
                if (diningService) features.Add(LegacyFacilityServiceAuthoring.RequireOrCreateDining());
                var blueprint = New<FacilityBlueprintSO>(id);
                Edit(blueprint, d =>
                {
                    d.FindProperty("id").stringValue = id; d.FindProperty("layer").enumValueIndex = (int)layer;
                    d.FindProperty("support").intValue = (int)(layer == OccupancyLayer.Structure ? SupportRequirement.Floor : SupportRequirement.None);
                    d.FindProperty("buildSeconds").floatValue = seats > 0 ? seats : layer == OccupancyLayer.Structure ? 4 : 1;
                    Amounts(d.FindProperty("materials"), seats > 0 ? new[] { (items["wood"], seats * 2) } :
                        layer == OccupancyLayer.Structure ? new[] { (items["wood"], 4), (items["stone"], 2) } : new[] { (items["stone"], 1) });
                    References(d.FindProperty("features"), features);
                });
                if (blueprint.Id != id) throw new InvalidOperationException("Existing legacy facility has a conflicting ID: " + blueprint.name);
                facilities.Add(blueprint);
            }
            internal string[] Run()
            {
                // Resolve required existing inputs before creating any migration assets.
                if (!items.ContainsKey("water") && (!facilities.Any(f => f.Id == "processor") || !facilities.Any(f => f.Id == "pipe-sorter")))
                    throw new InvalidOperationException("Legacy processor/pipe sorter require the catalog's water item.");
                foreach (var requirement in new[] { ("lamp", EnvironmentChannels.Light), ("heater", EnvironmentChannels.Temperature), ("smoke-emitter", EnvironmentChannels.Smoke) })
                    if (!facilities.Any(f => f.Id == requirement.Item1) && !channels.Any(c => c.Id == requirement.Item2))
                        throw new InvalidOperationException("Missing legacy emission channel: " + requirement.Item2);
                Item("wood", "#harvestable"); Item("stone", "#harvestable"); Item("meal", "#food"); Item("ore", "#mineral"); Item("crate", "#container");
                if (!tags.Any(t => t.Key == "#food"))
                {
                    scope = "food"; var food = New<WorldTagSO>("food"); Edit(food, d => d.FindProperty("id").stringValue = "#food"); tags.Add(food);
                }
                foreach (string id in new[] { "wood", "stone" })
                {
                    if (harvestSources.Any(s => s.Id == id)) continue;
                    scope = id;
                    var source = New<WorldHarvestSourceSO>(id + " harvest");
                    Edit(source, d => { d.FindProperty("id").stringValue = id; d.FindProperty("item").objectReferenceValue = items[id];
                        d.FindProperty("yieldUnits").intValue = 1; d.FindProperty("workSeconds").floatValue = 1; });
                    if (source.Id != id) throw new InvalidOperationException("Existing legacy harvest source has a conflicting ID: " + source.name);
                    harvestSources.Add(source);
                }
                Missing("generator", () =>
                {
                    Facility("generator", extra: new[] { Power(generation: 8) });
                });
                Missing("wire", () =>
                {
                    Facility("wire", layer: OccupancyLayer.Utility, extra: new[] { Power() });
                });
                Missing("lamp", () =>
                {
                    Facility("lamp", extra: new FacilityFeatureSO[] { Power(demand: 1), Emission(EnvironmentChannels.Light, 100) });
                });
                Missing("heater", () =>
                {
                    Facility("heater", extra: new FacilityFeatureSO[] { Power(demand: 2), Emission(EnvironmentChannels.Temperature, 10) });
                });
                Missing("smoke-emitter", () =>
                {
                    Facility("smoke-emitter", extra: new FacilityFeatureSO[] { Power(demand: 1), Emission(EnvironmentChannels.Smoke, 5) });
                });
                Missing("source-tank", () =>
                {
                    Facility("source-tank", TransportRole.FluidSource, fluidCapacity: 1024, fluidOut: 1);
                });
                Missing("pipe", () =>
                {
                    Facility("pipe", TransportRole.Pipe, fluidCapacity: 8, fluidIn: 14, fluidOut: 1, layer: OccupancyLayer.Utility);
                });
                Missing("pipe-sorter", () =>
                {
                    var pipeSorting = New<FacilityPipeSortingSO>("water sorting"); Edit(pipeSorting, d => d.FindProperty("initialFluid").objectReferenceValue = items["water"]);
                    Facility("pipe-sorter", TransportRole.Pipe, fluidCapacity: 8, fluidIn: 4, fluidOut: 3, layer: OccupancyLayer.Utility, extra: new FacilityFeatureSO[] { pipeSorting });
                });
                Missing("tank", () =>
                {
                    Facility("tank", TransportRole.FluidSink, fluidCapacity: 1024, fluidIn: 15);
                });
                Missing("warehouse", () =>
                {
                    Facility("warehouse", TransportRole.Storage, capacity: 128, beltIn: 15, beltOut: 15);
                });
                Missing("ejector", () =>
                {
                    Facility("ejector", TransportRole.Ejector, beltIn: 4, beltOut: 1);
                });
                Missing("belt", () =>
                {
                    Facility("belt", TransportRole.Belt, capacity: 1, beltIn: 14, beltOut: 1, layer: OccupancyLayer.FloorOverlay);
                });
                Missing("belt-sorter", () =>
                {
                    var sorting = New<FacilityBeltSortingSO>("ore sorting"); Edit(sorting, d => d.FindProperty("initialItem").objectReferenceValue = items["ore"]);
                    Facility("belt-sorter", TransportRole.Belt, capacity: 1, beltIn: 4, beltOut: 3, layer: OccupancyLayer.FloorOverlay, extra: new FacilityFeatureSO[] { sorting });
                });
                Missing("processor", () =>
                {
                    var recipe = New<FacilityRecipeSO>("water meal"); Edit(recipe, d =>
                    {
                        d.FindProperty("fluid").objectReferenceValue = items["water"]; d.FindProperty("fluidUnits").intValue = 1;
                        Amounts(d.FindProperty("outputs"), (items["meal"], 1));
                    });
                    Facility("processor", TransportRole.Processor, capacity: 4, fluidCapacity: 8, fluidIn: 4, beltOut: 1, extra: new FacilityFeatureSO[] { Power(demand: 2), recipe });
                });
                Missing("table", () =>
                {
                    Facility("table", TransportRole.Storage, capacity: 8, beltIn: 15, beltOut: 15, seats: 2, diningService: true);
                });
                Missing("banquet-table", () =>
                {
                    Facility("banquet-table", TransportRole.Storage, capacity: 16, beltIn: 15, beltOut: 15, seats: 4, diningService: true);
                });
                if (originalCount == items.Count + tags.Count + facilities.Count + harvestSources.Count) return Array.Empty<string>();
                using var edit = new SerializedObject(catalog);
                References(edit.FindProperty("items"), items.Values); References(edit.FindProperty("tags"), tags);
                References(edit.FindProperty("facilities"), facilities); References(edit.FindProperty("harvestSources"), harvestSources);
                if (edit.ApplyModifiedPropertiesWithoutUndo()) { EditorUtility.SetDirty(catalog); updated.Add(AssetDatabase.GetAssetPath(catalog)); }
                return updated.ToArray();
            }
        }
    }
}
