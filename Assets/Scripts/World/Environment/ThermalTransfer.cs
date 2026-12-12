using System;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Environment
{
    public enum ThermalTransferStatus { Ready, Applied, AtTarget, InvalidContact, OutdoorIntake, SameRoom, ExhaustSaturated, Unavailable }

    public readonly struct ThermalPathView
    {
        public ThermalTransferStatus Status { get; }
        public double IntakeTemperature { get; }
        public double ExhaustTemperature { get; }
        public bool ExhaustIsExterior { get; }
        internal ThermalPathView(ThermalTransferStatus status, double intake = 0, double exhaust = 0, bool exhaustIsExterior = false)
        { Status = status; IntakeTemperature = intake; ExhaustTemperature = exhaust; ExhaustIsExterior = exhaustIsExterior; }
    }

    public readonly struct ThermalTransferRequest
    {
        public CellCoord Intake { get; }
        public CellCoord Exhaust { get; }
        public double Target { get; }
        public double MaximumRemoval { get; }
        public double OperatingHeat { get; }
        public ThermalTransferRequest(CellCoord intake, CellCoord exhaust, double target, double maximumRemoval, double operatingHeat)
        {
            if (!EnvironmentChannelDefinition.Temperature.Contains(target) || !double.IsFinite(maximumRemoval) || maximumRemoval < 0 ||
                !double.IsFinite(operatingHeat) || operatingHeat < 0 || maximumRemoval == 0 && operatingHeat > 0 ||
                maximumRemoval > 0 && !double.IsFinite(operatingHeat / maximumRemoval)) throw new ArgumentException("Invalid heat-transfer request.");
            Intake = intake; Exhaust = exhaust; Target = target; MaximumRemoval = maximumRemoval; OperatingHeat = operatingHeat;
        }
    }

    public readonly struct ThermalTransferResult
    {
        public ThermalTransferStatus Status { get; }
        public double Removed { get; }
        public double Exhausted { get; }
        internal ThermalTransferResult(ThermalTransferStatus status, double removed = 0, double exhausted = 0)
        { Status = status; Removed = removed; Exhausted = exhausted; }
    }

    // A restricted execution capability: neither module registration nor environment stepping is exposed.
    public interface IThermalEnvironment
    {
        ThermalPathView Inspect(CellCoord intake, CellCoord exhaust);
        ThermalTransferResult Transfer(ThermalTransferRequest request);
    }

    internal interface IHeatTransferOwner : IThermalEnvironment { }
}
