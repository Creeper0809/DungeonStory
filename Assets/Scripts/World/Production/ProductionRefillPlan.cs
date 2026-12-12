using System;

namespace DungeonStory.World.Production
{
    public enum ProductionStockScope { Facility, Settlement }
    public enum ProductionRefillStatus { NotConfigured, Paused, Threshold, Refilling, BatchTooLarge, WaitingResources, WaitingPower, WaitingWorker }
    public readonly struct ProductionSupply
    {
        public long Ready { get; }
        public long Committed { get; }
        public long Coverage => checked(Ready+Committed);
        public ProductionSupply(long ready,long committed)
        {if(ready<0)throw new ArgumentOutOfRangeException(nameof(ready));Ready=ready;Committed=committed;}
    }
    public readonly struct ProductionRefillSnapshot
    {
        public bool Configured { get; }
        public int Start { get; }
        public int Target { get; }
        public long Ready { get; }
        public long Committed { get; }
        public int InProgress { get; }
        public long Remaining { get; }
        public bool Paused { get; }
        public bool Refilling { get; }
        public ProductionStockScope Scope { get; }
        public ProductionRefillStatus Status { get; }
        internal ProductionRefillSnapshot(ProductionRefillPlan plan,ProductionSupply supply,int progress,int net,ProductionStockScope scope,ProductionRefillStatus waiting)
        {
            Configured=true;Start=plan.Start;Target=plan.Target;Ready=supply.Ready;Committed=supply.Committed;
            InProgress=progress;Remaining=plan.Remaining(supply);Paused=plan.Paused;Refilling=plan.Refilling;Scope=scope;
            Status=Paused?ProductionRefillStatus.Paused:!Refilling?ProductionRefillStatus.Threshold:
                progress>0?ProductionRefillStatus.Refilling:Remaining<net?ProductionRefillStatus.BatchTooLarge:waiting;
        }
    }
    // Stock and promises come from their owners. All products share this refill cycle.
    public sealed class ProductionRefillPlan
    {
        public int Start { get; private set; }
        public int Target { get; private set; }
        public bool Paused { get; private set; }
        public bool Refilling { get; private set; }
        public ProductionRefillPlan(int start,int target,bool paused=false,bool refilling=false)
        {Validate(start,target);Start=start;Target=target;Paused=paused;Refilling=refilling;}
        private static void Validate(int start,int target)
        {if(start<0 || target<=start)throw new ArgumentException("Refill target must exceed a non-negative start threshold.");}
        public void Configure(int start,int target)
        {Validate(start,target);Start=start;Target=target;Paused=false;}
        public void Pause()=>Paused=true;
        public void Observe(ProductionSupply supply)
        {
            if(Paused)return;
            if(supply.Ready>=Target && supply.Coverage>=Target)Refilling=false;
            else if(!Refilling && NeedsCycle(supply,Start))Refilling=true;
        }
        public static bool NeedsCycle(ProductionSupply supply,int start)=>Math.Min(supply.Ready,supply.Coverage)<=start;
        public long Remaining(ProductionSupply supply)=>Math.Max(0L,checked((long)Target-supply.Coverage));
        public bool CanStart(ProductionSupply supply,int netUnits)
        {
            if(netUnits<=0)return false;
            bool reached=supply.Ready>=Target && supply.Coverage>=Target;
            return !Paused && !reached && (Refilling || NeedsCycle(supply,Start)) && netUnits<=Remaining(supply);
        }
        public ProductionRefillSnapshot Read(ProductionSupply supply,int inProgress,int netUnits,ProductionStockScope scope,
            ProductionRefillStatus waiting=ProductionRefillStatus.Refilling)=>new(this,supply,inProgress,netUnits,scope,waiting);
    }
    public sealed class ProductionRefillDefinition
    {
        public string RecipeKey { get; }
        public int Start { get; }
        public int Target { get; }
        public ProductionStockScope Scope { get; }
        public ProductionRefillDefinition(string recipeKey,int start,int target,ProductionStockScope scope=ProductionStockScope.Settlement)
        {
            if(string.IsNullOrWhiteSpace(recipeKey) || !Enum.IsDefined(typeof(ProductionStockScope),scope))throw new ArgumentException("Invalid refill recipe or scope.");
            _=new ProductionRefillPlan(start,target);RecipeKey=recipeKey;Start=start;Target=target;Scope=scope;
        }
    }
}
