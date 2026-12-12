using System;
using System.Collections.Generic;
using DungeonStory.World.Expeditions;
using DungeonStory.World.Trade;
using DungeonStory.World.Travel;
using DungeonStory.World.WorldMap;

namespace DungeonStory.World.Content
{
    public static partial class CampaignContentCompiler
    {
        public static string ResolveFaction(CampaignFactionSO source, IReadOnlyList<TravelPartySO> registeredParties)
        {
            RequireSource(source);
            if (registeredParties == null) throw new ArgumentNullException(nameof(registeredParties));
            foreach (var party in registeredParties)
                if (party && party.Faction == source) { source.Validate(); return source.Id; }
            throw new ArgumentException("Site or country must reference a registered travel faction: " + source.name);
        }

        internal static string RequireSpecies(CharacterSpeciesSO species, Converter<CharacterSpeciesSO, string> resolveSpecies, string owner)
        {
            if (!species) throw new ArgumentException("Missing character species on " + owner);
            string id = species.Id;
            if (resolveSpecies != null) id = resolveSpecies(species);
            if (string.IsNullOrWhiteSpace(id)) throw new ArgumentException("Invalid registered character species on " + owner);
            return id;
        }

        public static HexWorldDefinition CompileWorldMap(WorldMapGenerationSO source,
            Predicate<WorldItemSO> registeredItems, out FortDefinition[] forts, Converter<CharacterSpeciesSO, string> resolveSpecies = null,
            Converter<CampaignFactionSO, string> resolveOwnerFaction = null)
        {
            RequireSource(source);
            if (registeredItems == null) throw new ArgumentNullException(nameof(registeredItems));
            return source.Compile(registeredItems, out forts, resolveSpecies, resolveOwnerFaction);
        }

        public static FortDefinition CompileFort(WorldSiteSO source, Predicate<WorldItemSO> registeredItems,
            Converter<CharacterSpeciesSO, string> resolveSpecies = null, Converter<CampaignFactionSO, string> resolveOwnerFaction = null)
        {
            RequireSource(source);
            if (registeredItems == null) throw new ArgumentNullException(nameof(registeredItems));
            if (!source.Battlefield) throw new ArgumentException("Site has no battlefield template: " + source.name);
            return source.Battlefield.CompileFor(source, registeredItems, resolveSpecies, resolveOwnerFaction);
        }

        public static CaravanDefinition CompileCaravan(TradeCaravanSO source, Func<WorldItemSO, string> requireItem)
        {
            RequireSource(source);
            if (requireItem == null) throw new ArgumentNullException(nameof(requireItem));
            return source.Compile(requireItem);
        }

        public static IEnumerable<FortressSiteSO> EnumerateFortSites(WorldMapGenerationSO source)
        {
            RequireSource(source);
            return source.EnumerateFortSites();
        }

        public static IEnumerable<WorldSiteSO> EnumerateSites(WorldMapGenerationSO source)
        {
            RequireSource(source);
            return source.EnumerateSites();
        }

        public static TravelPartyDefinition[] CompileTravelParties(IReadOnlyList<TravelPartySO> sources)
        {
            if (sources == null) throw new ArgumentNullException(nameof(sources));
            var parties = new HashSet<string>(StringComparer.Ordinal);
            var factions = new Dictionary<string, CampaignFactionSO>(StringComparer.Ordinal);
            var profileSources = new Dictionary<string, TravelProfileSO>(StringComparer.Ordinal);
            var profiles = new Dictionary<string, TravelProfile>(StringComparer.Ordinal);
            var result = new TravelPartyDefinition[sources.Count];
            for (int i = 0; i < sources.Count; i++)
            {
                var source = sources[i];
                if (!source) throw new ArgumentException($"Missing travel party at {i}.", nameof(sources));
                if (!parties.Add(source.Id))
                    throw new ArgumentException($"Duplicate travel party ID {source.Id} on {source.name}.", nameof(sources));
                var faction = source.Faction;
                var profile = source.Profile;
                if (!faction || !profile)
                    throw new ArgumentException($"Missing faction or travel profile on {source.name}.", nameof(sources));
                faction.Validate();
                string factionId = faction.Id;
                if (factions.TryGetValue(factionId, out var previousFaction) && previousFaction != faction)
                    throw new ArgumentException($"Conflicting faction ID {factionId} on {source.name}: {previousFaction.name} and {faction.name}.", nameof(sources));
                factions[factionId] = faction;
                string profileId = profile.Id;
                if (profileSources.TryGetValue(profileId, out var previousProfile) && previousProfile != profile)
                    throw new ArgumentException($"Conflicting travel profile ID {profileId} on {source.name}: {previousProfile.name} and {profile.name}.", nameof(sources));
                if (!profiles.TryGetValue(profileId, out var compiledProfile))
                {
                    compiledProfile = profile.Compile();
                    profileSources.Add(profileId, profile);
                    profiles.Add(profileId, compiledProfile);
                }
                result[i] = source.Compile(factionId, compiledProfile);
            }
            return result;
        }

        private static void RequireSource(UnityEngine.Object source)
        {
            if (!source) throw new ArgumentNullException(nameof(source));
        }
    }
}
