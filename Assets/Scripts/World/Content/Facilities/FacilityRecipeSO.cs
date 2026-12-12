using System;
using DungeonStory.World.Industry;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Facility Features/Production Recipe")]
    public sealed class FacilityRecipeSO : FacilityFeatureSO
    {
        [Tooltip("Stable production order key. An empty key uses the first output's item ID for compatibility with existing recipes.")]
        [SerializeField] private string recipeKey;
        [SerializeField, Min(.01f)] private float seconds = 1;
        [SerializeField] private ItemAmount[] inputs = Array.Empty<ItemAmount>(), outputs = Array.Empty<ItemAmount>();
        [SerializeField] private WorldItemSO fluid;
        [Tooltip("Pollution mass captured by the solid outputs per batch. Zero consumes water normally; positive values retain the same water volume.")]
        [SerializeField, Min(0)] private double capturedPollutionMass;
        [SerializeField] private FluidQualitySO treatedQuality;
        [SerializeField, Min(0)] private double purificationUnitsPerSecond, capturedPollutionCapacity;
        [SerializeField, Min(0)] private int fluidUnits;
        [Serializable] private sealed class FluidInput
        {
            [SerializeField] internal FacilityReservoirSO reservoir;
            [SerializeField] internal WorldItemSO fluid;
            [SerializeField, Min(1)] internal int units = 1;
            internal DungeonStory.World.Inventory.FluidIngredient Compile(ContentRelations relations) =>
                new(reservoir ? reservoir.Key : DungeonStory.World.Inventory.FluidExchange.PrimaryReservoir, relations.Item(fluid), units);
        }
        [Serializable] private sealed class FluidOutput
        {
            [SerializeField] internal FacilityReservoirSO reservoir;
            [SerializeField] internal WorldItemSO fluid;
            [SerializeField, Min(1)] internal int units = 1;
            [SerializeField] internal FluidOriginSO origin;
            [SerializeField] internal FluidQualitySO quality;
            internal DungeonStory.World.Inventory.FluidProduct Compile(ContentRelations relations) =>
                new(reservoir ? reservoir.Key : DungeonStory.World.Inventory.FluidExchange.PrimaryReservoir,
                    relations.Item(fluid), units, origin ? relations.Origin(origin) : null, quality ? relations.Quality(quality) : null);
        }
        [SerializeField] private FluidInput[] fluidInputs = Array.Empty<FluidInput>();
        [SerializeField] private FluidOutput[] fluidOutputs = Array.Empty<FluidOutput>();
        [Tooltip("Output used for order quantities and refill targets. Required for recipes with only fluid outputs.")]
        [SerializeField] private WorldItemSO representativeProduct;
        internal override void ValidateAssembly(System.Collections.Generic.ISet<FacilityFeatureSO> features)
        {
            foreach (var row in fluidInputs ?? throw new ArgumentException("Missing recipe fluid input list: " + name))
                if (row == null || row.reservoir && !features.Contains(row.reservoir)) throw new ArgumentException("Fluid input reservoir does not belong to the facility: " + name);
            foreach (var row in fluidOutputs ?? throw new ArgumentException("Missing recipe fluid output list: " + name))
                if (row == null || row.reservoir && !features.Contains(row.reservoir)) throw new ArgumentException("Fluid output reservoir does not belong to the facility: " + name);
        }
        internal override bool ProvidesProductionRecipe(FacilityRecipeSO recipe) => this == recipe;
        public string OrderKey
        {
            get
            {
                if (!string.IsNullOrEmpty(recipeKey)) return WorldContentKey.Require(recipeKey, name);
                if (outputs == null || outputs.Length == 0) throw new ArgumentException("Missing recipe output on " + name);
                return outputs[0].Compile(item => item ? item.Id : throw new ArgumentException("Missing output item on " + name)).item;
            }
        }
        internal override void Apply(FacilityFeatures f, ContentRelations relations) => f.Recipes.Add(Compile(relations));
        internal FacilityRecipe Compile(ContentRelations relations, bool allowNoInputs = false)
        {
            if (fluidInputs == null || fluidOutputs == null) throw new ArgumentException("Missing recipe fluid lists: " + name);
            bool multiple = fluidInputs.Length > 0 || fluidOutputs.Length > 0;
            if (multiple && (fluid || fluidUnits != 0 || capturedPollutionMass != 0))
                throw new ArgumentException("Use one fluid recipe representation; legacy purification retains its primary tank: " + name);
            if (multiple && (outputs == null || outputs.Length == 0) && !representativeProduct)
                throw new ArgumentException("A fluid-only recipe needs an explicit representative output: " + name);
            return new FacilityRecipe(seconds, ItemAmount.CompileAll(inputs, relations.Item),
                ItemAmount.CompileAll(outputs, relations.RegisteredItem), fluid == null ? null : relations.Item(fluid), fluidUnits,
                OrderKey, allowNoInputs, capturedPollutionMass == 0 ? null : new DungeonStory.World.Inventory.FluidTreatment(capturedPollutionMass, treatedQuality ? relations.Quality(treatedQuality) : null, purificationUnitsPerSecond, capturedPollutionCapacity),
                multiple ? new DungeonStory.World.Inventory.FluidExchange(Array.ConvertAll(fluidInputs, row => row != null ? row.Compile(relations) : throw new ArgumentException("Missing fluid input.")),
                    Array.ConvertAll(fluidOutputs, row => row != null ? row.Compile(relations) : throw new ArgumentException("Missing fluid output."))) : null,
                representativeProduct ? relations.RegisteredItem(representativeProduct) : null);
        }
    }
}
