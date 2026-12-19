using System;
using System.Linq;
using DungeonStory.World.Campaign;
using DungeonStory.World.WorldMap;

namespace DungeonStory.World.Runtime
{
    public sealed partial class GridWorld
    {
        private CampaignDefinition strategicDefinition;
        private CampaignSimulation strategicCampaign;
        private RaidTravel campaignRaidTravel;
        public ICampaignQuery CampaignProgress => strategicCampaign?.Query;
        public ICampaignNotifications CampaignNotifications => strategicCampaign?.Notifications;

        internal void ConfigureStrategicCampaign(CampaignDefinition definition,bool enableRaidPacing=true)
        {
            if(strategicCampaign!=null||Campaign.Region==null)throw new InvalidOperationException("A generated map and an unconfigured campaign are required.");
            var availableDefinition=definition;
            if(!enableRaidPacing&&definition.Pacing!=null)
                definition=new CampaignDefinition(definition.Sources.ToArray(),definition.Effects.ToArray(),definition.GoalSites.ToArray(),firstRaid:definition.FirstRaid,awareness:definition.Awareness);
            foreach(var source in definition.Sources)
            {
                bool known=false;foreach(var party in travelDefinitions)if(party.Id==source.TravelDefinition&&!party.PlayerControlled)known=true;
                if(!known)throw new ArgumentException("Unknown campaign travel party: "+source.TravelDefinition);
                if (source.Recruitment != null && !Campaign.Forts.Any(fort => fort.Id == source.SiteId && fort.Recruitments.Any(program => program.Id == source.Recruitment)))
                    throw new ArgumentException("Raid source refers to an unknown training program: " + source.Id);
                void CheckRoster(System.Collections.Generic.IReadOnlyList<Industry.RaidRosterEntry> roster)
                {
                    foreach (var row in roster)
                        if (row.Recruitment != null && !Campaign.Forts.Any(fort => fort.Id == source.SiteId && fort.Recruitments.Any(program => program.Id == row.Recruitment)))
                            throw new ArgumentException("Raid roster refers to an unknown training program: " + source.Id + "/" + row.Recruitment);
                }
                CheckRoster(source.Plan.Roster);
                foreach (var stage in source.Stages) CheckRoster(stage.Roster);
            }
            double TravelDuration(RaidSourceDefinition source) =>
                Campaign.Region.TryGetSite(source.SiteId, out var site) &&
                travel.Parties.TryEstimateTravel(source.TravelDefinition, site.Cell, Campaign.Region.Home, out var seconds)
                    ? seconds : double.PositiveInfinity;
            var candidate=new CampaignSimulation(definition,expeditions.CampaignQuery,Defense.PlanCommands,Defense.PlanQuery,()=>SimulatedWorkSeconds,
                (source,reason)=>UnityEngine.Debug.LogWarning($"캠페인 습격 계획 대기 · {source}: {reason}"),
                new CampaignRecoveryAccess(this,id=>actors.TryFind(id,out var actor)?actor:null),expeditions.Mobilization,new SettlementReadinessAccess(this),
                () => patronTravel.CompletedTrips, TravelDuration, expeditions.RaidSupply);
            var origins=new RaidTravelOrigin[definition.Sources.Count];
            for(int i=0;i<origins.Length;i++) {
                var source=definition.Sources[i];
                origins[i]=new(source.Id,new Travel.JourneyOriginDefinition(source.TravelDefinition,source.SiteId),definition.Pacing!=null?source.RetainedGuards:0,source.Recruitment);
            }
            var travelRuntime=new RaidTravel(admissions,journeyPopulation,travel.Parties,null,()=>Campaign.Region);
            travelRuntime.ConfigureCampaignOrigins(origins,expeditions.Mobilization,expeditions.CampaignQuery);
            travelRuntime.ConfigureSupplies(expeditions.RaidSupply,individualItems,CarryingCapacityFactor);
            DefenseSimulation.ScoutObserved += candidate.ObserveScout;
            travelRuntime.DeploymentReturned += (site, source, plan, member) =>
            {
                if (actors.TryFindRemote(member, out var actor) && actor.HasCombatBody && !actor.IsDowned && !actor.CapturedAway)
                    candidate.ObserveGarrisonReturn(site, source, plan, member);
            };
            DefenseSimulation.ConfigureTravel(travelRuntime);
            DefenseSimulation.ConfigureReadiness(candidate.Readiness);
            admissions.ConfigureRaidReturns(travelRuntime);
            strategicDefinition=availableDefinition;strategicCampaign=candidate;campaignRaidTravel=travelRuntime;
        }
    }
}
