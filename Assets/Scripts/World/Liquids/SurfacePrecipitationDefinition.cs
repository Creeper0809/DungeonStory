using System;

namespace DungeonStory.World.Liquids
{
    public sealed class SurfacePrecipitationDefinition
    {
        public string FluidKind { get; }
        public double RainUnitsPerSecond { get; }
        public double SnowUnitsPerSecond { get; }
        public float MeltTemperature { get; }
        public double MeltUnitsPerSecond { get; }
        public float SnowThicknessRatio { get; }
        public bool FreezingEnabled { get; }
        public float FreezeTemperature { get; }
        public double FreezeUnitsPerSecond { get; }
        public double MaximumSurfaceIceUnits { get; }
        public double NaturalDrainageUnitsPerSecond { get; }
        public SurfacePrecipitationDefinition(string fluidKind, double rainUnitsPerSecond = 1, double snowUnitsPerSecond = 1,
            float meltTemperature = 0, double meltUnitsPerSecond = 1, float snowThicknessRatio = 5,
            bool freezingEnabled=false,float freezeTemperature=0,double freezeUnitsPerSecond=.1,double maximumSurfaceIceUnits=50,
            double naturalDrainageUnitsPerSecond = 0)
        {
            if (string.IsNullOrWhiteSpace(fluidKind) || !double.IsFinite(rainUnitsPerSecond) || rainUnitsPerSecond < 0 ||
                !double.IsFinite(snowUnitsPerSecond) || snowUnitsPerSecond < 0 ||
                !double.IsFinite(meltUnitsPerSecond) || meltUnitsPerSecond < 0 ||
                !float.IsFinite(meltTemperature) || !float.IsFinite(snowThicknessRatio) || snowThicknessRatio <= 0 ||
                !double.IsFinite(naturalDrainageUnitsPerSecond) || naturalDrainageUnitsPerSecond < 0)
                throw new ArgumentException("Invalid surface precipitation definition.");
            if(!float.IsFinite(freezeTemperature)||freezingEnabled && freezeTemperature>meltTemperature||!double.IsFinite(freezeUnitsPerSecond)||freezeUnitsPerSecond<0||
                !double.IsFinite(maximumSurfaceIceUnits)||maximumSurfaceIceUnits<=0)throw new ArgumentException("Invalid surface freezing definition.");
            FreezingEnabled=freezingEnabled;FreezeTemperature=freezeTemperature;FreezeUnitsPerSecond=freezeUnitsPerSecond;MaximumSurfaceIceUnits=maximumSurfaceIceUnits;
            NaturalDrainageUnitsPerSecond = naturalDrainageUnitsPerSecond;
            FluidKind = fluidKind; RainUnitsPerSecond = rainUnitsPerSecond; SnowUnitsPerSecond = snowUnitsPerSecond;
            MeltTemperature = meltTemperature; MeltUnitsPerSecond = meltUnitsPerSecond; SnowThicknessRatio = snowThicknessRatio;
        }
    }
}
