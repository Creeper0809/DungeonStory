using System;
using System.Collections.Generic;
using DungeonStory.World.Inventory;

namespace DungeonStory.World.Industry
{
    public enum ProductionReadinessKind
    {
        Ready, Working, MissingMaterials, MissingFluid, OutputFull, NoPower,
        NoWorker, WorkerTravelling, CollectingFluid, WorkPositionBusy,
        Ruined, Submerged, ResearchRequired, StoredWorkpiece, SupplyConditions, WaterBankRequired
    }

    public readonly struct ProductionMaterialShortage
    {
        public string Item { get; }
        public string Reservoir { get; }
        public int Required { get; }
        public int Available { get; }
        public int Missing => Math.Max(0, Required - Available);
        internal ProductionMaterialShortage(string item, int required, int available, string reservoir = null)
        { Item = item; Required = required; Available = available; Reservoir = reservoir; }
    }

    public readonly struct ProductionReadiness
    {
        private readonly IReadOnlyList<ProductionMaterialShortage> shortages;
        public ProductionReadinessKind Kind { get; }
        public IReadOnlyList<ProductionMaterialShortage> Shortages => shortages ?? Array.Empty<ProductionMaterialShortage>();
        internal ProductionReadiness(ProductionReadinessKind kind, List<ProductionMaterialShortage> missing = null)
        { Kind = kind; shortages = missing == null || missing.Count == 0 ? Array.Empty<ProductionMaterialShortage>() : Array.AsReadOnly(missing.ToArray()); }
    }

    public sealed partial class FacilitySystem
    {
        // One next batch of the requested recipe; observes the real current workpiece
        // so already reserved ingredients/output space are not reported as missing.
        public bool TryReadProductionReadiness(string facilityId, string recipeKey, out ProductionReadiness readiness)
        {
            readiness = default;
            if (!TryGet(facilityId, out var node) || node.Definition.FindProductionRecipe(recipeKey) is not { } recipe) return false;
            readiness = node.ReadProductionReadiness(recipe); return true;
        }
    }

    internal sealed partial class FacilityNode
    {
        internal ProductionReadiness ReadProductionReadiness(FacilityRecipe recipe)
        {
            if (Ruined) return new(ProductionReadinessKind.Ruined);
            if (Immersed) return new(ProductionReadinessKind.Submerged);
            if (!IsRecipeUnlocked(recipe)) return new(ProductionReadinessKind.ResearchRequired);
            if (!HasProductionWater) return new(ProductionReadinessKind.WaterBankRequired);
            if (WorkPowerFraction <= 0) return new(ProductionReadinessKind.NoPower);
            if (production != null) return production.ReadReadiness(recipe);
            var resources = ReadProductionResources(recipe);
            return resources.Kind != ProductionReadinessKind.Ready ? resources :
                new(Definition.RequiresProductionResident ? ProductionReadinessKind.NoWorker : ProductionReadinessKind.Ready);
        }

        internal ProductionReadiness ReadProductionResources(FacilityRecipe recipe)
        {
            if (!HasProductionSpace(recipe)) return new(ProductionReadinessKind.OutputFull);
            var available = recipe.ReadAvailability(exchange);
            if (available == StockExchangeAvailability.Ready) return new(ProductionReadinessKind.Ready);
            var missing = new List<ProductionMaterialShortage>();
            foreach (var row in recipe.Inputs)
            {
                int units = stock.Available(row.item);
                if (units < row.units) missing.Add(new(row.item, row.units, units));
            }
            if (recipe.Fluids != null)
            {
                foreach (var row in recipe.Fluids.Inputs)
                {
                    int units = reservoirs.TryGet(row.Reservoir, out var reservoir) ? reservoir.Available(row.Kind) : 0;
                    if (units < row.Units) missing.Add(new(row.Kind, row.Units, units, row.Reservoir));
                }
            }
            else if (recipe.Fluid != null)
            {
                int units = fluids?.Available(recipe.Fluid) ?? 0;
                if (units < recipe.FluidUnits) missing.Add(new(recipe.Fluid, recipe.FluidUnits, units, FluidExchange.PrimaryReservoir));
            }
            if (missing.Count > 0)
            {
                bool solids = false; foreach (var row in missing) solids |= row.Reservoir == null;
                return new(solids ? ProductionReadinessKind.MissingMaterials : ProductionReadinessKind.MissingFluid, missing);
            }
            return new(available == StockExchangeAvailability.NoSpace ? ProductionReadinessKind.OutputFull :
                available == StockExchangeAvailability.MissingFluid ? ProductionReadinessKind.MissingFluid : ProductionReadinessKind.SupplyConditions);
        }
    }

    internal sealed partial class FacilityProduction
    {
        internal ProductionReadiness ReadReadiness(FacilityRecipe recipe)
        {
            bool current = Recipe?.Key == recipe.Key;
            bool held = current && (HasBatch || PreparingIntake);
            if (!held)
            {
                if (plans.TryGetValue(recipe.Key, out var plan) && plan != automatic && plan.Batch?.InProgress > 0)
                    return new(ProductionReadinessKind.StoredWorkpiece);
                foreach (var order in orders.ReadQueue())
                    if (order.RecipeKey == recipe.Key && order.InProgress > 0 && !order.IsCurrent)
                        return new(ProductionReadinessKind.StoredWorkpiece);
            }
            if (HoldsProcessingPosition && !current || node.HasKitchenPreparation && !HoldsProcessingPosition)
                return new(ProductionReadinessKind.WorkPositionBusy);
            if (!held && !CanStartUnlocked(recipe)) return node.ReadProductionResources(recipe);
            if (node.Definition.RequiresProductionResident)
            {
                if (!current || Worker == null)
                    return new(current && IncomingWorker != null ? ProductionReadinessKind.WorkerTravelling : ProductionReadinessKind.NoWorker);
                if (!present) return new(ProductionReadinessKind.WorkerTravelling);
            }
            if (current && PreparingIntake) return new(ProductionReadinessKind.CollectingFluid);
            return new(held ? ProductionReadinessKind.Working : ProductionReadinessKind.Ready);
        }
    }
}
