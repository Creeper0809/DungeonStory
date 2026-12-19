using System;
using System.Collections.Generic;
using DungeonStory.World.Content;
using DungeonStory.World.ResourceSites;
using DungeonStory.World.TerrainGeneration;
using UnityEngine;

namespace DungeonStory.World.Authoring
{
    [UnityEngine.Scripting.APIUpdating.MovedFrom(true, sourceNamespace: "DungeonStory.World.Authoring", sourceAssembly: "DungeonStory.World.Presentation", sourceClassName: "LocalTerrainProfileSO")]
    [CreateAssetMenu(menuName = "DungeonStory/World/Local Terrain Profile")]
    public sealed class LocalTerrainProfileSO : ScriptableObject
    {
        [Serializable] private sealed class SiteRule
        {
            [SerializeField] private string key, label;
            [SerializeField] private ResourceSiteDefinitionSO definition;
            internal ResourceSiteDefinitionSO Definition => definition;
            [SerializeField] private GenerationFrequency frequency = GenerationFrequency.Normal;
            [SerializeField, Min(0)] private int minimumY = 1, edgeMargin = 1;
            [SerializeField, Min(1)] private int surfaceClearance = 1;
            [SerializeField] private bool excludeStartColumns, preferExposedCaveFloor;
            [SerializeField] private StartingResourcePlacement startingPlacement;
            [SerializeField, Min(1)] private int patchWidth = 12, patchHeight = 10, minimumSpacing = 3;
            internal ResourceSiteGenerationOption Option => new(key, startingPlacement == StartingResourcePlacement.NearSettlement ? "추가 " + label : label, frequency);
            internal ResourceSiteGenerationRule Compile()
            {
                _ = Option;
                if (!definition) throw new ArgumentException("Missing resource site definition for rule " + key);
                _ = definition.Compile();
                return new ResourceSiteGenerationRule(key, definition.Id, frequency, minimumY, surfaceClearance, edgeMargin,
                    excludeStartColumns, preferExposedCaveFloor, patchWidth, patchHeight, minimumSpacing, startingPlacement: startingPlacement);
            }
        }
        [SerializeField] private bool guaranteeStartingLandmarks;
        public bool GuaranteeStartingLandmarks => guaranteeStartingLandmarks;
        [SerializeField, Min(5)] private int surface = 9;
        [SerializeField, Min(0)] private int relief = 3;
        [SerializeField, Min(2)] private int lakeWidth = 6;
        [SerializeField, Min(1)] private int lakeHeight = 2;
        [SerializeField, Range(0, 400)] private int treePercent = 100, resourcePercent = 100;
        [Header("Underground chambers and connecting passages")]
        [SerializeField, Min(6)] private int caveWidth = 16;
        [SerializeField, Min(3)] private int cavePassageHeight = 3;
        [SerializeField, Min(2)] private int caveSurfaceCover = 3;
        [SerializeField, Min(1)] private int capacityPerCell = 1000;
        [SerializeField, Min(1)] private float flowUnitsPerSecond = 1000;
        [SerializeField, Min(.001f)] private float stepSeconds = .1f;
        [SerializeField] private WorldItemSO lakeLiquid;
        [SerializeField] private WorldLiquidSO[] liquidTypes = Array.Empty<WorldLiquidSO>();
        internal WorldItemSO LakeLiquid => lakeLiquid;
        [SerializeField] private SiteRule[] resourceRules = Array.Empty<SiteRule>();
        [SerializeField] private GenerationFrequency surfaceLakeFrequency = GenerationFrequency.Frequent, undergroundLakeFrequency = GenerationFrequency.Frequent;
        [SerializeField] private GenerationFrequency caveFrequency = GenerationFrequency.Normal;
        [SerializeField] private LakeSizePreference lakeSize = LakeSizePreference.Normal;

        // Only the explicit Editor migration reads these retired inputs.
        [SerializeField, HideInInspector] private ResourceSiteDefinitionSO springDefinition, oreDefinition;
        [SerializeField, HideInInspector] private GenerationFrequency waterSourceFrequency = GenerationFrequency.Frequent, oreFrequency = GenerationFrequency.Normal;
        [SerializeField, HideInInspector] private int lakeCount = 1, surfaceLakeCount = 1, oreCount = 3, springCount = 4, caveCount;
        public int Surface => surface;
        public IReadOnlyList<ResourceSiteGenerationOption> ResourceOptions
        {
            get
            {
                if (resourceRules == null) throw new ArgumentException("Missing resource generation rules on " + name);
                var result = new ResourceSiteGenerationOption[resourceRules.Length];
                var keys = new HashSet<string>(StringComparer.Ordinal);
                for (int i = 0; i < result.Length; i++)
                {
                    result[i] = (resourceRules[i] ?? throw new ArgumentException("Missing resource rule on " + name)).Option;
                    if (!keys.Add(result[i].Key)) throw new ArgumentException("Duplicate resource generation rule: " + result[i].Key);
                }
                return Array.AsReadOnly(result);
            }
        }
        public LocalGenerationSettings GenerationDefaults
        {
            get
            {
                var options = ResourceOptions; var frequencies = new ResourceSiteFrequency[options.Count];
                for (int i = 0; i < frequencies.Length; i++) frequencies[i] = new(options[i].Key, options[i].Frequency);
                return new LocalGenerationSettings(relief, (int)surfaceLakeFrequency, (int)undergroundLakeFrequency,
                    (int)lakeSize, (int)caveFrequency, treePercent, resourcePercent, resources: frequencies);
            }
        }
        internal DungeonStory.World.Liquids.LiquidDefinition CompileLiquid(Converter<WorldItemSO, string> resolveItem)
        {
            if (liquidTypes == null) throw new ArgumentException("Missing liquid material list on " + name);
            var materials = new DungeonStory.World.Liquids.LiquidMaterialDefinition[liquidTypes.Length];
            for (int i = 0; i < materials.Length; i++)
                materials[i] = liquidTypes[i] ? liquidTypes[i].Compile(resolveItem) :
                    throw new ArgumentException("Missing liquid material on " + name);
            return new(materials, capacityPerCell, flowUnitsPerSecond, stepSeconds);
        }
        internal ResourceSiteDefinition[] CompileResourceDefinitions(Converter<WorldItemSO, string> resolveItem)
        {
            var sources = ResourceDefinitions(); var result = new ResourceSiteDefinition[sources.Count];
            for (int i = 0; i < result.Length; i++) result[i] = sources[i].Compile(resolveItem);
            return result;
        }
        private List<ResourceSiteDefinitionSO> ResourceDefinitions()
        {
            if (resourceRules == null) throw new ArgumentException("Missing resource generation rules on " + name);
            var indexed = new Dictionary<string, ResourceSiteDefinitionSO>(StringComparer.Ordinal);
            var result = new List<ResourceSiteDefinitionSO>();
            foreach (var rule in resourceRules)
            {
                if (rule == null || !rule.Definition) throw new ArgumentException("Missing resource generation definition on " + name);
                string id = rule.Definition.Id;
                if (indexed.TryGetValue(id, out var registered))
                { if (registered != rule.Definition) throw new ArgumentException("Different resource definitions share ID " + id); }
                else { indexed.Add(id, rule.Definition); result.Add(rule.Definition); }
            }
            return result;
        }
        public LocalTerrainProfile Compile(LocalGenerationSettings settings = null)
        {
            settings ??= GenerationDefaults;
            var liquid = CompileLiquid(item => item.Id);
            if (guaranteeStartingLandmarks || settings.SurfaceLakeFrequency != GenerationFrequency.None || settings.UndergroundLakeFrequency != GenerationFrequency.None)
            {
                if (!lakeLiquid) throw new ArgumentException("Lake generation requires a liquid reference on " + name);
                bool registered = false;
                foreach (var material in liquid.Materials) registered |= material.FluidKind == lakeLiquid.Id;
                if (!registered) throw new ArgumentException("Lake liquid is absent from the material list on " + name);
            }
            _ = ResourceDefinitions();
            var rules = new ResourceSiteGenerationRule[resourceRules.Length];
            for (int i = 0; i < rules.Length; i++) rules[i] = resourceRules[i].Compile();
            return new LocalTerrainProfile(settings.MapSize?.UndergroundDepth ?? surface, settings.Relief, lakeWidth, lakeHeight, capacityPerCell,
                rules, 0, 0, settings.CaveFrequency != GenerationFrequency.None ? new LocalCaveProfile(1, caveWidth, cavePassageHeight, caveSurfaceCover) : null, settings, guaranteeStartingLandmarks);
        }
    }
}
