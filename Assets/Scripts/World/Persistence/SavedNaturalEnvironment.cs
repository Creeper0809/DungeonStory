using System;
using DungeonStory.World.Liquids;
using DungeonStory.World.ResourceSites;

namespace DungeonStory.World.Persistence
{
    [Serializable] public sealed class SavedNaturalEnvironment
    {
        [Serializable] public sealed class Material
        { public string fluidKind; public double density; }
        public Material[] materials;
        public int capacityPerCell;
        public double flowUnitsPerSecond, stepSeconds;
        public ResourceSitesCheckpoint resources;
        public bool hasPrecipitation;
        public double rainUnitsPerSecond, snowUnitsPerSecond, meltUnitsPerSecond, naturalDrainageUnitsPerSecond;
        public float meltTemperature, snowThicknessRatio;
        public int surfaceFreezingVersion;
        public bool freezingEnabled;
        public float freezeTemperature;
        public double freezeUnitsPerSecond,maximumSurfaceIceUnits;
        public string precipitation;
        public string naturalDrinkingWater;
        public string naturalDrinkingFluid, precipitationFluid;
        // JsonUtility creates empty inline objects for absent optional systems.
        internal bool HasPayload => materials?.Length > 0 || capacityPerCell != 0 || flowUnitsPerSecond != 0 || stepSeconds != 0 ||
            resources?.definitions?.Length > 0 || resources?.sites?.Length > 0 || hasPrecipitation || rainUnitsPerSecond != 0 ||
            snowUnitsPerSecond != 0 || meltUnitsPerSecond != 0 || naturalDrainageUnitsPerSecond != 0 || meltTemperature != 0 || snowThicknessRatio != 0 ||
            !string.IsNullOrEmpty(precipitation) || !string.IsNullOrEmpty(naturalDrinkingWater) ||
            !string.IsNullOrEmpty(naturalDrinkingFluid) || !string.IsNullOrEmpty(precipitationFluid) || HasFreezingPayload;
        private bool HasFreezingPayload=>surfaceFreezingVersion!=0||freezingEnabled||freezeTemperature!=0||freezeUnitsPerSecond!=0||maximumSurfaceIceUnits!=0;
        internal SurfacePrecipitationSimulation RestorePrecipitation(Spatial.Grid grid, LiquidSimulation liquid)
        {
            if (!hasPrecipitation)
            {
                if (!string.IsNullOrEmpty(precipitation) || !string.IsNullOrEmpty(precipitationFluid) || rainUnitsPerSecond != 0 || snowUnitsPerSecond != 0 ||
                    meltUnitsPerSecond != 0 || naturalDrainageUnitsPerSecond != 0 || meltTemperature != 0 || snowThicknessRatio != 0 || HasFreezingPayload)
                    throw new ArgumentException("Unexpected disabled precipitation state.");
                return null;
            }
            if(surfaceFreezingVersion!=0 && surfaceFreezingVersion!=1 || surfaceFreezingVersion==0 && HasFreezingPayload)
                throw new ArgumentException("Invalid surface freezing definition schema.");
            // Earlier precipitation definitions had no phase settings; their registered material remains non-freezing.
            var definition=surfaceFreezingVersion==0
                ?new SurfacePrecipitationDefinition(precipitationFluid,rainUnitsPerSecond,snowUnitsPerSecond,meltTemperature,meltUnitsPerSecond,snowThicknessRatio,
                    naturalDrainageUnitsPerSecond:naturalDrainageUnitsPerSecond)
                :new SurfacePrecipitationDefinition(precipitationFluid,rainUnitsPerSecond,snowUnitsPerSecond,meltTemperature,meltUnitsPerSecond,snowThicknessRatio,
                    freezingEnabled,freezeTemperature,freezeUnitsPerSecond,maximumSurfaceIceUnits,naturalDrainageUnitsPerSecond);
            var state = new SurfacePrecipitationSimulation(grid, liquid, definition);
            state.RestoreCheckpoint(precipitation);
            return state;
        }
        internal LiquidDefinition ReadLiquidDefinition()
        {
            if (materials == null) throw new ArgumentException("Missing saved liquid material definitions.");
            var definitions = new LiquidMaterialDefinition[materials.Length];
            for (int i = 0; i < definitions.Length; i++)
                definitions[i] = materials[i] != null ? new LiquidMaterialDefinition(materials[i].fluidKind, materials[i].density) :
                    throw new ArgumentException("Missing saved liquid material.");
            return new LiquidDefinition(definitions, capacityPerCell, flowUnitsPerSecond, stepSeconds);
        }
        internal static SavedNaturalEnvironment Capture(LiquidSimulation liquid, ResourceSiteSystem sites, SurfacePrecipitationSimulation surface,
            string naturalDrinkingWater, string naturalDrinkingFluid)
        {
            if (liquid == null) return null;
            var definitions = new Material[liquid.Definition.Materials.Count];
            for (int i = 0; i < definitions.Length; i++)
            {
                var material = liquid.Definition.Materials[i];
                definitions[i] = new Material { fluidKind = material.FluidKind, density = material.Density };
            }
            return new SavedNaturalEnvironment { materials = definitions, capacityPerCell = liquid.CapacityPerCell,
                flowUnitsPerSecond = liquid.Definition.FlowUnitsPerSecond, stepSeconds = liquid.StepSeconds,
                resources = sites.CaptureCheckpoint(), hasPrecipitation = surface != null,
                rainUnitsPerSecond = surface?.Definition.RainUnitsPerSecond ?? 0,
                snowUnitsPerSecond = surface?.Definition.SnowUnitsPerSecond ?? 0,
                meltUnitsPerSecond = surface?.Definition.MeltUnitsPerSecond ?? 0,
                naturalDrainageUnitsPerSecond = surface?.Definition.NaturalDrainageUnitsPerSecond ?? 0,
                meltTemperature = surface?.Definition.MeltTemperature ?? 0,
                snowThicknessRatio = surface?.Definition.SnowThicknessRatio ?? 0,
                precipitation = surface?.CaptureCheckpoint(), precipitationFluid = surface?.Definition.FluidKind,
                surfaceFreezingVersion=surface==null?0:1,freezingEnabled=surface?.Definition.FreezingEnabled??false,freezeTemperature=surface?.Definition.FreezeTemperature??0,
                freezeUnitsPerSecond=surface?.Definition.FreezeUnitsPerSecond??0,maximumSurfaceIceUnits=surface?.Definition.MaximumSurfaceIceUnits??0,
                naturalDrinkingWater = naturalDrinkingWater, naturalDrinkingFluid = naturalDrinkingFluid };
        }
    }
}
