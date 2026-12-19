using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Authoring;
using DungeonStory.World.Construction;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Industry;
using DungeonStory.World.ResourceSites;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using DungeonStory.World.TerrainGeneration;
using DungeonStory.World.WorldMap;
using UnityEngine;

namespace DungeonStory.World
{
    public readonly struct LocalCellRegion
    {
        public RectInt Bounds { get; }
        public CellData Cell { get; }
        public LocalCellRegion(RectInt bounds, CellData cell) { Bounds = bounds; Cell = cell; }
    }

    public readonly struct LocalOutdoorGas
    {
        public EnvironmentChannelSO Channel { get; }
        public float Concentration { get; }
        public LocalOutdoorGas(EnvironmentChannelSO channel, float concentration)
        { Channel = channel; Concentration = concentration; }
    }

    // Assembles local simulation inputs. No camera, appearance, Tilemap or scene references.
    public sealed class LocalWorldFactory
    {
        private readonly WorldContentCatalogSO content;
        private readonly LocalTerrainProfileSO generation;
        private readonly BuilderProfileSO[] builders;
        private readonly LocalCellRegion[] regions;
        private readonly LocalOutdoorGas[] gases;
        private readonly string sourceName;
        private readonly float outdoorTemperature, outdoorLight;

        public LocalWorldFactory(WorldContentCatalogSO content, LocalTerrainProfileSO generation,
            IReadOnlyList<BuilderProfileSO> builders, IReadOnlyList<LocalCellRegion> regions,
            IReadOnlyList<LocalOutdoorGas> gases, string sourceName, float outdoorTemperature = 20, float outdoorLight = 70)
        {
            if (builders == null || content == null && builders.Count != 0)
                throw new ArgumentException("Builder profiles must reference skills in a world content catalog.");
            this.content = content; this.generation = generation;
            this.builders = builders.ToArray(); this.regions = regions.ToArray();
            this.gases = gases.ToArray(); this.sourceName = sourceName;
            _ = new EnvironmentStepInputs(outdoorTemperature, outdoorLight);
            this.outdoorTemperature = outdoorTemperature; this.outdoorLight = outdoorLight;
        }

        public void ValidateGeneration(int width, int height, int seed, HexCoord home,
            TerrainStartFootprint start, LocalGenerationSettings settings)
        {
            var dimensions = GenerationDimensions(width, height, settings);
            if (!generation) return;
            var profile = generation.Compile(settings);
            try { LocalTerrainGenerator.Generate(seed, FormattableString.Invariant($"home/{home.Q}/{home.R}"), dimensions.width, dimensions.height, profile, start); }
            catch (ArgumentException error)
            { throw new ArgumentException("지형을 만들 공간이 부족합니다. 맵 크기나 지형 설정을 조정해주세요.", error); }
        }

        public GridWorld CreateForStart(int width, int height, CellData cell, int seed, HexCoord home,
            TerrainStartFootprint start, out LocalTerrainResult generated, out EnvironmentStepInputs inputs,
            LocalGenerationSettings settings = null)
        {
            var dimensions = GenerationDimensions(width, height, settings);
            generated = generation ? LocalTerrainGenerator.Generate(seed, FormattableString.Invariant($"home/{home.Q}/{home.R}"),
                dimensions.width, dimensions.height, generation.Compile(settings), start) : null;
            return CreateGenerated(dimensions.width, dimensions.height, cell, null, out inputs, seed, home, generated);
        }

        public GridWorld Create(int width, int height, CellData cell, IReadOnlyList<EnvironmentModuleFactory> modules,
            out EnvironmentStepInputs inputs, int? seed = null, HexCoord? home = null)
            => CreateGenerated(width, height, cell, modules, out inputs, seed, home, null);

        private GridWorld CreateGenerated(int width, int height, CellData cell, IReadOnlyList<EnvironmentModuleFactory> modules,
            out EnvironmentStepInputs inputs, int? seed, HexCoord? home, LocalTerrainResult generated)
        {
            CellData[] initial = generated?.CopyCells();
            if (initial == null && regions.Length > 0)
            {
                initial = new CellData[checked(width * height)];
                Array.Fill(initial, cell);
                foreach (var region in regions)
                {
                    var bounds = region.Bounds;
                    if (bounds.width <= 0 || bounds.height <= 0 || bounds.xMin < 0 || bounds.yMin < 0 || bounds.xMax > width || bounds.yMax > height)
                        throw new ArgumentException("Cell region exceeds the initial grid: " + bounds);
                    for (int y = bounds.yMin; y < bounds.yMax; y++)
                        for (int x = bounds.xMin; x < bounds.xMax; x++) initial[y * width + x] = region.Cell;
                }
            }
            NaturalEnvironmentSetup natural = null;
            if (generation && content == null) throw new ArgumentException("Natural terrain requires a world content catalog.");
            if (generation)
            {
                var water = new DungeonStory.World.Liquids.LiquidCellVolume[generated?.Lakes.Count ?? 0];
                string lakeFluid = generation.LakeLiquid ? content.RequireRegisteredItem(generation.LakeLiquid) : null;
                for (int i = 0; i < water.Length; i++) water[i] = new DungeonStory.World.Liquids.LiquidCellVolume(generated.Lakes[i].Cell, lakeFluid, generated.Lakes[i].Units);
                var sites = new ResourceSitePlacement[generated?.Sites.Count ?? 0];
                for (int i = 0; i < sites.Length; i++)
                {
                    var site = generated.Sites[i];
                    sites[i] = new ResourceSitePlacement(site.InstanceKey, site.DefinitionKey, site.Cell);
                }
                natural = new NaturalEnvironmentSetup(generation.CompileLiquid(content.RequireRegisteredItem), water,
                    generation.CompileResourceDefinitions(content.RequireRegisteredItem), sites);
            }
            var candidate = content == null ? new GridWorld(width, height, cell, moduleFactories: modules, initialCells: initial)
                : content.CreateNewGame(width, height, cell, modules, builders, seed, home, initial, natural);
            var outdoor = new List<OutdoorGas>();
            foreach (var gas in gases)
            {
                if (!content) throw new ArgumentException($"Outdoor gas settings on {sourceName} require a world content catalog.");
                outdoor.Add(new OutdoorGas(content.RequireChannel(gas.Channel), gas.Concentration));
            }
            inputs = candidate.ReadEnvironmentInputs(new EnvironmentStepInputs(outdoorTemperature, outdoorLight, outdoorGases: outdoor));
            if (generated != null) candidate.InitializeLighting(inputs);
            else candidate.Environment.ValidateStep(0, inputs);
            return candidate;
        }

        private (int width, int height) GenerationDimensions(int width, int height, LocalGenerationSettings settings)
        {
            if (settings?.MapSize == null) return (width, height);
            if (!generation) throw new InvalidOperationException("Map size selection requires generated terrain.");
            return (settings.MapSize.Width, checked(height - generation.Surface + settings.MapSize.UndergroundDepth));
        }

    }
}
