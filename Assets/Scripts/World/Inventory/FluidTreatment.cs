using System;

namespace DungeonStory.World.Inventory
{
    // A recipe's solid outputs contain exactly this mass removed from its held water.
    public sealed class FluidTreatment
    {
        public double PollutionMass { get; }
        public string OutputQuality { get; }
        public double WaterUnitsPerSecond { get; }
        public double PollutionCapacity { get; }
        public bool Buffered => WaterUnitsPerSecond > 0;
        public FluidTreatment(double pollutionMass, string outputQuality = null, double waterUnitsPerSecond = 0, double pollutionCapacity = 0)
        {
            if (!double.IsFinite(pollutionMass) || pollutionMass <= 0) throw new ArgumentOutOfRangeException(nameof(pollutionMass));
            if (outputQuality != null && string.IsNullOrWhiteSpace(outputQuality)) throw new ArgumentException("Invalid treatment output quality.");
            if (!double.IsFinite(waterUnitsPerSecond) || waterUnitsPerSecond < 0 || !double.IsFinite(pollutionCapacity) ||
                (waterUnitsPerSecond == 0 ? pollutionCapacity != 0 : pollutionCapacity < pollutionMass || outputQuality == null))
                throw new ArgumentException("Invalid buffered purification profile.");
            WaterUnitsPerSecond = waterUnitsPerSecond; PollutionCapacity = pollutionCapacity;
            PollutionMass = pollutionMass; OutputQuality = outputQuality;
        }
    }
}
