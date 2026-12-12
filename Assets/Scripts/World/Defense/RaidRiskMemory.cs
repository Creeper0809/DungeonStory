using System;
using System.Collections.Generic;
using DungeonStory.World.Navigation;
using DungeonStory.World.Spatial;
namespace DungeonStory.World.Industry
{
    public enum RaidObservedRisk { Trap, Blockade }
    public sealed class RaidRiskPolicyDefinition
    {
        public double ObservationRange { get; }
        public double MemorySeconds { get; }
        public double Weight { get; }
        public int TrapCentiseconds { get; }
        public int BlockadeCentiseconds { get; }
        public RaidRiskPolicyDefinition(double observationRange,double memorySeconds,double weight,int trapCentiseconds,int blockadeCentiseconds)
        {
            if(!double.IsFinite(observationRange)||observationRange<0||!double.IsFinite(memorySeconds)||memorySeconds<=0||
                !double.IsFinite(weight)||weight<0||trapCentiseconds<0||blockadeCentiseconds<0||
                weight*((double)trapCentiseconds+blockadeCentiseconds)>=long.MaxValue)throw new ArgumentException("Invalid personal raid risk policy.");
            ObservationRange=observationRange;MemorySeconds=memorySeconds;Weight=weight;TrapCentiseconds=trapCentiseconds;BlockadeCentiseconds=blockadeCentiseconds;
        }
        internal long Cost(RaidObservedRisk kind)=>(long)Math.Ceiling(Weight*(kind==RaidObservedRisk.Trap?TrapCentiseconds:BlockadeCentiseconds));
    }
    [Serializable] public sealed class SavedRaidRisk
    {
        public int x,y,kind;
        public double remaining;
    }
    internal interface IDefenseRiskObservation { void Commit(); }
    // Personal observations only. No trap charges, real geometry, body or item state is copied.
    internal sealed class RaidRiskMemory : ITraversalAdditionalCost
    {
        private readonly RaidRiskPolicyDefinition policy;
        private readonly Dictionary<(CellCoord cell,RaidObservedRisk kind),double> observations=new();
        private readonly List<(CellCoord cell,RaidObservedRisk kind)> expired=new();
        private readonly Dictionary<TraversalPolicy,TraversalPolicy> views=new();
        private double now;
        internal bool IsEmpty => observations.Count == 0;
        public long Revision { get; private set; }
        internal RaidRiskMemory(RaidRiskPolicyDefinition policy)=>this.policy=policy;
        internal TraversalPolicy Bind(TraversalPolicy source)
        {if(!views.TryGetValue(source,out var view))views.Add(source,view=source.WithAdditionalCost(this));return view;}
        public long ReadCost(CellCoord cell)
        {
            if(observations.Count==0)return 0;
            long cost=0;
            foreach(RaidObservedRisk kind in Kinds)
                if(observations.TryGetValue((cell,kind),out double until)&&until>now)cost=checked(cost+policy.Cost(kind));
            return cost;
        }
        private static readonly RaidObservedRisk[] Kinds={RaidObservedRisk.Trap,RaidObservedRisk.Blockade};
        internal void Observe(CellCoord cell,RaidObservedRisk kind)
        {
            if(policy.Cost(kind)==0)return;
            double until=now+policy.MemorySeconds;if(!double.IsFinite(until))throw new OverflowException("Personal raid risk clock overflow.");
            bool fresh=!observations.ContainsKey((cell,kind));observations[(cell,kind)]=until;
            if(fresh)Revision++;
        }
        internal void Forget(CellCoord cell,RaidObservedRisk kind){if(observations.Remove((cell,kind)))Revision++;}
        internal void Advance(double seconds)
        {
            if(!double.IsFinite(seconds)||seconds<0||!double.IsFinite(now+seconds))throw new ArgumentOutOfRangeException(nameof(seconds));
            now+=seconds;
            if(observations.Count==0)return;
            expired.Clear();foreach(var row in observations)if(row.Value<=now)expired.Add(row.Key);
            foreach(var key in expired)observations.Remove(key);
            if(expired.Count>0)Revision++;
        }
        internal SavedRaidRisk[] Capture()
        {
            var rows=new SavedRaidRisk[observations.Count];int i=0;
            foreach(var row in observations)rows[i++]=new SavedRaidRisk{x=row.Key.cell.X,y=row.Key.cell.Y,kind=(int)row.Key.kind,remaining=row.Value-now};
            return rows;
        }
        internal void Restore(SavedRaidRisk[] rows,Grid grid)
        {
            if(rows==null)throw new ArgumentException("Missing personal raid observations.");
            foreach(var row in rows)
            {
                if(row==null||!grid.Contains(new CellCoord(row.x,row.y))||!Enum.IsDefined(typeof(RaidObservedRisk),row.kind)||
                    !double.IsFinite(row.remaining)||row.remaining<=0||row.remaining>policy.MemorySeconds||policy.Cost((RaidObservedRisk)row.kind)==0||
                    !observations.TryAdd((new CellCoord(row.x,row.y),(RaidObservedRisk)row.kind),row.remaining))throw new ArgumentException("Invalid personal raid observation.");
            }
            if(rows.Length>0)Revision++;
        }
    }
}
