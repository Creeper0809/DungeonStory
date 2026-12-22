using System;
using DungeonStory.World.Inventory;
using System.Collections.Generic;
using DungeonStory.World.Construction;
using DungeonStory.World.Industry;
using DungeonStory.World.Production;
using UnityEngine;

namespace DungeonStory.World.Content
{
    public abstract class FacilityFeatureSO : ScriptableObject
    {
        internal virtual bool ProvidesProductionRecipe(FacilityRecipeSO recipe) => false;
        internal virtual bool UsesRecipe(FacilityRecipeSO recipe) => ProvidesProductionRecipe(recipe);
        internal abstract void Apply(FacilityFeatures features, ContentRelations relations);
        internal virtual void ValidateAssembly(ISet<FacilityFeatureSO> features) { }
    }

    [Flags]
    public enum FacilityPortSides { None = 0, Forward = 1, Left = 2, Rear = 4, Right = 8, All = 15 }

    internal sealed class FacilityFeatures
    {
        internal readonly FacilityBlueprintSO Blueprint;
        internal FacilityFeatures(FacilityBlueprintSO blueprint) => Blueprint = blueprint;

        private TransportRole inventoryRole, featureRole;
        private FacilityTransportStrategy inventoryTransport, featureTransport;
        internal TransportRole Role => featureTransport == null ? inventoryRole : featureRole;
        internal int Seats, Capacity, FluidCapacity, Generation, Demand, Power, Priority;
        internal int EquipmentReturnPriority;
        internal DungeonStory.World.Spatial.CellCoord[] SeatCells;
        internal int FluidIn, FluidOut, BeltIn, BeltOut;
        internal string Fuel, ServiceTag;
        internal string[] MealTags;
        internal double FuelSeconds;
        internal bool OffersHauling;
        internal bool IsMedicalBed;
        internal bool DiningService;
        internal bool AllowsDyeing;
        internal double ResearchWorkRate;
        internal bool SupportsStageUpgrade;
        internal string[] ResearchTags = Array.Empty<string>();
        internal FacilityImmersionDefinition Immersion;
        internal FacilityLiquidTransferDefinition LiquidTransfer;
        internal FacilityServiceDischarge ServiceDischarge;
        internal FacilityServiceResources ServiceResources;
        internal FacilityStockExport StockExport;
        internal double StockExposureFactor = 1;
        internal double MaximumOutputPollutionConcentration = double.PositiveInfinity;
        internal DrainageControlDefinition DrainageControl;
        internal FacilityExtractionDefinition Extraction;
        internal ThermalControlDefinition ThermalControl;
        internal FacilityFurnishingDefinition Furnishing;
        internal FacilityCombustionDefinition Combustion;
        internal FacilityDurabilityDefinition Durability;
        internal FacilitySprinklerDefinition Sprinkler;
        internal string[] AllowedItems;
        internal ConstructionMaterial[] ReplenishmentTargets;
        internal ConstructionMaterial[] DisposalTargets;
        internal readonly List<FacilityRecipe> Recipes = new List<FacilityRecipe>();
        internal readonly List<ItemServiceRule> ItemServices = new();
        internal readonly List<FacilityReservoirDefinition> Reservoirs = new();
        internal readonly List<ProductionRefillDefinition> ProductionPlans = new();
        internal KitchenRecipes Kitchen;
        internal readonly List<FacilityInteraction> Interactions = new();
        internal DefenseWeapon Weapon;
        internal TrapFrameDefinition TrapFrame;
        internal int CoreCapacity;
        internal PrisonWorkshop Prison;
        internal FluidIntake FluidIntake;
        internal readonly List<FacilityEmission> Emissions = new List<FacilityEmission>();
        private readonly HashSet<Type> unique = new HashSet<Type>();

        internal void SetInventoryTransport(TransportRole role, string initialDispatchItem = null)
        {
            inventoryRole = role;
            // The final set of ports, sorters and reservoirs is only known after all features have applied.
            inventoryTransport = role == TransportRole.Ejector ? FacilityTransportStrategy.Eject(initialDispatchItem) : null;
        }

        internal void SetTransport(FacilityTransportStrategy strategy, TransportRole appearance)
        {
            if (featureTransport != null) throw new ArgumentException("Only one transport behaviour can be assigned to a facility.");
            featureTransport = strategy ?? throw new ArgumentNullException(nameof(strategy));
            featureRole = appearance;
        }

        internal FacilityTransportStrategy CompileTransport(string facility)
        {
            if (featureTransport?.FilteredOutputSide is int branch && featureTransport.FilterMedium is PortMedium medium)
            {
                int outputs = medium switch { PortMedium.Belt => BeltOut, PortMedium.Pipe => FluidOut, _ => Power };
                int required = (1 << branch) | (1 << featureTransport.DefaultOutputSide);
                if ((outputs & required) != required)
                    throw new ArgumentException($"Both sorter exits must have output ports on {facility}.");
            }
            return featureTransport ?? inventoryTransport;
        }

        internal void RequireSingle(FacilityFeatureSO feature)
        {
            if (!unique.Add(feature.GetType()))
                throw new ArgumentException($"Conflicting {feature.GetType().Name} on one facility.");
        }

        internal static int Ports(FacilityPortSides ports)
        {
            if (((int)ports & ~15) != 0) throw new ArgumentException("Invalid facility port direction.");
            return (int)ports;
        }
    }
}
