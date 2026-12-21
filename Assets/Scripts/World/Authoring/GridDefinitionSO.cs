using DungeonStory.World.Spatial;
using DungeonStory.World.Construction;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Runes;
using DungeonStory.World.Runtime;
using System.Collections.Generic;
using System;
using UnityEngine;
using DungeonStory.World.TerrainGeneration;

namespace DungeonStory.World.Authoring
{
    //////////////////////////////
    // 타입 정의 영역
    //////////////////////////////
    [CreateAssetMenu(menuName = "DungeonStory/World/Grid Definition")]
    public sealed class GridDefinitionSO : ScriptableObject
    {
        [Serializable] private struct CellRegion { public RectInt bounds; public TerrainKind terrain; public CellArea area; }
        [SerializeField] private CellRegion[] cellRegions = Array.Empty<CellRegion>();
        [SerializeField] private LocalTerrainProfileSO terrainGeneration;
        internal bool GeneratesTerrain => terrainGeneration;
        internal LocalTerrainProfileSO TerrainProfile => terrainGeneration;
        internal int Width => width;
        internal LocalMapSize DefaultMapSize => new LocalMapSize(width, terrainGeneration.Surface);
        [SerializeField] private WorldContentCatalogSO content;
        [SerializeField] private RuneCatalogSO runeCatalog;
        [SerializeField] private WorldSiteArtSO appearance;
        [SerializeField] private StairwaySO[] stairways = Array.Empty<StairwaySO>();
        internal int StairwayCount => stairways?.Length ?? throw new ArgumentException("Missing stairway list on " + name);
        internal StairwaySO ReadStairway(int index) => stairways[index]
            ? stairways[index] : throw new ArgumentException("Missing stairway definition on " + name);
        [SerializeField] private float outdoorTemperature = 20;
        [SerializeField, Range(0, 100)] private float outdoorLight = 70;
        [SerializeField] private DungeonStory.World.Presentation.SandboxSettingsSO sandboxSettings;
        internal DungeonStory.World.Presentation.SandboxSettingsSO SandboxSettings => sandboxSettings
            ? sandboxSettings : throw new InvalidOperationException("World definition requires sandbox settings: " + name);
        [SerializeField] private DungeonStory.World.Presentation.WorldParticleStyleSO livingParticles;
        internal DungeonStory.World.Presentation.WorldParticleStyleSO LivingParticles => livingParticles;
        [SerializeField] private DungeonStory.World.Presentation.WeaponEffectsSO weaponEffects;
        internal DungeonStory.World.Presentation.WeaponEffectsSO WeaponEffects => weaponEffects;
        [SerializeField] private DungeonStory.World.Presentation.CharacterAppearanceCatalogSO characterAppearance;
        internal DungeonStory.World.Presentation.CharacterAppearanceCatalogSO CharacterAppearance => characterAppearance
            ? characterAppearance : throw new InvalidOperationException("World definition requires a character appearance catalog: " + name);
        internal WorldSiteArtSO Appearance => WorldSiteArtSO.Resolve(appearance);
        internal WorldContentCatalogSO Content => content;
        internal string ItemDisplayName(string id) => content ? content.ItemDisplayName(id) : id;
        internal IEnumerable<string> FluidOrigins => content == null ? Array.Empty<string>() : content.FluidOrigins;
        internal IEnumerable<string> FluidQualities => content == null ? Array.Empty<string>() : content.FluidQualities;
        [SerializeField] private TraversalProfileSO[] traversalProfiles = Array.Empty<TraversalProfileSO>();
        [SerializeField] private DoorAccessSO[] doorProfiles = Array.Empty<DoorAccessSO>();
        internal ReadOnlySpan<TraversalProfileSO> TraversalProfiles => traversalProfiles;
        [SerializeField] private BuilderProfileSO[] builderProfiles = Array.Empty<BuilderProfileSO>();
        internal ReadOnlySpan<BuilderProfileSO> BuilderProfiles => builderProfiles;
        internal ReadOnlySpan<DoorAccessSO> DoorProfiles => doorProfiles;
        [Serializable] private struct OutdoorGasSetting
        {
            public EnvironmentChannelSO channel;
            [Range(0, 100)] public float concentration;
        }
        [SerializeField] private OutdoorGasSetting[] outdoorGases = Array.Empty<OutdoorGasSetting>();

        private RuneCatalog CompileRuneCatalog()
        {
            if (!runeCatalog) return RuneDefaultCatalogFactory.CreateDefaultDemoCatalog();
            if (!content) throw new ArgumentException("Rune catalog requires a world content catalog on " + name);
            return runeCatalog.Compile(content.RequireRegisteredItem, content.RequireRegisteredTag, content.RequireChannel);
        }

        internal GridWorld EnsureRuneWorkshop(GridWorld world, bool isRestore = false, int? seed = null)
        {
            if (world.HasRuneWorkshop) return world;
            uint workshopSeed = unchecked((uint)(seed ?? world.Campaign.Region?.Seed ?? 1));
            world.ConfigureRunes(CompileRuneCatalog(), workshopSeed, grantStarterKit: !isRestore);
            return world;
        }

        public GridWorld CreateWorld(IReadOnlyList<EnvironmentModuleFactory> moduleFactories = null)
            => CreateWorld(moduleFactories, out _);

        internal GridWorld CreateWorld(IReadOnlyList<EnvironmentModuleFactory> moduleFactories, out EnvironmentStepInputs inputs)
            => CreateWorld(moduleFactories, out inputs, isRestore: false);

        internal GridWorld CreateWorld(IReadOnlyList<EnvironmentModuleFactory> moduleFactories, out EnvironmentStepInputs inputs, bool isRestore)
            => EnsureRuneWorkshop(Factory().Create(width, Height, new CellData(terrain, area), moduleFactories, out inputs), isRestore);

        internal GridWorld CreateForStart(int seed, DungeonStory.World.WorldMap.HexCoord home,
            IReadOnlyList<EnvironmentModuleFactory> factories, out EnvironmentStepInputs inputs)
            => EnsureRuneWorkshop(Factory().Create(width, Height, new CellData(terrain, area), factories, out inputs, seed, home), seed: seed);

        internal void ValidateGeneration(int seed, DungeonStory.World.WorldMap.HexCoord home, TerrainStartFootprint start, LocalGenerationSettings settings)
            => Factory().ValidateGeneration(width, Height, seed, home, start, settings);

        internal GridWorld CreateForStart(int seed, DungeonStory.World.WorldMap.HexCoord home,
            TerrainStartFootprint start, out LocalTerrainResult generated, out EnvironmentStepInputs inputs, LocalGenerationSettings settings = null)
            => EnsureRuneWorkshop(Factory().CreateForStart(width, Height, new CellData(terrain, area), seed, home,
                start, out generated, out inputs, settings), seed: seed);

        internal GridWorld CreateWorld(int width, int height, CellData cell, IReadOnlyList<EnvironmentModuleFactory> moduleFactories = null, int? seed = null)
            => EnsureRuneWorkshop(Factory().Create(width, height, cell, moduleFactories, out _, seed), seed: seed);

        private LocalWorldFactory Factory() => new(content, terrainGeneration, builderProfiles,
            Array.ConvertAll(cellRegions, r => new LocalCellRegion(r.bounds, new CellData(r.terrain, r.area))),
            Array.ConvertAll(outdoorGases ?? throw new ArgumentException("Missing outdoor gas list."),
                gas => new LocalOutdoorGas(gas.channel, gas.concentration)), name, outdoorTemperature, outdoorLight);

        [SerializeField, Min(1)] private int width = 12;
        [SerializeField, Min(1)] private int floorCount = 3;
        [SerializeField, Min(1)] private int cellsPerFloor = 3;
        [SerializeField, Min(0.01f)] private float cellWidth = 1;
        [SerializeField, Min(0.01f)] private float cellHeight = 1;
        [SerializeField] private TerrainKind terrain = TerrainKind.Ground;
        [SerializeField] private CellArea area = CellArea.Interior;
        public int Height => floorCount > 0 && cellsPerFloor > 0
            ? checked(floorCount * cellsPerFloor) : throw new ArgumentOutOfRangeException(nameof(floorCount), "Floor dimensions must be positive.");
        public float CellWidth => cellWidth;
        public float CellHeight => cellHeight;
    }
}
