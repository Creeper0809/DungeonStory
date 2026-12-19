using System;
using System.Collections.Generic;
using DungeonStory.World.Campaign;

namespace DungeonStory.World.Content
{
    public static partial class CampaignContentCompiler
    {
        public static CampaignDefinition CompileCampaign(CampaignScenarioSO source, WorldMapGenerationSO actualMap,
            Predicate<string> knownParty, Predicate<string> knownKind, Predicate<string> knownObjective, Predicate<WorldItemSO> knownItem = null)
        {
            RequireSource(source);
            RequireSource(actualMap);
            if (knownParty == null) throw new ArgumentNullException(nameof(knownParty));
            if (knownKind == null) throw new ArgumentNullException(nameof(knownKind));
            if (knownObjective == null) throw new ArgumentNullException(nameof(knownObjective));
            if (source.Map != actualMap)
                throw new ArgumentException("Campaign scenario must reference the active world map on " + source.name);

            var sites = new HashSet<WorldSiteSO>();
            var siteIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var site in EnumerateSites(actualMap))
                if (!sites.Add(site) || !siteIds.Add(site.Id))
                    throw new ArgumentException("Duplicate campaign map fortress " + site.Id + " on " + actualMap.name);

            var sourceAssets = source.Sources;
            var rosterOverrides = source.Autonomy ? source.Autonomy.CompileRosterOverrides(sourceAssets) : null;
            var autonomy = source.Autonomy ? source.Autonomy.Compile(knownObjective) : null;
            var sourceRefs = new HashSet<RaidSourceSO>();
            var sourceIds = new HashSet<string>(StringComparer.Ordinal);
            var parties = new List<TravelPartySO>();
            var partyRefs = new HashSet<TravelPartySO>();
            var sources = new RaidSourceDefinition[sourceAssets.Count];
            for (int i = 0; i < sources.Length; i++)
            {
                var item = sourceAssets[i];
                if (!item || !sourceRefs.Add(item))
                    throw new ArgumentException("Missing or repeated raid source at " + i + " on " + source.name);
                if (!sourceIds.Add(item.Id))
                    throw new ArgumentException("Duplicate raid source ID " + item.Id + " on " + source.name);
                if (!item.Route || !sites.Contains(item.Route.Origin) || !item.Route.Origin.Battlefield)
                    throw new ArgumentException("Raid route origin must belong to the campaign map on " + item.name);
                RaidRosterSO rosterOverride = null;
                rosterOverrides?.TryGetValue(item, out rosterOverride);
                sources[i] = item.Compile(knownParty, knownKind, knownObjective, sites.Contains, knownItem, rosterOverride);
                if (partyRefs.Add(item.Route.Party)) parties.Add(item.Route.Party);
            }
            foreach (var party in CompileTravelParties(parties))
                if (party.PlayerControlled)
                    throw new ArgumentException("A raid source needs a non-player travel party: " + party.Id);

            var effectAssets = source.Effects;
            var effectRefs = new HashSet<CampaignSiteEffectSO>();
            var effectRelations = new HashSet<(string Site, string Target)>();
            var effects = new CampaignEffectDefinition[effectAssets.Count];
            for (int i = 0; i < effects.Length; i++)
            {
                var effect = effectAssets[i];
                if (!effect || !effectRefs.Add(effect))
                    throw new ArgumentException("Missing or repeated campaign effect at " + i + " on " + source.name);
                effects[i] = effect.Compile(sites.Contains, sourceRefs.Contains);
                foreach (var target in effects[i].Targets)
                    if (!effectRelations.Add((effects[i].SiteId, target)))
                        throw new ArgumentException("Repeated campaign support relation to " + target + " on " + effect.name);
            }

            var goalAssets = source.Goals;
            var goalRefs = new HashSet<CampaignGoalSO>();
            var goalSites = new HashSet<WorldSiteSO>();
            var goals = new string[goalAssets.Count];
            for (int i = 0; i < goals.Length; i++)
            {
                var goal = goalAssets[i];
                if (!goal || !goalRefs.Add(goal))
                    throw new ArgumentException("Missing or repeated campaign goal at " + i + " on " + source.name);
                goals[i] = goal.Compile(sites.Contains);
                if (!goalSites.Add(goal.Site))
                    throw new ArgumentException("Repeated campaign goal fortress " + goals[i] + " on " + source.name);
            }
            foreach (var primary in actualMap.PrimaryObjectives)
                if (!goalSites.Contains(primary))
                    throw new ArgumentException("Campaign goals must include each world map primary objective on " + source.name + ": " + primary.Id);
            return new CampaignDefinition(sources, effects, goals, source.Pacing ? source.Pacing.Compile() : null,
                source.FirstRaid ? source.FirstRaid.Compile() : null, source.Awareness ? source.Awareness.Compile() : null,
                autonomy: autonomy);
        }
    }
}
