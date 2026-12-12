using System;
using System.Collections.Generic;
using DungeonStory.World.JourneyCare;

namespace DungeonStory.World.Content
{
    public static partial class CampaignContentCompiler
    {
        public static JourneyCareDefinition[] CompileJourneyCare(IReadOnlyList<TravelPartySO> sources,
            Func<WorldItemSO, string> requireItem)
        {
            if (sources == null) throw new ArgumentNullException(nameof(sources));
            if (requireItem == null) throw new ArgumentNullException(nameof(requireItem));
            var parties = new HashSet<string>(StringComparer.Ordinal);
            var result = new List<JourneyCareDefinition>();
            for (int i = 0; i < sources.Count; i++)
            {
                var source = sources[i];
                if (!source) throw new ArgumentException($"Missing travel party at {i}.", nameof(sources));
                string party = source.Id;
                if (!parties.Add(party))
                    throw new ArgumentException($"Duplicate travel party ID {party} on {source.name}.", nameof(sources));
                if (source.Care) result.Add(source.Care.Compile(party, requireItem));
            }
            return result.ToArray();
        }
    }
}
