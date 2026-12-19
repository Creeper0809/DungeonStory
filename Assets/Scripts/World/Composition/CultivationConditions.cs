using System;
using DungeonStory.World.Cultivation;
using DungeonStory.World.Environment;
using DungeonStory.World.Liquids;
using DungeonStory.World.Spatial;
using WorldGrid = DungeonStory.World.Spatial.Grid;

namespace DungeonStory.World.Runtime
{
    internal sealed class CultivationConditions : ICultivationConditions
    {
        private readonly EnvironmentQuery environment;
        private readonly WorldGrid grid;
        private readonly Func<WeatherReading> readWeather;
        private readonly Func<SurfacePrecipitationDefinition> readPrecipitation;
        internal CultivationConditions(EnvironmentQuery environment, WorldGrid grid = null,
            Func<WeatherReading> readWeather = null, Func<SurfacePrecipitationDefinition> readPrecipitation = null)
        {
            this.environment = environment;
            this.grid = grid;
            this.readWeather = readWeather;
            this.readPrecipitation = readPrecipitation;
        }
        public bool TryRead(string channel, CellCoord cell, out double value)
        {
            bool found = environment.TryGetValue(channel, cell, out float result);
            value = result; return found;
        }
        public double ReadOutdoorRainUnitsPerSecond(CellCoord cell, string fluidKind)
        {
            if (grid == null || readWeather == null || readPrecipitation == null || string.IsNullOrEmpty(fluidKind)) return 0;
            var precipitation = readPrecipitation();
            if (precipitation == null || precipitation.RainUnitsPerSecond <= 0 || precipitation.FluidKind != fluidKind) return 0;
            var current = readWeather();
            if (current.Kind != WeatherKind.Rain || current.PrecipitationIntensity <= 0) return 0;
            return IsExposedToSky(cell) ? current.PrecipitationIntensity * precipitation.RainUnitsPerSecond : 0;
        }
        private bool IsExposedToSky(CellCoord cell)
        {
            if (!grid.TryGetCell(cell, out var data) || data.Area != CellArea.Exterior) return false;
            for (int y = cell.Y + 1; y < grid.Height; y++)
            {
                if (!grid.GetBoundary(new BoundaryCoord(cell.X, y, BoundaryAxis.Horizontal)).TransmitsLiquid) return false;
                if (!grid.TryGetCell(new CellCoord(cell.X, y), out var above) || above.Area == CellArea.Blocked) return false;
            }
            return grid.GetBoundary(new BoundaryCoord(cell.X, grid.Height, BoundaryAxis.Horizontal)).TransmitsLiquid;
        }
    }
}
