using System;
using DungeonStory.World.Environment;

namespace DungeonStory.World.Runtime
{
    public sealed partial class GridWorld
    {
        private double EquipmentReceptionFactor(string actor) => 1 - (equipment?.ReadReceptionPenalty(actor) ?? 0);
        private double EquipmentWorkFactor(string actor) => (1 - (equipment?.ReadEncumbrance(actor) ?? 0)) *
            (1 - EquipmentHeatPenalty(actor));
        private double EquipmentHeatPenalty(string actor) => equipment != null && equipment.HasHeatSensitivity(actor) &&
            TryReadLocalEquipmentTemperature(actor, out double temperature) ? equipment.ReadHeatPenalty(actor, temperature) : 0;
        private bool TryReadLocalEquipmentTemperature(string actor, out double temperature)
        {
            temperature = 0;
            // Remote activity owns its environment; home comfort never samples a remote coordinate.
            if (!actors.TryFind(actor, out var person) || person.OnExpedition) return false;
            if (!Environment.Query.TryGetValue(EnvironmentChannels.Temperature, person.Cell, out float current))
                throw new InvalidOperationException("Missing equipment ambient temperature for " + actor);
            temperature = current;
            return true;
        }
        private Func<double?> BindResidentEquipmentPerformance(string actor, string formula)
        {
            var read = performance.Bind(actor, formula);
            return () =>
            {
                var value = read();
                if (!value.HasValue || equipment == null) return value;
                double temperature = 0;
                if (equipment.HasHeatSensitivity(actor) && !TryReadLocalEquipmentTemperature(actor, out temperature)) return value;
                return value.Value * equipment.ReadRecoveryMultiplier(actor, formula, temperature);
            };
        }
    }
}
