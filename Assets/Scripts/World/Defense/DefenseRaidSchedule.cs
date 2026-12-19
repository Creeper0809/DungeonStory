using System;
using System.Collections.Generic;
using DungeonStory.World.Persistence;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Industry
{
    public readonly struct RaidScheduleView
    {
        public string Label { get; }
        public string TargetId { get; }
        public string InvaderKind { get; }
        public IReadOnlyList<RaidRosterEntry> Roster { get; }
        public CellCoord Entry { get; }
        public int Planned { get; }
        public int Remaining { get; }
        public int Active { get; }
        public bool WaitingForCustomers { get; }
        public bool EntryBlocked { get; }

        internal RaidScheduleView(string label, string target, string kind, CellCoord entry,
            int planned, int remaining, int active, bool waiting, bool blocked, IReadOnlyList<RaidRosterEntry> roster)
        {
            Label = label; TargetId = target; InvaderKind = kind; Entry = entry;
            Planned = planned; Remaining = remaining; Active = active;
            WaitingForCustomers = waiting; EntryBlocked = blocked; Roster=roster;
        }
    }

    public readonly struct RaidPlanView
    {
        public long PlanId { get; }
        public string SourceId { get; }
        public string SourceSiteId { get; }
        public string Problem { get; }
        public string ObjectiveId { get; }
        public string Label { get; }
        public string TargetId { get; }
        public string InvaderKind { get; }
        public IReadOnlyList<RaidRosterEntry> Roster { get; }
        public CellCoord Entry { get; }
        public int Planned { get; }
        public double PreparationRemaining { get; }
        public double? EstimatedArrivalRemaining { get; }
        public bool Marching { get; }
        public bool Approaching => PreparationRemaining > 0 || Marching;
        internal RaidPlanView(long id, string objectiveId, string label, string target, string kind,
            CellCoord entry, int planned, double preparationRemaining, bool marching, double? estimatedArrivalRemaining, string source = null, string problem = null, string sourceSite = null, IReadOnlyList<RaidRosterEntry> roster = null)
        {
            PlanId = id; SourceId = source; SourceSiteId = sourceSite; Problem = problem; ObjectiveId = objectiveId; Label = label; TargetId = target;
            InvaderKind = kind; Entry = entry; Planned = planned; PreparationRemaining = preparationRemaining;
            Marching = marching; EstimatedArrivalRemaining = estimatedArrivalRemaining; Roster=roster;
        }
    }

    public sealed partial class DefenseSystem
    {
        private sealed class RaidSchedule
        {
            internal readonly long PlanId;
            internal string SourceId;
            internal long Sequence;
            internal int Active;
            internal double PreparationRemaining;
            internal readonly RaidObjectiveDefinition Objective;
            internal readonly string TargetId;
            internal readonly RaidNotice Notice;
            internal readonly InvaderDefinition Kind;
            internal IReadOnlyList<RaidRosterEntry> Roster;
            internal IReadOnlyList<RaidProvision> Provisions=Array.Empty<RaidProvision>();
            internal readonly Dictionary<string,string> Members = new(StringComparer.Ordinal);
            internal readonly CellCoord Entry;
            internal readonly int Planned;
            internal readonly double Interval;
            internal int Remaining;
            internal double UntilNext;
            internal bool EntryBlocked;
            internal string TravellingParty, TravelProblem;
            internal bool Dispatched, LocalAdmissionStarted;
            internal int Withdrawn;

            internal RaidSchedule(RaidObjectiveDefinition objective, string targetId, RaidNotice notice,
                InvaderDefinition kind, CellCoord entry, int count, double interval, long planId, double preparationRemaining)
            {
                PlanId = planId; PreparationRemaining = preparationRemaining;
                Objective = objective; TargetId = targetId; Notice = notice; Kind = kind;
                Entry = entry; Planned = Remaining = count; Interval = interval;
                Roster = Array.AsReadOnly(new[]{new RaidRosterEntry(kind.Id,count)});
            }
        }

        private readonly RaidPlanBook raidPlans = new();
        private sealed class RaidPlanBook
        {
            internal readonly List<RaidSchedule> Plans = new();
            internal readonly Dictionary<string, RaidReceipt> Receipts = new(StringComparer.Ordinal);
            internal RaidSchedule Find(long id) { foreach (var p in Plans) if (p.PlanId == id) return p; return null; }
        }
        private IRaidTravel raidTravel;
        internal bool OwnsTravelParty(string id) { if (id != null) foreach (var p in raidPlans.Plans) if (p.TravellingParty == id) return true; return id != null && raidTravel?.OwnsMusterParty(id) == true; }
        internal void ConfigureTravel(IRaidTravel travel)
        { if (HasRaidSchedule) throw new InvalidOperationException("A raid is already scheduled."); raidTravel = travel ?? throw new ArgumentNullException(nameof(travel)); }
        internal void ValidateTravel()
        {
            foreach(var p in raidPlans.Plans)if(p.Dispatched)
            {
                (raidTravel??throw new ArgumentException("Missing raid travel route.")).Validate(p.TravellingParty,p.Remaining,p.SourceId);
                // A prior checkpoint could still contain a closed schedule for the tick
                // in which the last member left. Verify the real transfer before retiring it.
                if (p.Remaining == 0 && p.Active == 0)
                {
                    bool returning = false;
                    if (raidTravel is IRaidRosterTravel returnRoute)
                        foreach (var member in p.Members)
                            if (returnRoute.IsReturningFrom(p.SourceId, p.PlanId, member.Key)) { returning = true; break; }
                    if (!returning) throw new ArgumentException("Closed raid plan has no returning deployment.");
                }
                if(p.Remaining>0 && p.Members.Count>0)
                {
                    if(raidTravel is not IRaidRosterTravel rosterTravel)throw new ArgumentException("Missing roster travel validation.");
                    int present=0;foreach(var member in p.Members)if(rosterTravel.ContainsMember(p.TravellingParty,member.Key))present++;
                    if(present!=p.Remaining)throw new ArgumentException("Travelling members disagree with accepted roster.");
                }
            }
            raidPlans.Plans.RemoveAll(p => p.Remaining == 0 && p.Active == 0);
        }
        private long lastRaidPlanId;
        private bool HasRaidSchedule => raidPlans.Plans.Count != 0;
        public bool HasHostilePresence
        {
            get { foreach (var actor in incoming) if (actor.Active && actor.Objective?.IsScout != true) return true; return false; }
        }
        public bool RaidInProgress {
            get { if (HasHostilePresence) return true; foreach (var p in raidPlans.Plans) if (!p.Objective.IsScout && p.Remaining > 0 && p.PreparationRemaining <= 0 && (raidTravel == null || p.LocalAdmissionStarted)) return true; return false; }
        }

        public bool TryScheduleRaid(string objectiveId, string targetId, string invaderKind, CellCoord entry,
            int count, double intervalSeconds, out string reason)
            => TryPlanRaid(objectiveId, targetId, invaderKind, entry, count, intervalSeconds, 0, out reason);

        public bool TryPlanRaid(string objectiveId, string targetId, string invaderKind, CellCoord entry,
            int count, double intervalSeconds, double preparationSeconds, out string reason)
            => TryCreatePlan(objectiveId, targetId, invaderKind, entry, count, intervalSeconds, preparationSeconds, null, 0, out _, out reason);

        public bool TryPlanRaid(RaidPlanDefinition definition,string targetId,out string reason)
        {
            if(definition==null){reason="Missing raid plan definition.";return false;}
            return TryCreateRosterPlan(definition,targetId,null,0,out _,out reason);
        }
        private bool TryCreatePlan(string objectiveId, string targetId, string invaderKind, CellCoord entry,
            int count, double intervalSeconds, double preparationSeconds, string source, long sequence, out long id, out string reason)
        {
            id = 0;
            long reserved = Entered; foreach (var p in raidPlans.Plans) reserved += p.Remaining;
            if (source == null && (HasRaidSchedule || RaidInProgress || raidReadiness != null)) reason = "이미 진행 중인 습격이 있거나 캠페인 출발지가 필요합니다.";
            else if (lastRaidPlanId == long.MaxValue) reason = "습격 계획 식별자를 더 생성할 수 없습니다.";
            else if (!double.IsFinite(preparationSeconds) || preparationSeconds < 0)
                reason = "습격 준비 시간은 유한한 0 이상의 값이어야 합니다.";
            else if (count < 1 || count > int.MaxValue - reserved || !(intervalSeconds > 0) || !double.IsFinite(intervalSeconds))
                reason = "인원과 입장 간격은 양수여야 합니다.";
            else if (objectiveId == null || !objectives.TryGetValue(objectiveId, out var objective) ||
                targetId == null || !facilities.TryGet(targetId, out var target) || !objective.Accepts(target) || !objective.HasWork(target))
                reason = "해당 목표를 수행할 시설을 선택하세요.";
            else if (invaderKind == null || !definitions.TryGetValue(invaderKind, out var kind) || !grid.Contains(entry) ||
                !TryResolveRaidEntrance(entry,kind.Traversal,false,out entry,objective.IsScout ? null : kind))
                reason = "침입자가 설 수 있는 입구와 침입자 종류를 선택하세요.";
            else
            {
                var created = new RaidSchedule(objective, targetId, new RaidNotice(objective, target), kind, entry, count, intervalSeconds, ++lastRaidPlanId, preparationSeconds) { SourceId = source, Sequence = sequence };
                raidPlans.Plans.Add(created); id = created.PlanId;
                if (!objective.IsScout && preparationSeconds == 0 && raidTravel == null) evacuate();
                Revision++;
                reason = null;
                return true;
            }
            return false;
        }

        private Predicate<string> knownProvisionItem;
        internal void ConfigureProvisionItems(Predicate<string> registered)
        {if(HasRaidSchedule)throw new InvalidOperationException("Cannot replace active raid supply item validation.");knownProvisionItem=registered??throw new ArgumentNullException(nameof(registered));}
        private bool ValidProvisions(IReadOnlyList<RaidProvision> provisions)
        {foreach(var row in provisions)if(!definitions.ContainsKey(row.InvaderKind)||knownProvisionItem==null||!knownProvisionItem(row.Item))return false;return true;}
        private bool TryCreateRosterPlan(RaidPlanDefinition definition, string target, string source, long sequence, out long id, out string reason)
        {
            id=0;
            bool scout = objectives.TryGetValue(definition.ObjectiveId, out var objective) && objective.IsScout;
            if(!ValidProvisions(definition.Provisions)){reason="Raid provisions refer to an unknown kind or registered supply item.";return false;}
            foreach(var row in definition.Roster)
                if(!definitions.TryGetValue(row.InvaderKind,out var kind) || !TryResolveRaidEntrance(definition.Entry,kind.Traversal,false,out _,scout ? null : kind))
                { reason="A roster member has an unknown kind or invalid entrance: "+row.InvaderKind; return false; }
            if((definition.Provisions.Count>0 || definition.Roster.Count>1 && raidTravel!=null) && raidTravel is not IRaidRosterTravel)
            { reason="Raid travel does not support mixed rosters."; return false; }
            if(!TryCreatePlan(definition.ObjectiveId,target,definition.InvaderKind,definition.Entry,definition.Count,definition.AdmissionInterval,definition.PreparationWork,source,sequence,out id,out reason))return false;
            raidPlans.Find(id).Roster=definition.Roster;raidPlans.Find(id).Provisions=definition.Provisions;
            return true;
        }
        private static RaidProvision[] CopyProvisions(IReadOnlyList<RaidProvision> rows)
        {var result=new RaidProvision[rows.Count];for(int i=0;i<result.Length;i++)result[i]=rows[i];return result;}
        private static SavedRaidProvision[] CaptureProvisions(IReadOnlyList<RaidProvision> rows)
        {var result=new SavedRaidProvision[rows.Count];for(int i=0;i<result.Length;i++)result[i]=new(){kind=rows[i].InvaderKind,item=rows[i].Item,unitsPerMember=rows[i].UnitsPerMember};return result;}
        private static RaidProvision[] RestoreProvisions(SavedRaidProvision[] rows)
        {
            if(rows==null)throw new ArgumentException("Missing saved raid provision definition.");
            var result=new RaidProvision[rows.Length];for(int i=0;i<result.Length;i++){var row=rows[i]??throw new ArgumentException("Missing raid provision row.");result[i]=new(row.kind,row.item,row.unitsPerMember);}
            _=new RaidPlanDefinition("validate",new[]{new RaidRosterEntry("validate",1)},default,0,1,result);return result;
        }
        private static RaidRosterEntry[] CopyRoster(IReadOnlyList<RaidRosterEntry> roster)
        { var rows=new RaidRosterEntry[roster.Count];for(int i=0;i<rows.Length;i++)rows[i]=roster[i];return rows; }
        private static SavedRaidRosterEntry[] CaptureRoster(IReadOnlyList<RaidRosterEntry> roster)
        {
            var rows=new SavedRaidRosterEntry[roster.Count];
            for(int i=0;i<rows.Length;i++)rows[i]=new(){kind=roster[i].InvaderKind,count=roster[i].Count,recruitment=roster[i].Recruitment};
            return rows;
        }
        private static RaidRosterEntry[] RestoreRoster(SavedRaidRosterEntry[] rows,string legacyKind,int legacyCount)
        {
            if(rows==null)return new[]{new RaidRosterEntry(legacyKind,legacyCount)};
            // JsonUtility represents an absent optional string as empty on a JSON
            // round trip. Required kind/count and nonempty recruitment IDs retain
            // their strict domain validation; whitespace is still invalid.
            var result=new RaidRosterEntry[rows.Length];
            for(int i=0;i<rows.Length;i++) { var row=rows[i]??throw new ArgumentException("Missing roster entry."); result[i]=new(row.kind,row.count,row.recruitment == string.Empty ? null : row.recruitment); }
            // Shared plan validation rejects empty lists, duplicate kinds and overflow.
            _=new RaidPlanDefinition("validate",result,default,0,1);
            return result;
        }
        private InvaderDefinition NextRosterKind(RaidSchedule plan,string arriving)
        {
            if(arriving!=null && plan.Members.TryGetValue(arriving,out var id))return definitions[id];
            if(arriving!=null && plan.Roster.Count>1)throw new InvalidOperationException("Missing travelling roster assignment: "+arriving);
            int offset=plan.Planned-plan.Remaining;
            foreach(var row in plan.Roster) { if(offset<row.Count)return definitions[row.InvaderKind]; offset-=row.Count; }
            throw new InvalidOperationException("Raid roster exhausted.");
        }
        public bool TryReadPlan(out RaidPlanView plan)
        {
            if (raidPlans.Plans.Count != 1) { plan = default; return false; }
            plan = PlanView(raidPlans.Plans[0]); return true;
        }
        private RaidPlanView PlanView(RaidSchedule p)
        {
            var ready = p.SourceId == null ? new RaidReadinessView(true, 1) : raidReadiness.Read(p.SourceId);
            double? estimate = p.Dispatched ? 0 : ready.Available ? p.PreparationRemaining / ready.PreparationRate : null;
            if (raidTravel != null && p.Remaining > 0)
                estimate = estimate.HasValue && raidTravel.TryEstimateArrival(p.TravellingParty, out double journey, p.SourceId) ? estimate + journey : null;
            return new RaidPlanView(p.PlanId, p.Objective.Id, p.Objective.Label, p.TargetId, p.Kind.Id, p.Entry,
                p.Planned, p.PreparationRemaining, p.Dispatched && p.Remaining > 0 && raidTravel?.IsApproaching(p.TravellingParty) == true, estimate, p.SourceId, p.TravelProblem, ready.SiteId, p.Roster);
        }

        public bool TryReadRaid(out RaidScheduleView raid)
        {
            if (raidPlans.Plans.Count != 1) { raid = default; return false; }
            var plan = raidPlans.Plans[0];
            raid = new RaidScheduleView(plan.Objective.Label, plan.TargetId, plan.Kind.Id, plan.Entry,
                plan.Planned, plan.Remaining, plan.Active, false, plan.EntryBlocked, plan.Roster);
            return true;
        }

        private void AdvanceRaidSchedule(double seconds)
        {
            foreach (var plan in raidPlans.Plans) AdvanceRaidPlan(plan, seconds);
            raidPlans.Plans.RemoveAll(p => p.Remaining == 0 && p.Active == 0);
        }
        private void AdvanceRaidPlan(RaidSchedule plan, double seconds)
        {
            if (plan.Remaining == 0) return;
            double rate = 1;
            if (plan.SourceId != null && !plan.Dispatched)
            {
                var ready = raidReadiness.Read(plan.SourceId);
                if (!ready.Available) { plan.Withdrawn += plan.Remaining; plan.Remaining = 0; plan.TravelProblem = ready.Reason; Revision++; return; }
                rate = ready.PreparationRate;
            }
            if (plan.PreparationRemaining > 0)
            {
                double elapsed = Math.Min(seconds, plan.PreparationRemaining / rate);
                plan.PreparationRemaining = Math.Max(0, plan.PreparationRemaining - elapsed * rate);
                seconds -= elapsed;
                if (plan.PreparationRemaining > 1e-9) return;
                plan.PreparationRemaining = 0;
                if (!plan.Objective.IsScout && raidTravel == null) evacuate();
                Revision++;
            }
            string arriving = null;
            if (raidTravel != null)
            {
                if (!plan.Dispatched)
                {
                    string party, reason;
                    bool dispatched;
                    if(raidTravel is IRaidRosterTravel rosterTravel)
                    {
                        var requests=new RaidTroopRequest[plan.Roster.Count];
                        for(int i=0;i<requests.Length;i++) { var row=plan.Roster[i];var kind=definitions[row.InvaderKind]; requests[i]=new(row,kind.Equipment,kind.HumanSkills,kind.Species,plan.Provisions); }
                        dispatched=rosterTravel.TryDispatchRoster(plan.PlanId,requests,plan.Objective.Id,plan.TargetId,out party,out var members,out reason,plan.SourceId);
                        if(dispatched)foreach(var member in members)plan.Members.Add(member.Character,member.InvaderKind);
                    }
                    else dispatched=raidTravel.TryDispatch(plan.PlanId, plan.Remaining, plan.Kind.Equipment, plan.Kind.HumanSkills, plan.Objective.Id, plan.TargetId, out party, out reason, plan.SourceId, plan.Kind.Species);
                    if(!dispatched){plan.TravelProblem=reason;plan.EntryBlocked=true;return;}
                    plan.TravellingParty = party; plan.Dispatched = true; plan.TravelProblem = null; plan.EntryBlocked = false; Revision++;
                }
                if (raidTravel.TryEndApproach(plan.TravellingParty, out int returned))
                {
                    if (returned != plan.Remaining) throw new InvalidOperationException("Returned raid size disagrees with its plan.");
                    plan.Withdrawn += returned; plan.Remaining = 0; plan.TravellingParty = null; Revision++; return;
                }
                if (!raidTravel.TryPeekArrival(plan.TravellingParty, out arriving)) return;
                if (!plan.LocalAdmissionStarted) { plan.LocalAdmissionStarted = true; if (!plan.Objective.IsScout) evacuate(); Revision++; }
            }
            if (plan.UntilNext > 0) plan.UntilNext -= seconds;
            if (plan.UntilNext > 1e-9) return;
            // A depleted or demolished target sends its wave home. Reusing a facility ID
            // cannot redirect an announced raid to a replacement.
            var admissionKind=NextRosterKind(plan,arriving);
            bool admitted;
            if (plan.Notice != null && IsCurrent(plan.Notice) && plan.Objective.HasWork(plan.Notice.Target))
                admitted = TryAdmitMission(plan.Notice, admissionKind, plan.Entry, plan.TravellingParty, arriving, plan.PlanId);
            else
            {
                var returningEntry = plan.Entry;
                admitted = TryResolveRaidEntrance(returningEntry, admissionKind.Traversal, true, out returningEntry) &&
                    navigation.CanOccupy(returningEntry, admissionKind.Traversal) &&
                    AddInvader(admissionKind, returningEntry, returningEntry, default, null, plan, plan.TravellingParty, arriving, plan.PlanId);
            }
            bool blocked = !admitted;
            if (plan.EntryBlocked != blocked) Revision++;
            plan.EntryBlocked = blocked;
            if (admitted) { plan.Remaining--; if (plan.Remaining == 0) plan.TravellingParty = null; }
            plan.UntilNext = Math.Max(0, plan.Interval + Math.Min(0, plan.UntilNext));
        }

        private static bool RosterContains(RaidSchedule plan,string kind)
        { foreach(var row in plan.Roster)if(row.InvaderKind==kind)return true;return false; }
        private static SavedRaidMember[] CaptureMembers(RaidSchedule plan)
        { var rows=new SavedRaidMember[plan.Members.Count];int i=0;foreach(var pair in plan.Members)rows[i++]=new(){character=pair.Key,kind=pair.Value};return rows; }
        private SavedRaidSchedule[] CaptureRaidSchedule()
        {
            var rows = new SavedRaidSchedule[raidPlans.Plans.Count];
            for (int i = 0; i < rows.Length; i++) {
                var p = raidPlans.Plans[i];
                rows[i] = new SavedRaidSchedule { planId=p.PlanId, source=p.SourceId, sequence=p.Sequence, preparationRemaining=p.PreparationRemaining,
                    objective=p.Objective.Id,target=p.TargetId,kind=p.Kind.Id,entry=new SavedCell(p.Entry),planned=p.Planned,remaining=p.Remaining,
                    interval=p.Interval,untilNext=p.UntilNext,entryBlocked=p.EntryBlocked,targetRemoved=p.Notice==null||!IsCurrent(p.Notice),
                    dispatched=p.Dispatched,localAdmissionStarted=p.LocalAdmissionStarted,travellingParty=p.TravellingParty,travelProblem=p.TravelProblem,withdrawn=p.Withdrawn,roster=CaptureRoster(p.Roster),provisions=CaptureProvisions(p.Provisions),members=CaptureMembers(p) };
            }
            return rows;
        }
        private void RestoreRaidSchedule(SavedRaidSchedule[] rows, int version, long savedLastPlanId, SavedRaidReceipt[] receipts)
        {
            if (savedLastPlanId < 0) throw new ArgumentException("Invalid raid plan identifier.");
            lastRaidPlanId = version >= 62 ? savedLastPlanId : 0;
            rows ??= Array.Empty<SavedRaidSchedule>();
            if (version < 84 && rows.Length > 1) throw new ArgumentException("Invalid legacy raid count.");
            var seen = new HashSet<long>(); var sources = new HashSet<(string source, long sequence)>();
            foreach (var p in rows) {
                string source = string.IsNullOrEmpty(p?.source) ? null : p.source;
                long id = version >= 62 ? p?.planId ?? 0 : ++lastRaidPlanId;
                if (p == null || id <= 0 || id > lastRaidPlanId || !seen.Add(id) ||
                    source != null && (!sources.Add((source, p.sequence)) || p.sequence < 1 || raidReadiness == null || raidReadiness.Read(source).SiteId == null) ||
                    p.objective == null || !objectives.TryGetValue(p.objective, out var objective) || p.kind == null || !definitions.TryGetValue(p.kind, out var kind) ||
                    string.IsNullOrWhiteSpace(p.target) || !grid.Contains(p.entry.Coordinate) || p.planned < 1 || p.remaining < 0 || p.remaining > p.planned ||
                    p.withdrawn < 0 || p.withdrawn > p.planned-p.remaining || !double.IsFinite(p.interval) || p.interval <= 0 ||
                    !double.IsFinite(p.untilNext) || p.untilNext < 0 || p.untilNext > p.interval || !double.IsFinite(p.preparationRemaining) || p.preparationRemaining < 0 ||
                    p.preparationRemaining > 0 && (p.dispatched || p.remaining != p.planned || p.localAdmissionStarted || p.entryBlocked || p.untilNext != 0) ||
                    (p.dispatched ? (p.remaining > 0) != !string.IsNullOrEmpty(p.travellingParty) : !string.IsNullOrEmpty(p.travellingParty) || p.localAdmissionStarted || p.withdrawn != 0))
                    throw new ArgumentException("Invalid saved raid schedule.");
                RaidNotice notice = null;
                if (!p.targetRemoved) { if (!facilities.TryGet(p.target, out var target) || !objective.Accepts(target)) throw new ArgumentException("Missing raid target."); notice = new RaidNotice(objective,target); }
                var plan = new RaidSchedule(objective,p.target,notice,kind,p.entry.Coordinate,p.planned,p.interval,id,p.preparationRemaining) {
                    SourceId=source,Sequence=p.sequence,Remaining=p.remaining,UntilNext=p.untilNext,EntryBlocked=p.entryBlocked,Dispatched=p.dispatched,
                    LocalAdmissionStarted=p.localAdmissionStarted,TravellingParty=string.IsNullOrEmpty(p.travellingParty)?null:p.travellingParty,TravelProblem=p.travelProblem,Withdrawn=p.withdrawn };
                if(version>=122 && (p.roster==null || p.members==null))throw new ArgumentException("Missing saved raid roster or member assignments.");
                var restoredRoster=RestoreRoster(p.roster,p.kind,p.planned);
                int rosterCount=0;foreach(var row in restoredRoster) { if(!definitions.ContainsKey(row.InvaderKind))throw new ArgumentException("Unknown saved roster kind.");rosterCount=checked(rosterCount+row.Count); }
                if(rosterCount!=p.planned || restoredRoster[0].InvaderKind!=p.kind)throw new ArgumentException("Saved roster headcount disagrees.");
                plan.Roster=Array.AsReadOnly(restoredRoster);
                plan.Provisions=Array.AsReadOnly(RestoreProvisions(p.provisions));
                if(!ValidProvisions(plan.Provisions))throw new ArgumentException("Saved raid provisions refer to missing definitions.");
                if(p.members!=null)foreach(var member in p.members)
                { if(member==null || string.IsNullOrWhiteSpace(member.character) || !RosterContains(plan,member.kind) || !plan.Members.TryAdd(member.character,member.kind))throw new ArgumentException("Invalid saved roster member."); }
                if(plan.Roster.Count>1 && plan.Dispatched && plan.Members.Count!=plan.Planned)throw new ArgumentException("Missing saved roster identities.");
                if(plan.Members.Count>0)
                {
                    if(!plan.Dispatched || plan.Members.Count!=plan.Planned)throw new ArgumentException("Invalid roster identity count.");
                    foreach(var row in plan.Roster) { int count=0;foreach(var member in plan.Members)if(member.Value==row.InvaderKind)count++;if(count!=row.Count)throw new ArgumentException("Roster identity kinds disagree."); }
                    foreach(var prior in raidPlans.Plans)foreach(var member in plan.Members)if(prior.Members.ContainsKey(member.Key))throw new ArgumentException("Raid identity belongs to multiple plans.");
                }
                foreach (var actor in incoming) {
                    if (version < 84 && rows.Length == 1) actor.PlanId = id;
                    if (actor.PlanId != id) continue;
                    // Old saves may retain an interior preferred gate. Existing members keep that
                    // gate; newly admitted members use an actual exterior boundary and retain it.
                    bool legacyInterior = entrance != null && p.entry.Coordinate.X != 0 && p.entry.Coordinate.X != grid.Width - 1;
                    bool exteriorEntry = actor.Entry.X == 0 || actor.Entry.X == grid.Width - 1;
                    if (!RosterContains(plan,actor.Kind.Id) || plan.Members.Count>0 && (!plan.Members.TryGetValue(actor.CharacterId,out var assignedKind) || assignedKind!=actor.Kind.Id) || actor.Objective != objective || actor.TargetId != p.target ||
                        actor.Entry != p.entry.Coordinate && !(legacyInterior && exteriorEntry)) throw new ArgumentException("Raider belongs to another plan.");
                    plan.Active++;
                }
                foreach(var row in plan.Roster)
                { int active=0;foreach(var actor in incoming)if(actor.PlanId==id && actor.Kind.Id==row.InvaderKind)active++;if(active>row.Count)throw new ArgumentException("Active raiders exceed accepted roster group."); }
                if (plan.Active > p.planned-p.remaining-p.withdrawn || p.remaining == 0 && plan.Active == 0 &&
                    (source == null || !p.dispatched || !p.localAdmissionStarted || plan.Members.Count != p.planned))
                    throw new ArgumentException("Invalid plan headcount.");
                raidPlans.Plans.Add(plan);
            }
            foreach (var actor in incoming) if (actor.PlanId != 0 && !seen.Contains(actor.PlanId)) throw new ArgumentException("Missing raider plan.");
            if (version >= 84) {
                if (receipts == null) throw new ArgumentException("Missing raid receipts.");
                foreach (var row in receipts) { if(version>=122 && row?.roster==null)throw new ArgumentException("Missing saved raid receipt roster.");var r = RaidReceipt.Restore(row); if(!ValidProvisions(r.Provisions))throw new ArgumentException("Saved raid receipt provisions refer to missing definitions."); if (r.PlanId > lastRaidPlanId || !raidPlans.Receipts.TryAdd(r.Source,r)) throw new ArgumentException("Invalid raid receipt."); }
                foreach (var p in raidPlans.Plans)
                {
                    if (p.SourceId == null) continue;
                    if (!raidPlans.Receipts.TryGetValue(p.SourceId, out var r) || p.Sequence > r.Sequence || p.PlanId > r.PlanId)
                        throw new ArgumentException("Raid receipt disagrees.");
                    if (p.Sequence == r.Sequence)
                    {
                        if (p.PlanId != r.PlanId || !r.MatchesSchedule(new RaidPlanDefinition(p.Objective.Id, CopyRoster(p.Roster), p.Entry, 0, p.Interval, CopyProvisions(p.Provisions))))
                            throw new ArgumentException("Raid receipt disagrees.");
                    }
                    else
                    {
                        if (p.PlanId >= r.PlanId || p.Remaining != 0)
                            throw new ArgumentException("An older raid plan still owns unadmitted members.");
                        foreach (var actor in incoming)
                            if (actor.PlanId == p.PlanId && !characters.IsDowned(actor.CharacterId) && actor.Activity != RaidActivity.Retreating)
                                throw new ArgumentException("An older raid plan still owns an operational mission.");
                    }
                }
            }
        }
    }
}
