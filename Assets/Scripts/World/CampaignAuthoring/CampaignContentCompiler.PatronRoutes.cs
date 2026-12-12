using System;
using System.Collections.Generic;
using DungeonStory.World.PatronJourneys;

namespace DungeonStory.World.Content
{
    public static partial class CampaignContentCompiler
    {
        public static PatronRouteDefinition[] CompilePatronRoutes(WorldMapGenerationSO source)
        {
            RequireSource(source);
            var routes = source.PatronRoutes;
            var settlements = new HashSet<WorldSiteSO>(source.EnumerateSites());
            foreach (var route in routes)
                if (!route || !settlements.Contains(route.Settlement))
                    throw new ArgumentException("Patron route settlement must belong to its world map on " + source.name);
            return CompilePatronRoutes(routes);
        }

        public static PatronRouteDefinition[] CompilePatronRoutes(IReadOnlyList<PatronRouteSO> sources)
        {
            if (sources == null) throw new ArgumentNullException(nameof(sources));
            var ids = new HashSet<string>(StringComparer.Ordinal);
            var settlements = new Dictionary<string, WorldSiteSO>(StringComparer.Ordinal);
            var countries = new Dictionary<string, WorldCountrySO>(StringComparer.Ordinal);
            var parties = new List<TravelPartySO>();
            var partyRefs = new HashSet<TravelPartySO>();
            var result = new PatronRouteDefinition[sources.Count];
            for (int i = 0; i < result.Length; i++)
            {
                var source = sources[i];
                if (!source) throw new ArgumentException("Missing patron route at " + i);
                if (!ids.Add(source.Id)) throw new ArgumentException("Duplicate patron route ID: " + source.Id);
                result[i] = source.Compile();
                var settlement = source.Settlement;
                if (settlements.TryGetValue(settlement.Id, out var prior) && prior != settlement)
                    throw new ArgumentException("Conflicting settlement ID: " + settlement.Id);
                settlements[settlement.Id] = settlement;
                var country = settlement.Country;
                if (country)
                {
                    country.Compile();
                    if (countries.TryGetValue(country.Id, out var priorCountry) && priorCountry != country)
                        throw new ArgumentException("Conflicting country ID: " + country.Id);
                    countries[country.Id] = country;
                    if (source.Party.Faction != country.Faction) throw new ArgumentException("Patron party must use its home country's faction: " + source.Id);
                }
                if (partyRefs.Add(source.Party)) parties.Add(source.Party);
            }
            foreach (var party in CompileTravelParties(parties))
                if (party.PlayerControlled) throw new ArgumentException("A patron route needs a non-player travel party: " + party.Id);
            return result;
        }
    }
}
