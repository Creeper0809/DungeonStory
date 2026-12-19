using System;
using System.Collections.Generic;
using DungeonStory.World.Expeditions;
using DungeonStory.World.Industry;

namespace DungeonStory.World.Campaign
{
    public sealed class RaidStageDefinition
    {
        public IReadOnlyList<RaidRosterEntry> Roster { get; }
        public IReadOnlyList<string> RequiredCapturedSites { get; }
        public bool RequiresFirstRaidCompletion { get; }
        public double MinimumAwareness { get; }
        public RaidStageDefinition(RaidRosterEntry[] roster,string[] requiredCapturedSites,bool requiresFirstRaidCompletion=false,double minimumAwareness=0)
        {
            if(!double.IsFinite(minimumAwareness)||minimumAwareness<0)throw new ArgumentException("Invalid raid awareness threshold.");
            MinimumAwareness=minimumAwareness;
            var validated=new RaidPlanDefinition("stage",roster,default,0,1);
            if(requiredCapturedSites==null)throw new ArgumentNullException(nameof(requiredCapturedSites));
            var unique=new HashSet<string>(StringComparer.Ordinal);
            foreach(var site in requiredCapturedSites)if(string.IsNullOrWhiteSpace(site)||!unique.Add(site))throw new ArgumentException("Invalid stage progression site.");
            Roster=validated.Roster;RequiredCapturedSites=Array.AsReadOnly((string[])requiredCapturedSites.Clone());RequiresFirstRaidCompletion=requiresFirstRaidCompletion;
        }
        internal RaidPlanDefinition Plan(RaidPlanDefinition basis)
        {
            var rows=new RaidRosterEntry[Roster.Count];for(int i=0;i<rows.Length;i++)rows[i]=Roster[i];
            var provisions=new RaidProvision[basis.Provisions.Count];for(int i=0;i<provisions.Length;i++)provisions[i]=basis.Provisions[i];
            return new(basis.ObjectiveId,rows,basis.Entry,basis.PreparationWork,basis.AdmissionInterval,provisions);
        }
    }
    public sealed class RaidSourceDefinition
    {
        public string Id { get; }
        public string SiteId { get; }
        public string TravelDefinition { get; }
        public RaidPlanDefinition Plan { get; }
        public double InitialDelay { get; }
        public double RepeatInterval { get; }
        public double RetryInterval { get; }
        public double BasePreparationRate { get; }
        public double MaximumPreparationRate { get; }
        public int RetainedGuards { get; }
        public string Recruitment { get; }
        public IReadOnlyList<RaidStageDefinition> Stages { get; }
        public RaidSourceDefinition(string id, string siteId, string travelDefinition, RaidPlanDefinition plan,
            double initialDelay, double repeatInterval, double retryInterval = 1, double basePreparationRate = 1, double maximumPreparationRate = 1, int retainedGuards = 0, string recruitment = null, RaidStageDefinition[] stages = null)
        {
            if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(siteId) || string.IsNullOrWhiteSpace(travelDefinition) || plan == null ||
                !double.IsFinite(initialDelay) || initialDelay < 0 || !Positive(repeatInterval) || !Positive(retryInterval) ||
                !Positive(basePreparationRate) || !Positive(maximumPreparationRate) || maximumPreparationRate < basePreparationRate || retainedGuards < 0)
                throw new ArgumentException("Invalid campaign raid source: " + id);
            Id = id; SiteId = siteId; TravelDefinition = travelDefinition; Plan = plan;
            InitialDelay = initialDelay; RepeatInterval = repeatInterval; RetryInterval = retryInterval;
            BasePreparationRate = basePreparationRate; MaximumPreparationRate = maximumPreparationRate;
            RetainedGuards = retainedGuards; Recruitment = recruitment;
            var stageCopy=stages==null?Array.Empty<RaidStageDefinition>():(RaidStageDefinition[])stages.Clone();
            foreach(var stage in stageCopy)if(stage==null)throw new ArgumentException("Missing raid stage.");
            Stages=Array.AsReadOnly(stageCopy);
        }
        private static bool Positive(double n) => double.IsFinite(n) && n > 0;
    }
    public abstract class CampaignEffectDefinition
    {
        public string SiteId { get; }
        public IReadOnlyList<string> Targets { get; }
        protected CampaignEffectDefinition(string siteId, string[] targets)
        {
            if (string.IsNullOrWhiteSpace(siteId) || targets == null || targets.Length == 0) throw new ArgumentException("Missing campaign effect relations.");
            var unique = new HashSet<string>(StringComparer.Ordinal);
            foreach (var id in targets) if (string.IsNullOrWhiteSpace(id) || !unique.Add(id)) throw new ArgumentException("Invalid campaign effect target.");
            SiteId = siteId; Targets = Array.AsReadOnly((string[])targets.Clone());
        }
        internal abstract double PreparationContribution { get; }
    }
    public sealed class RaidPreparationSupport : CampaignEffectDefinition
    {
        public double Contribution { get; }
        internal override double PreparationContribution => Contribution;
        public RaidPreparationSupport(string siteId, string[] targets, double contribution) : base(siteId, targets)
        {
            if (!double.IsFinite(contribution) || contribution < 0) throw new ArgumentException("Invalid preparation support.");
            Contribution = contribution;
        }
    }
    public sealed class CampaignDefinition
    {
        public IReadOnlyList<RaidSourceDefinition> Sources { get; }
        public IReadOnlyList<CampaignEffectDefinition> Effects { get; }
        public IReadOnlyList<string> GoalSites { get; }
        public RaidPacingDefinition Pacing { get; }
        public FirstRaidDefinition FirstRaid { get; }
        public CampaignAwarenessDefinition Awareness { get; }
        public AutonomousRaidDefinition Autonomy { get; }
        public CampaignDefinition(RaidSourceDefinition[] sources, CampaignEffectDefinition[] effects, string[] goalSites, RaidPacingDefinition pacing = null, FirstRaidDefinition firstRaid = null, CampaignAwarenessDefinition awareness = null, AutonomousRaidDefinition autonomy = null)
        {
            if (sources == null || effects == null || goalSites == null) throw new ArgumentException("Missing campaign definition.");
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var s in sources) if (s == null || !ids.Add(s.Id)) throw new ArgumentException("Missing or duplicate campaign source.");
            var relations = new HashSet<(string site, string target)>();
            foreach (var e in effects)
            {
                if (e == null) throw new ArgumentException("Missing campaign effect.");
                foreach (var t in e.Targets) if (!ids.Contains(t) || !relations.Add((e.SiteId,t))) throw new ArgumentException("Unknown or repeated campaign support relation.");
            }
            ids.Clear();
            foreach (var goal in goalSites) if (string.IsNullOrWhiteSpace(goal) || !ids.Add(goal)) throw new ArgumentException("Invalid campaign goal.");
            Sources = Array.AsReadOnly((RaidSourceDefinition[])sources.Clone());
            Effects = Array.AsReadOnly((CampaignEffectDefinition[])effects.Clone());
            GoalSites = Array.AsReadOnly((string[])goalSites.Clone());
            Pacing = pacing; FirstRaid = firstRaid; Awareness = awareness; Autonomy = autonomy;
            if (autonomy != null && (firstRaid == null || pacing == null || sources.Length == 0))
                throw new ArgumentException("Autonomous raids need campaign sources, a first raid record and a pacing policy.");
            if (autonomy != null)
                foreach (var source in Sources)
                    if (source.Plan.ObjectiveId == autonomy.ScoutObjective)
                        throw new ArgumentException("Scouting and hostilities require distinct objectives: " + source.Id);
            foreach(var source in Sources)foreach(var stage in source.Stages)
                if(stage.MinimumAwareness > (awareness?.Maximum ?? 0))throw new ArgumentException("Raid awareness condition has no compatible campaign policy.");
        }
    }
}
