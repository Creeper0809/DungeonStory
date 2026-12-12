using System;
using System.Collections.Generic;
using DungeonStory.World.Inventory;
using DungeonStory.World.Construction;
using DungeonStory.World.Navigation;
using DungeonStory.World.Residents;
using DungeonStory.World.Spatial;
namespace DungeonStory.World.Industry
{
    public readonly struct SiegeMaterial
    {
        public string Item { get; }
        public int UnitsPerCell { get; }
        public SiegeMaterial(string item,int unitsPerCell)
        {if(string.IsNullOrWhiteSpace(item)||unitsPerCell<=0)throw new ArgumentException("Invalid siege material.");Item=item;UnitsPerCell=unitsPerCell;}
    }
    public interface IRaidSiegeMaterials
    {
        long Revision { get; }
        long ReadRevision(string actor);
        int Available(string actor,string item);
        bool TryReserve(string actor,string owner,string item,int units,out StockReservation reservation);
        bool HasTool(string actor,string item);
    }
    // Only members of the same committed raid with an authored supply role may offer stock.
    public interface IRaidSiegeSupplyDirectory
    {
        bool CanSupplyGroup(string actor,string group);
        void CollectSuppliers(string group,string worker,CellCoord workFace,List<string> output);
    }
    public interface IRaidSiegeDeliveries
    {
        bool TryReadDelivery(string actor,out SiegeDeliveryPlan plan);
        bool TryClaimDelivery(string actor,string group,CellCoord from,TraversalPolicy traversal,out SiegeDeliveryPlan plan);
        bool TryDeliver(string actor,CellCoord position,out string reason);
        void ReleaseDelivery(string actor);
    }
    public readonly struct SiegeDeliveryPlan
    {
        public string Site {get;}
        public string Item {get;}
        public int Units {get;}
        public CellCoord WorkFace {get;}
        public SiegeDeliveryPlan(string site,string item,int units,CellCoord workFace)
        {Site=site;Item=item;Units=units;WorkFace=workFace;}
    }
    public interface ISiegeConstructionSpace
    {
        bool CanBuildDeck(IReadOnlyList<BoundaryEdit> edits);
        bool TryBuildDeck(IReadOnlyList<BoundaryEdit> edits);
        bool TryInstallLink(TraversalLink link);
        bool TryRemoveLink(string id);
        bool CanExcavate(CellCoord cell,string source,CellCoord from,TraversalPolicy policy);
        bool TryReadExcavationWork(CellCoord cell,string source,out double seconds);
        bool TryClaimExcavation(CellCoord cell,string source,string worksite,string actor);
        bool TryWorkExcavation(CellCoord cell,string source,string worksite,string actor,double seconds,out bool complete);
        void ReleaseExcavation(CellCoord cell,string source,string worksite,string actor);
    }
    public interface IRaidSiegeWorks
    {
        long Revision { get; }
        long ReadRevision(string actor);
        bool TryReadAssignment(string actor,out SiegeWorkPlan plan);
        void Reconcile(Predicate<string> available);
        bool TryPlan(string actor,string faction,CellCoord from,CellCoord destination,TraversalPolicy traversal,SiegePlanPolicyDefinition policy,out SiegeWorkPlan plan,out string reason,double movementRate=1);
        bool TryClaim(string actor,SiegeWorkPlan plan,out string reason);
        bool Advance(string actor,CellCoord position,BuilderQualifications qualifications,double seconds,out bool complete,out string reason,TraversalPolicy traversal=null);
        void Release(string actor);
    }
    public sealed class SiegeWorkPlan
    {
        public string Id { get; }
        public string Faction { get; }
        public SiegeActionDefinition Action { get; }
        public CellCoord From { get; }
        public CellCoord To { get; }
        public int Length { get; }
        public double Cost { get; }
        public PathResult Approach { get; }
        public TraversalPolicy Traversal {get;}
        public bool AcceptExternalSupplies {get;}
        public SiegeWorkPlan(string faction,SiegeActionDefinition action,CellCoord from,CellCoord to,int length,double cost,PathResult approach,TraversalPolicy traversal=null,bool acceptExternalSupplies=false)
        {
            if(string.IsNullOrWhiteSpace(faction)||action==null||length<=0||!double.IsFinite(cost)||cost<0)throw new ArgumentException("Invalid siege plan.");
            Faction=faction;Action=action;From=from;To=to;Length=length;Cost=cost;Approach=approach;Traversal=traversal;AcceptExternalSupplies=acceptExternalSupplies;
            Id=FormattableString.Invariant($"siege/{faction}/{action.Id}/{from.X}/{from.Y}/{to.X}/{to.Y}");
        }
    }
    public enum SiegeFailureAction { AttackKnownTargetAtRange, WaitForChange, Retreat }
    public sealed class SiegePlanPolicyDefinition
    {
        public IReadOnlyList<SiegeActionDefinition> Actions { get; }
        public double TravelWeight { get; }
        public double WorkWeight { get; }
        public double MaterialWeight { get; }
        public bool PreferOpenRoutes {get;}
        public bool AcceptExternalSupplies {get;}
        public bool SupplyOtherSites {get;}
        public IReadOnlyList<SiegeFailureAction> FailureActions {get;}
        public SiegePlanPolicyDefinition(SiegeActionDefinition[] actions,double travelWeight=1,double workWeight=1,double materialWeight=1,bool preferOpenRoutes=true,SiegeFailureAction[] failureActions=null,bool acceptExternalSupplies=false,bool supplyOtherSites=false)
        {
            if(actions==null||actions.Length==0&&!supplyOtherSites||(!Valid(travelWeight)||travelWeight==0)||!Valid(workWeight)||!Valid(materialWeight))throw new ArgumentException("Invalid siege planning policy.");
            var failure=failureActions??new[]{SiegeFailureAction.WaitForChange};
            if(failure.Length==0||failure[failure.Length-1]==SiegeFailureAction.AttackKnownTargetAtRange)throw new ArgumentException("Siege failure policy needs a terminal wait or retreat action.");
            for(int i=0;i<failure.Length;i++)if(!Enum.IsDefined(typeof(SiegeFailureAction),failure[i])||i<failure.Length-1&&failure[i]!=SiegeFailureAction.AttackKnownTargetAtRange)
                throw new ArgumentException("Invalid or unreachable siege failure action.");
            FailureActions=Array.AsReadOnly((SiegeFailureAction[])failure.Clone());
            var ids=new HashSet<string>(StringComparer.Ordinal);
            foreach(var action in actions)if(action==null||!ids.Add(action.Id))throw new ArgumentException("Missing or repeated siege action.");
            Actions=Array.AsReadOnly((SiegeActionDefinition[])actions.Clone());TravelWeight=travelWeight;WorkWeight=workWeight;MaterialWeight=materialWeight;PreferOpenRoutes=preferOpenRoutes;
            AcceptExternalSupplies=acceptExternalSupplies;SupplyOtherSites=supplyOtherSites;
        }
        private static bool Valid(double value)=>double.IsFinite(value)&&value>=0;
    }
    public sealed class SiegeRecoveryDefinition
    {
        public double SecondsPerCell {get;}
        public IReadOnlyList<SiegeMaterial> Materials {get;}
        public SiegeRecoveryDefinition(double secondsPerCell,SiegeMaterial[] materials)
        {
            if(!double.IsFinite(secondsPerCell)||secondsPerCell<=0||materials==null||materials.Length==0)throw new ArgumentException("Invalid siege recovery definition.");
            var items=new HashSet<string>(StringComparer.Ordinal);foreach(var row in materials)if(row.Item==null||!items.Add(row.Item))throw new ArgumentException("Invalid or repeated recovery material.");
            SecondsPerCell=secondsPerCell;Materials=Array.AsReadOnly((SiegeMaterial[])materials.Clone());
        }
        internal bool Matches(SiegeRecoveryDefinition other)
        {
            if(other==null||other.SecondsPerCell!=SecondsPerCell||other.Materials.Count!=Materials.Count)return false;
            for(int i=0;i<Materials.Count;i++)if(Materials[i].Item!=other.Materials[i].Item||Materials[i].UnitsPerCell!=other.Materials[i].UnitsPerCell)return false;
            return true;
        }
    }
    public readonly struct SiegeRecoveryPlan
    {
        public string Structure {get;}
        public CellCoord WorkFace {get;}
        public double SecondsRequired {get;}
        public double WorkDone {get;}
        public SiegeRecoveryPlan(string structure,CellCoord workFace,double secondsRequired,double workDone)
        {Structure=structure;WorkFace=workFace;SecondsRequired=secondsRequired;WorkDone=workDone;}
    }
    public abstract class SiegeActionDefinition
    {
        public string Id { get; }
        public string Tool { get; }
        public int MaximumLength { get; }
        public double SecondsPerCell { get; }
        public double HitPoints { get; }
        public IReadOnlyList<SiegeMaterial> Materials { get; }
        public SiegeRecoveryDefinition Recovery {get;}
        protected SiegeActionDefinition(string id,string tool,int maximumLength,double secondsPerCell,double hitPoints,SiegeMaterial[] materials,SiegeRecoveryDefinition recovery=null)
        {
            if(string.IsNullOrWhiteSpace(id)||maximumLength<1||!double.IsFinite(secondsPerCell)||secondsPerCell<=0||!double.IsFinite(hitPoints)||hitPoints<=0||materials==null)
                throw new ArgumentException("Invalid siege action.");
            var seen=new HashSet<string>(StringComparer.Ordinal);
            foreach(var row in materials)if(row.Item==null||!seen.Add(row.Item))throw new ArgumentException("Repeated siege material.");
            if(recovery!=null&&!double.IsFinite(recovery.SecondsPerCell*maximumLength))throw new ArgumentException("Recovery duration exceeds the supported range.");
            if(recovery!=null)foreach(var recovered in recovery.Materials)
            {
                int supplied=0;foreach(var material in materials)if(material.Item==recovered.Item)supplied=material.UnitsPerCell;
                if(recovered.UnitsPerCell>supplied)throw new ArgumentException("Siege recovery exceeds the actual construction input: "+recovered.Item);
            }
            Recovery=recovery;
            Id=id;Tool=tool;MaximumLength=maximumLength;SecondsPerCell=secondsPerCell;HitPoints=hitPoints;
            Materials=Array.AsReadOnly((SiegeMaterial[])materials.Clone());
        }
        public bool Matches(SiegeActionDefinition other)
        {
            if(other==null||GetType()!=other.GetType()||Id!=other.Id||Tool!=other.Tool||MaximumLength!=other.MaximumLength||SecondsPerCell!=other.SecondsPerCell||HitPoints!=other.HitPoints||Materials.Count!=other.Materials.Count)return false;
            for(int i=0;i<Materials.Count;i++)if(Materials[i].Item!=other.Materials[i].Item||Materials[i].UnitsPerCell!=other.Materials[i].UnitsPerCell)return false;
            if(Recovery==null?other.Recovery!=null:!Recovery.Matches(other.Recovery))return false;
            return MatchesGeometry(other);
        }
        protected abstract bool MatchesGeometry(SiegeActionDefinition other);
        public abstract int CandidateCount { get; }
        public abstract CellCoord Candidate(CellCoord from,int index);
        public abstract bool TryGeometry(Grid grid,NavigationService navigation,TraversalPolicy policy,CellCoord from,CellCoord to,ISiegeConstructionSpace space,out int length);
        public abstract bool TryComplete(SiegeWorkPlan plan,ISiegeConstructionSpace space);
        public abstract bool TryReadCrossingCost(NavigationService navigation,TraversalPolicy policy,CellCoord from,CellCoord to,out long cost);
        public virtual bool AdvanceTerrain(SiegeWorkPlan plan,string actor,double seconds,ISiegeConstructionSpace space,out bool complete)
        {complete=true;return true;}
        public virtual bool TryAcquireWork(SiegeWorkPlan plan,string actor,ISiegeConstructionSpace space)=>true;
        public virtual void ReleaseWork(SiegeWorkPlan plan,string actor,ISiegeConstructionSpace space) { }
        public virtual bool UsesTerrainWork=>false;
        public virtual bool OwnsTraversalLink=>false;
        public virtual IReadOnlyList<BoundaryEdit> StructureBoundaries(SiegeWorkPlan plan)=>Array.Empty<BoundaryEdit>();
        public virtual bool IsStructureCurrent(SiegeWorkPlan plan,Grid grid,NavigationService navigation)
        {
            if(!OwnsTraversalLink)return false;
            foreach(var link in navigation.Links)if(link.Id==plan.Id&&link.From==plan.From&&link.To==plan.To&&link.Kind==TraversalKind.Stairs)return true;
            return false;
        }
        public virtual bool CanRemoveStructure(SiegeWorkPlan plan,ISiegeConstructionSpace space)=>OwnsTraversalLink;
        public virtual bool TryRemoveStructure(SiegeWorkPlan plan,ISiegeConstructionSpace space)=>OwnsTraversalLink&&space.TryRemoveLink(plan.Id);

    }
    public sealed class SiegeDeckDefinition : SiegeActionDefinition
    {
        public BoundaryProfile Profile { get; }
        protected override bool MatchesGeometry(SiegeActionDefinition other)=>Profile.Equals(((SiegeDeckDefinition)other).Profile);
        public SiegeDeckDefinition(string id,string tool,int maximumLength,double secondsPerCell,double hitPoints,SiegeMaterial[] materials,BoundaryProfile profile,SiegeRecoveryDefinition recovery=null)
            :base(id,tool,maximumLength,secondsPerCell,hitPoints,materials,recovery)
        {if(materials.Length==0||profile==null||profile.Kind!=BoundaryKind.Floor)throw new ArgumentException("A deck requires a floor construction profile.");Profile=profile;}
        public override int CandidateCount=>checked(MaximumLength*2);
        public override CellCoord Candidate(CellCoord from,int index)=>new(from.X+(index%2==0?1:-1)*(index/2+2),from.Y);
        private BoundaryEdit[] Edits(CellCoord from,CellCoord to)
        {
            int direction=Math.Sign(to.X-from.X);var edits=new BoundaryEdit[Math.Abs(to.X-from.X)-1];
            for(int i=0;i<edits.Length;i++)edits[i]=new BoundaryEdit(new BoundaryCoord(from.X+direction*(i+1),from.Y,BoundaryAxis.Horizontal),new CellBoundary(BoundaryKind.Floor,profile:Profile));
            return edits;
        }
        public override bool TryGeometry(Grid grid,NavigationService navigation,TraversalPolicy policy,CellCoord from,CellCoord to,ISiegeConstructionSpace space,out int length)
        {
            length=Math.Abs(to.X-from.X)-1;
            if(from.Y!=to.Y||length<1||length>MaximumLength||!navigation.CanOccupy(from,policy)||!navigation.CanOccupy(to,policy))return false;
            int direction=Math.Sign(to.X-from.X);var previous=from;
            for(int i=1;i<=length+1;i++)
            {
                var cell=new CellCoord(from.X+direction*i,from.Y);
                if(!navigation.CanFitBody(cell,policy)||!navigation.CanCrossForcedMotion(previous,cell,policy))return false;
                for(int h=0;h<policy.StandingHeightCells&&cell.Y+h<grid.Height;h++)
                    if(!policy.CanPass(grid.GetBoundary(new BoundaryCoord(Math.Max(previous.X,cell.X),cell.Y+h,BoundaryAxis.Vertical))))return false;
                if(i<=length)
                {
                    var edge=new BoundaryCoord(cell.X,cell.Y,BoundaryAxis.Horizontal);
                    if(grid.GetBoundary(edge).IsSolid||grid.GetBoundary(edge).CanOpen)return false;
                }
                previous=cell;
            }
            return space.CanBuildDeck(Edits(from,to));
        }
        public override bool TryReadCrossingCost(NavigationService navigation,TraversalPolicy policy,CellCoord from,CellCoord to,out long cost)
        {
            cost=0;int direction=Math.Sign(to.X-from.X);var previous=from;
            for(int i=1;i<=Math.Abs(to.X-from.X);i++)
            {
                var next=new CellCoord(from.X+direction*i,from.Y);
                if(!navigation.TryReadPlannedWalkCost(new TraversalStep(previous,next),policy,out long step)||cost>long.MaxValue-step)return false;
                cost+=step;previous=next;
            }
            return true;
        }
        public override bool TryComplete(SiegeWorkPlan plan,ISiegeConstructionSpace space)=>space.TryBuildDeck(Edits(plan.From,plan.To));
        public override IReadOnlyList<BoundaryEdit> StructureBoundaries(SiegeWorkPlan plan)=>Edits(plan.From,plan.To);
        public override bool IsStructureCurrent(SiegeWorkPlan plan,Grid grid,NavigationService navigation)
        {foreach(var edit in Edits(plan.From,plan.To))if(!grid.GetBoundary(edit.Edge).Equals(edit.Value))return false;return true;}
        private BoundaryEdit[] Removal(SiegeWorkPlan plan)
        {var edits=Edits(plan.From,plan.To);for(int i=0;i<edits.Length;i++)edits[i]=new BoundaryEdit(edits[i].Edge,new CellBoundary(BoundaryKind.Open));return edits;}
        public override bool CanRemoveStructure(SiegeWorkPlan plan,ISiegeConstructionSpace space)=>space.CanBuildDeck(Removal(plan));
        public override bool TryRemoveStructure(SiegeWorkPlan plan,ISiegeConstructionSpace space)=>space.TryBuildDeck(Removal(plan));

    }
    public sealed class SiegeClimbDefinition : SiegeActionDefinition
    {
        public override int CandidateCount=>checked(MaximumLength*2);
        public override CellCoord Candidate(CellCoord from,int index)=>new(from.X,from.Y+(index%2==0?1:-1)*(index/2+1));
        public override bool OwnsTraversalLink=>true;
        public int CostPerCell { get; }
        protected override bool MatchesGeometry(SiegeActionDefinition other)=>CostPerCell==((SiegeClimbDefinition)other).CostPerCell;
        public SiegeClimbDefinition(string id,string tool,int maximumLength,double secondsPerCell,double hitPoints,SiegeMaterial[] materials,int costPerCell,SiegeRecoveryDefinition recovery=null)
            :base(id,tool,maximumLength,secondsPerCell,hitPoints,materials,recovery)
        {if(materials.Length==0||costPerCell<=0)throw new ArgumentException("Invalid climb traversal cost.");CostPerCell=costPerCell;}
        public override bool TryGeometry(Grid grid,NavigationService navigation,TraversalPolicy policy,CellCoord from,CellCoord to,ISiegeConstructionSpace space,out int length)
        {
            length=Math.Abs(to.Y-from.Y);
            if(from.X!=to.X||length<1||length>MaximumLength)return false;
            return navigation.CanPlanStairLink(new TraversalLink(Id,from,to,TraversalKind.Stairs,checked(CostPerCell*length),openingWidth:1),policy);
        }
        public override bool TryReadCrossingCost(NavigationService navigation,TraversalPolicy policy,CellCoord from,CellCoord to,out long cost)=>
            navigation.TryReadPlannedStairCost(new TraversalLink(Id,from,to,TraversalKind.Stairs,checked(CostPerCell*Math.Abs(to.Y-from.Y)),openingWidth:1),policy,out cost);
        public override bool TryComplete(SiegeWorkPlan plan,ISiegeConstructionSpace space)=>space.TryInstallLink(new TraversalLink(plan.Id,plan.From,plan.To,TraversalKind.Stairs,checked(CostPerCell*plan.Length),openingWidth:1));
    }
    public sealed class SiegeExcavationDefinition : SiegeActionDefinition
    {
        public override int CandidateCount=>4;
        public override CellCoord Candidate(CellCoord from,int index)=>index switch {0=>new(from.X-1,from.Y),1=>new(from.X+1,from.Y),2=>new(from.X,from.Y-1),3=>new(from.X,from.Y+1),_=>throw new ArgumentOutOfRangeException(nameof(index))};
        public string Source { get; }
        protected override bool MatchesGeometry(SiegeActionDefinition other)=>Source==((SiegeExcavationDefinition)other).Source;
        public SiegeExcavationDefinition(string id,string tool,double seconds,double hitPoints,SiegeMaterial[] materials,string source)
            :base(id,tool,1,seconds,hitPoints,materials)
        {if(string.IsNullOrWhiteSpace(source))throw new ArgumentException("Missing excavation source.");Source=source;}
        public override bool UsesTerrainWork=>true;
        public override bool TryAcquireWork(SiegeWorkPlan plan,string actor,ISiegeConstructionSpace space)=>space.TryClaimExcavation(plan.To,Source,plan.Id,actor);
        public override void ReleaseWork(SiegeWorkPlan plan,string actor,ISiegeConstructionSpace space)=>space.ReleaseExcavation(plan.To,Source,plan.Id,actor);
        public override bool TryGeometry(Grid grid,NavigationService navigation,TraversalPolicy policy,CellCoord from,CellCoord to,ISiegeConstructionSpace space,out int length)
        {length=1;return navigation.CanOccupy(from,policy)&&space.CanExcavate(to,Source,from,policy);}
        public override bool AdvanceTerrain(SiegeWorkPlan plan,string actor,double seconds,ISiegeConstructionSpace space,out bool complete)=>space.TryWorkExcavation(plan.To,Source,plan.Id,actor,seconds,out complete);
        public override bool TryReadCrossingCost(NavigationService navigation,TraversalPolicy policy,CellCoord from,CellCoord to,out long cost){cost=0;return true;}
        public override bool TryComplete(SiegeWorkPlan plan,ISiegeConstructionSpace space)=>true;
    }
}
