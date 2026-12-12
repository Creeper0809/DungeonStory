using System;
using System.Collections.Generic;
using DungeonStory.World.Expeditions;
using DungeonStory.World.WorldMap;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/World Map Generation")]
    public sealed class WorldMapGenerationSO : ScriptableObject
    {
        [Serializable] private struct Placement
        {
            public WorldSiteSO site;
            [Min(1)] public int minDistance, maxDistance;
            public bool primaryObjective;
        }

        [Serializable] private struct SettlementPlacement
        {
            public WorldSettlementSO settlement;
            [Min(1)] public int minDistance, maxDistance;
        }

        [SerializeField, Min(1)] private int radius = 8;
        [SerializeField] private bool rectangular;
        [SerializeField, Min(1)] private int halfColumns = 16;
        [SerializeField, Min(1)] private int halfRows = 10;
        [SerializeField, Min(1)] private int goalRadius = 6;
        [SerializeField, Min(.01f)] private float secondsPerStep = 6;
        [SerializeField] private HexTerrainSO[] terrains = Array.Empty<HexTerrainSO>();
        [SerializeField] private HexTerrainSO connectionTerrain;
        [SerializeField] private Placement[] placements = Array.Empty<Placement>();

        [SerializeField, HideInInspector] private SettlementPlacement[] settlementPlacements = Array.Empty<SettlementPlacement>();
        [SerializeField] private PatronRouteSO[] patronRoutes = Array.Empty<PatronRouteSO>();
        internal IEnumerable<WorldSiteSO> PrimaryObjectives
        {
            get
            {
                if (placements == null) throw new ArgumentException("Missing world map placements on " + name);
                foreach (var placement in placements) if (placement.primaryObjective)
                    yield return placement.site ? placement.site : throw new ArgumentException("Missing primary objective site on " + name);
            }
        }
        internal IReadOnlyList<PatronRouteSO> PatronRoutes => patronRoutes ?? throw new ArgumentException("Missing patron routes on " + name);
        public string PatronOriginDisplayName(string origin)
        {
            foreach (var route in PatronRoutes)
                if (route && route.OriginId == origin && route.Settlement) return route.Settlement.Label;
            return null;
        }
        internal IEnumerable<WorldSiteSO> EnumerateSites()
        {
            RequireMigratedPlacements();
            foreach (var placement in placements)
            {
                if (!placement.site) throw new ArgumentException("Missing world map site on " + name);
                yield return placement.site;
            }
        }
        private void RequireMigratedPlacements()
        {
            if (settlementPlacements == null || settlementPlacements.Length != 0)
                throw new ArgumentException("Legacy settlement placements must be migrated before compiling " + name);
            if (placements == null) throw new ArgumentException("Missing world map placements on " + name);
        }

        internal IEnumerable<FortressSiteSO> EnumerateFortSites()
        {
            foreach (var site in EnumerateSites()) if (site is FortressSiteSO fort) yield return fort;
        }

        internal HexWorldDefinition Compile(Predicate<WorldItemSO> knownItems, out FortDefinition[] forts,
            Converter<CharacterSpeciesSO, string> resolveSpecies = null, Converter<CampaignFactionSO, string> resolveOwnerFaction = null)
        {
            if (knownItems == null) throw new ArgumentNullException(nameof(knownItems));
            if (terrains == null || placements == null || settlementPlacements == null || !connectionTerrain)
                throw new ArgumentException("Missing world map terrain or placement configuration on " + name);
            var terrainIds = new HashSet<string>(StringComparer.Ordinal);
            var terrainRefs = new HashSet<HexTerrainSO>();
            var compiledTerrains = new HexTerrain[terrains.Length];
            for (int i = 0; i < terrains.Length; i++)
            {
                var terrain = terrains[i];
                if (!terrain || !terrainRefs.Add(terrain) || !terrainIds.Add(terrain.Id))
                    throw new ArgumentException($"Missing or duplicate terrain at {i} on {name}.");
                compiledTerrains[i] = terrain.Compile();
            }
            if (!terrainRefs.Contains(connectionTerrain))
                throw new ArgumentException("Connection terrain must belong to the world map terrain list on " + name);
            var siteIds = new HashSet<string>(StringComparer.Ordinal);
            var siteRefs = new HashSet<WorldSiteSO>();
            var rules = new HexSiteRule[placements.Length];
            var compiledForts = new List<FortDefinition>();
            var countries = new List<WorldCountryDefinition>();
            var countryRefs = new Dictionary<string, WorldCountrySO>(StringComparer.Ordinal);
            var factionRefs = new Dictionary<string, CampaignFactionSO>(StringComparer.Ordinal);
            void RegisterFaction(CampaignFactionSO faction)
            {
                if (!faction) return;
                faction.Validate();
                if (factionRefs.TryGetValue(faction.Id, out var previous) && previous != faction)
                    throw new ArgumentException("Conflicting site faction ID: " + faction.Id);
                factionRefs[faction.Id] = faction;
                if (resolveOwnerFaction != null) resolveOwnerFaction(faction);
            }
            RequireMigratedPlacements();
            for (int i = 0; i < placements.Length; i++)
            {
                var placement = placements[i];
                if (!placement.site || !siteRefs.Add(placement.site) || !siteIds.Add(placement.site.Id))
                    throw new ArgumentException($"Missing or duplicate world site at {i} on {name}.");
                var site = placement.site;
                rules[i] = site.CompileRule(placement.minDistance, placement.maxDistance, placement.primaryObjective);
                RegisterFaction(site.OwnerFaction);
                if (site.Battlefield)
                    compiledForts.Add(site.Battlefield.CompileFor(site, knownItems, resolveSpecies, resolveOwnerFaction));
                var country = site.Country;
                if (!country) continue;
                if (countryRefs.TryGetValue(country.Id, out var previousCountry))
                {
                    if (previousCountry != country) throw new ArgumentException("Conflicting country ID: " + country.Id);
                }
                else
                {
                    var definitionCountry = country.Compile();
                    RegisterFaction(country.Faction);
                    countryRefs.Add(country.Id, country); countries.Add(definitionCountry);
                }
            }
            var area = rectangular ? HexRegionArea.Rectangle(halfColumns, halfRows) : HexRegionArea.Hexagon(radius);
            var definition = new HexWorldDefinition(area, goalRadius, secondsPerStep, connectionTerrain.Id, compiledTerrains, rules, countries);
            forts = compiledForts.ToArray();
            return definition;
        }
    }
}
