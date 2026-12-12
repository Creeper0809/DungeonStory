using System;
using DungeonStory.World.Environment;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Industry
{
    public sealed class ThermalControlDefinition
    {
        public double MinimumTarget { get; }
        public double MaximumTarget { get; }
        public double DefaultTarget { get; }
        public double RestartMargin { get; }
        public double CoolingPerSecond { get; }
        public double OperatingHeatPerSecond { get; }
        public int PowerDemand { get; }
        public CellCoord Intake { get; }
        public CellCoord Exhaust { get; }
        public ThermalControlDefinition(double minimumTarget, double maximumTarget, double defaultTarget, double restartMargin,
            double coolingPerSecond, double operatingHeatPerSecond, int powerDemand, CellCoord intake, CellCoord exhaust)
        {
            if (!double.IsFinite(minimumTarget) || !double.IsFinite(maximumTarget) || minimumTarget > maximumTarget ||
                minimumTarget < EnvironmentChannelDefinition.Temperature.Minimum || maximumTarget > EnvironmentChannelDefinition.Temperature.Maximum ||
                !double.IsFinite(defaultTarget) || defaultTarget < minimumTarget || defaultTarget > maximumTarget ||
                !double.IsFinite(restartMargin) || restartMargin < 0 || !double.IsFinite(coolingPerSecond) || coolingPerSecond <= 0 ||
                !double.IsFinite(operatingHeatPerSecond) || operatingHeatPerSecond < 0 || !double.IsFinite(operatingHeatPerSecond / coolingPerSecond) ||
                powerDemand < 0 || intake == exhaust) throw new ArgumentException("Invalid thermal-control definition.");
            MinimumTarget = minimumTarget; MaximumTarget = maximumTarget; DefaultTarget = defaultTarget; RestartMargin = restartMargin;
            CoolingPerSecond = coolingPerSecond; OperatingHeatPerSecond = operatingHeatPerSecond; PowerDemand = powerDemand;
            Intake = intake; Exhaust = exhaust;
        }
        internal bool AcceptsTarget(double target) => double.IsFinite(target) && target >= MinimumTarget && target <= MaximumTarget;
    }

    public readonly struct CoolingControlView
    {
        public double Target { get; }
        public double IntakeTemperature { get; }
        public double ExhaustTemperature { get; }
        public ThermalTransferStatus Status { get; }
        public bool RequestsPower { get; }
        public int RequestedPower { get; }
        public float PowerFraction { get; }
        public double RemovedPerSecond { get; }
        public double ExhaustedPerSecond { get; }
        public CellCoord Intake { get; }
        public CellCoord Exhaust { get; }
        internal CoolingControlView(CoolingController controller, float power)
        {
            Target = controller.Target; IntakeTemperature = controller.Path.IntakeTemperature; ExhaustTemperature = controller.Path.ExhaustTemperature;
            Status = controller.Status; RequestsPower = controller.Calling; RequestedPower = RequestsPower ? controller.Definition.PowerDemand : 0;
            PowerFraction = power; RemovedPerSecond = controller.RemovedPerSecond; ExhaustedPerSecond = controller.ExhaustedPerSecond;
            Intake = controller.Intake; Exhaust = controller.Exhaust;
        }
    }

    internal sealed class CoolingController
    {
        internal ThermalControlDefinition Definition { get; }
        internal CellCoord Intake { get; }
        internal CellCoord Exhaust { get; }
        internal double Target { get; private set; }
        internal bool Calling { get; private set; }
        internal ThermalPathView Path { get; private set; }
        internal ThermalTransferStatus Status { get; private set; } = ThermalTransferStatus.Unavailable;
        internal double RemovedPerSecond { get; private set; }
        internal double ExhaustedPerSecond { get; private set; }
        internal CoolingController(ThermalControlDefinition definition, CellCoord intake, CellCoord exhaust)
        { Definition = definition; Target = definition.DefaultTarget; Intake = intake; Exhaust = exhaust; }

        internal bool TrySetTarget(double target)
        {
            if (!Definition.AcceptsTarget(target)) return false;
            Target = target; return true;
        }
        internal bool Prepare(IThermalEnvironment environment)
        {
            bool before = Calling;
            Path = environment.Inspect(Intake, Exhaust); Status = Path.Status;
            if (Path.Status != ThermalTransferStatus.Ready) Calling = false;
            else if (!Path.ExhaustIsExterior && Path.ExhaustTemperature >= EnvironmentChannelDefinition.Temperature.Maximum)
            { Calling = false; Status = ThermalTransferStatus.ExhaustSaturated; }
            else if (Path.IntakeTemperature <= Target) { Calling = false; Status = ThermalTransferStatus.AtTarget; }
            else if (!Calling) Calling = Path.IntakeTemperature >= Math.Min(EnvironmentChannelDefinition.Temperature.Maximum, Target + Definition.RestartMargin);
            return before != Calling;
        }
        internal bool Advance(double seconds, float power, IThermalEnvironment environment)
        {
            RemovedPerSecond = ExhaustedPerSecond = 0;
            if (!Calling || !(seconds > 0) || !(power > 0)) return false;
            var result = environment.Transfer(new ThermalTransferRequest(Intake, Exhaust, Target,
                Definition.CoolingPerSecond * seconds * power, Definition.OperatingHeatPerSecond * seconds * power));
            Status = result.Status;
            RemovedPerSecond = result.Removed / seconds; ExhaustedPerSecond = result.Exhausted / seconds;
            if (result.Status == ThermalTransferStatus.Applied)
            {
                Path = environment.Inspect(Intake, Exhaust);
                if (Path.Status == ThermalTransferStatus.Ready && Path.IntakeTemperature > Target) return false;
            }
            Calling = false; return true;
        }
    }
}
