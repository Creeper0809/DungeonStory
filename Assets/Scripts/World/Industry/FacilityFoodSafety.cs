using System;
using System.Collections.Generic;
using DungeonStory.World.Inventory;
namespace DungeonStory.World.Industry
{
    public sealed partial class FacilitySimulation
    {
        public void BindFoodSafety(Func<string, (string Pathogen, double Dose)?> read, Action<string, IReadOnlyList<FoodExposureDose>> consume,
            Action<string, string, int> handledInputs = null) => Facilities.BindFoodSafety(read, consume, handledInputs);
    }
    public sealed partial class FacilitySystem
    {
        private Func<string, (string Pathogen, double Dose)?> readFoodExposure;
        private Action<string, string, int> handledProcessingInputs;
        private Action<string, IReadOnlyList<FoodExposureDose>> consumedFood;
        internal void BindFoodSafety(Func<string, (string Pathogen, double Dose)?> read, Action<string, IReadOnlyList<FoodExposureDose>> consume,
            Action<string, string, int> handledInputs)
        {
            if (readFoodExposure != null || read == null || consume == null) throw new InvalidOperationException("Food safety already bound or missing.");
            readFoodExposure = read; consumedFood = consume; handledProcessingInputs = handledInputs; seating.BindFoodConsumption(consume);
        }
        internal void ReportConsumedFood(string actor, IReadOnlyList<FoodExposureDose> exposures) => consumedFood?.Invoke(actor, exposures);
        internal void ReportProcessingInput(string actor, string item, int units) => handledProcessingInputs?.Invoke(actor, item, units);
        internal bool TryReadCookExposure(string actor, out FoodExposure exposure)
        {
            exposure = default;
            if (actor == null || readFoodExposure?.Invoke(actor) is not { } value) return false;
            exposure = new FoodExposure(value.Pathogen, value.Dose); return true;
        }
    }
    internal sealed partial class FacilityNode
    {
        internal void HandledProcessingInputs(string actor, IReadOnlyList<Construction.ConstructionMaterial> inputs)
        { foreach (var input in inputs) owner.ReportProcessingInput(actor, input.item, input.units); }
        internal bool IsPreparingFood(string resident) =>
            production?.AssignedProduct(resident) is string item && stock.TracksFood(item);

        internal void MarkProducedFood(string actor, string item, int units)
        {
            if (!stock.TracksFood(item) || !owner.TryReadCookExposure(actor, out var exposure)) return;
            if (!stock.TryMarkFoodExposure(item, units, new[] { exposure })) throw new InvalidOperationException("Could not attach production food exposure: " + Id);
        }
    }
}
