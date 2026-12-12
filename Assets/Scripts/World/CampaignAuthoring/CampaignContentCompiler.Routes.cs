using System;
using System.Collections.Generic;
using DungeonStory.World.Trade;
using DungeonStory.World.Travel;

namespace DungeonStory.World.Content
{
    public static partial class CampaignContentCompiler
    {
        public static JourneyOriginDefinition CompileRaidOrigin(RaidRouteSO source)
        {
            RequireSource(source);
            if (!source.Origin || !source.Origin.Battlefield) throw new ArgumentException("A raid origin needs its garrison/economy template: " + source.name);
            return source.CompileOrigin();
        }

        public static CaravanRouteDefinition[] CompileCaravanRoutes(IReadOnlyList<CaravanRouteSO> sources,
            Func<WorldItemSO, string> requireEquipment)
        {
            if (sources == null) throw new ArgumentNullException(nameof(sources));
            if (requireEquipment == null) throw new ArgumentNullException(nameof(requireEquipment));
            var result = new CaravanRouteDefinition[sources.Count];
            var caravans = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < result.Length; i++)
            {
                var source = sources[i];
                if (!source) throw new ArgumentException($"Missing caravan route at {i}.", nameof(sources));
                var route = source.Compile(requireEquipment);
                if (!caravans.Add(route.Caravan)) throw new ArgumentException("Duplicate route for caravan " + route.Caravan, nameof(sources));
                result[i] = route;
            }
            return result;
        }
    }
}
