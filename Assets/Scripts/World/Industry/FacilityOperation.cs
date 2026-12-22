using System;
using System.Collections.Generic;
using DungeonStory.World.Construction;
using DungeonStory.World.Industry;
using DungeonStory.World.Inventory;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Production
{
    public sealed class ProductionRecipeOption
    {
        private readonly FacilityRecipe recipe;
        internal ProductionRecipeOption(FacilityRecipe recipe) => this.recipe = recipe;
        public string Key => recipe.Key;
        public string Product => recipe.Product;
        public int UnitsPerBatch => recipe.UnitsPerBatch;
        public bool AcceptsTarget(int units) => ProductionQueue<FacilityRecipe>.AcceptsTarget(recipe, units);
        public IReadOnlyList<ConstructionMaterial> Inputs => recipe.Inputs;
        public IReadOnlyList<ConstructionMaterial> Outputs => recipe.Outputs;
        public string Fluid => recipe.Fluid;
        public int FluidUnits => recipe.FluidUnits;
        public IReadOnlyList<FluidIngredient> FluidInputs => recipe.Fluids?.Inputs ?? Array.Empty<FluidIngredient>();
        public IReadOnlyList<FluidProduct> FluidOutputs => recipe.Fluids?.Outputs ?? Array.Empty<FluidProduct>();
        public double Seconds => recipe.Seconds;
        public double CapturedPollutionMass => recipe.Treatment?.PollutionMass ?? 0;
    }
}

namespace DungeonStory.World.Industry
{
    // Authored emission condition shared by FacilityEmissionSO and Editor content tools.
    public enum FacilityEmissionTrigger { Always, Powered, Operating }

    internal readonly struct FacilityEmission
    {
        internal readonly string Channel;
        internal readonly float Strength;
        internal readonly int Radius;
        internal readonly CellCoord LocalCell;
        internal readonly FacilityEmissionTrigger Trigger;
        internal FacilityEmission(string channel, float strength, int radius, FacilityEmissionTrigger trigger, CellCoord localCell = default)
        {
            if (string.IsNullOrWhiteSpace(channel) || !float.IsFinite(strength) || radius < 0 ||
                !Enum.IsDefined(typeof(FacilityEmissionTrigger), trigger)) throw new ArgumentException("Invalid facility emission.");
            Channel = channel; Strength = strength; Radius = radius; Trigger = trigger; LocalCell = localCell;
        }
    }

    internal sealed class FacilityRecipe : Production.IQueuedProductionRecipe
    {
        public string Key { get; }
        public string Product { get; }
        internal double Seconds { get; }
        internal bool RequiresWaterBank { get; }
        internal string WorkSpeedFormula { get; }
        internal int UnitsPerBatch { get; }
        internal IReadOnlyList<ConstructionMaterial> Inputs { get; }
        internal IReadOnlyList<ConstructionMaterial> Outputs { get; }
        internal string Fluid { get; }
        internal int FluidUnits { get; }
        internal FluidTreatment Treatment { get; }
        internal FluidExchange Fluids { get; }
        internal int InputCount { get; }
        internal int OutputCount { get; }
        private StockLoad? ingredients, products;
        private StockLoad Ingredients => ingredients ??= StockLoad.FromRequirements(Inputs, row => (row.item, row.units));
        private StockLoad Products => products ??= StockLoad.FromRequirements(Outputs, row => (row.item, row.units));

        int Production.IProductionRecipe.UnitsPerBatch => UnitsPerBatch;
        bool Production.IProductionRecipe.TryReserve(StockExchange stock, string owner, out StockExchange.Reservation claim) => Fluids == null
            ? stock.TryReserve(owner, Ingredients, Products, out claim, Fluid, FluidUnits, Treatment)
            : stock.TryReserveWithFluids(owner, Ingredients, Products, Fluids, out claim);

        internal int PossibleBatches(StockExchange stock) => Fluids == null ? stock.PossibleExchanges(Ingredients, Products, Fluid, FluidUnits, Treatment)
            : stock.PossibleFluidExchanges(Ingredients, Products, Fluids);

        internal StockExchangeAvailability ReadAvailability(StockExchange stock) => Fluids == null
            ? stock.Availability(Ingredients, Products, Fluid, FluidUnits, Treatment)
            : stock.AvailabilityWithFluids(Ingredients, Products, Fluids);

        internal void Commit(StockExchange stock, int batches)
        {
            if (!(Fluids == null ? stock.TryApply(Ingredients, Products, batches, Fluid, FluidUnits, Treatment) : stock.TryApplyWithFluids(Ingredients, Products, batches, Fluids)))
                throw new InvalidOperationException("Insufficient ingredients or storage for completed production.");
        }

        internal bool TryReserveMeal(StockExchange stock, string guest, out IMealReservation portion)
        {
            portion = null;
            if (Treatment != null || Fluids?.Outputs.Count > 0) return false;
            StockExchange.Reservation claim;
            if (!(Fluids == null ? stock.TryReserve(guest, Ingredients, default, out claim, Fluid, FluidUnits) :
                stock.TryReserveWithFluids(guest, Ingredients, default, Fluids, out claim))) return false;
            portion = new MealIngredients(claim, Product);
            return true;
        }

        private sealed class MealIngredients : IMealReservation
        {
            private readonly StockExchange.Reservation claim;
            private readonly string product;
            internal MealIngredients(StockExchange.Reservation claim, string product) { this.claim = claim; this.product = product; }
            public bool IsUsable => claim.State == StockReservationState.Held;
            public void Release()
            {
                if (!claim.Release()) throw new InvalidOperationException("Meal ingredients have already been used or released.");
            }
            public bool TryPrepare(StockInventory destination)
            {
                if (!IsUsable || !destination.CanAdd(product, 1) || !claim.Consume()) return false;
                // The private, empty serving inventory has no other writer between this check and completion.
                if (!destination.TryAdd(product, 1)) throw new InvalidOperationException("Prepared dish lost its reserved serving space.");
                return true;
            }
        }

        internal FacilityRecipe(double seconds, IReadOnlyList<ConstructionMaterial> inputs,
            IReadOnlyList<ConstructionMaterial> outputs, string fluid = null, int fluidUnits = 0, string key = null, bool allowNoInputs = false, FluidTreatment treatment = null,
            FluidExchange fluids = null, string product = null, bool requiresWaterBank = false, string workSpeedFormula = null)
        {
            if (!double.IsFinite(seconds) || seconds <= 0 || fluidUnits < 0 ||
                (fluid == null ? fluidUnits != 0 : string.IsNullOrWhiteSpace(fluid) || fluidUnits == 0 && treatment?.Buffered != true))
                throw new ArgumentException("Invalid recipe duration or fluid relation.");
            if (treatment != null && fluid == null) throw new ArgumentException("Treatment requires a fluid input.");
            if (fluids != null && (fluid != null || treatment != null)) throw new ArgumentException("Ambiguous fluid recipe representation.");
            Treatment = treatment;
            Fluids = fluids;
            RequiresWaterBank = requiresWaterBank;
            WorkSpeedFormula = workSpeedFormula;
            Inputs = Copy(inputs, out int incoming);
            Outputs = Copy(outputs, out int outgoing);
            if (outgoing == 0 && (fluids == null || fluids.Outputs.Count == 0) || incoming == 0 && fluid == null && (fluids == null || fluids.Inputs.Count == 0) && !allowNoInputs && !requiresWaterBank)
                throw new ArgumentException("Recipe needs inputs and outputs.");
            Product = product ?? (Outputs.Count > 0 ? Outputs[0].item : fluids.Outputs[0].Kind);
            int productUnits = 0;
            foreach (var row in Outputs) if (row.item == Product) productUnits = checked(productUnits + row.units);
            if (fluids != null) foreach (var row in fluids.Outputs) if (row.Kind == Product) productUnits = checked(productUnits + row.Units);
            if (productUnits == 0) throw new ArgumentException("Representative product is not a recipe output.");
            UnitsPerBatch = productUnits;
            Key = key ?? Product;
            Seconds = seconds; Fluid = fluid; FluidUnits = fluidUnits; InputCount = incoming; OutputCount = outgoing;
        }

        internal void ValidateStorage(string owner, int capacity, Predicate<string> accepts, bool storesProducts, int? fluidCapacity = null)
        {
            // Production consumes its ingredients before adding the products. A plated
            // order goes directly to the diner and only its ingredients need storage.
            int required = storesProducts ? Math.Max(InputCount, OutputCount) : InputCount;
            if (required > capacity) throw new ArgumentException($"{owner}: recipe needs {required} storage units, capacity is {capacity}.");
            if (fluidCapacity.HasValue && FluidUnits > fluidCapacity.Value)
                throw new ArgumentException($"{owner}: recipe needs {FluidUnits} fluid units, capacity is {fluidCapacity.Value}.");
            foreach (var row in Inputs)
                if (!accepts(row.item)) throw new ArgumentException($"{owner}: storage rejects ingredient {row.item}.");
            if (storesProducts)
                foreach (var row in Outputs)
                    if (!accepts(row.item)) throw new ArgumentException($"{owner}: storage rejects product {row.item}.");
        }

        private static IReadOnlyList<ConstructionMaterial> Copy(IReadOnlyList<ConstructionMaterial> source, out int total)
        {
            total = 0;
            if (source == null) return Array.Empty<ConstructionMaterial>();
            int count = source.Count;
            var rows = new List<ConstructionMaterial>(count);
            var ids = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < count; i++)
            {
                var row = source[i];
                if (string.IsNullOrWhiteSpace(row.item) || !ids.Add(row.item) || row.units <= 0)
                    throw new ArgumentException("Invalid or duplicate recipe relation: " + row.item);
                total = checked(total + row.units);
                rows.Add(row);
            }
            return rows.AsReadOnly();
        }
    }
}
