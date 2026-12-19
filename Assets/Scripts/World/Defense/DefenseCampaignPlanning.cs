using System;
using System.Collections.Generic;
using DungeonStory.World.Persistence;

namespace DungeonStory.World.Industry
{
    public sealed partial class DefenseSystem
    {
        private IRaidReadiness raidReadiness;
        private IRaidPlanCommands planCommands;
        private IRaidPlanQuery planQuery;
        public IRaidPlanCommands PlanCommands => planCommands ??= new PlanCommandPort(this);
        public IRaidPlanQuery PlanQuery => planQuery ??= new PlanQueryPort(this);
        internal void ConfigureReadiness(IRaidReadiness readiness)
        {
            if (HasRaidSchedule) throw new InvalidOperationException("Cannot replace active raid policy.");
            raidReadiness = readiness ?? throw new ArgumentNullException(nameof(readiness));
        }
        private sealed class PlanCommandPort : IRaidPlanCommands
        {
            private readonly DefenseSystem owner;
            internal PlanCommandPort(DefenseSystem owner) => this.owner=owner;
            public bool TryPlan(RaidPlanRequest request,out long planId,out string reason) => owner.TryPlan(request,out planId,out reason);
        }
        private sealed class PlanQueryPort : IRaidPlanQuery
        {
            private readonly DefenseSystem owner;
            internal PlanQueryPort(DefenseSystem owner) => this.owner=owner;
            public int CommittedCount
            {
                get { long count=owner.ActiveCount; foreach(var plan in owner.raidPlans.Plans)count+=plan.Remaining; return (int)Math.Min(int.MaxValue,count); }
            }
            public int OperationalCount
            {
                get
                {
                    long count = 0;
                    foreach (var actor in owner.incoming)
                        if (actor.Active && !owner.characters.IsDowned(actor.CharacterId)) count++;
                    foreach (var plan in owner.raidPlans.Plans) count += plan.Remaining;
                    return (int)Math.Min(int.MaxValue, count);
                }
            }
            public int CountAwaitingMuster(string siteId,string source=null)
            {
                long count=0;
                foreach(var plan in owner.raidPlans.Plans)
                    if(!plan.Dispatched && plan.SourceId!=null && (source==null || plan.SourceId==source) && owner.raidReadiness.Read(plan.SourceId).SiteId==siteId)count+=plan.Remaining;
                return (int)Math.Min(int.MaxValue,count);
            }
            public bool HasOpenPlan(string sourceId) { foreach(var p in owner.raidPlans.Plans)if(p.SourceId==sourceId)return true;return false; }
            public bool HasOperationalPlan(string sourceId)
            {
                foreach (var plan in owner.raidPlans.Plans)
                {
                    if (plan.SourceId != sourceId) continue;
                    if (plan.Remaining > 0) return true;
                    foreach (var actor in owner.incoming)
                        if (actor.PlanId == plan.PlanId && actor.Active && !owner.characters.IsDowned(actor.CharacterId)) return true;
                }
                return false;
            }
            public bool TryReadPlan(long id,out RaidPlanView plan) {var p=owner.raidPlans.Find(id);if(p==null){plan=default;return false;}plan=owner.PlanView(p);return true;}
            public void CopyPlans(List<RaidPlanView> output)
            {if(output==null)throw new ArgumentNullException(nameof(output));output.Clear();foreach(var p in owner.raidPlans.Plans)output.Add(owner.PlanView(p));}
        }
        private bool TryPlan(RaidPlanRequest request,out long id,out string reason)
        {
            id=0;var d=request.Definition;
            if(string.IsNullOrWhiteSpace(request.SourceId)||request.Sequence<=0||d==null||raidReadiness==null)
            {reason="등록된 캠페인 출발지와 계획이 필요합니다.";return false;}
            if(raidPlans.Receipts.TryGetValue(request.SourceId,out var receipt))
            {
                if(request.Sequence==receipt.Sequence)
                {
                    if(!receipt.Matches(d)){reason="같은 발급 차수의 계획 내용이 다릅니다.";return false;}
                    id=receipt.PlanId;reason=null;return true;
                }
                if(request.Sequence!=receipt.Sequence+1){reason="습격 발급 차수가 연속되지 않습니다.";return false;}
            }
            else if(request.Sequence!=1){reason="첫 습격 발급 차수가 아닙니다.";return false;}
            if(PlanQuery.HasOperationalPlan(request.SourceId)){reason="해당 출발지의 습격이 진행 중입니다.";return false;}
            var ready=raidReadiness.Read(request.SourceId);
            if(!ready.Available){reason=ready.Reason;return false;}
            string targetId=null;
            if(objectives.TryGetValue(d.ObjectiveId,out var objective))
                foreach(var target in facilities.Targets)
                    if(objective.Accepts(target)&&objective.HasWork(target)&&(targetId==null||string.CompareOrdinal(target.Id,targetId)<0))targetId=target.Id;
            if(!TryCreateRosterPlan(d,targetId,request.SourceId,request.Sequence,out id,out reason))return false;
            // Preserve incapacitated bodies in their original plans. If they recover after
            // a new deployment is accepted, they return instead of restarting the old mission.
            foreach (var prior in raidPlans.Plans)
                if (prior.SourceId == request.SourceId && prior.PlanId != id)
                    foreach (var actor in incoming)
                        if (actor.PlanId == prior.PlanId) Retreat(actor);
            raidPlans.Receipts[request.SourceId]=new RaidReceipt(request,id);
            return true;
        }
        private sealed class RaidReceipt
        {
            internal readonly string Source;
            internal readonly long Sequence,PlanId;
            internal IReadOnlyList<RaidProvision> Provisions=>definition.Provisions;
            private readonly RaidPlanDefinition definition;
            internal RaidReceipt(RaidPlanRequest request,long id)
            {Source=request.SourceId;Sequence=request.Sequence;PlanId=id;definition=request.Definition;}
            internal bool Matches(RaidPlanDefinition d)=>d.ObjectiveId==definition.ObjectiveId&&d.SameRoster(definition)&&d.Entry==definition.Entry&&d.Count==definition.Count&&d.PreparationWork==definition.PreparationWork&&d.AdmissionInterval==definition.AdmissionInterval;
            internal bool MatchesSchedule(RaidPlanDefinition plan)=>definition.ObjectiveId==plan.ObjectiveId && definition.Count==plan.Count && definition.AdmissionInterval==plan.AdmissionInterval && definition.SameRoster(plan);
            internal SavedRaidReceipt Capture()=>new(){source=Source,sequence=Sequence,planId=PlanId,objective=definition.ObjectiveId,kind=definition.InvaderKind,
                entry=new SavedCell(definition.Entry),count=definition.Count,preparation=definition.PreparationWork,interval=definition.AdmissionInterval,roster=CaptureRoster(definition.Roster),provisions=CaptureProvisions(definition.Provisions)};
            internal static RaidReceipt Restore(SavedRaidReceipt r)
            {
                if(r==null||string.IsNullOrWhiteSpace(r.source)||r.sequence<1||r.planId<1)throw new ArgumentException("Invalid raid receipt.");
                var definition=new RaidPlanDefinition(r.objective,RestoreRoster(r.roster,r.kind,r.count),r.entry.Coordinate,r.preparation,r.interval,RestoreProvisions(r.provisions));
                if(definition.Count!=r.count || definition.InvaderKind!=r.kind)throw new ArgumentException("Raid receipt roster disagrees.");
                return new RaidReceipt(new RaidPlanRequest(r.source,r.sequence,definition),r.planId);
            }
        }
        private SavedRaidReceipt[] CaptureReceipts()
        {
            var rows=new SavedRaidReceipt[raidPlans.Receipts.Count];int index=0;
            foreach(var r in raidPlans.Receipts.Values)rows[index++]=r.Capture();return rows;
        }
    }
}
