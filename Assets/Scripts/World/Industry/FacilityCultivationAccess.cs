using System.Collections.Generic;
using DungeonStory.World.Cultivation;
using DungeonStory.World.Inventory;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Industry
{
    internal sealed class FacilityCultivationAccess : ICultivationResources
    {
        private readonly FacilitySystem facilities;
        private readonly System.Func<Construction.IGroundProduction> ground;
        private static readonly Footprint slotShape = new(new[] { new CellCoord(0, 0) }, OccupancyLayer.FloorOverlay, SupportRequirement.None);
        internal FacilityCultivationAccess(FacilitySystem facilities, System.Func<Construction.IGroundProduction> ground)
        { this.facilities = facilities; this.ground = ground; }
        public bool TryLocate(string facility, string definition, CellCoord slot, out WorkplaceApproach location)
        {
            location = default;
            if (!facilities.TryGet(facility, out var node) || node.Definition.Id != definition) return false;
            bool contains = false;
            for (int i = 0; i < node.Definition.Shape.Count; i++)
                if (node.Definition.Shape.GetOffset(i) == slot) { contains = true; break; }
            if (!contains) return false;
            location = new WorkplaceApproach(facility, node.PlacementRevision,
                node.Definition.WorldCell(node.Cell, node.Rotation, slot), slotShape);
            return true;
        }
        public bool TryReserve(string facility, string owner, StockLoad inputs, StockLoad outputs, string fluid, int fluidUnits,
            out IStockOperation reservation, CellCoord? groundOutput = null)
        {
            reservation = null;
            if (!facilities.TryGet(facility, out var node)) return false;
            if (groundOutput.HasValue)
                return inputs.TotalUnits == 0 && fluid == null && fluidUnits == 0 && ground?.Invoke() is { } output &&
                    output.TryReserve(owner, groundOutput.Value, outputs, out reservation);
            if (!node.TryReserveWorkStock(owner, inputs, outputs, fluid, fluidUnits, out var ticket)) return false;
            reservation = ticket; return true;
        }
        public StockExchangeAvailability Availability(string facility, StockLoad inputs, StockLoad outputs, string fluid, int fluidUnits, CellCoord? groundOutput = null)
        {
            if (!facilities.TryGet(facility, out var node)) return StockExchangeAvailability.InvalidRequest;
            if (!groundOutput.HasValue) return node.WorkStockAvailability(inputs, outputs, fluid, fluidUnits);
            return inputs.TotalUnits == 0 && fluid == null && fluidUnits == 0 && ground?.Invoke() is { } output
                ? output.Availability(groundOutput.Value, outputs) : StockExchangeAvailability.InvalidRequest;
        }
        public bool TrySetTargets(string facility, IReadOnlyList<InventoryStack> targets)
        {
            if (targets == null) return false;
            foreach (var row in targets)
                if (!facilities.CanRequestStock(facility, row.Item, row.Count)) return false;
            foreach (var row in targets)
                if (!facilities.TryRequestStock(facility, row.Item, row.Count))
                    throw new System.InvalidOperationException("Validated crop stock target could not be applied.");
            return true;
        }
    }
}
