using System;
namespace DungeonStory.World.Campaign
{
    public readonly struct SettlementReadinessView
    {
        public int Residents { get; }
        public int ShelteredBeds { get; }
        public double FoodMeals { get; }
        public int ArmedResidents { get; }
        public SettlementReadinessView(int residents, int shelteredBeds, double foodMeals, int armedResidents)
        {
            if (residents < 0 || shelteredBeds < 0 || !double.IsFinite(foodMeals) || foodMeals < 0 || armedResidents < 0 || armedResidents > residents) throw new ArgumentException("Invalid settlement readiness.");
            Residents=residents; ShelteredBeds=shelteredBeds; FoodMeals=foodMeals; ArmedResidents=armedResidents;
        }
    }
    public interface ISettlementReadiness { SettlementReadinessView ReadSettlementReadiness(); }
    public sealed class FirstRaidDefinition
    {
        public double MinimumPeaceSeconds { get; } public double MaximumPeaceSeconds { get; }
        public double ReadinessHoldSeconds { get; } public double RecheckSeconds { get; }
        public int FirstWaveCount { get; } public double WarningSeconds { get; } public double RecoverySeconds { get; }
        public double ShelteredBedsPerResident { get; } public double FoodMealsPerResident { get; } public int ArmedResidents { get; }
        public FirstRaidDefinition(double minimumPeaceSeconds,double maximumPeaceSeconds,double readinessHoldSeconds,double recheckSeconds,int firstWaveCount,double warningSeconds,double recoverySeconds,double shelteredBedsPerResident,double foodMealsPerResident,int armedResidents)
        {
            foreach(double value in new[]{minimumPeaceSeconds,maximumPeaceSeconds,readinessHoldSeconds,recheckSeconds,warningSeconds,recoverySeconds,shelteredBedsPerResident,foodMealsPerResident})
                if(!double.IsFinite(value)||value<0)throw new ArgumentException("Invalid first raid policy.");
            if(maximumPeaceSeconds>0&&maximumPeaceSeconds<minimumPeaceSeconds||recheckSeconds<=0||firstWaveCount<1||armedResidents<0)throw new ArgumentException("Invalid first raid policy.");
            MinimumPeaceSeconds=minimumPeaceSeconds;MaximumPeaceSeconds=maximumPeaceSeconds;ReadinessHoldSeconds=readinessHoldSeconds;RecheckSeconds=recheckSeconds;FirstWaveCount=firstWaveCount;WarningSeconds=warningSeconds;RecoverySeconds=recoverySeconds;ShelteredBedsPerResident=shelteredBedsPerResident;FoodMealsPerResident=foodMealsPerResident;ArmedResidents=armedResidents;
        }
    }
    public enum FirstRaidPhase { Disabled, Waiting, Ready, Active, Recovery, Complete }
    public readonly struct FirstRaidView
    {
        public FirstRaidPhase Phase { get; } public double RemainingSeconds { get; }
        public long PlanId { get; } public string SourceId { get; }
        internal FirstRaidView(FirstRaidPhase phase,double remaining,long planId,string source){Phase=phase;RemainingSeconds=remaining;PlanId=planId;SourceId=source;}
    }
    [Serializable] public sealed class FirstRaidState
    {
        public FirstRaidPhase phase; public double startedAt,readySince,nextCheck,recoveryUntil;
        public bool observing, legacyBypassed; public long planId; public string source;
    }
    internal sealed class FirstRaidGate
    {
        private readonly FirstRaidDefinition definition; private readonly ISettlementReadiness observation;
        private FirstRaidState state;
        internal FirstRaidGate(FirstRaidDefinition definition,ISettlementReadiness observation,double now,bool autonomous=false)
        {
            if(!autonomous && observation==null)throw new ArgumentNullException(nameof(observation));
            this.definition=definition;this.observation=observation;state=new(){phase=FirstRaidPhase.Waiting,startedAt=now};}
        internal bool IsFirst => state.phase!=FirstRaidPhase.Complete;
        internal FirstRaidView Read(double now)=>new(state.phase,state.phase==FirstRaidPhase.Recovery?Math.Max(0,state.recoveryUntil-now):state.phase==FirstRaidPhase.Waiting&&definition.MaximumPeaceSeconds>0?Math.Max(0,state.startedAt+definition.MaximumPeaceSeconds-now):0,state.planId,state.source);
        // Autonomous scouts are not battles. Only a real hostile plan advances this milestone.
        internal void UpdateBattle(double now, Industry.IRaidPlanQuery plans)
        {
            if (state.phase == FirstRaidPhase.Active && !plans.HasOperationalPlan(state.source) ||
                state.phase == FirstRaidPhase.Recovery && now >= state.recoveryUntil)
                state.phase = FirstRaidPhase.Complete;
        }
        internal bool CanPlan(double now,Industry.IRaidPlanQuery plans,out bool rebase)
        {
            rebase=false;
            if(state.phase==FirstRaidPhase.Active)
            {if(plans.HasOpenPlan(state.source))return false;state.phase=FirstRaidPhase.Recovery;state.recoveryUntil=now+definition.RecoverySeconds;}
            if(state.phase==FirstRaidPhase.Recovery)
            {if(now<state.recoveryUntil)return false;state.phase=FirstRaidPhase.Complete;rebase=true;return false;}
            if(state.phase==FirstRaidPhase.Complete)return true;
            if(state.phase==FirstRaidPhase.Ready)return true;
            if(definition.MaximumPeaceSeconds>0&&now>=state.startedAt+definition.MaximumPeaceSeconds){state.phase=FirstRaidPhase.Ready;return true;}
            if(now<state.nextCheck)return false;
            state.nextCheck=now+definition.RecheckSeconds;
            var value=observation.ReadSettlementReadiness();
            bool ready=value.Residents>0 && value.ShelteredBeds>=value.Residents*definition.ShelteredBedsPerResident && value.FoodMeals>=value.Residents*definition.FoodMealsPerResident && value.ArmedResidents>=definition.ArmedResidents;
            if(!ready)state.observing=false;
            else if(!state.observing){state.observing=true;state.readySince=now;}
            if(now>=state.startedAt+definition.MinimumPeaceSeconds && state.observing && now>=state.readySince+definition.ReadinessHoldSeconds)state.phase=FirstRaidPhase.Ready;
            return state.phase==FirstRaidPhase.Ready;
        }
        internal int Limit(int count,int committed)=>Math.Min(count,Math.Max(0,definition.FirstWaveCount-committed));
        internal double WarningWork(double original,double maximumRate)=>Math.Max(original,definition.WarningSeconds*maximumRate);
        internal void Accepted(string source,long id){state.phase=FirstRaidPhase.Active;state.source=source;state.planId=id;}
        internal FirstRaidState Capture()=>new(){phase=state.phase,startedAt=state.startedAt,readySince=state.readySince,nextCheck=state.nextCheck,recoveryUntil=state.recoveryUntil,observing=state.observing,legacyBypassed=state.legacyBypassed,source=state.source,planId=state.planId};
        internal void Validate(FirstRaidState saved,CampaignSourceState[] sources,double now, bool allowsScouts = false)
        {
            if(saved==null)return;
            if(!Enum.IsDefined(typeof(FirstRaidPhase),saved.phase)||saved.phase==FirstRaidPhase.Disabled||saved.startedAt<0||saved.startedAt>now||saved.readySince<0||saved.readySince>now||saved.nextCheck<0||saved.recoveryUntil<0||!double.IsFinite(saved.startedAt)||!double.IsFinite(saved.readySince)||!double.IsFinite(saved.nextCheck)||!double.IsFinite(saved.recoveryUntil))throw new ArgumentException("Invalid first raid checkpoint.");
            bool issued=saved.phase==FirstRaidPhase.Active||saved.phase==FirstRaidPhase.Recovery||saved.phase==FirstRaidPhase.Complete;
            long issuedCount=0;bool matching=false;foreach(var row in sources){issuedCount=checked(issuedCount+row.sequence);if(row.source==saved.source&&row.sequence>0)matching=true;}
            if(saved.legacyBypassed)
            {if(saved.phase!=FirstRaidPhase.Complete||issuedCount==0||saved.planId!=0||!string.IsNullOrEmpty(saved.source))throw new ArgumentException("Invalid legacy first raid bypass.");return;}
            if(issued ? saved.planId<=0||!matching : saved.planId!=0||!string.IsNullOrEmpty(saved.source)||!allowsScouts&&issuedCount!=0)throw new ArgumentException("First raid source state disagrees.");
            if(!allowsScouts&&(saved.phase==FirstRaidPhase.Active||saved.phase==FirstRaidPhase.Recovery)&&issuedCount!=1 ||
                saved.observing&&saved.readySince<saved.startedAt ||
                saved.phase==FirstRaidPhase.Recovery&&saved.recoveryUntil<saved.startedAt ||
                saved.phase!=FirstRaidPhase.Recovery&&saved.phase!=FirstRaidPhase.Complete&&saved.recoveryUntil!=0)
                throw new ArgumentException("Invalid first raid phase state.");
        }
        internal void Restore(FirstRaidState saved,CampaignSourceState[] sources)
        {
            if(saved!=null){state=new(){phase=saved.phase,startedAt=saved.startedAt,readySince=saved.readySince,nextCheck=0,recoveryUntil=saved.recoveryUntil,observing=saved.observing,legacyBypassed=saved.legacyBypassed,source=saved.source,planId=saved.planId};return;}
            state=new(){phase=FirstRaidPhase.Waiting};
            foreach(var row in sources)if(row.sequence>0){state.phase=FirstRaidPhase.Complete;state.legacyBypassed=true;return;}
        }
    }
}
