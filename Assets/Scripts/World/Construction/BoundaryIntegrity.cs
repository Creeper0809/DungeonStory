using System;
using System.Collections.Generic;
using DungeonStory.World.Persistence;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Construction
{
    public readonly struct BoundaryIntegrityView
    {
        public BoundaryCoord Edge { get; }
        public string DefinitionId { get; }
        public double Health { get; }
        public double MaximumHealth { get; }
        public bool Broken => Health==0;
        public bool AutomaticRepair { get; }
        internal BoundaryIntegrityView(BoundaryCoord edge,string definition,double health,double maximum,bool automatic)
        {Edge=edge;DefinitionId=definition;Health=health;MaximumHealth=maximum;AutomaticRepair=automatic;}
    }

    // Intact full-health edges derive from their registered profile. Only damage or a changed
    // repair setting needs runtime state; a destroyed edge also retains its restoration intent.
    internal sealed class BoundaryIntegrity
    {
        private sealed class State
        {
            internal BoundaryCoord Edge;
            internal string Definition;
            internal double Health;
            internal bool Automatic=true;
            internal CellBoundary? Destroyed;
        }
        private readonly ConstructionSystem owner;
        private readonly BoundaryConstruction boundaries;
        private readonly IBoundaryConstructionSpace space;
        private readonly Dictionary<BoundaryCoord,State> states=new();
        private readonly List<BoundaryCoord> automatic=new();
        private BoundaryCoord? breaking;
        internal long Revision { get; private set; }
        internal bool HasAutomaticWork=>automatic.Count>0;
        internal BoundaryIntegrity(ConstructionSystem owner,BoundaryConstruction boundaries,IBoundaryConstructionSpace space)
        {this.owner=owner;this.boundaries=boundaries;this.space=space;}

        private bool Resolve(BoundaryCoord edge,out State state,out BoundaryConstructionDefinition definition,out CellBoundary current)
        {
            state=null;definition=null;current=default;
            if(space==null || !space.ContainsBoundary(edge))return false;
            states.TryGetValue(edge,out state);
            current=space.ReadBoundary(edge);
            var original=state?.Destroyed ?? current;
            if(original.Profile.Id==null || !boundaries.TryGetDefinition(original.Profile.Id,out definition) ||
                !original.Profile.Equals(definition.Profile) || definition.Axis!=edge.Axis ||
                state!=null && (state.Definition!=definition.Id || state.Destroyed.HasValue && current.Kind!=BoundaryKind.Open))return false;
            return true;
        }
        internal bool TryRead(BoundaryCoord edge,out BoundaryIntegrityView view)
        {
            view=default;
            if(!Resolve(edge,out var state,out var definition,out _))return false;
            view=new(edge,definition.Id,state?.Health ?? definition.HitPoints,definition.HitPoints,state?.Automatic ?? true);return true;
        }
        internal bool TryReadRestoration(BoundaryCoord edge,out BoundaryConstructionDefinition definition,out CellBoundary after,out double health)
        {
            after=default;health=0;
            if(!Resolve(edge,out var state,out definition,out var current))return false;
            after=state?.Destroyed ?? current;health=state?.Health ?? definition.HitPoints;return true;
        }
        private State Keep(BoundaryCoord edge,BoundaryConstructionDefinition definition)
        {
            if(!states.TryGetValue(edge,out var state))states.Add(edge,state=new State{Edge=edge,Definition=definition.Id,Health=definition.HitPoints});
            return state;
        }
        private void Changed(State state,BoundaryConstructionDefinition definition)
        {
            if(state.Health==definition.HitPoints && state.Automatic && !state.Destroyed.HasValue)
            {states.Remove(state.Edge);automatic.Remove(state.Edge);}
            else if(state.Automatic && state.Health<definition.HitPoints)
            {if(!automatic.Contains(state.Edge))automatic.Add(state.Edge);}
            else automatic.Remove(state.Edge);
            Revision++;owner.MarkChanged();
        }
        internal bool TrySetAutomatic(BoundaryCoord edge,bool value,out string reason)
        {
            reason=null;
            if(!Resolve(edge,out var state,out var definition,out _)){reason="내구 정의가 있는 경계를 선택하세요.";return false;}
            if((state?.Automatic ?? true)==value)return true;
            state=Keep(edge,definition);state.Automatic=value;Changed(state,definition);return true;
        }
        internal bool CanBreak(BoundaryCoord edge,out string reason)
        {
            reason=null;
            if(!Resolve(edge,out var state,out _,out _) || state?.Destroyed.HasValue==true)
            {reason="파괴할 수 있는 경계가 없습니다.";return false;}
            if(!space.CanChangeBoundaries(new[]{new BoundaryEdit(edge,Opening(space.ReadBoundary(edge)))},out var failure))
            {reason=failure.ToString();return false;}
            return true;
        }
        internal bool TryDamage(BoundaryCoord edge,double amount,out bool destroyed,out string reason)
        {
            destroyed=false;reason=null;
            if(!double.IsFinite(amount) || amount<=0){reason="경계 피해량이 올바르지 않습니다.";return false;}
            if(!Resolve(edge,out var previous,out var definition,out var current) || previous?.Destroyed.HasValue==true)
            {reason="내구 정의가 있는 경계가 필요합니다.";return false;}
            double oldHealth=previous?.Health ?? definition.HitPoints;
            double health=Math.Max(0,oldHealth-amount);
            if(health>0)
            {var damaged=Keep(edge,definition);damaged.Health=health;Changed(damaged,definition);return true;}
            if(!CanBreak(edge,out reason))return false;
            var state=Keep(edge,definition);state.Health=0;state.Destroyed=current;
            breaking=edge;
            try
            {
                if(!space.TryChangeBoundary(edge,Opening(current),out var failure))
                {
                    state.Health=oldHealth;state.Destroyed=null;if(previous==null)states.Remove(edge);
                    reason=failure.ToString();return false;
                }
            }
            finally{breaking=null;}
            destroyed=true;Changed(state,definition);return true;
        }
        private static CellBoundary Opening(CellBoundary current)=>current.OpeningHeight>0
            ?new CellBoundary(BoundaryKind.Open,profile:current.Profile.AsOpening()):new CellBoundary(BoundaryKind.Open);
        internal void SpatialChanged(IReadOnlyList<BoundaryDelta> changes)
        {
            if(changes==null)return;
            foreach(var change in changes)
            {
                if(!states.TryGetValue(change.Edge,out var state))continue;
                if(breaking.HasValue && breaking.Value.Equals(change.Edge) && change.After.Kind==BoundaryKind.Open)
                {boundaries.Broken(change.Edge);continue;}
                if(boundaries.IsCommitting(change.Edge) && state.Destroyed.HasValue &&
                    boundaries.TryGetDefinition(state.Definition,out var restored) && restored.Profile.Equals(change.After.Profile))
                {state.Destroyed=null;state.Health=restored.HitPoints;Changed(state,restored);continue;}
                if(!state.Destroyed.HasValue && change.After.Profile.Id==state.Definition &&
                    boundaries.TryGetDefinition(state.Definition,out var definition) && definition.Profile.Equals(change.After.Profile))continue;
                states.Remove(change.Edge);automatic.Remove(change.Edge);Revision++;owner.MarkChanged();
                if(!boundaries.IsCommitting(change.Edge))boundaries.CancelMaintenance(change.Edge);
            }
        }
        internal bool FinishRepair(BoundaryCoord edge,double points)
        {
            if(!double.IsFinite(points) || points<=0 || !Resolve(edge,out var state,out var definition,out _) ||
                state==null || state.Destroyed.HasValue || state.Health>=definition.HitPoints)return false;
            state.Health=Math.Min(definition.HitPoints,state.Health+points);Changed(state,definition);return true;
        }
        internal void Reconcile()
        {
            for(int i=0;i<automatic.Count;i++)
            {
                var edge=automatic[i];
                if(!boundaries.TryGetSite(edge,out _))
                    boundaries.TryPlanMaintenance(edge,states[edge].Health==0?ConstructionProjectKind.Rebuild:ConstructionProjectKind.Repair,out _);
            }
        }
        internal SavedBoundaryIntegrity[] Capture()
        {
            var result=new SavedBoundaryIntegrity[states.Count];int index=0;
            foreach(var state in states.Values)
            {
                if(!Resolve(state.Edge,out _,out _,out _))throw new InvalidOperationException("Stale boundary integrity: "+state.Definition);
                result[index++]=new SavedBoundaryIntegrity{x=state.Edge.X,y=state.Edge.Y,axis=(int)state.Edge.Axis,definition=state.Definition,
                    health=state.Health,automatic=state.Automatic,broken=state.Destroyed.HasValue,
                    original=state.Destroyed.HasValue?new[]{SavedConstructionBoundaryValue.Capture(state.Destroyed.Value)}:Array.Empty<SavedConstructionBoundaryValue>()};
            }
            return result;
        }
        internal void Restore(SavedBoundaryIntegrity[] saved)
        {
            if(saved==null)throw new ArgumentException("Missing boundary integrity records.");
            var staged=new Dictionary<BoundaryCoord,State>();
            foreach(var row in saved)
            {
                if(row==null || row.axis<0 || row.axis>1 || row.definition==null || !double.IsFinite(row.health) || row.health<0 ||
                    !boundaries.TryGetDefinition(row.definition,out var definition) || row.health>definition.HitPoints || row.broken!=(row.health==0))
                    throw new ArgumentException("Invalid saved boundary integrity.");
                var edge=new BoundaryCoord(row.x,row.y,(BoundaryAxis)row.axis);
                if(space==null || !space.ContainsBoundary(edge) || definition.Axis!=edge.Axis || staged.ContainsKey(edge))
                    throw new ArgumentException("Invalid boundary integrity position.");
                var current=space.ReadBoundary(edge);CellBoundary? original=null;
                if(row.broken)
                {
                    if(row.original==null || row.original.Length!=1 || row.original[0]==null || current.Kind!=BoundaryKind.Open)throw new ArgumentException("Missing destroyed boundary intent.");
                    var decoded=row.original[0].Decode(boundaries.ResolveProfile);
                    if(!decoded.Profile.Equals(definition.Profile))throw new ArgumentException("Destroyed boundary definition mismatch.");
                    original=decoded;
                }
                else if(row.original==null || row.original.Length!=0 || !current.Profile.Equals(definition.Profile))throw new ArgumentException("Boundary integrity definition mismatch.");
                staged.Add(edge,new State{Edge=edge,Definition=definition.Id,Health=row.health,Automatic=row.automatic,Destroyed=original});
            }
            states.Clear();automatic.Clear();
            foreach(var pair in staged)
            {
                states.Add(pair.Key,pair.Value);
                if(pair.Value.Automatic && boundaries.TryGetDefinition(pair.Value.Definition,out var definition) && pair.Value.Health<definition.HitPoints)automatic.Add(pair.Key);
            }
            Revision++;
        }
    }
}
