using System;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Fire
{
    public sealed class FireMaterialDefinition
    {
        public string Id { get; }
        public double Fuel { get; }
        public double IgnitionDose { get; }
        public double BurnPerSecond { get; }
        public float HeatPerFuel { get; }
        public float SmokePerFuel { get; }
        public string GasChannel { get; }
        public double SuppressionPerUnit { get; }
        public double ContactDamagePerSecond { get; }
        public double BurningSeconds { get; }

        public FireMaterialDefinition(string id, double fuel, double ignitionDose, double burnPerSecond,
            float heatPerFuel, float smokePerFuel, double suppressionPerUnit,
            double contactDamagePerSecond = 0, double burningSeconds = 2, string gasChannel = null)
        {
            if (string.IsNullOrWhiteSpace(id) || !Positive(fuel) || !Positive(ignitionDose) ||
                !Positive(burnPerSecond) || !Positive(suppressionPerUnit) ||
                !Emission(fuel, heatPerFuel) || !Emission(fuel, smokePerFuel) ||
                !double.IsFinite(contactDamagePerSecond) || contactDamagePerSecond < 0 ||
                contactDamagePerSecond > float.MaxValue || !Positive(burningSeconds) ||
                (gasChannel != null && string.IsNullOrWhiteSpace(gasChannel)) || smokePerFuel > 0 && gasChannel == null)
                throw new ArgumentException("Invalid fire material definition: " + id);
            Id = id; Fuel = fuel; IgnitionDose = ignitionDose; BurnPerSecond = burnPerSecond;
            HeatPerFuel = heatPerFuel; SmokePerFuel = smokePerFuel; SuppressionPerUnit = suppressionPerUnit;
            ContactDamagePerSecond = contactDamagePerSecond; BurningSeconds = burningSeconds;
            GasChannel = gasChannel;
        }

        private static bool Positive(double value) => double.IsFinite(value) && value > 0;
        private static bool Emission(double fuel, float value) => float.IsFinite(value) && value >= 0 &&
            fuel * value <= float.MaxValue;
    }

    public readonly struct FireExposure
    {
        public double DamagePerSecond { get; }
        public double BurningSeconds { get; }
        internal FireExposure(double damagePerSecond, double burningSeconds)
        { DamagePerSecond = damagePerSecond; BurningSeconds = burningSeconds; }
    }

    public readonly struct FireView
    {
        public string Id { get; }
        public CellCoord Cell { get; }
        public double Fuel { get; }
        public double Intensity { get; }
        public long Generation { get; }
        public bool Burning => Intensity > 0;
        internal FireView(string id, CellCoord cell, double fuel, double intensity, long generation)
        { Id = id; Cell = cell; Fuel = fuel; Intensity = intensity; Generation = generation; }
    }

    public interface IFireQuery
    {
        long Revision { get; }
        long ExposureRevision { get; }
        int Count { get; }
        int BurningCount { get; }
        FireView ReadAt(int index);
        FireView ReadBurningAt(int index);
        bool TryRead(string id, out FireView value);
        bool TryReadExposure(CellCoord cell, out FireExposure exposure);
    }

    public interface IFireIgnition
    {
        bool TryExpose(string id, double dose);
        bool CanExposeAt(CellCoord cell, double dose);
        bool TryExposeAt(CellCoord cell, double dose);
    }

    public interface IFireResponse
    {
        bool TrySuppress(string id, long generation, double units);
    }

    [Serializable]
    public sealed class SavedFire
    {
        public string id;
        public double fuel, intensity, exposure;
        public long generation;
    }
}
