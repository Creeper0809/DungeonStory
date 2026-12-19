using System;

namespace DungeonStory.World.Campaign
{
    public sealed class AutonomousRaidDefinition
    {
        public string ScoutObjective { get; }
        internal double SearchRate { get; }
        internal double RumorPerVisit { get; }
        internal double InformationLifetime { get; }
        internal double DecisionInterval { get; }
        internal double ReturnGrace { get; }
        internal double Initiative { get; }

        public AutonomousRaidDefinition(string scoutObjective, double searchRate = .00018, double rumorPerVisit = .08,
            double informationLifetime = 5400, double decisionInterval = 10, double returnGrace = 360, double initiative = 1)
        {
            if (string.IsNullOrWhiteSpace(scoutObjective) || !Positive(searchRate) || !double.IsFinite(rumorPerVisit) ||
                rumorPerVisit < 0 || !Positive(informationLifetime) || !Positive(decisionInterval) ||
                !Positive(returnGrace) || !Positive(initiative))
                throw new ArgumentException("Invalid autonomous campaign policy.");
            ScoutObjective = scoutObjective;
            SearchRate = searchRate;
            RumorPerVisit = rumorPerVisit;
            InformationLifetime = informationLifetime;
            DecisionInterval = decisionInterval;
            ReturnGrace = returnGrace;
            Initiative = initiative;
        }

        private static bool Positive(double value) => double.IsFinite(value) && value > 0;
    }

    public enum RaidSignalKind { None, Rumor, Scouting, Support, Mobilizing, Recovery }
    public readonly struct RaidSignalView
    {
        public RaidSignalKind Kind { get; }
        public long PlanId { get; }
        internal RaidSignalView(RaidSignalKind kind, long planId = 0) { Kind = kind; PlanId = planId; }
    }

    [Serializable]
    public sealed class AutonomousRaidState
    {
        public int completedVisits;
        public double sampledAt, nextReview, rumorUntil;
        public RaidSiteState[] sites;
    }

    [Serializable]
    public sealed class RaidSiteState
    {
        public string site, source, observer;
        public long planId;
        public int strength, returned;
        public double leads, confidence, strain, assistance, returnBy;
        public bool scouting, requestedHelp;
    }
}
