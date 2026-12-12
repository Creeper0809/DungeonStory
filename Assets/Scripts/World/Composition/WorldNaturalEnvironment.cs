using System;
using System.Collections.Generic;
using DungeonStory.World.Liquids;
using DungeonStory.World.ResourceSites;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Runtime
{
    // Immutable creation input; runtime quantities belong to LiquidSimulation/ResourceSiteSystem.
    public sealed class NaturalEnvironmentSetup
    {
        private readonly LiquidDefinition liquid;
        private readonly LiquidCellVolume[] water;
        private readonly ResourceSiteDefinition[] definitions;
        private readonly ResourceSitePlacement[] sites;
        public NaturalEnvironmentSetup(LiquidDefinition liquid, IReadOnlyList<LiquidCellVolume> water,
            IReadOnlyList<ResourceSiteDefinition> definitions, IReadOnlyList<ResourceSitePlacement> sites)
        {
            this.liquid = liquid ?? throw new ArgumentNullException(nameof(liquid));
            this.water = Copy(water); this.definitions = Copy(definitions); this.sites = Copy(sites);
        }
        private static T[] Copy<T>(IReadOnlyList<T> values)
        {
            if (values == null) return Array.Empty<T>();
            var copy = new T[values.Count]; for (int i = 0; i < copy.Length; i++) copy[i] = values[i]; return copy;
        }
        internal void Initialize(GridWorld world) => world.InitializeNaturalEnvironment(liquid, water, definitions, sites);
    }

    public sealed partial class GridWorld
    {
        private LiquidSimulation liquids;
        private ResourceSiteSystem resourceSites;
        private NaturalSourceReceiver naturalSourceReceiver;
        private SurfacePrecipitationSimulation surfacePrecipitation;
        private Func<CellCoord, float> precipitationTemperature;
        private readonly NaturalIntakeAccess naturalIntakeAccess = new NaturalIntakeAccess();
        private string naturalDrinkingWater, naturalDrinkingFluid;
        public ILiquidQuery Liquids => liquids?.Query;
        public ISurfacePrecipitationQuery SurfacePrecipitation => surfacePrecipitation?.Query;
        internal void ConfigureNaturalIntake(string item, string fluidKind)
        {
            bool registered = false;
            foreach (var known in Facilities.ItemIds) if (known == item) { registered = true; break; }
            if (ticking || naturalDrinkingWater != null || liquids == null || !registered || !Facilities.AcceptsCountedItem(item) ||
                !liquids.TryReadMaterial(fluidKind, out _))
                throw new InvalidOperationException("Natural intake needs a registered counted item and an unbound liquid world.");
            var intake = naturalIntakeAccess.Bind(Grid, Navigation, liquids, item, fluidKind);
            workforce.BindCollectionSources(new NaturalWaterSupplies(intake));
            naturalDrinkingWater = item;
            naturalDrinkingFluid = fluidKind;
        }
        internal void ConfigureSurfacePrecipitation(SurfacePrecipitationDefinition definition) =>
            BindSurfacePrecipitation(new SurfacePrecipitationSimulation(Grid,
                liquids ?? throw new InvalidOperationException("Precipitation needs a natural liquid owner."), definition));
        private void BindSurfacePrecipitation(SurfacePrecipitationSimulation value)
        {
            if (ticking || surfacePrecipitation != null) throw new InvalidOperationException("Surface precipitation is already bound or running.");
            surfacePrecipitation = value ?? throw new ArgumentNullException(nameof(value));
            precipitationTemperature = cell => Environment.Query.TryGetValue(
                DungeonStory.World.Environment.EnvironmentChannels.Temperature, cell, out var temperature)
                ? temperature : throw new InvalidOperationException("Missing surface temperature at " + cell);
        }
        public IReadOnlyList<ResourceSiteView> NaturalResourceSites => resourceSites?.Sites ?? Array.Empty<ResourceSiteView>();
        public IReadOnlyList<ResourceSiteDefinition> NaturalResourceDefinitions => resourceSites?.Definitions ?? Array.Empty<ResourceSiteDefinition>();

        // Creation command: a candidate is validated before it is connected to the running world.
        public void InitializeNaturalEnvironment(LiquidDefinition definition, IReadOnlyList<LiquidCellVolume> water,
            IReadOnlyList<ResourceSiteDefinition> resources, IReadOnlyList<ResourceSitePlacement> sites)
        {
            if (ticking || liquids != null || SimulatedWorkSeconds != 0)
                throw new InvalidOperationException("Natural environment must be initialized once, before world advancement.");
            if (resources == null || sites == null) throw new ArgumentNullException(resources == null ? nameof(resources) : nameof(sites));
            var candidate = new LiquidSimulation(Grid, definition, water);
            foreach (var material in definition.Materials)
            {
                bool registered = false;
                foreach (string item in Facilities.ItemIds) if (item == material.FluidKind) { registered = true; break; }
                if (!registered || !Facilities.AcceptsCountedItem(material.FluidKind))
                    throw new ArgumentException("Natural liquid requires a registered counted item: " + material.FluidKind);
            }
            var points = new ResourceSiteSystem();
            foreach (var resource in resources)
                if (!points.RegisterDefinition(resource)) throw new ArgumentException("Invalid or duplicate natural resource definition.");
            foreach (var site in sites)
                if (!Grid.Contains(site.Cell) || !points.TryAdd(site.Id, site.DefinitionId, site.Cell))
                    throw new ArgumentException("Invalid natural resource site: " + site.Id);
            ValidateSourceMaterials(candidate, points);
            simulation.RegisterEnvironmentModule(candidate);
            BindNaturalEnvironment(candidate, points);
        }
        private void BindNaturalEnvironment(LiquidSimulation liquid, ResourceSiteSystem sites)
        {
            if (liquid == null && sites == null) return;
            if (liquid == null || sites == null || liquids != null) throw new InvalidOperationException("Incomplete natural environment binding.");
            ValidateSourceMaterials(liquid, sites);
            liquids = liquid; resourceSites = sites; naturalSourceReceiver = new NaturalSourceReceiver(liquid);
            simulation.BindFluidMedium(liquid);
            FacilitySimulation.BindNaturalResources(sites, liquid);
            actors.BindImmersion(liquid.DepthAt, ReadImmersionPosture);
        }
        private static void ValidateSourceMaterials(LiquidSimulation liquid, ResourceSiteSystem sites)
        {
            foreach (var definition in sites.Definitions)
                if (definition.EmitsLiquid && !liquid.TryReadMaterial(definition.ResourceKind, out _))
                    throw new ArgumentException("Natural source uses an unregistered liquid material: " + definition.Id + "/" + definition.ResourceKind);
        }
        private void AdvanceNaturalSources(double seconds)
        {
            if (liquids == null || seconds <= 0) return;
            resourceSites.EmitSources(seconds, naturalSourceReceiver);
            surfacePrecipitation?.Advance(seconds, Weather, precipitationTemperature);
            FacilitySimulation.RefreshImmersion();
        }
        private sealed class NaturalSourceReceiver : IResourceSourceReceiver
        {
            private readonly ILiquidTransfer liquid;
            internal NaturalSourceReceiver(ILiquidTransfer liquid) => this.liquid = liquid;
            public bool AcceptsFluid(string fluidKind) => liquid.TryReadMaterial(fluidKind, out _);
            public int CapacityPerCell => liquid.CapacityPerCell;
            public int UnitsAt(CellCoord cell) => liquid.UnitsAt(cell);
            public int DepositCapacity(CellCoord cell, string fluidKind) => liquid.DepositCapacity(cell, fluidKind);
            public bool TryDeposit(CellCoord cell, string fluidKind, int units) => liquid.TryDeposit(cell, fluidKind, units);
        }
    }
}
