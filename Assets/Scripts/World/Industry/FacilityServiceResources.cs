using System;
using DungeonStory.World.Inventory;

namespace DungeonStory.World.Industry
{
    // Immutable completion exchange: a service either moves water or produces stored material.
    public sealed class FacilityServiceResources
    {
        public string Fluid { get; }
        public string InputReservoir { get; }
        public string OutputReservoir { get; }
        public int Units { get; }
        public double PollutionMass { get; }
        public string Product { get; }
        public int ProductUnits { get; }
        internal StockLoad Products { get; }
        internal StockLoad Inputs { get; } = new StockLoad();
        internal bool UsesFluid => Fluid != null;
        public FacilityServiceResources(string fluid, string inputReservoir, string outputReservoir, int units, double pollutionMass,
            string product = null, int productUnits = 0)
        {
            bool piped = fluid != null;
            if (piped ? string.IsNullOrWhiteSpace(fluid) || string.IsNullOrWhiteSpace(inputReservoir) ||
                string.IsNullOrWhiteSpace(outputReservoir) || inputReservoir == outputReservoir || units <= 0 || product != null || productUnits != 0
                : string.IsNullOrWhiteSpace(product) || productUnits <= 0 || units != 0 || inputReservoir != null || outputReservoir != null || pollutionMass != 0)
                throw new ArgumentException("Invalid service resource exchange.");
            if (!double.IsFinite(pollutionMass) || pollutionMass < 0) throw new ArgumentOutOfRangeException(nameof(pollutionMass));
            Fluid = fluid; InputReservoir = inputReservoir; OutputReservoir = outputReservoir; Units = units; PollutionMass = pollutionMass;
            Product = product; ProductUnits = productUnits;
            Products = product == null ? default : StockLoad.FromRequirements(new[] { (product, productUnits) }, row => row);
        }
    }

    internal sealed partial class FacilityNode
    {
        internal bool CanCompleteServiceResources()
        {
            var rule = Definition.ServiceResources;
            if (rule == null) return true;
            if (!Operational) return false;
            if (!rule.UsesFluid) return WorkStockAvailability(rule.Inputs, rule.Products, null, 0) == StockExchangeAvailability.Ready;
            return reservoirs.TryGet(rule.InputReservoir, out var source) && reservoirs.TryGet(rule.OutputReservoir, out var destination) &&
                source.TryReadDrainPollution(rule.Fluid, rule.Units, out double mass) &&
                destination.CanFill(rule.Fluid, new FluidLot(null, null, rule.Units, mass + rule.PollutionMass));
        }
        private bool CompleteServiceResources()
        {
            var rule = Definition.ServiceResources;
            if (!CanCompleteServiceResources()) return false;
            if (!rule.UsesFluid)
                return TryReserveWorkStock("service:" + Id, rule.Inputs, rule.Products, null, 0, out var claim) && claim.Consume();
            reservoirs.TryGet(rule.InputReservoir, out var source); reservoirs.TryGet(rule.OutputReservoir, out var destination);
            bool completed = source.TryDrainIf(rule.Fluid, rule.Units,
                mass => destination.TryFill(rule.Fluid, new FluidLot(null, null, rule.Units, mass + rule.PollutionMass)));
            if (completed) { owner.OperationChanged(); ProductionSupplyChanged(); }
            return completed;
        }
    }
}
