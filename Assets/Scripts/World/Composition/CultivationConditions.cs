using DungeonStory.World.Cultivation;
using DungeonStory.World.Environment;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Runtime
{
    internal sealed class CultivationConditions : ICultivationConditions
    {
        private readonly EnvironmentQuery environment;
        internal CultivationConditions(EnvironmentQuery environment) => this.environment = environment;
        public bool TryRead(string channel, CellCoord cell, out double value)
        {
            bool found = environment.TryGetValue(channel, cell, out float result);
            value = result; return found;
        }
    }
}
