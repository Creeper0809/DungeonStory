using System;
using System.Collections.Generic;
using DungeonStory.World.Construction;
using DungeonStory.World.Industry;
using DungeonStory.World.Spatial;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Facility Blueprint")]
    public sealed class FacilityBlueprintSO : ScriptableObject
    {
        public bool ContainsLocalCell(CellCoord cell)
        {
            if (cells == null) return false;
            foreach (var offset in cells) if (offset.x == cell.X && offset.y == cell.Y) return true;
            return false;
        }
        [SerializeField, WorldContentIdentity] private string id;
        [SerializeField] private string displayName;
        [SerializeField] private string buildCategory;
        [SerializeField, Tooltip("Show this definition in player construction menus. Hide retired definitions while retaining existing placed facilities and saved games.")]
        private bool showInBuildMenu = true;
        public bool ShowInBuildMenu => showInBuildMenu;
        public string DisplayName => string.IsNullOrWhiteSpace(displayName) ? name : displayName;
        public string BuildCategory => string.IsNullOrWhiteSpace(buildCategory) ? "기타" : buildCategory;
        [SerializeField] private Vector2Int[] cells = { Vector2Int.zero };
        [Tooltip("Optional port cells in local coordinates. Assign four cells per medium (power, pipe, belt), ordered forward, left, rear, right. An empty list uses the outer face of the footprint.")]
        [SerializeField] private Vector2Int[] portCells = Array.Empty<Vector2Int>();
        [SerializeField] private OccupancyLayer layer = OccupancyLayer.Structure;
        [SerializeField] private SupportRequirement support = SupportRequirement.Floor;
        [SerializeField] private bool providesSupport, blocksMovement, requiresEnclosedRoom;
        [Tooltip("Allow new placement in dynamic water occupying at least 5% of a footprint cell. Support, terrain and occupancy rules still apply.")]
        [SerializeField] private bool allowsWaterPlacement;
        [SerializeField, Range(0, 1)] private double minimumSaleCondition = .8;
        [SerializeField, Min(.01f)] private float buildSeconds = 1;
        [SerializeField] private ItemAmount[] materials = Array.Empty<ItemAmount>();
        [SerializeField] private ConstructionStageSO[] stages = Array.Empty<ConstructionStageSO>();
        [SerializeField] private BuildConditionSO[] buildConditions = Array.Empty<BuildConditionSO>();
        [Tooltip("Production recipes appear in this order. Continuous production uses the first recipe.")]
        [SerializeField] private FacilityFeatureSO[] features = Array.Empty<FacilityFeatureSO>();
        private enum ProductionStaffing { FacilityDefault, Resident, Unattended }
        [Tooltip("Operator requirement for a processing recipe or buffet. The default preserves the authored facility behaviour.")]
        [SerializeField] private ProductionStaffing productionStaffing;
        public string Id => WorldContentKey.Require(id, name);
        public RectInt LocalBounds
        {
            get
            {
                if (cells == null || cells.Length == 0) throw new InvalidOperationException("Empty facility footprint: " + name);
                int left = cells[0].x, right = left + 1, bottom = cells[0].y, top = bottom + 1;
                foreach (var cell in cells)
                { left = Math.Min(left, cell.x); right = Math.Max(right, cell.x + 1); bottom = Math.Min(bottom, cell.y); top = Math.Max(top, cell.y + 1); }
                return new RectInt(left, bottom, right - left, top - bottom);
            }
        }

        public string RequireProductionKey(FacilityRecipeSO recipe) => RequireProductionKey(recipe, includeMenus: true);

        internal string RequireProductionKey(FacilityRecipeSO recipe, bool includeMenus)
        {
            if (recipe && features != null)
                foreach (var feature in features)
                    if (feature && (includeMenus ? feature.UsesRecipe(recipe) : feature.ProvidesProductionRecipe(recipe)))
                        return recipe.OrderKey;
            throw new ArgumentException($"Recipe {recipe?.name} does not belong to the facility {name}.");
        }

        public void Register(FacilitySimulation simulation, ContentRelations relations, FacilityDurabilityDefaults durabilityDefaults = null)
        {
            var attributes = new FacilityFeatures(this);
            var unique = new HashSet<FacilityFeatureSO>();
            foreach (var feature in features ?? throw new ArgumentException($"Missing feature list on {name}."))
            {
                if (feature == null || !unique.Add(feature)) throw new ArgumentException($"Missing or repeated feature on {name}.");
                feature.Apply(attributes, relations);
            }
            foreach (var feature in unique)
                feature.ValidateAssembly(unique);
            var shape = new Footprint(Array.ConvertAll(cells ?? throw new ArgumentException($"Missing footprint on {name}."),
                cell => new CellCoord(cell.x, cell.y)), layer, support, providesSupport, blocksMovement);
            if (attributes.Combustion != null && !ContainsLocalCell(attributes.Combustion.LocalCell))
                throw new ArgumentException("Combustion contact must belong to the facility footprint: " + name);
            var conditions = new List<IBuildCondition>();
            if (requiresEnclosedRoom) conditions.Add(new IndoorBuildCondition());
            var seenConditions = new HashSet<BuildConditionSO>();
            foreach (var condition in buildConditions ?? throw new ArgumentException($"Missing build condition list on {name}."))
            {
                if (condition == null || !seenConditions.Add(condition))
                    throw new ArgumentException($"Missing or duplicate build condition on {name}.");
                conditions.Add(condition.CreateCondition());
            }
            if (stages == null || materials == null || stages.Length > 0 && materials.Length > 0)
                throw new ArgumentException($"Assign materials to either construction stages or the blueprint on {name}.");
            var build = stages.Length == 0
                ? new BuildSpecification(buildSeconds, ItemAmount.CompileAll(materials, relations.Item), conditions.ToArray())
                : new BuildSpecification(Array.ConvertAll(stages, stage =>
                    stage != null ? stage.Compile(relations.Item, relations.Skill) : throw new ArgumentException($"Missing construction stage on {name}.")), conditions.ToArray());
            durabilityDefaults?.Apply(attributes, build, relations, cells[0]);
            var definition = new FacilityDefinition(Id, attributes.Role, capacity: attributes.Capacity,
                fluidCapacity: attributes.FluidCapacity, seats: attributes.Seats, generation: attributes.Generation,
                demand: attributes.Demand, power: attributes.Power, fluidIn: attributes.FluidIn, fluidOut: attributes.FluidOut,
                beltIn: attributes.BeltIn, beltOut: attributes.BeltOut, layer: layer, build: build, footprint: shape,
                emissions: attributes.Emissions, productionRecipes: attributes.Recipes, offersHauling: attributes.OffersHauling,
                allowedItems: attributes.AllowedItems, powerPriority: attributes.Priority, fuelItem: attributes.Fuel, fuelSeconds: attributes.FuelSeconds,
                portCells: portCells is { Length: > 0 } ? Array.ConvertAll(portCells, c => new CellCoord(c.x, c.y)) : null,
                fluidIntake: attributes.FluidIntake, transportStrategy: attributes.CompileTransport(Id), weapon: attributes.Weapon,
                coreCapacity: attributes.CoreCapacity, serviceTag: attributes.ServiceTag, interactions: attributes.Interactions,
                replenishmentTargets: attributes.ReplenishmentTargets, kitchen: attributes.Kitchen, prison: attributes.Prison,
                isMedicalBed: attributes.IsMedicalBed, researchWorkRate: attributes.ResearchWorkRate, researchTags: attributes.ResearchTags, requiresProductionResident: productionStaffing switch
                {
                    ProductionStaffing.FacilityDefault => (bool?)null,
                    ProductionStaffing.Resident => true,
                    ProductionStaffing.Unattended => false,
                    _ => throw new ArgumentException("Invalid production staffing on " + name)
                }, productionPlans: attributes.ProductionPlans, disposalTargets: attributes.DisposalTargets, thermalControl: attributes.ThermalControl,
                combustion: attributes.Combustion, durability: attributes.Durability, sprinkler: attributes.Sprinkler, furnishing: attributes.Furnishing, trapFrame: attributes.TrapFrame, liquidTransfer: attributes.LiquidTransfer, extraction: attributes.Extraction, immersion: attributes.Immersion, drainageControl: attributes.DrainageControl, serviceDischarge: attributes.ServiceDischarge, maximumOutputPollutionConcentration: attributes.MaximumOutputPollutionConcentration, allowsWaterPlacement: allowsWaterPlacement, mealTags: attributes.MealTags, seatCells: attributes.SeatCells, diningService: attributes.DiningService, reservoirs: attributes.Reservoirs, itemServices: attributes.ItemServices, minimumSaleCondition: minimumSaleCondition, equipmentReturnPriority: attributes.EquipmentReturnPriority, serviceResources: attributes.ServiceResources, stockExport: attributes.StockExport, stockExposureFactor: attributes.StockExposureFactor, supportsStageUpgrade: attributes.SupportsStageUpgrade, allowsDyeing: attributes.AllowsDyeing);
            if (durabilityDefaults != null)
                definition = durabilityDefaults.AddFrameChoices(definition, attributes, relations, cells[0]);
            if (!simulation.Facilities.TryRegisterDefinition(definition)) throw new ArgumentException($"Duplicate or invalid facility {Id}.");
        }
    }
}
