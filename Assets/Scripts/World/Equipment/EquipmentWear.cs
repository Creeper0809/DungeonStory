using System;
namespace DungeonStory.World.Equipment
{
    public sealed partial class EquipmentRuntime
    {
        public void AdvanceWear(double seconds) => wardrobe.AdvanceWear(seconds);
        public double ReadEncumbrance(string actor) => wardrobe.ReadEncumbrance(actor);
        public double ReadReceptionPenalty(string actor) => wardrobe.ReadReceptionPenalty(actor);
        public double ReadHeatPenalty(string actor, double temperature) => wardrobe.ReadHeatPenalty(actor, temperature);
        public bool HasHeatSensitivity(string actor) => wardrobe.HasHeatSensitivity(actor);
        public double ReadRecoveryMultiplier(string actor, string formula, double temperature) => wardrobe.ReadRecoveryMultiplier(actor, formula, temperature);
    }
    internal sealed partial class EquipmentWardrobe
    {
        private double wearRemainder;
        internal void AdvanceWear(double seconds)
        {
            if (!double.IsFinite(seconds) || seconds < 0) throw new ArgumentOutOfRangeException(nameof(seconds));
            wearRemainder += seconds;
            if (wearRemainder < 10) return;
            double elapsed = wearRemainder; wearRemainder = 0;
            foreach (var loadout in loadouts.Values)
                foreach (var worn in loadout.Items)
                {
                    double lifetime = 0;
                    foreach (var feature in worn.Definition.Features) if (feature.LifetimeSeconds > 0)
                        lifetime = lifetime == 0 ? feature.LifetimeSeconds : Math.Min(lifetime, feature.LifetimeSeconds);
                    if (lifetime > 0) items.TryWear(worn.Instance, elapsed / lifetime);
                }
        }
        internal double ReadEncumbrance(string actor)
        {
            double penalty = 0;
            if (actor == null || !loadouts.TryGetValue(actor, out var loadout)) return 0;
            foreach (var worn in loadout.Items)
                if (items.TryRead(worn.Instance, out var item) && item.Condition > 0)
                    foreach (var feature in worn.Definition.Features) penalty = Math.Max(penalty, feature.Encumbrance);
            return penalty;
        }
        internal double ReadReceptionPenalty(string actor) => ReadComfort(actor, null, 0).Reception;
        internal bool HasHeatSensitivity(string actor)
        {
            if (actor == null || !loadouts.TryGetValue(actor, out var loadout)) return false;
            foreach (var worn in loadout.Items)
                if (items.TryRead(worn.Instance, out var item) && item.Condition > 0)
                    foreach (var feature in worn.Definition.Features) if (feature.HeatSensitive) return true;
            return false;
        }
        internal double ReadHeatPenalty(string actor, double temperature)
        {
            if (!double.IsFinite(temperature)) throw new ArgumentOutOfRangeException(nameof(temperature));
            return ReadComfort(actor, null, temperature).Heat;
        }
        internal double ReadRecoveryMultiplier(string actor, string formula, double temperature)
        {
            if (formula == null) return 1;
            if (!double.IsFinite(temperature)) throw new ArgumentOutOfRangeException(nameof(temperature));
            var comfort = ReadComfort(actor, formula, temperature);
            return comfort.SleepApplies ? (1 - comfort.Sleep) * (1 - comfort.Heat) : 1;
        }
        private (double Reception, double Heat, double Sleep, bool SleepApplies) ReadComfort(string actor, string formula, double temperature)
        {
            (double Reception, double Heat, double Sleep, bool SleepApplies) result = default;
            if (actor == null || !loadouts.TryGetValue(actor, out var loadout)) return result;
            foreach (var worn in loadout.Items)
                if (items.TryRead(worn.Instance, out var item) && item.Condition > 0)
                    foreach (var feature in worn.Definition.Features)
                    {
                        result.Reception = Math.Max(result.Reception, feature.ReceptionPenalty);
                        result.Heat = Math.Max(result.Heat, feature.HeatPenalty(temperature));
                        if (formula != null && feature.SleepRecoveryFormula == formula)
                        {
                            result.SleepApplies = true;
                            result.Sleep = Math.Max(result.Sleep, feature.SleepPenalty);
                        }
                    }
            return result;
        }
    }
}
