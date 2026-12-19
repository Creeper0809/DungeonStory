using System;
using System.Collections.Generic;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Industry
{
    public readonly struct RaidRosterEntry
    {
        public string InvaderKind { get; }
        public int Count { get; }
        public string Recruitment { get; }
        public RaidRosterEntry(string invaderKind, int count, string recruitment = null)
        {
            if (string.IsNullOrWhiteSpace(invaderKind) || count < 1 || recruitment != null && string.IsNullOrWhiteSpace(recruitment))
                throw new ArgumentException("Invalid raid roster entry.");
            InvaderKind = invaderKind; Count = count; Recruitment = recruitment;
        }
    }
    public readonly struct RaidProvision
    {
        public string InvaderKind { get; }
        public string Item { get; }
        public int UnitsPerMember { get; }
        public RaidProvision(string invaderKind,string item,int unitsPerMember)
        {
            if(string.IsNullOrWhiteSpace(invaderKind)||string.IsNullOrWhiteSpace(item)||unitsPerMember<1)throw new ArgumentException("Invalid raid provision.");
            InvaderKind=invaderKind;Item=item;UnitsPerMember=unitsPerMember;
        }
    }
    public sealed class RaidPlanDefinition
    {
        public string ObjectiveId { get; }
        // Compatibility summary. Mixed plans expose their complete Roster.
        public string InvaderKind => Roster[0].InvaderKind;
        public IReadOnlyList<RaidRosterEntry> Roster { get; }
        public IReadOnlyList<RaidProvision> Provisions { get; }
        public CellCoord Entry { get; }
        public int Count { get; }
        public double PreparationWork { get; }
        public double AdmissionInterval { get; }
        public RaidPlanDefinition ForCount(int count)
        {
            if (count < 1 || count > Count) throw new ArgumentOutOfRangeException(nameof(count));
            if (count == Count) return this;
            var counts = new int[Roster.Count]; var remainders = new long[Roster.Count]; int allocated = 0;
            for (int i = 0; i < counts.Length; i++)
            { long scaled = (long)Roster[i].Count * count; counts[i] = (int)(scaled / Count); remainders[i] = scaled % Count; allocated += counts[i]; }
            while (allocated < count)
            { int best = 0; for (int i = 1; i < counts.Length; i++) if (remainders[i] > remainders[best]) best = i; counts[best]++; remainders[best] = -1; allocated++; }
            var rows = new List<RaidRosterEntry>();
            for (int i = 0; i < counts.Length; i++) if (counts[i] > 0) rows.Add(new(Roster[i].InvaderKind, counts[i], Roster[i].Recruitment));
            return new(ObjectiveId, rows.ToArray(), Entry, PreparationWork, AdmissionInterval, CopyProvisions());
        }
        public RaidPlanDefinition WithPreparationWork(double work) => new(ObjectiveId, CopyRoster(), Entry, work, AdmissionInterval, CopyProvisions());
        private RaidProvision[] CopyProvisions() {var rows=new RaidProvision[Provisions.Count];for(int i=0;i<rows.Length;i++)rows[i]=Provisions[i];return rows;}
        private RaidRosterEntry[] CopyRoster() { var rows = new RaidRosterEntry[Roster.Count]; for (int i=0;i<rows.Length;i++) rows[i]=Roster[i]; return rows; }
        public RaidPlanDefinition(string objectiveId, string invaderKind, CellCoord entry, int count, double preparationWork, double admissionInterval)
            : this(objectiveId, new[]{new RaidRosterEntry(invaderKind,count)}, entry, preparationWork, admissionInterval) { }
        public RaidPlanDefinition(string objectiveId, RaidRosterEntry[] roster, CellCoord entry, double preparationWork, double admissionInterval, RaidProvision[] provisions = null)
        {
            if (string.IsNullOrWhiteSpace(objectiveId) || roster == null || roster.Length == 0 ||
                !double.IsFinite(preparationWork) || preparationWork < 0 || !double.IsFinite(admissionInterval) || admissionInterval <= 0)
                throw new ArgumentException("Invalid raid plan definition.");
            var copy = (RaidRosterEntry[])roster.Clone(); var kinds = new HashSet<string>(StringComparer.Ordinal); int count=0;
            foreach (var row in copy)
            { if (string.IsNullOrWhiteSpace(row.InvaderKind) || row.Count<1 || !kinds.Add(row.InvaderKind)) throw new ArgumentException("Invalid or duplicate raid roster kind."); count=checked(count+row.Count); }
            var supplies=provisions==null?Array.Empty<RaidProvision>():(RaidProvision[])provisions.Clone();
            var supplyKeys=new HashSet<(string kind,string item)>();
            foreach(var supply in supplies)if(string.IsNullOrWhiteSpace(supply.InvaderKind)||string.IsNullOrWhiteSpace(supply.Item)||supply.UnitsPerMember<1||!supplyKeys.Add((supply.InvaderKind,supply.Item)))throw new ArgumentException("Invalid or duplicate raid provision.");
            Provisions=Array.AsReadOnly(supplies);
            ObjectiveId=objectiveId; Roster=Array.AsReadOnly(copy); Entry=entry; Count=count;
            PreparationWork=preparationWork; AdmissionInterval=admissionInterval;
        }
        internal bool SameRoster(RaidPlanDefinition other)
        {
            if(Provisions.Count!=other.Provisions.Count)return false;
            for(int i=0;i<Provisions.Count;i++)if(Provisions[i].InvaderKind!=other.Provisions[i].InvaderKind || Provisions[i].Item!=other.Provisions[i].Item || Provisions[i].UnitsPerMember!=other.Provisions[i].UnitsPerMember)return false;
            if (Roster.Count != other.Roster.Count) return false;
            for(int i=0;i<Roster.Count;i++) if(Roster[i].InvaderKind!=other.Roster[i].InvaderKind || Roster[i].Count!=other.Roster[i].Count || Roster[i].Recruitment!=other.Roster[i].Recruitment)return false;
            return true;
        }
    }
    public readonly struct RaidPlanRequest
    {
        public string SourceId { get; }
        public long Sequence { get; }
        public RaidPlanDefinition Definition { get; }
        public RaidPlanRequest(string sourceId, long sequence, RaidPlanDefinition definition)
        { SourceId = sourceId; Sequence = sequence; Definition = definition; }
    }
    public readonly struct RaidReadinessView
    {
        public bool Available { get; }
        public double PreparationRate { get; }
        public string Reason { get; }
        public string SiteId { get; }
        public RaidReadinessView(bool available, double preparationRate, string reason = null, string siteId = null)
        {
            if (!double.IsFinite(preparationRate) || preparationRate < 0 || available && preparationRate <= 0)
                throw new ArgumentException("Invalid raid preparation rate.");
            Available = available; PreparationRate = preparationRate; Reason = reason; SiteId = siteId;
        }
    }
    public interface IRaidReadiness { RaidReadinessView Read(string sourceId); }
    public interface IRaidDeparture { bool TryDepart(string actorId); }
    public interface IRaidPlanCommands { bool TryPlan(RaidPlanRequest request, out long planId, out string reason); }
    public interface IRaidPlanQuery
    {
        int CommittedCount { get; }
        int OperationalCount => CommittedCount;
        int CountAwaitingMuster(string siteId,string source=null);
        bool HasOpenPlan(string sourceId);
        bool HasOperationalPlan(string sourceId) => HasOpenPlan(sourceId);
        bool TryReadPlan(long planId, out RaidPlanView plan);
        void CopyPlans(List<RaidPlanView> output);
    }
}
