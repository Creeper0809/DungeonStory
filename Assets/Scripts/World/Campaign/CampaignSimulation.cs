using System;
using System.Collections.Generic;
using DungeonStory.World.Expeditions;
using DungeonStory.World.Industry;

namespace DungeonStory.World.Campaign
{
    public readonly struct CampaignProgressView
    {
        public bool Completed { get; }
        public bool CompletionAcknowledged { get; }
        public double CompletedAt { get; }
        internal CampaignProgressView(bool complete, bool acknowledged, double at)
        { Completed = complete; CompletionAcknowledged = acknowledged; CompletedAt = at; }
    }
    public interface ICampaignQuery { CampaignProgressView ReadProgress(); FirstRaidView ReadFirstRaid() => default; double ReadAwareness() => 0; RaidSignalView ReadRaidSignal() => default; }
    public interface ICampaignNotifications { bool TryAcknowledgeCompletion(out string reason); }
    [Serializable] public sealed class CampaignCheckpoint
    {
        public bool completed, acknowledged;
        public double completedAt, now;
        public CampaignSourceState[] sources;
        public bool hasRaidPacing;
        public RaidPacingState raidPacing;
        public bool hasFirstRaid;
        public FirstRaidState firstRaid;
        public bool hasAwareness;
        public double awareness;
        public int autonomyVersion;
        public AutonomousRaidState autonomy;
    }
    [Serializable] public sealed class CampaignSourceState { public string source; public long sequence; public double nextAt; }

    public sealed class CampaignSimulation
    {
        private readonly CampaignDefinition definition;
        private readonly IFortCampaignQuery forts;
        private readonly Func<double> clock;
        private double timeOffset;
        private double Now => clock()+timeOffset;
        private readonly CampaignProgress progress = new();
        private readonly RaidSourcePlanner planner;
        private readonly CampaignReadiness readiness;
        private readonly CampaignAwareness awareness;
        public ICampaignQuery Query { get; }
        public ICampaignNotifications Notifications { get; }
        public IRaidReadiness Readiness => readiness;
        public CampaignSimulation(CampaignDefinition definition, IFortCampaignQuery forts, IRaidPlanCommands commands, IRaidPlanQuery plans, Func<double> clock, Action<string,string> rejected = null,
            ICampaignRecovery recovery = null, IGarrisonMobilization troops = null, ISettlementReadiness settlementReadiness = null,
            Func<int> completedVisits = null, Func<RaidSourceDefinition, double> travelSeconds = null,
            IRaidOriginSupply supply = null)
        {
            this.definition = definition ?? throw new ArgumentNullException(nameof(definition));
            this.forts = forts ?? throw new ArgumentNullException(nameof(forts));
            this.clock = clock ?? throw new ArgumentNullException(nameof(clock));
            readiness = new CampaignReadiness(definition, forts);
            awareness = new CampaignAwareness(definition.Awareness, Now);
            planner = new RaidSourcePlanner(definition, readiness, commands, plans, clock(), rejected, recovery, troops, settlementReadiness, forts, awareness.Read, completedVisits, travelSeconds, supply);
            Query = new QueryPort(progress,planner,()=>Now,awareness); Notifications = new NotificationPort(progress);
            ValidateSites();
        }
        private void ValidateSites()
        {
            void Require(string site) { if (!forts.TryReadOutcome(site, out _)) throw new ArgumentException("Missing campaign site: " + site); }
            foreach (var s in definition.Sources)
            {
                Require(s.SiteId);
                foreach(var stage in s.Stages)
                {
                    if(stage.RequiresFirstRaidCompletion && definition.FirstRaid==null)throw new ArgumentException("Raid stage requires an unconfigured first raid progression provider.");
                    foreach(var site in stage.RequiredCapturedSites)Require(site);
                }
            }
            foreach (var e in definition.Effects) Require(e.SiteId);
            foreach (var g in definition.GoalSites) Require(g);
        }
        public void Advance()
        {
            bool won = definition.GoalSites.Count > 0;
            foreach (var g in definition.GoalSites) won &= forts.TryReadOutcome(g, out var result) && result.Captured;
            progress.Observe(won, Now);
            if (!progress.Completed) planner.Advance(Now);
        }
        public void ObserveScout(long planId, string actorId) => planner.Autonomy?.Observe(planId, actorId);

        public void ObserveGarrisonReturn(string siteId, string sourceId, long planId, string actorId)
        {
            RequireReturnSite(siteId);
            if (planner.Autonomy == null || planner.Autonomy.Receive(siteId, sourceId, planId, actorId))
                awareness.Returned(Now);
        }

        public void ObserveGarrisonReturn(string siteId)
        {
            if (planner.Autonomy != null) throw new InvalidOperationException("A returning campaign member needs a deployment.");
            RequireReturnSite(siteId);
            awareness.Returned(Now);
        }

        private void RequireReturnSite(string siteId)
        {
            if(string.IsNullOrWhiteSpace(siteId)||!forts.TryReadOutcome(siteId,out var result)||result.Captured)
                throw new ArgumentException("An actual surviving return destination is required.");
        }
        public CampaignCheckpoint Capture() => new() { completed=progress.Completed, acknowledged=progress.Acknowledged, completedAt=progress.At, now=Now, sources=planner.Capture(),
            hasRaidPacing=planner.PacingEnabled, raidPacing=planner.CapturePacing(), hasFirstRaid=definition.FirstRaid!=null, firstRaid=planner.CaptureFirstRaid(),
            hasAwareness=definition.Awareness!=null, awareness=awareness.Read(Now),
            autonomyVersion=planner.Autonomy == null ? 0 : 1, autonomy=planner.Autonomy?.Capture() };
        public void Restore(CampaignCheckpoint state)
        {
            ValidateSites();
            if (state == null || state.sources == null || state.acknowledged && !state.completed ||
                !double.IsFinite(state.completedAt) || state.completedAt < 0 || !double.IsFinite(state.now) || state.now < 0 || state.completedAt > state.now || !state.completed && state.completedAt != 0)
                throw new ArgumentException("Invalid campaign checkpoint.");
            bool won=definition.GoalSites.Count>0; foreach(var g in definition.GoalSites) won &= forts.TryReadOutcome(g,out var r) && r.Captured;
            if (state.completed && !won) throw new ArgumentException("Campaign completion disagrees with fortress outcomes.");
            planner.ValidateSources(state.sources);
            if (state.hasFirstRaid != (definition.FirstRaid != null) || state.hasFirstRaid && state.firstRaid == null)
                throw new ArgumentException("First raid policy presence disagrees with the campaign definition.");
            var firstRaid = state.hasFirstRaid ? state.firstRaid : null;
            if (state.autonomyVersion < 0 || state.autonomyVersion > 1 ||
                state.autonomyVersion == 1 && (planner.Autonomy == null || state.autonomy == null || !state.hasRaidPacing) ||
                state.autonomyVersion == 0 && state.autonomy != null && (state.autonomy.sites?.Length > 0 ||
                    state.autonomy.completedVisits != 0 || state.autonomy.rumorUntil != 0 || state.autonomy.nextReview != 0 || state.autonomy.sampledAt != 0))
                throw new ArgumentException("Autonomous campaign state does not match its version or scenario.");
            planner.ValidateFirstRaid(firstRaid,state.sources,state.now,state.autonomyVersion == 1);
            planner.Autonomy?.Validate(state);
            planner.ValidatePacing(state.hasRaidPacing,state.raidPacing);
            if(state.hasAwareness!=(definition.Awareness!=null))throw new ArgumentException("Awareness policy presence disagrees with the campaign definition.");
            awareness.Validate(state.awareness);
            planner.Restore(state.sources);
            planner.RestorePacing(state.hasRaidPacing,state.raidPacing);
            planner.RestoreFirstRaid(firstRaid,state.sources);
            planner.Autonomy?.Restore(state);
            timeOffset=state.now-clock();
            awareness.Restore(state.awareness,Now);
            progress.Restore(state.completed,state.acknowledged,state.completedAt);
        }
        private sealed class QueryPort : ICampaignQuery
        {
            private readonly CampaignProgress progress;
            private readonly RaidSourcePlanner planner; private readonly Func<double> now;
            private readonly CampaignAwareness awareness;
            internal QueryPort(CampaignProgress progress,RaidSourcePlanner planner,Func<double> now,CampaignAwareness awareness) {this.progress=progress;this.planner=planner;this.now=now;this.awareness=awareness;}
            public double ReadAwareness()=>awareness.Read(now());
            public RaidSignalView ReadRaidSignal()=>planner.Autonomy?.ReadSignal() ?? default;
            public FirstRaidView ReadFirstRaid()=>planner.ReadFirstRaid(now());
            public CampaignProgressView ReadProgress() => new(progress.Completed,progress.Acknowledged,progress.At);
        }
        private sealed class NotificationPort : ICampaignNotifications
        {
            private readonly CampaignProgress progress;
            internal NotificationPort(CampaignProgress progress) => this.progress=progress;
            public bool TryAcknowledgeCompletion(out string reason) => progress.TryAcknowledge(out reason);
        }
    }
    internal sealed class CampaignProgress
    {
        internal bool Completed { get; private set; }
        internal bool Acknowledged { get; private set; }
        internal double At { get; private set; }
        internal void Observe(bool won,double now) { if(won&&!Completed) { Completed=true;At=now; } }
        internal void Restore(bool complete,bool acknowledged,double at) { Completed=complete;Acknowledged=acknowledged;At=at; }
        internal bool TryAcknowledge(out string reason)
        {
            if(!Completed) {reason="아직 캠페인을 완료하지 않았습니다.";return false;}
            Acknowledged=true;reason=null;return true;
        }
    }
    internal sealed class CampaignReadiness : IRaidReadiness
    {
        private readonly IFortCampaignQuery forts;
        private readonly Dictionary<string,(RaidSourceDefinition source,CampaignEffectDefinition[] effects)> entries=new(StringComparer.Ordinal);
        internal CampaignReadiness(CampaignDefinition definition,IFortCampaignQuery forts)
        {
            this.forts=forts;
            foreach(var s in definition.Sources)
            {
                var list=new List<CampaignEffectDefinition>();
                foreach(var e in definition.Effects) foreach(var target in e.Targets) if(target==s.Id) list.Add(e);
                entries.Add(s.Id,(s,list.ToArray()));
            }
        }
        public RaidReadinessView Read(string sourceId)
        {
            if(sourceId==null||!entries.TryGetValue(sourceId,out var e)) return new(false,0,"등록되지 않은 습격 출발지입니다.");
            if(!forts.TryReadOutcome(e.source.SiteId,out var result)) throw new InvalidOperationException("Campaign site disappeared: "+e.source.SiteId);
            if(result.Captured) return new(false,0,"출발 거점이 제압됐습니다.",e.source.SiteId);
            double rate=e.source.BasePreparationRate;
            foreach(var effect in e.effects)
            {
                if(!forts.TryReadOutcome(effect.SiteId,out var support)) throw new InvalidOperationException("Campaign support disappeared.");
                if(!support.Captured) rate+=effect.PreparationContribution;
            }
            return new(true,Math.Min(rate,e.source.MaximumPreparationRate),siteId:e.source.SiteId);
        }
    }
    internal sealed class RaidSourcePlanner
    {
        internal sealed class Source
        {
            internal readonly RaidSourceDefinition Definition;
            internal long Sequence;
            internal double NextAt;
            internal string Problem;
            // Scratch values recalculated for each garrison review.
            internal double Fitness;
            internal int Free;
            internal Source(RaidSourceDefinition definition,double now) {Definition=definition;NextAt=now+definition.InitialDelay;}
        }
        private readonly Source[] sources;
        private readonly IRaidReadiness readiness;
        private readonly IRaidPlanCommands commands;
        private readonly IRaidPlanQuery plans;
        private readonly Action<string,string> rejected;
        private readonly RaidPacing pacing;
        private readonly FirstRaidGate firstRaid;
        private readonly IFortCampaignQuery progression;
        private readonly Func<double,double> readAwareness;
        internal bool PacingEnabled { get; private set; }
        internal AutonomousRaidPlanner Autonomy { get; }
        internal RaidSourcePlanner(CampaignDefinition definition,IRaidReadiness readiness,IRaidPlanCommands commands,IRaidPlanQuery plans,double now,Action<string,string> rejected,
            ICampaignRecovery recovery,IGarrisonMobilization troops,ISettlementReadiness settlementReadiness, IFortCampaignQuery progression, Func<double,double> readAwareness,
            Func<int> completedVisits, Func<RaidSourceDefinition,double> travelSeconds, IRaidOriginSupply supply)
        {
            this.readAwareness=readAwareness;
            this.progression=progression;
            this.rejected=rejected;
            this.readiness=readiness;this.commands=commands??throw new ArgumentNullException(nameof(commands));this.plans=plans??throw new ArgumentNullException(nameof(plans));
            sources=new Source[definition.Sources.Count];
            for(int i=0;i<sources.Length;i++) sources[i]=new Source(definition.Sources[i],now);
            if(definition.FirstRaid!=null)firstRaid=new FirstRaidGate(definition.FirstRaid,settlementReadiness,now,definition.Autonomy != null);
            if(definition.Pacing!=null){pacing=new RaidPacing(definition.Pacing,recovery,troops,plans,definition.Sources);PacingEnabled=true;}
            if (definition.Autonomy != null)
                Autonomy = new AutonomousRaidPlanner(definition.Autonomy, sources, plans, readiness, troops,
                    completedVisits, travelSeconds, supply, now, SelectPlan);
        }
        internal void Advance(double now)
        {
            if (Autonomy != null)
            {
                firstRaid.UpdateBattle(now, plans);
                if (!Autonomy.Decide(now, readAwareness(now), out var source, out bool scouting, out var plan)) return;
                var allowance = pacing.Assess(source.Definition, now, plan.Count, autonomous: true);
                if (allowance.Count == 0) return;
                if (allowance.Count < plan.Count)
                {
                    plan = Autonomy.Prepare(source.Definition, plan, allowance.Count, scouting);
                    if (plan == null) return;
                }
                if (!scouting && firstRaid.IsFirst)
                    plan = plan.WithPreparationWork(firstRaid.WarningWork(plan.PreparationWork, source.Definition.MaximumPreparationRate));
                if (Issue(source, plan, now, allowance.IntervalMultiplier, out var accepted))
                {
                    Autonomy.Accept(source.Definition, plan.Count, accepted, scouting);
                    if (!scouting && firstRaid.IsFirst) firstRaid.Accepted(source.Definition.Id, accepted);
                }
                return;
            }
            if(firstRaid!=null&&!firstRaid.CanPlan(now,plans,out bool rebase))
            {if(rebase)foreach(var source in sources)source.NextAt=now+source.Definition.RepeatInterval;return;}
            if(PacingEnabled)
            {
                bool due=false;foreach(var source in sources)if(now>=source.NextAt){due=true;break;}
                if(!due)return;
                // Earliest deadline, then least-issued source. Sorting does not change source identity or saved ownership.
                Array.Sort(sources,CompareDue);
            }
            foreach(var s in sources)
            {
                if(now<s.NextAt)continue;
                if(!readiness.Read(s.Definition.Id).Available)continue;
                if(plans.HasOpenPlan(s.Definition.Id)) {s.NextAt=now+s.Definition.RetryInterval;continue;}
                var plan = SelectPlan(s.Definition, now);
                double interval=1;
                if(PacingEnabled)
                {
                    var allowance=pacing.Assess(s.Definition,now,plan.Count);
                    if(allowance.Count==0)
                    { Report(s,allowance.Reason);s.NextAt=now+pacing.RecheckInterval;continue; }
                    interval=allowance.IntervalMultiplier;
                    if(allowance.Count!=plan.Count)plan=plan.ForCount(allowance.Count);
                }
                if(firstRaid?.IsFirst==true)
                {
                    int count=firstRaid.Limit(plan.Count,plans.CommittedCount);
                    if(count==0)continue;
                    plan=plan.ForCount(count).WithPreparationWork(firstRaid.WarningWork(plan.PreparationWork,s.Definition.MaximumPreparationRate));
                }
                if (Issue(s, plan, now, interval, out var acceptedId) && firstRaid?.IsFirst == true)
                { firstRaid.Accepted(s.Definition.Id,acceptedId);return; }
            }
        }

        private RaidPlanDefinition SelectPlan(RaidSourceDefinition source, double now)
        {
            var plan = source.Plan;
            foreach(var stage in source.Stages)
            {
                if(stage.RequiresFirstRaidCompletion && (firstRaid==null || firstRaid.IsFirst))continue;
                if(readAwareness(now)<stage.MinimumAwareness)continue;
                bool eligible=true;
                foreach(var site in stage.RequiredCapturedSites)
                { if(progression==null || !progression.TryReadOutcome(site,out var outcome))throw new InvalidOperationException("Missing raid stage progression site: "+site);if(!outcome.Captured){eligible=false;break;} }
                if(eligible)plan=stage.Plan(source.Plan);
            }
            return plan;
        }

        private bool Issue(Source source, RaidPlanDefinition plan, double now, double interval, out long accepted)
        {
            if (source.Sequence == long.MaxValue) throw new InvalidOperationException("Campaign source sequence exhausted.");
            var def = source.Definition;
            if (!commands.TryPlan(new(def.Id, source.Sequence + 1, plan), out accepted, out var reason))
            {
                Report(source, reason);
                source.NextAt = now + def.RetryInterval;
                return false;
            }
            source.Problem = null;
            source.Sequence++;
            source.NextAt = now + def.RepeatInterval * interval;
            return true;
        }
        private static int CompareDue(Source left,Source right)
        {
            int order=left.NextAt.CompareTo(right.NextAt);
            if(order==0)order=left.Sequence.CompareTo(right.Sequence);
            return order!=0?order:string.CompareOrdinal(left.Definition.Id,right.Definition.Id);
        }
        private void Report(Source source,string reason)
        {
            if(string.IsNullOrWhiteSpace(reason))throw new InvalidOperationException("Raid pacing refused without a reason.");
            if(source.Problem!=reason){source.Problem=reason;rejected?.Invoke(source.Definition.Id,reason);}
        }
        internal RaidPacingState CapturePacing()=>PacingEnabled?pacing.Capture():null;
        internal void ValidatePacing(bool enabled,RaidPacingState state)
        {
            if(enabled)
            {
                if(pacing==null)throw new ArgumentException("Saved raid pacing requires a configured policy.");
                RaidPacing.Validate(state);
            }
            else if(state!=null&&(state.recoveryUntil!=0||state.nextRecoveryAt!=0))throw new ArgumentException("Disabled raid pacing contains active state.");
        }
        internal void RestorePacing(bool enabled,RaidPacingState state)
        {
            if(enabled)pacing.Restore(state);
            PacingEnabled=enabled;
        }
        internal FirstRaidView ReadFirstRaid(double now)=>firstRaid?.Read(now)??default;
        internal FirstRaidState CaptureFirstRaid()=>firstRaid?.Capture();
        internal void ValidateFirstRaid(FirstRaidState saved,CampaignSourceState[] rows,double now,bool allowsScouts)
        {if(firstRaid==null){if(saved!=null)throw new ArgumentException("First raid policy missing.");}else firstRaid.Validate(saved,rows,now,allowsScouts);}
        internal void RestoreFirstRaid(FirstRaidState saved,CampaignSourceState[] rows)=>firstRaid?.Restore(saved,rows);
        internal CampaignSourceState[] Capture()
        {
            var rows=new CampaignSourceState[sources.Length];
            for(int i=0;i<rows.Length;i++)rows[i]=new(){source=sources[i].Definition.Id,sequence=sources[i].Sequence,nextAt=sources[i].NextAt};
            return rows;
        }
        internal void ValidateSources(CampaignSourceState[] rows)
        {
            if(rows==null||rows.Length!=sources.Length)throw new ArgumentException("Campaign source count disagrees.");
            var byId=new Dictionary<string,CampaignSourceState>(StringComparer.Ordinal);
            foreach(var r in rows)if(r==null||r.source==null||!byId.TryAdd(r.source,r)||r.sequence<0||!double.IsFinite(r.nextAt)||r.nextAt<0)throw new ArgumentException("Invalid campaign source state.");
            foreach(var s in sources)if(!byId.ContainsKey(s.Definition.Id))throw new ArgumentException("Missing campaign source state.");
        }
        internal void Restore(CampaignSourceState[] rows)
        {
            ValidateSources(rows);
            foreach(var s in sources)foreach(var r in rows)if(s.Definition.Id==r.source){s.Sequence=r.sequence;s.NextAt=r.nextAt;}
        }
    }
}
