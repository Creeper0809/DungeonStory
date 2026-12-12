using System;
using DungeonStory.World.Fire;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Industry
{
    public sealed class FacilityCombustionDefinition
    {
        public FireMaterialDefinition Material { get; }
        public CellCoord LocalCell { get; }
        public double OperatingExposurePerSecond { get; }
        public FacilityCombustionDefinition(FireMaterialDefinition material, CellCoord localCell, double operatingExposurePerSecond)
        {
            if (material == null || !double.IsFinite(operatingExposurePerSecond) || operatingExposurePerSecond < 0)
                throw new ArgumentException("Invalid facility combustion feature.");
            Material = material; LocalCell = localCell; OperatingExposurePerSecond = operatingExposurePerSecond;
        }
    }
}
