using System;
using DungeonStory.World.Liquids;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Industry
{
    public sealed class FacilityServiceDischarge
    {
        public string Fluid { get; }
        public int Units { get; }
        public double PollutionMass { get; }
        public bool ToTank { get; }
        public CellCoord Offset { get; }
        public bool RequiresFlushWater { get; }
        public CellCoord FlushSource { get; }
        public FacilityServiceDischarge(string fluid, int units, double pollutionMass, bool toTank, CellCoord offset, bool requiresFlushWater = false, CellCoord flushSource = default)
        {
            if (string.IsNullOrWhiteSpace(fluid) || units <= 0 || !double.IsFinite(pollutionMass) || pollutionMass < 0)
                throw new ArgumentException("Invalid service discharge.");
            if (requiresFlushWater && !toTank) throw new ArgumentException("Flush water requires a wastewater tank.");
            RequiresFlushWater = requiresFlushWater; FlushSource = flushSource;
            Fluid = fluid; Units = units; PollutionMass = pollutionMass; ToTank = toTank; Offset = offset;
        }
    }
    internal sealed partial class FacilityNode
    {
        internal bool TryCompleteServiceUse()
        {
            if (!Operational) return false;
            if (Definition.ServiceResources != null) return CompleteServiceResources();
            var discharge = Definition.ServiceDischarge;
            if (discharge == null) return true;
            if (discharge.RequiresFlushWater)
            {
                if (owner.TerrainLiquids is not ILiquidPollutionTransfer supply) return false;
                return supply.TryWithdraw(Definition.WorldCell(Cell, Rotation, discharge.FlushSource), discharge.Fluid, discharge.Units,
                    mass => TryFillFluid(discharge.Fluid, discharge.Units, pollutionMass: mass + discharge.PollutionMass));
            }
            if (discharge.ToTank)
                return TryFillFluid(discharge.Fluid, discharge.Units, pollutionMass: discharge.PollutionMass);
            return owner.TerrainLiquids is ILiquidPollutionTransfer liquid &&
                liquid.TryDeposit(Definition.WorldCell(Cell, Rotation, discharge.Offset), discharge.Fluid, discharge.Units, discharge.PollutionMass);
        }
    }
}
