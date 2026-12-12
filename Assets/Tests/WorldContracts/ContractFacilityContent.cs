using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Industry;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DungeonStory.Tests.WorldContracts
{
    // Test-owned definitions stay alive while worlds retain their display-name resolvers.
    // Callers receive compiled worlds, never the mutable authoring templates.
    public static class ContractFacilityContent
    {
        private static readonly List<Object> objects = new();
        private static readonly Dictionary<string, WorldItemSO> items = new(StringComparer.Ordinal);
        private static readonly List<WorldTagSO> tags = new();
        private static readonly List<EnvironmentChannelSO> channels = new();
        private static readonly List<FacilityBlueprintSO> facilities = new();
        private static readonly List<WorldHarvestSourceSO> harvestSources = new();
        private static WorldContentCatalogSO catalog;

        public static GridWorld CreateWorld(int width, int height = 1, CellData? cell = null,
            IReadOnlyList<EnvironmentModuleFactory> moduleFactories = null, CellData[] initialCells = null)
        {
            EnsureTemplates();
            return catalog.CreateWorld(width, height, cell ?? new CellData(TerrainKind.Ground, CellArea.Interior),
                moduleFactories, Array.Empty<BuilderProfileSO>(), initialCells);
        }

        public static GasDefinition[] CompileGases()
        {
            EnsureTemplates();
            return channels.Select(channel => channel.CreateGas()).Where(gas => gas != null).ToArray();
        }

        public static void Register(FacilitySimulation simulation)
        {
            if (simulation == null) throw new ArgumentNullException(nameof(simulation));
            EnsureTemplates();
            foreach (var item in items.Values)
            {
                var value = item.Compile(tags.Contains);
                Assert.That(simulation.TryRegisterItem(item.Id, value.tags, value.unitMassGrams, value.requiresIdentity), Is.True, item.Id);
            }
            var relations = new ContentRelations(simulation.Facilities.AcceptsCountedItem, (_, _, _) => { },
                new(items.Values), new(channels), new(), new(), new(tags), new(), new(), new(), null);
            foreach (var blueprint in facilities) blueprint.Register(simulation, relations);
        }

        public static void Cleanup()
        {
            for (int i = objects.Count - 1; i >= 0; i--) if (objects[i]) Object.DestroyImmediate(objects[i]);
            objects.Clear(); items.Clear(); tags.Clear(); channels.Clear(); facilities.Clear(); harvestSources.Clear(); catalog = null;
        }

        private static T New<T>(string name) where T : ScriptableObject
        {
            var value = ScriptableObject.CreateInstance<T>(); value.name = name;
            value.hideFlags = HideFlags.HideAndDontSave; objects.Add(value); return value;
        }
        private static void Edit(Object target, Action<SerializedObject> edit)
        {
            using var data = new SerializedObject(target); edit(data); data.ApplyModifiedPropertiesWithoutUndo();
        }
        private static void References<T>(SerializedProperty list, IEnumerable<T> values) where T : Object
        {
            var rows = values.ToArray(); list.arraySize = rows.Length;
            for (int i = 0; i < rows.Length; i++) list.GetArrayElementAtIndex(i).objectReferenceValue = rows[i];
        }
        private static void Amounts(SerializedProperty list, params (WorldItemSO item, int units)[] rows)
        {
            list.arraySize = rows.Length;
            for (int i = 0; i < rows.Length; i++)
            {
                var row = list.GetArrayElementAtIndex(i);
                row.FindPropertyRelative("item").objectReferenceValue = rows[i].item;
                row.FindPropertyRelative("units").intValue = rows[i].units;
            }
        }
        private static void Item(string id, string tag = null)
        {
            WorldTagSO label = null;
            if (tag != null)
            {
                label = tags.Find(value => value.Key == tag);
                if (!label) { label = New<WorldTagSO>(tag); Edit(label, d => d.FindProperty("id").stringValue = tag); tags.Add(label); }
            }
            var item = New<WorldItemSO>(id);
            Edit(item, d => { d.FindProperty("id").stringValue = id; d.FindProperty("unitMassGrams").intValue = 1000;
                References(d.FindProperty("tags"), label ? new[] { label } : Array.Empty<WorldTagSO>()); });
            items.Add(id, item);
        }
        private static FacilityPowerSO Power(int generation = 0, int demand = 0)
        {
            var feature = New<FacilityPowerSO>("contract power");
            Edit(feature, d => { d.FindProperty("generation").intValue = generation; d.FindProperty("demand").intValue = demand; });
            return feature;
        }
        private static FacilityEmissionSO Emission(string channel, float strength)
        {
            var definition = channels.Single(value => value.Id == channel);
            var feature = New<FacilityEmissionSO>("contract " + channel);
            Edit(feature, d => { d.FindProperty("channel").objectReferenceValue = definition; d.FindProperty("strength").floatValue = strength;
                d.FindProperty("trigger").enumValueIndex = (int)FacilityEmissionTrigger.Powered; });
            return feature;
        }
        private static void Facility(string id, TransportRole role = TransportRole.None, int capacity = 0, int fluidCapacity = 0,
            int beltIn = 0, int beltOut = 0, int fluidIn = 0, int fluidOut = 0,
            OccupancyLayer layer = OccupancyLayer.Structure, int seats = 0, params FacilityFeatureSO[] extra)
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
            facilities.Add(blueprint);
        }
        private static void EnsureTemplates()
        {
            if (catalog) return;
            try
            {
                Item("wood", "#harvestable"); Item("stone", "#harvestable"); Item("meal", "#food"); Item("ore", "#mineral"); Item("crate", "#container"); Item("water"); Item("wastewater");
                Item("resource:grass-straw", "#harvestable"); Item("food:cave-mushroom", "#food");
                foreach (string id in new[] { "wood", "stone" })
                {
                    var source = New<WorldHarvestSourceSO>(id + " harvest");
                    Edit(source, d => { d.FindProperty("id").stringValue = id; d.FindProperty("item").objectReferenceValue = items[id];
                        d.FindProperty("yieldUnits").intValue = 1; d.FindProperty("workSeconds").floatValue = 1; });
                    harvestSources.Add(source);
                }
                // The sorter contract deliberately alternates registered custom goods with ore.
                for (int i = 1; i < 20; i += 2) Item("custom-" + i);
                foreach (string id in new[] { EnvironmentChannels.Light, EnvironmentChannels.Temperature, EnvironmentChannels.Smoke, EnvironmentChannels.ToxicGas })
                {
                    var channel = New<EnvironmentChannelSO>(id);
                    Edit(channel, d =>
                    {
                        d.FindProperty("id").stringValue = id;
                        if (id == EnvironmentChannels.Smoke || id == EnvironmentChannels.ToxicGas)
                        {
                            bool smoke = id == EnvironmentChannels.Smoke;
                            d.FindProperty("registerGas").boolValue = true;
                            d.FindProperty("diffusion").floatValue = smoke ? .35f : .2f;
                            d.FindProperty("airQualityPenalty").floatValue = smoke ? 1 : 2;
                            d.FindProperty("displayName").stringValue = smoke ? "연기" : "독성 가스";
                            d.FindProperty("overlay").colorValue = smoke ? new Color32(191, 204, 217, 255) : new Color32(102, 255, 51, 255);
                        }
                    });
                    channels.Add(channel);
                }
                Facility("generator", extra: new[] { Power(generation: 8) });
                Facility("wire", layer: OccupancyLayer.Utility, extra: new[] { Power() });
                Facility("lamp", extra: new FacilityFeatureSO[] { Power(demand: 1), Emission(EnvironmentChannels.Light, 100) });
                Facility("heater", extra: new FacilityFeatureSO[] { Power(demand: 2), Emission(EnvironmentChannels.Temperature, 10) });
                Facility("smoke-emitter", extra: new FacilityFeatureSO[] { Power(demand: 1), Emission(EnvironmentChannels.Smoke, 5) });
                Facility("source-tank", TransportRole.FluidSource, fluidCapacity: 1024, fluidOut: 1);
                Facility("pipe", TransportRole.Pipe, fluidCapacity: 8, fluidIn: 14, fluidOut: 1, layer: OccupancyLayer.Utility);
                var pipeSorting = New<FacilityPipeSortingSO>("water sorting"); Edit(pipeSorting, d => d.FindProperty("initialFluid").objectReferenceValue = items["water"]);
                Facility("pipe-sorter", TransportRole.Pipe, fluidCapacity: 8, fluidIn: 4, fluidOut: 3, layer: OccupancyLayer.Utility, extra: new FacilityFeatureSO[] { pipeSorting });
                Facility("tank", TransportRole.FluidSink, fluidCapacity: 1024, fluidIn: 15);
                Facility("warehouse", TransportRole.Storage, capacity: 128, beltIn: 15, beltOut: 15);
                Facility("ejector", TransportRole.Ejector, beltIn: 4, beltOut: 1);
                Facility("belt", TransportRole.Belt, capacity: 1, beltIn: 14, beltOut: 1, layer: OccupancyLayer.FloorOverlay);
                var sorting = New<FacilityBeltSortingSO>("ore sorting"); Edit(sorting, d => d.FindProperty("initialItem").objectReferenceValue = items["ore"]);
                Facility("belt-sorter", TransportRole.Belt, capacity: 1, beltIn: 4, beltOut: 3, layer: OccupancyLayer.FloorOverlay, extra: new FacilityFeatureSO[] { sorting });
                var recipe = New<FacilityRecipeSO>("water meal"); Edit(recipe, d =>
                {
                    d.FindProperty("fluid").objectReferenceValue = items["water"]; d.FindProperty("fluidUnits").intValue = 1;
                    Amounts(d.FindProperty("outputs"), (items["meal"], 1));
                });
                Facility("processor", TransportRole.Processor, capacity: 4, fluidCapacity: 8, fluidIn: 4, beltOut: 1, extra: new FacilityFeatureSO[] { Power(demand: 2), recipe });
                Facility("table", TransportRole.Storage, capacity: 8, beltIn: 15, beltOut: 15, seats: 2);
                Facility("banquet-table", TransportRole.Storage, capacity: 16, beltIn: 15, beltOut: 15, seats: 4);
                catalog = New<WorldContentCatalogSO>("contract facility catalog");
                Edit(catalog, d => { References(d.FindProperty("items"), items.Values); References(d.FindProperty("tags"), tags);
                    References(d.FindProperty("channels"), channels); References(d.FindProperty("facilities"), facilities);
                    References(d.FindProperty("harvestSources"), harvestSources); });
            }
            catch { Cleanup(); throw; }
        }
    }

    [SetUpFixture]
    public sealed class ContractFacilityContentLifetime
    {
        [OneTimeTearDown] public void Cleanup() => ContractFacilityContent.Cleanup();
    }
}
