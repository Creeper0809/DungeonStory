using System;
using System.Collections.Generic;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Liquids
{
    public interface ILiquidQuery
    {
        IReadOnlyList<LiquidMaterialDefinition> Materials { get; }
        string FluidAt(CellCoord cell);
        bool TryReadMaterial(string fluidKind, out LiquidMaterialDefinition material);
        int CapacityPerCell { get; }
        long Revision { get; }
        long TotalUnits { get; }
        IReadOnlyList<CellCoord> OccupiedCells { get; }
        int UnitsAt(CellCoord cell);
        float DepthAt(CellCoord cell);
        int DepositCapacity(CellCoord cell, string fluidKind);
    }

    // Pollution is conserved mass. Dry cells retain residue; concentration is mass per liquid unit.
    public interface ILiquidPollutionQuery : ILiquidQuery
    {
        double TotalPollutionMass { get; }
        IReadOnlyList<CellCoord> PollutedCells { get; }
        double PollutionMassAt(CellCoord cell);
        double PollutionConcentrationAt(CellCoord cell);
    }

    public interface ILiquidPollutionTransfer : ILiquidTransfer, ILiquidPollutionQuery
    {
        bool TryAddPollution(CellCoord cell, double mass);
        bool TryRemovePollution(CellCoord cell, double mass);
        bool TryRemovePollution(CellCoord cell, double mass, Func<bool> receiverCommit);
        bool TryDeposit(CellCoord cell, string fluidKind, int units, double pollutionMass);
        bool TryWithdraw(CellCoord cell, string expectedFluid, int units, Func<double, bool> receiverCommit);
    }

    // A receiver commits the entire offered amount or changes nothing. Callbacks must not
    // reenter this source. One liquid unit is one existing FluidStock unit; no rounding occurs.
    public interface ILiquidTransfer : ILiquidQuery
    {
        bool TryDeposit(CellCoord cell, string fluidKind, int units);
        bool TryWithdraw(CellCoord cell, string expectedFluid, int units, Func<bool> receiverCommit);
        bool TryMove(CellCoord source, CellCoord destination, int units);
    }
}
