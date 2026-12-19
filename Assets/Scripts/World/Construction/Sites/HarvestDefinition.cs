using System;

namespace DungeonStory.World.Construction
{
    public sealed class WildlifeProfile
    {
        public string Tool { get; }
        public string Ammunition { get; }
        public bool Retaliates { get; }
        public double Health { get; }
        public double AlertRange { get; }
        public double Evasion { get; }
        public double FleeSeconds { get; }
        public double StrikeDamage { get; }
        public WildlifeProfile(string tool, string ammo, bool retaliates, double health, double alertRange,
            double evasion, double fleeSeconds, double strikeDamage)
        {
            if (string.IsNullOrWhiteSpace(tool) || ammo != null && string.IsNullOrWhiteSpace(ammo) ||
                !double.IsFinite(health + alertRange + evasion + fleeSeconds + strikeDamage) ||
                health <= 0 || alertRange <= 0 || evasion < 0 || fleeSeconds <= 0 || strikeDamage < 0 ||
                retaliates && strikeDamage == 0) throw new ArgumentException("Invalid wildlife profile.");
            Tool = tool; Ammunition = ammo; Retaliates = retaliates; Health = health;
            AlertRange = alertRange; Evasion = evasion; FleeSeconds = fleeSeconds; StrikeDamage = strikeDamage;
        }
    }

    public sealed class HarvestLife
    {
        public string Remains { get; }
        public int RemainsUnits { get; }
        public string GrowsInto { get; }
        public int MatureUnits { get; }
        public double GrowthSeconds { get; }
        public double RoamSeconds { get; }
        public bool RequiresShore { get; }
        public bool Swims { get; }
        public WildlifeProfile Wildlife { get; }
        public string Discovery { get; }
        public HarvestLife(string remains, int remainsUnits, string growsInto, int matureUnits,
            double growthSeconds, double roamSeconds, bool requiresShore, string discovery, bool swims = false, WildlifeProfile wildlife = null)
        {
            if ((remains == null ? remainsUnits != 0 : string.IsNullOrWhiteSpace(remains) || remainsUnits < 1) ||
                (growsInto == null ? matureUnits != 0 || growthSeconds != 0 :
                    string.IsNullOrWhiteSpace(growsInto) || matureUnits < 1 || growthSeconds <= 0) ||
                !double.IsFinite(growthSeconds) || !double.IsFinite(roamSeconds) || roamSeconds < 0 ||
                swims && (roamSeconds == 0 || requiresShore))
                throw new ArgumentException("Invalid harvest life cycle.");
            Remains = remains; RemainsUnits = remainsUnits; GrowsInto = growsInto; MatureUnits = matureUnits;
            GrowthSeconds = growthSeconds; RoamSeconds = roamSeconds; RequiresShore = requiresShore; Swims = swims;
            if (wildlife != null && (roamSeconds <= 0 || swims != (wildlife.Ammunition == null) || growsInto != null || remains != null))
                throw new ArgumentException("Hunting requires mobile wildlife and a compatible tool.");
            Wildlife = wildlife;
            Discovery = discovery;
        }
    }

    public sealed class HarvestDefinition
    {
        public string Id { get; }
        public string Item { get; }
        public int YieldUnits { get; }
        public double WorkSeconds { get; }
        public string WorkSpeedFormula { get; }
        public bool ExcavatesTerrain { get; }
        public string OrderGroup { get; }
        public string OrderLabel { get; }
        public HarvestLife Life { get; }

        public HarvestDefinition(string id, string item, int yieldUnits, double workSeconds, string workSpeedFormula,
            bool excavatesTerrain = false, string orderGroup = null, string orderLabel = null, HarvestLife life = null)
        {
            if (excavatesTerrain && life != null) throw new ArgumentException("Underground excavation cannot have a surface cycle.");
            Id = id; Item = item; YieldUnits = yieldUnits; WorkSeconds = workSeconds;
            WorkSpeedFormula = workSpeedFormula; ExcavatesTerrain = excavatesTerrain;
            OrderGroup = string.IsNullOrWhiteSpace(orderGroup) ? id : orderGroup;
            OrderLabel = string.IsNullOrWhiteSpace(orderLabel) ? null : orderLabel; Life = life;
        }
    }
}
