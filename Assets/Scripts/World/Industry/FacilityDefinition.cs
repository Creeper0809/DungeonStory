using System;
using DungeonStory.World.Inventory;
using System.Collections.Generic;
using DungeonStory.World.Spatial;
using DungeonStory.World.Environment;
using DungeonStory.World.Construction;
using DungeonStory.World.Production;

namespace DungeonStory.World.Industry
{
    public enum FacilityFrameStyle { None, Timber, Masonry, Metal }
    public enum TransportRole { None, Storage, Ejector, Belt, BeltSorter, FluidSource, Pipe, PipeSorter, FluidSink, Processor }

    public readonly struct FacilityResearchStation
    {
        public string Id { get; }
        public double WorkRate { get; }
        public IReadOnlyList<string> Tags { get; }
        internal FacilityResearchStation(string id, double workRate, IReadOnlyList<string> tags)
        { Id = id; WorkRate = workRate; Tags = tags; }
    }

    // Local port masks use the four counter-clockwise directions, starting at right.
    public sealed class FacilityDefinition : IConstructionBlueprint
    {
        internal const int AllPorts = 15, Forward = 1, Branch = 2, Rear = 4;
        public string Id { get; }
        public TransportRole Transport { get; }
        internal FacilityTransportStrategy TransportStrategy { get; }
        public bool IsConveyor => TransportStrategy.IsConveyor;
        public bool IsDispatchStorage => TransportStrategy.IsDispatchStorage;
        public bool CanConfigureDispatch => TransportStrategy.CanConfigureDispatch;
        public PortMedium? FilterMedium => TransportStrategy.FilterMedium;
        public int DefaultOutputSide => TransportStrategy.DefaultOutputSide;
        public int? FilteredOutputSide => TransportStrategy.FilteredOutputSide;
        public int Seats { get; }
        private readonly FacilitySeatLayout seatLayout;

        internal bool TryReadSeatPosition(CellCoord origin, int rotation, int slot, out CellCoord cell, out float offsetX)
            => seatLayout.TryRead(origin, rotation, slot, out cell, out offsetX);

        public bool AllowsWaterPlacement { get; }
        public FacilityImmersionDefinition Immersion { get; }
        public FacilityLiquidTransferDefinition LiquidTransfer { get; }
        public FacilityServiceDischarge ServiceDischarge { get; }
        public FacilityServiceResources ServiceResources { get; }
        public FacilityStockExport StockExport { get; }
        public double StockExposureFactor { get; }
        internal double MaximumOutputPollutionConcentration { get; }
        public DrainageControlDefinition DrainageControl { get; }
        public FacilityExtractionDefinition Extraction { get; }
        public ThermalControlDefinition ThermalControl { get; }
        public FacilityFurnishingDefinition Furnishing { get; }
        public FacilityCombustionDefinition Combustion { get; private set; }
        public FacilityDurabilityDefinition Durability { get; private set; }
        public FacilitySprinklerDefinition Sprinkler { get; }
        internal int WorkDemand { get; }
        internal bool IsMedicalBed { get; }
        public double ResearchWorkRate { get; }
        public IReadOnlyList<string> ResearchTags { get; }
        public string ServiceTag { get; }
        public IReadOnlyList<string> MealTags { get; }
        public IReadOnlyList<FacilityInteraction> Interactions { get; }
        public FacilityInteraction Interaction => Interactions.Count == 0 ? null : Interactions[0];
        public FacilityInteraction FindInteraction(FacilityInteractionKind kind)
        {
            foreach (var interaction in Interactions) if (interaction.Kind == kind) return interaction;
            return null;
        }
        public string InteractionStationId(string facilityId, FacilityInteractionKind kind)
        {
            FacilityInteraction match = null;
            foreach (var interaction in Interactions)
                if (interaction.Kind == kind)
                {
                    if (match != null) return null;
                    match = interaction;
                }
            return match == null ? null : InteractionStationId(facilityId, match);
        }
        public string InteractionStationId(string facilityId, FacilityInteraction interaction) =>
            interaction.Kind == FacilityInteractionKind.Shelf || interaction.Kind == FacilityInteractionKind.Checkout
                ? $"service:{facilityId.Length}:{facilityId}:{interaction.Key}" : facilityId;
        internal int Capacity { get; }
        public int FluidCapacity { get; }
        internal int PrimaryFluidInputs { get; }
        internal int PrimaryFluidOutputs { get; }
        internal IReadOnlyList<FacilityReservoirDefinition> AdditionalReservoirs { get; }
        internal FluidIntake FluidIntake { get; }
        internal FluidTreatment PollutionCapture { get; }
        internal string PollutionCaptureFluid { get; }
        private Predicate<string> RecipeFluidFilter { get; }
        internal FluidStock CreateTank() => FluidCapacity > 0
            ? new FluidStock(FluidCapacity, intake: FluidIntake, acceptsKind: RecipeFluidFilter, pollutionCapacity: PollutionCapture?.PollutionCapacity ?? 0) : null;
        internal int ProductionCapacity(FacilityRecipe recipe)
        {
            int capacity = 0;
            foreach (var row in recipe.Outputs) if (row.item == recipe.Product) { capacity = Capacity; break; }
            if (recipe.Fluids != null)
                foreach (var output in recipe.Fluids.Outputs)
                    if (output.Kind == recipe.Product)
                    {
                        if (output.Reservoir == FluidExchange.PrimaryReservoir) capacity = checked(capacity + FluidCapacity);
                        else foreach (var reservoir in AdditionalReservoirs) if (reservoir.Key == output.Reservoir) capacity = checked(capacity + reservoir.Capacity);
                    }
            return capacity;
        }
        internal DefenseWeapon Weapon { get; }
        public TrapFrameDefinition TrapFrame { get; }
        public bool HasDefense => Weapon != null || TrapFrame != null;
        public int CoreCapacity { get; }
        internal PrisonWorkshop Prison { get; }
        public int PrisonCapacity => Prison?.Places ?? 0;
        public IReadOnlyList<ConstructionMaterial> PrisonWorkInputs => Prison?.Work.Inputs ?? Array.Empty<ConstructionMaterial>();
        public IReadOnlyList<ConstructionMaterial> PrisonWorkOutputs => Prison?.Work.Outputs ?? Array.Empty<ConstructionMaterial>();
        public double PrisonWorkSeconds => Prison?.Work.Seconds ?? 0;
        public string PrisonWorkFormula => Prison?.WorkPerformance;
        public string PrisonSecondarySkill => Prison?.SecondaryWorkSkill;
        public string PrisonWorkProduct => Prison?.Product;
        internal IReadOnlyList<ProductionRefillDefinition> ProductionPlans { get; }
        public int Generation => Network.Generation;
        public int Demand => Network.Demand;
        public string Product { get; }
        public Footprint Shape { get; }
        public BuildSpecification Construction { get; private set; }
        public string FrameMaterialId { get; private set; }
        public int FrameUnits { get; private set; }
        public FacilityFrameStyle FrameStyle { get; private set; }
        public IReadOnlyList<FacilityDefinition> MaterialChoices { get; private set; } = Array.Empty<FacilityDefinition>();

        // Built once before catalog registration. A material changes only the frame, never the
        // facility identity, recipes, footprint, unlocks, or interaction addresses.
        internal FacilityDefinition WithFrames(string original, int units,
            IReadOnlyList<(string Item, FacilityFrameStyle Style, BuildSpecification Build,
                FacilityDurabilityDefinition Durability, FacilityCombustionDefinition Combustion)> choices)
        {
            var variants = new FacilityDefinition[choices.Count];
            var view = Array.AsReadOnly(variants);
            FacilityDefinition primary = null;
            for (int i = 0; i < choices.Count; i++)
            {
                var choice = choices[i];
                var copy = (FacilityDefinition)MemberwiseClone();
                copy.FrameMaterialId = choice.Item;
                copy.FrameUnits = units;
                copy.FrameStyle = choice.Style;
                copy.Construction = choice.Build;
                copy.Durability = choice.Durability;
                copy.Combustion = choice.Combustion;
                copy.MaterialChoices = view;
                variants[i] = copy;
                if (choice.Item == original) primary = copy;
            }
            return primary ?? throw new ArgumentException("Missing original frame for " + Id);
        }

        public bool TrySelectMaterial(string materialId, out FacilityDefinition definition)
        {
            if (string.IsNullOrEmpty(materialId) || materialId == FrameMaterialId)
            {
                definition = this;
                return true;
            }
            for (int i = 0; i < MaterialChoices.Count; i++)
                if (MaterialChoices[i].FrameMaterialId == materialId)
                {
                    definition = MaterialChoices[i];
                    return true;
                }
            definition = null;
            return false;
        }
        public bool RequiresProductionResident { get; }
        internal bool RequiresWaterBank => Recipe?.RequiresWaterBank == true;
        public IReadOnlyList<ItemServiceRule> ItemServices { get; }
        public double MinimumSaleCondition { get; }
        public int EquipmentReturnPriority { get; }
        internal IReadOnlyList<FacilityRecipe> ProductionRecipes { get; }
        public IReadOnlyList<ProductionRecipeOption> ProductionOptions { get; }
        internal FacilityRecipe Recipe { get; }
        internal FacilityRecipe FindProductionRecipe(string key)
        {
            for (int i = 0; i < ProductionRecipes.Count; i++)
            {
                var entry = ProductionRecipes[i];
                if (string.Equals(entry.Key, key, StringComparison.Ordinal)) return entry;
            }
            return null;
        }
        internal KitchenRecipes Kitchen { get; }
        public bool IsRestaurantKitchen => Kitchen != null;
        public bool PreparesMeals => Kitchen?.PreparesFood == true;
        public string DiningStationId(string facilityId) => IsDiningTable && Kitchen == null
            ? $"service:{facilityId.Length}:{facilityId}:DiningTable" : facilityId;
        public int BuffetTarget => Kitchen?.BuffetTarget ?? 0;
        public bool HasDiningService => IsDiningTable;
        public bool SupportsStageUpgrade { get; }
        public bool AllowsDyeing { get; }
        internal bool IsDiningTable { get; }
        public IReadOnlyList<ConstructionMaterial> RecipeInputs => Recipe?.Inputs ?? Array.Empty<ConstructionMaterial>();
        public IReadOnlyList<ConstructionMaterial> RecipeOutputs => Recipe?.Outputs ?? Array.Empty<ConstructionMaterial>();
        internal IReadOnlyList<FacilityEmission> Emissions { get; }
        internal bool UsesOperatingOutput { get; }
        internal bool OffersHauling { get; }
        internal IReadOnlyList<ConstructionMaterial> ReplenishmentTargets { get; }
        internal IReadOnlyList<ConstructionMaterial> DisposalTargets { get; }
        internal IEnumerable<string> CountedItems
        {
            get
            {
                if (TransportStrategy.InitialDispatchItem != null) yield return TransportStrategy.InitialDispatchItem;
                if (FuelItem != null) yield return FuelItem;
                if (LiquidTransfer != null) yield return LiquidTransfer.FluidKind;
                if (ServiceDischarge != null) yield return ServiceDischarge.Fluid;
                if (ServiceResources?.Fluid != null) yield return ServiceResources.Fluid;
                if (ServiceResources?.Product != null) yield return ServiceResources.Product;
                if (StockExport != null) yield return StockExport.Item;
                if (Sprinkler != null) yield return Sprinkler.Fluid;
                foreach (var item in Construction.Items) yield return item;
                foreach (var choice in MaterialChoices)
                    if (choice != this) yield return choice.FrameMaterialId;
                if (Durability?.Repair != null) foreach (var item in Durability.Repair.Items) yield return item;
                if (TrapFrame != null)
                    foreach (var payload in TrapFrame.AllowedPayloads) if (!payload.RequiresIdentity) yield return payload.ItemId;
                foreach (var row in DisposalTargets) yield return row.item;
                foreach (var recipe in ProductionRecipes)
                    foreach (var item in RecipeIngredients(recipe)) yield return item;
                if (Prison != null)
                    foreach (var item in RecipeItems(Prison.Work)) yield return item;
                if (Kitchen != null)
                    foreach (var menu in Kitchen.Menus)
                        foreach (var item in RecipeItems(Kitchen.Find(menu.Id))) yield return item;
            }
        }
        internal void ValidateFluidStorage(FacilityRecipe recipe)
        {
            if (recipe.Fluids == null) return;
            foreach (var row in FluidRequirements(recipe.Fluids))
            {
                int capacity = FluidCapacity; FluidIntake intake = FluidIntake;
                if (row.Reservoir != FluidExchange.PrimaryReservoir)
                {
                    FacilityReservoirDefinition found = null;
                    foreach (var reservoir in AdditionalReservoirs) if (reservoir.Key == row.Reservoir) { found = reservoir; break; }
                    if (found == null) throw new ArgumentException("Recipe references an unregistered reservoir on " + Id + ": " + row.Reservoir);
                    capacity = found.Capacity; intake = found.Intake;
                }
                if (capacity == 0 || Math.Max(row.InputUnits, row.Output.Units) > capacity ||
                    row.InputUnits > 0 && intake?.AllowsKind(row.InputKind) == false || row.Output.Units > 0 && intake?.AllowsKind(row.Output.Kind) == false)
                    throw new ArgumentException("Recipe fluid does not fit its reservoir on " + Id + ": " + row.Reservoir);
            }
        }
        private static IEnumerable<(string Reservoir, string InputKind, int InputUnits, FluidProduct Output)> FluidRequirements(FluidExchange plan)
        {
            foreach (var row in plan.Inputs) yield return (row.Reservoir, row.Kind, row.Units, default);
            foreach (var row in plan.Outputs) yield return (row.Reservoir, null, 0, row);
        }
        private static IEnumerable<string> RecipeItems(FacilityRecipe recipe)
        {
            foreach (var item in RecipeIngredients(recipe)) yield return item;
            foreach (var row in recipe.Outputs) yield return row.item;
            if (recipe.Fluids != null) foreach (var row in recipe.Fluids.Outputs) yield return row.Kind;
        }
        private static IEnumerable<string> RecipeIngredients(FacilityRecipe recipe)
        {
            if (recipe.Fluid != null) yield return recipe.Fluid;
            if (recipe.Fluids != null) foreach (var row in recipe.Fluids.Inputs) yield return row.Kind;
            foreach (var row in recipe.Inputs) yield return row.item;
        }
        internal string FuelItem { get; }
        internal double FuelSeconds { get; }
        private readonly string[] acceptedItems;
        internal bool AllowsItem(string item) => acceptedItems == null || Array.IndexOf(acceptedItems, item) >= 0;
        internal bool AcceptsStockTarget(string item, int target) =>
            Capacity > 0 && !IsConveyor && AllowsItem(item) && target >= 0 && target <= Capacity;
        public FacilityNetworkLayout Network { get; }
        internal CellCoord PortCell(CellCoord origin, int rotation, PortMedium medium, int side) => Network.PortCell(origin, rotation, medium, side);
        internal CellCoord WorldCell(CellCoord origin, int rotation, CellCoord offset) => Network.WorldCell(origin, rotation, offset);
        public Footprint ShapeAt(int rotation) => Network.ShapeAt(rotation);

        internal FacilityDefinition(string id, TransportRole transport = TransportRole.None,
            int capacity = 0, int fluidCapacity = 0, int seats = 0, int generation = 0, int demand = 0,
            int power = 0, int fluidIn = 0, int fluidOut = 0, int beltIn = 0, int beltOut = 0,
            OccupancyLayer layer = OccupancyLayer.Structure, string product = null, string ingredientFluid = null,
            string outputChannel = null, float outputStrength = 0, BuildSpecification build = null,
            IReadOnlyList<FacilityEmission> emissions = null, FacilityRecipe recipe = null, Footprint footprint = null,
            bool? offersHauling = null, string[] allowedItems = null, int powerPriority = 0, string fuelItem = null, double fuelSeconds = 0, CellCoord[] portCells = null,
            FluidIntake fluidIntake = null, FacilityTransportStrategy transportStrategy = null, DefenseWeapon weapon = null,
            int coreCapacity = 0, string serviceTag = null, FacilityInteraction interaction = null,
            IReadOnlyList<ConstructionMaterial> replenishmentTargets = null, KitchenRecipes kitchen = null, PrisonWorkshop prison = null,
            bool isMedicalBed = false, bool? requiresProductionResident = null,
            IReadOnlyList<FacilityRecipe> productionRecipes = null, double researchWorkRate = 0,
            IReadOnlyList<FacilityInteraction> interactions = null, IReadOnlyList<ProductionRefillDefinition> productionPlans = null,
            IReadOnlyList<ConstructionMaterial> disposalTargets = null, ThermalControlDefinition thermalControl = null, FacilityCombustionDefinition combustion = null,
            FacilityDurabilityDefinition durability = null, FacilitySprinklerDefinition sprinkler = null, FacilityFurnishingDefinition furnishing = null, TrapFrameDefinition trapFrame = null, FacilityLiquidTransferDefinition liquidTransfer = null, FacilityExtractionDefinition extraction = null, FacilityImmersionDefinition immersion = null, DrainageControlDefinition drainageControl = null, FacilityServiceDischarge serviceDischarge = null, double maximumOutputPollutionConcentration = double.PositiveInfinity, bool allowsWaterPlacement = false, IReadOnlyList<string> mealTags = null, IReadOnlyList<CellCoord> seatCells = null, bool diningService = false, IReadOnlyList<FacilityReservoirDefinition> reservoirs = null, IReadOnlyList<string> researchTags = null, IReadOnlyList<ItemServiceRule> itemServices = null, double minimumSaleCondition = .8, int equipmentReturnPriority = 0, FacilityServiceResources serviceResources = null, FacilityStockExport stockExport = null, double stockExposureFactor = 1, bool supportsStageUpgrade = false, bool allowsDyeing = false)
        {
            if (string.IsNullOrWhiteSpace(id) || capacity < 0 || fluidCapacity < 0 || generation < 0 || demand < 0 || seats < 0 ||
                powerPriority < 0 || !double.IsFinite(fuelSeconds) || (fuelItem == null ? fuelSeconds != 0 : string.IsNullOrWhiteSpace(fuelItem) || fuelSeconds <= 0 || generation == 0 || capacity == 0))
                throw new ArgumentException("Invalid facility definition: " + id);
            if (furnishing != null && furnishing.Slots.Count > capacity)
                throw new ArgumentException("Attachment slots require one retained stock space each: " + id);
            if (extraction != null && liquidTransfer?.Source == FacilityLiquidSource.ResourceSite)
                throw new ArgumentException("One facility cannot own two resource extraction consumers.");
            var itemServiceRules = new List<ItemServiceRule>();
            var serviceIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var service in itemServices ?? Array.Empty<ItemServiceRule>())
            {
                if (service == null || !serviceIds.Add(service.Id)) throw new ArgumentException("Missing or duplicate item service: " + id);
                itemServiceRules.Add(service);
            }
            ItemServices = itemServiceRules.AsReadOnly();
            if (!double.IsFinite(minimumSaleCondition) || minimumSaleCondition < 0 || minimumSaleCondition > 1) throw new ArgumentException("Invalid sale condition: " + id);
            MinimumSaleCondition = minimumSaleCondition;
            if (equipmentReturnPriority < 0) throw new ArgumentException("Invalid equipment return priority: " + id);
            EquipmentReturnPriority = equipmentReturnPriority;
            PrimaryFluidInputs = fluidIn; PrimaryFluidOutputs = fluidOut;
            var reservoirRows = new List<FacilityReservoirDefinition>();
            var reservoirKeys = new HashSet<string>(StringComparer.Ordinal);
            foreach (var reservoir in reservoirs ?? Array.Empty<FacilityReservoirDefinition>())
            {
                if (reservoir == null || !reservoirKeys.Add(reservoir.Key) || (fluidIn & reservoir.Inputs) != 0 || (fluidOut & reservoir.Outputs) != 0)
                    throw new ArgumentException("Duplicate reservoir key or overlapping fluid port ownership on " + id);
                reservoirRows.Add(reservoir); fluidIn |= reservoir.Inputs; fluidOut |= reservoir.Outputs;
            }
            AdditionalReservoirs = reservoirRows.AsReadOnly();
            Capacity = capacity; FluidCapacity = fluidCapacity;
            AllowsWaterPlacement = allowsWaterPlacement;
            LiquidTransfer=liquidTransfer; Extraction=extraction; Immersion=immersion;
            DrainageControl = drainageControl;
            if (double.IsNaN(maximumOutputPollutionConcentration) || maximumOutputPollutionConcentration < 0) throw new ArgumentOutOfRangeException(nameof(maximumOutputPollutionConcentration));
            MaximumOutputPollutionConcentration = maximumOutputPollutionConcentration;
            ServiceDischarge = serviceDischarge;
            if (!double.IsFinite(stockExposureFactor) || stockExposureFactor < 0 || stockExposureFactor > 1) throw new ArgumentException("Invalid stock containment.");
            ServiceResources = serviceResources; StockExport = stockExport; StockExposureFactor = stockExposureFactor;
            if (serviceResources != null && serviceDischarge != null) throw new ArgumentException("A service cannot have two completion resource owners.");
            if (serviceDischarge != null && (seats <= 0 || serviceDischarge.ToTank && fluidCapacity < serviceDischarge.Units))
                throw new ArgumentException("Service discharge requires seats and sufficient tank space: " + id);
            if (drainageControl != null && (liquidTransfer == null || liquidTransfer.Source != FacilityLiquidSource.Terrain))
                throw new ArgumentException("Drainage control requires terrain intake: " + id);
            if (liquidTransfer != null && (!liquidTransfer.TerrainOutlet || liquidTransfer.Source == FacilityLiquidSource.Tank) && fluidCapacity <= 0)
                throw new ArgumentException("Liquid tank transfer requires storage: " + id);
            if(liquidTransfer!=null && !liquidTransfer.TerrainOutlet && fluidCapacity<=0)throw new ArgumentException("A tank pump requires fluid storage.");
            FuelItem = fuelItem; FuelSeconds = fuelSeconds;
            ThermalControl = thermalControl; WorkDemand = demand; Furnishing = furnishing;
            Combustion = combustion;
            Durability = durability; Sprinkler = sprinkler;
            if (sprinkler != null && (fluidCapacity < sprinkler.Units || fluidIntake?.AllowsKind(sprinkler.Fluid) == false))
                throw new ArgumentException("Sprinkler requires a compatible tank with capacity for one pulse: " + id);
            if (!double.IsFinite(researchWorkRate) || researchWorkRate < 0) throw new ArgumentException("Invalid research rate: " + id);
            ResearchWorkRate = researchWorkRate;
            if (supportsStageUpgrade && !(researchWorkRate > 0))
                throw new ArgumentException("Stage upgrade requires a research work station: " + id);
            SupportsStageUpgrade = supportsStageUpgrade;
            AllowsDyeing = allowsDyeing;
            ResearchTags = RoomArrangementValues.Copy(researchTags);
            if (fluidIntake != null && fluidCapacity == 0) throw new ArgumentException("A fluid intake requires fluid storage: " + id);
            FluidIntake = fluidIntake;
            Weapon = weapon;
            TrapFrame = trapFrame;
            if (weapon != null && trapFrame != null) throw new ArgumentException("Choose one defense mechanism per facility.");
            if (coreCapacity < 0) throw new ArgumentOutOfRangeException(nameof(coreCapacity));
            CoreCapacity = coreCapacity;
            ServiceTag = serviceTag;
            MealTags = RoomArrangementValues.Copy(mealTags);
            if (isMedicalBed && (seats == 0 || footprint?.BlocksMovement == true))
                throw new ArgumentException("A medical bed needs accessible patient places: " + id);
            IsMedicalBed = isMedicalBed;
            acceptedItems = allowedItems == null ? null : (string[])allowedItems.Clone();
            Prison = prison;
            prison?.Work.ValidateStorage("Prison workshop " + id, capacity, AllowsItem, storesProducts: true);
            if (prison != null && footprint?.BlocksMovement == true)
                throw new ArgumentException("A prisoner must be able to enter the workshop footprint: " + id);
            var services = new List<FacilityInteraction>();
            if (interaction != null) services.Add(interaction);
            if (interactions != null) services.AddRange(interactions);
            var kinds = new HashSet<FacilityInteractionKind>();
            var interactionKeys = new HashSet<string>(StringComparer.Ordinal);
            foreach (var service in services)
            {
                if (service == null || !interactionKeys.Add(service.Key))
                    throw new ArgumentException("Missing or repeated interaction key on " + id);
                if (!kinds.Add(service.Kind) && (service.Kind == FacilityInteractionKind.Bed || service.Kind == FacilityInteractionKind.Tap))
                    throw new ArgumentException("A shared seat layout supports one bed or tap posture on " + id);
            }
            services.Sort((a, b) => { int kind = a.Kind.CompareTo(b.Kind); return kind != 0 ? kind : StringComparer.Ordinal.Compare(a.Key, b.Key); });
            Interactions = services.AsReadOnly();
            if (kinds.Contains(FacilityInteractionKind.Bed) && kinds.Contains(FacilityInteractionKind.Tap))
                throw new ArgumentException("A seat cannot simultaneously be a bed and a supply tap: " + id);
            foreach (var service in services)
            {
                interaction = service;
                if (interaction.Kind == FacilityInteractionKind.Shelf && (capacity == 0 || !AllowsItem(interaction.Item)))
                    throw new ArgumentException("Shelf storage must accept its merchandise: " + id);
                if (interaction.Kind != FacilityInteractionKind.Shelf && (seats == 0 || string.IsNullOrWhiteSpace(serviceTag)))
                    throw new ArgumentException("Interaction requires tagged service seats: " + id);
                if (interaction.Kind == FacilityInteractionKind.Tap && capacity == 0 && serviceResources?.UsesFluid != true)
                    throw new ArgumentException("A service tap needs a supply inventory: " + id);
            }
            TransportStrategy = transportStrategy ?? FacilityTransportStrategy.For(
                transport, id, beltOut, PrimaryFluidOutputs, AdditionalReservoirs.Count > 0);
            if (diningService && (seats <= 0 || capacity <= 0 || isMedicalBed || kinds.Contains(FacilityInteractionKind.Bed) ||
                kinds.Contains(FacilityInteractionKind.Tap) || IsConveyor || kitchen != null && kitchen.BuffetTarget <= 0))
                throw new ArgumentException("Dining service requires accessible seats and meal storage on " + id);
            IsDiningTable = diningService;
            OffersHauling = offersHauling ?? (IsDispatchStorage && seats == 0);
            if (equipmentReturnPriority > 0 && !OffersHauling) throw new ArgumentException("Equipment return storage must allow physical delivery: " + id);
            if (productionRecipes != null && (recipe != null || product != null))
                throw new ArgumentException("Supply either the production recipe list or a single recipe: " + id);
            if (productionRecipes == null)
            {
                recipe ??= product == null ? null : new FacilityRecipe(1, null,
                    new[] { new ConstructionMaterial(product, 1) }, ingredientFluid, 1);
                productionRecipes = recipe == null ? Array.Empty<FacilityRecipe>() : new[] { recipe };
            }
            if (productionRecipes.Count == 0)
            {
                ProductionRecipes = Array.Empty<FacilityRecipe>();
                ProductionOptions = Array.Empty<ProductionRecipeOption>();
            }
            else
            {
                var recipes = new FacilityRecipe[productionRecipes.Count];
                var options = new ProductionRecipeOption[recipes.Length];
                var keys = new HashSet<string>(StringComparer.Ordinal);
                HashSet<string> fluidKinds = null;
                for (int i = 0; i < recipes.Length; i++)
                {
                    var entry = productionRecipes[i] ?? throw new ArgumentException($"Missing recipe at index {i} on {id}.");
                    if (!keys.Add(entry.Key))
                        throw new ArgumentException($"Duplicate production recipe '{entry.Key}' on {id}.");
                    if (entry.Fluid != null)
                    {
                        if (FluidIntake != null && !FluidIntake.AllowsKind(entry.Fluid))
                            throw new ArgumentException($"Fluid intake on {id} rejects '{entry.Fluid}' for recipe '{entry.Key}'.");
                        fluidKinds ??= new HashSet<string>(StringComparer.Ordinal);
                        fluidKinds.Add(entry.Fluid);
                    }
                    if (entry.Treatment?.Buffered == true)
                    {
                        if (fluidCapacity <= 0) throw new ArgumentException("Buffered purification requires a tank: " + id);
                        var profile = entry.Treatment;
                        if (PollutionCapture != null && (PollutionCapture.WaterUnitsPerSecond != profile.WaterUnitsPerSecond ||
                            PollutionCapture.PollutionCapacity != profile.PollutionCapacity || PollutionCapture.OutputQuality != profile.OutputQuality || PollutionCaptureFluid != entry.Fluid))
                            throw new ArgumentException("Tank purification profiles disagree: " + id);
                        PollutionCapture = profile; PollutionCaptureFluid = entry.Fluid;
                    }
                    ValidateFluidStorage(entry);
                    if (entry.Fluids != null)
                        foreach (var row in FluidRequirements(entry.Fluids))
                            if (row.Reservoir == FluidExchange.PrimaryReservoir)
                            {
                                fluidKinds ??= new HashSet<string>(StringComparer.Ordinal);
                                if (row.InputUnits > 0) fluidKinds.Add(row.InputKind);
                                if (row.Output.Units > 0) fluidKinds.Add(row.Output.Kind);
                            }
                    entry.ValidateStorage($"Facility {id}, recipe {entry.Key}", capacity, AllowsItem, storesProducts: true, fluidCapacity: fluidCapacity);
                    recipes[i] = entry;
                    options[i] = new ProductionRecipeOption(entry);
                }
                ProductionRecipes = Array.AsReadOnly(recipes);
                ProductionOptions = Array.AsReadOnly(options);
                if (fluidKinds != null) RecipeFluidFilter = fluidKinds.Contains;
            }
            Recipe = ProductionRecipes.Count == 0 ? null : ProductionRecipes[0];
            foreach(var entry in ProductionRecipes)
            {
                if (entry.RequiresWaterBank != RequiresWaterBank)
                    throw new ArgumentException("Production recipes must agree on water-bank placement: " + id);
                if (entry.InputCount == 0 && entry.Fluid == null && (entry.Fluids == null || entry.Fluids.Inputs.Count == 0) && extraction == null && !entry.RequiresWaterBank)
                    throw new ArgumentException("Input-free recipes require a natural resource site or staffed water bank: " + id);
                if(extraction!=null && entry.Product!=extraction.ResourceKind)throw new ArgumentException("Extraction recipe does not match the site resource.");
            }
            if(extraction!=null && Recipe==null)throw new ArgumentException("Extraction requires a production recipe.");
            var planDefaults=new List<ProductionRefillDefinition>();var plannedKeys=new HashSet<string>(StringComparer.Ordinal);
            foreach(var plan in productionPlans??Array.Empty<ProductionRefillDefinition>())
            {
                var plannedRecipe=plan==null?null:FindProductionRecipe(plan.RecipeKey);
                if(plannedRecipe==null || !plannedKeys.Add(plan.RecipeKey) || FacilityProduction.NetUnits(plannedRecipe,plannedRecipe.Product)<=0 ||
                    plan.Scope==ProductionStockScope.Facility && plan.Target>ProductionCapacity(plannedRecipe))
                    throw new ArgumentException("Invalid automatic production recipe on "+id);
                planDefaults.Add(plan);
            }
            ProductionPlans=planDefaults.AsReadOnly();
            if (TransportStrategy.RequiresRecipe && Recipe == null)
                throw new ArgumentException("Product dispatch requires a recipe: " + id);
            if (fuelItem != null && !AllowsItem(fuelItem)) throw new ArgumentException("Storage rejects fuel: " + fuelItem);
            var effects = emissions == null ? new List<FacilityEmission>() : new List<FacilityEmission>(emissions);
            if (outputChannel != null) effects.Add(new FacilityEmission(outputChannel, outputStrength, 0, FacilityEmissionTrigger.Powered));
            foreach (var effect in effects)
                if (effect.Trigger == FacilityEmissionTrigger.Operating) UsesOperatingOutput = true;
            if (combustion?.OperatingExposurePerSecond > 0) UsesOperatingOutput = true;
            if (UsesOperatingOutput && Recipe == null && kitchen == null && prison == null && ResearchWorkRate <= 0 && thermalControl == null && liquidTransfer == null) throw new ArgumentException("An operating emission requires an active facility operation: " + id);
            Emissions = effects.AsReadOnly();
            Id = id; Transport = transport; Capacity = capacity; FluidCapacity = fluidCapacity; Seats = seats;
            Kitchen = kitchen;
            RequiresProductionResident = requiresProductionResident ?? kitchen?.PreparesFood == true;
            if (RequiresWaterBank && (!RequiresProductionResident || extraction != null))
                throw new ArgumentException("Water-bank recipes require direct resident production: " + id);
            if (ItemServices.Count > 0 && (!RequiresProductionResident || Recipe == null))
                throw new ArgumentException("Item servicing requires a staffed production workbench: " + id);
            if (requiresProductionResident.HasValue && Recipe == null && !(BuffetTarget > 0))
                throw new ArgumentException("Production staffing requires a processor or buffet: " + id);
            if (Kitchen != null)
            {
                if (!Kitchen.PreparesFood && RequiresProductionResident)
                    throw new ArgumentException("A prepared-food counter does not own cooking work: " + id);
                if (Interaction != null || Recipe != null && (!RequiresProductionResident || BuffetTarget > 0))
                    throw new ArgumentException("Shared processing requires a staffed, cook-to-order kitchen without interaction services: " + id);
                if (BuffetTarget > 0 && !IsDiningTable) throw new ArgumentException("A buffet counter needs dining seats: " + id);
                Kitchen.ValidateStorage(this);
                var processingFluids = RecipeFluidFilter;
                var cookingFluids = Kitchen.FluidFilter();
                RecipeFluidFilter = processingFluids == null ? cookingFluids : cookingFluids == null ? processingFluids :
                    fluid => processingFluids(fluid) || cookingFluids(fluid);
            }
            if(LiquidTransfer!=null && RecipeFluidFilter!=null)
            {
                var original=RecipeFluidFilter;
                RecipeFluidFilter=kind=>kind==LiquidTransfer.FluidKind||original(kind);
            }
            if (Sprinkler != null && RecipeFluidFilter != null)
            {
                var recipesAccept = RecipeFluidFilter;
                RecipeFluidFilter = kind => kind == Sprinkler.Fluid || recipesAccept(kind);
            }
            if (ServiceDischarge is { ToTank: true } && RecipeFluidFilter != null)
            {
                var recipesAccept = RecipeFluidFilter;
                RecipeFluidFilter = kind => kind == ServiceDischarge.Fluid || recipesAccept(kind);
            }
            if (TrapFrame != null && RecipeFluidFilter != null)
            {
                var trapFluids = new HashSet<string>(StringComparer.Ordinal);
                foreach (var payload in TrapFrame.AllowedPayloads) if (payload.IsFluid && !payload.RequiresIdentity) trapFluids.Add(payload.ItemId);
                if (trapFluids.Count > 0)
                { var existingFilter = RecipeFluidFilter; RecipeFluidFilter = kind => trapFluids.Contains(kind) || existingFilter(kind); }
            }
            ReplenishmentTargets = ValidateReplenishmentTargets(replenishmentTargets);
            DisposalTargets = ValidateReplenishmentTargets(disposalTargets, simultaneous: false);
            Product = Recipe?.Product;
            Construction = build ?? throw new ArgumentException("Facility construction must be explicitly defined: " + id);
            Shape = footprint ?? new Footprint(new[] { new CellCoord(0, 0) }, layer,
                layer == OccupancyLayer.Structure ? SupportRequirement.Floor : SupportRequirement.None);
            if (StockExport != null && (Capacity <= 0 || !OffersHauling || !AllowsItem(StockExport.Item)))
                throw new ArgumentException("Stock export needs matching storage and a hauling source: " + id);
            if (ServiceResources != null)
            {
                if (seats <= 0) throw new ArgumentException("Service resources need actual service seats: " + id);
                if (ServiceResources.UsesFluid)
                {
                    int TankCapacity(string key)
                    {
                        if (key == FluidExchange.PrimaryReservoir) return FluidCapacity;
                        foreach (var tank in AdditionalReservoirs) if (tank.Key == key) return tank.Capacity;
                        return 0;
                    }
                    if (TankCapacity(ServiceResources.InputReservoir) < ServiceResources.Units ||
                        TankCapacity(ServiceResources.OutputReservoir) < ServiceResources.Units)
                        throw new ArgumentException("Service resources need separate sized supply and wastewater tanks: " + id);
                    FluidIntake TankIntake(string key)
                    {
                        if (key == FluidExchange.PrimaryReservoir) return FluidIntake;
                        foreach (var tank in AdditionalReservoirs) if (tank.Key == key) return tank.Intake;
                        return null;
                    }
                    var serviceOutput = new FluidStock(TankCapacity(ServiceResources.OutputReservoir), intake: TankIntake(ServiceResources.OutputReservoir));
                    if (TankIntake(ServiceResources.InputReservoir)?.AllowsKind(ServiceResources.Fluid) == false ||
                        !serviceOutput.CanFill(ServiceResources.Fluid, new FluidLot(null, null, ServiceResources.Units, ServiceResources.PollutionMass)))
                        throw new ArgumentException("Service reservoir intake rejects the authored fluid exchange: " + id);
                }
                else if (Capacity < ServiceResources.ProductUnits || !AllowsItem(ServiceResources.Product))
                    throw new ArgumentException("Service resources need matching product storage: " + id);
            }
            foreach (var effect in effects)
            {
                bool onFootprint = false;
                for (int i = 0; i < Shape.Count; i++) if (Shape.GetOffset(i) == effect.LocalCell) { onFootprint = true; break; }
                if (!onFootprint) throw new ArgumentException("Emission outside facility footprint: " + id);
            }
            if (RequiresWaterBank && Shape.BlocksMovement)
                throw new ArgumentException("A water-bank work position must be walkable: " + id);
            Network = new FacilityNetworkLayout(id, Shape, power, fluidIn, fluidOut, beltIn, beltOut, portCells,
                generation, checked(demand + (thermalControl?.PowerDemand ?? 0)), powerPriority);
            seatLayout = new FacilitySeatLayout(id, Network, seats, seatCells);
            ValidateDefaultTrapStorage();
        }
        private void ValidateDefaultTrapStorage()
        {
            if (TrapFrame == null) return;
            long solids = 0, liquids = 0; string fluid = null;
            foreach (var selection in TrapFrame.DefaultLoadout.Selections)
            {
                var payload = selection.Payload;
                if (payload.RequiresIdentity) throw new ArgumentException("Default trap loadout requires unsupported individual-item hauling: " + Id);
                if (payload.IsFluid)
                {
                    if (fluid != null && fluid != payload.ItemId) throw new ArgumentException("Default trap loadout requires multiple tank fluids: " + Id);
                    fluid = payload.ItemId; liquids += selection.Units;
                }
                else
                {
                    if (!AcceptsStockTarget(payload.ItemId, selection.Units)) throw new ArgumentException("Facility storage rejects its default trap payload: " + Id);
                    solids += selection.Units;
                }
            }
            if (solids > Capacity || liquids > FluidCapacity) throw new ArgumentException("Facility storage cannot hold its default trap loadout: " + Id);
        }

        private IReadOnlyList<ConstructionMaterial> ValidateReplenishmentTargets(IReadOnlyList<ConstructionMaterial> targets, bool simultaneous = true)
        {
            if (targets == null || targets.Count == 0) return Array.Empty<ConstructionMaterial>();
            var items = new HashSet<string>(StringComparer.Ordinal);
            var values = new ConstructionMaterial[targets.Count];
            int remaining = Capacity;
            for (int i = 0; i < targets.Count; i++)
            {
                var target = targets[i];
                if (string.IsNullOrWhiteSpace(target.item) || !AcceptsStockTarget(target.item, target.units))
                    throw new ArgumentException($"Facility {Id} cannot accept a replenishment target of {target.units} '{target.item}'.");
                if (!items.Add(target.item))
                    throw new ArgumentException($"Duplicate replenishment target '{target.item}' on {Id}.");
                if (target.units <= 0 || target.units > remaining)
                    throw new ArgumentException($"Invalid replenishment quantity for '{target.item}' on {Id}: {target.units}, remaining capacity {remaining}.");
                if (simultaneous) remaining -= target.units;
                values[i] = target;
            }
            return Array.AsReadOnly(values);
        }

        public bool HasPowerPort => Network.HasPowerPort;
        internal int Ports(PortMedium medium, bool output) => Network.Ports(medium, output);
    }

}
