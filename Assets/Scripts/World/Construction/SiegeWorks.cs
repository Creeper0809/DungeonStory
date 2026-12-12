using System;
using System.Collections.Generic;
using DungeonStory.World.Industry;
using DungeonStory.World.Inventory;
using DungeonStory.World.Hauling;
using DungeonStory.World.Navigation;
using DungeonStory.World.Residents;
using DungeonStory.World.Spatial;
namespace DungeonStory.World.Construction
{
    [Serializable] public sealed class SavedSiegeWork
    {
        public string action,faction,owner;
        public int fromX,fromY,toX,toY,length;
        public double work,health;
        public bool completed;
        public string recoveryOwner;
        public double recoveryWork;
        public int recoveryX,recoveryY;
        public bool acceptExternalSupplies;
        public SiegeSavedDelivery[] deliveries;
        public SiegeSavedMaterial[] stock;
        public SavedStockLot[] food;
    }
    [Serializable] public sealed class SiegeSavedDelivery {public string actor,item;public int units;}
    public readonly struct SiegeStructureView
    {
        public string Id {get;}
        public CellCoord From {get;}
        public CellCoord To {get;}
        public CellCoord Cell {get;}
        public double Health {get;}
        public double MaximumHealth {get;}
        public SiegeStructureView(string id,CellCoord from,CellCoord to,CellCoord cell,double health,double maximum)
        {Id=id;From=from;To=to;Cell=cell;Health=health;MaximumHealth=maximum;}
    }
    [Serializable] public sealed class SiegeSavedMaterial { public string item;public int units; }
    // Foreign work uses the same staged construction and physical delivery as resident work.
    // These sites stay outside the resident job queue; the caller supplies faction-qualified workers.
    public sealed partial class SiegeWorks : IRaidSiegeWorks,IRaidSiegeDeliveries
    {
        private sealed class Blueprint : ISpatialConstructionBlueprint
        {
            public string Id { get; }
            public BuildSpecification Construction { get; }
            private static readonly Footprint shape=new(new[]{new CellCoord(0,0)},OccupancyLayer.Structure);
            internal Blueprint(SiegeWorkPlan plan)
            {
                Id=plan.Action.Id;var rows=new ConstructionMaterial[plan.Action.Materials.Count];
                for(int i=0;i<rows.Length;i++)rows[i]=new ConstructionMaterial(plan.Action.Materials[i].Item,checked(plan.Action.Materials[i].UnitsPerCell*plan.Length));
                Construction=new BuildSpecification(new[]{new ConstructionStage(Id,plan.Action.SecondsPerCell*plan.Length,rows)});
            }
            public Footprint ShapeAt(int rotation)=>rotation==0?shape:throw new ArgumentOutOfRangeException(nameof(rotation));
        }
        private sealed class Project
        {
            internal SiegeWorkPlan Plan;
            internal ConstructionSite<Blueprint> Site;
            internal string Owner;
            internal bool Completed;
            internal double Health;
            internal string RecoveryOwner;
            internal double RecoveryWork;
            internal CellCoord RecoveryFace;
            internal TraversalPolicy RecoveryTraversal;
            internal readonly List<(string item,int units,StockReservation claim)> Reserved=new();
        }
        private sealed class Delivery
        {
            internal string Actor,Item;
            internal int Units;
            internal Project Project;
            internal StockReservation Reservation;
        }
        private readonly Grid grid;
        private readonly NavigationService navigation;
        private readonly ISiegeConstructionSpace space;
        private readonly IRaidSiegeMaterials materials;
        private readonly Action<StockInventory,Func<CellCoord>,SavedStockLot[]> bindStorage;
        private readonly Dictionary<string,SiegeActionDefinition> actions=new(StringComparer.Ordinal);
        private readonly Dictionary<string,Project> projects=new(StringComparer.Ordinal);
        private readonly Dictionary<string,Project> assigned=new(StringComparer.Ordinal);
        private readonly Dictionary<string,Delivery> deliveries=new(StringComparer.Ordinal);
        private readonly List<string> suppliers=new();
        private readonly List<string> unavailable=new();
        private long revision,observedMaterialRevision=long.MinValue;
        private readonly Dictionary<string,long> materialRevisions=new(StringComparer.Ordinal);
        public long ReadRevision(string actor)
        {
            long current=materials.ReadRevision(actor);
            if(!materialRevisions.TryGetValue(actor,out long prior)||prior!=current){materialRevisions[actor]=current;revision++;}
            return Revision;
        }
        public long Revision
        {
            get {long current=materials.Revision;if(current!=observedMaterialRevision){observedMaterialRevision=current;revision++;}return revision;}
        }
        public bool TryReadAssignment(string actor,out SiegeWorkPlan plan)
        {plan=null;if(actor==null||!assigned.TryGetValue(actor,out var project))return false;plan=project.Plan;return true;}
        public void Reconcile(Predicate<string> available)
        {
            if(available==null)throw new ArgumentNullException(nameof(available));
            unavailable.Clear();foreach(var actor in assigned.Keys)if(!available(actor))unavailable.Add(actor);
            foreach(var actor in unavailable)Release(actor);
            unavailable.Clear();foreach(var actor in materialRevisions.Keys)if(!available(actor))unavailable.Add(actor);
            foreach(var actor in unavailable)materialRevisions.Remove(actor);
            unavailable.Clear();foreach(var pair in deliveries)if(!available(pair.Key)||
                materials is not IRaidSiegeSupplyDirectory directory||!directory.CanSupplyGroup(pair.Key,pair.Value.Project.Plan.Faction)||
                !pair.Value.Reservation.Holds(pair.Value.Item,pair.Value.Units))unavailable.Add(pair.Key);
            foreach(var actor in unavailable)ReleaseDelivery(actor);
        }
        public SiegeWorks(Grid grid,NavigationService navigation,ISiegeConstructionSpace space,IRaidSiegeMaterials materials,
            SiegeActionDefinition[] actions,Action<StockInventory,Func<CellCoord>,SavedStockLot[]> bindStorage=null)
        {
            this.grid=grid??throw new ArgumentNullException(nameof(grid));this.navigation=navigation??throw new ArgumentNullException(nameof(navigation));
            this.space=space??throw new ArgumentNullException(nameof(space));this.materials=materials??throw new ArgumentNullException(nameof(materials));this.bindStorage=bindStorage;
            if(actions==null)throw new ArgumentNullException(nameof(actions));
            foreach(var action in actions)
            {
                if(action==null)throw new ArgumentException("Missing siege definition.");
                if(this.actions.TryGetValue(action.Id,out var previous)){if(!previous.Matches(action))throw new ArgumentException("Conflicting siege definition.");}
                else this.actions.Add(action.Id,action);
            }
        }
        private bool CanSupply(string actor,SiegeWorkPlan plan,Project existing)
        {
            if(existing?.Completed==true)return false;
            if(plan.Action.Tool!=null&&!materials.HasTool(actor,plan.Action.Tool))return false;
            foreach(var row in plan.Action.Materials)
            {
                int need=existing?.Site.UnclaimedDelivery(row.Item)??checked(row.UnitsPerCell*plan.Length);
                if(SuppliedUnits(actor,plan.Faction,plan.From,row.Item,plan.AcceptExternalSupplies,need)<need)return false;
            }
            return true;
        }
        private int SuppliedUnits(string actor,string group,CellCoord face,string item,bool external,int required)
        {
            int total=materials.Available(actor,item);
            if(!external||total>=required)return total;
            if(materials is not IRaidSiegeSupplyDirectory directory)throw new InvalidOperationException("External siege supply needs a group supply directory.");
            suppliers.Clear();directory.CollectSuppliers(group,actor,face,suppliers);
            foreach(var supplier in suppliers)
            {
                total=checked(total+materials.Available(supplier,item));
                if(total>=required)break;
            }
            return total;
        }
        private Project TerrainProject(string faction,CellCoord cell)
        {foreach(var project in projects.Values)if(!project.Completed&&project.Plan.Action.UsesTerrainWork&&project.Plan.Faction==faction&&project.Plan.To==cell)return project;return null;}
        private sealed class TerrainCosts : ITerrainPassagePlan
        {
            private readonly SiegeWorks owner;private readonly string actor,faction;private readonly SiegePlanPolicyDefinition policy;private readonly double movementRate;
            private readonly CellCoord supplyFace;
            internal readonly Dictionary<CellCoord,(SiegeExcavationDefinition action,Project project)> Choices=new();
            internal TerrainCosts(SiegeWorks owner,string actor,string faction,SiegePlanPolicyDefinition policy,double rate,CellCoord supplyFace)
            {this.owner=owner;this.actor=actor;this.faction=faction;this.policy=policy;movementRate=rate;this.supplyFace=supplyFace;}
            public bool TryRead(CellCoord cell,out CellData excavated,out long workCentiseconds)
            {
                excavated=default;workCentiseconds=0;double best=double.PositiveInfinity;SiegeExcavationDefinition selected=null;Project existing=owner.TerrainProject(faction,cell);
                if(existing?.Owner!=null&&existing.Owner!=actor)return false;
                foreach(var definition in policy.Actions)if(definition is SiegeExcavationDefinition action)
                {
                    if(existing!=null&&existing.Plan.Action.Id!=action.Id||action.Tool!=null&&!owner.materials.HasTool(actor,action.Tool)||
                        !owner.space.TryReadExcavationWork(cell,action.Source,out double actualWork))continue;
                    double preparation=existing==null?action.SecondsPerCell:Math.Max(0,existing.Site.WorkRequired-existing.Site.WorkDone);
                    double material=0;bool supplied=true;
                    foreach(var row in action.Materials)
                    {int need=existing?.Site.UnclaimedDelivery(row.Item)??row.UnitsPerCell;if(owner.SuppliedUnits(actor,faction,existing?.Plan.From??supplyFace,row.Item,policy.AcceptExternalSupplies,need)<need){supplied=false;break;}material+=need;}
                    if(!supplied)continue;
                    double cost=(actualWork+preparation)*policy.WorkWeight+material*policy.MaterialWeight;
                    if(cost>=best)continue;best=cost;selected=action;
                }
                if(selected==null)return false;
                double scaled=Math.Ceiling(best/policy.TravelWeight*movementRate*100);
                if(!double.IsFinite(scaled)||scaled>long.MaxValue)throw new OverflowException("Excavation planning cost overflow.");
                workCentiseconds=(long)scaled;excavated=new CellData(TerrainKind.Ground,CellArea.Interior);
                Choices[cell]=(selected,existing);return true;
            }
        }
        public bool TryPlan(string actor,string faction,CellCoord from,CellCoord destination,TraversalPolicy traversal,SiegePlanPolicyDefinition policy,out SiegeWorkPlan plan,out string reason,double movementRate=1)
        {
            plan=null;reason="No legal supplied siege approach.";
            if(actor==null||faction==null||policy==null||traversal==null||!double.IsFinite(movementRate)||movementRate<=0)return false;
            var routes=navigation.MapRoutes(from,traversal,false);
            foreach(var action in policy.Actions)
            {
                if(!actions.TryGetValue(action.Id,out var registered)||!registered.Matches(action))throw new ArgumentException("Unregistered siege action.");
                if(action.UsesTerrainWork||action.Tool!=null&&!materials.HasTool(actor,action.Tool))continue;
                for(int y=0;y<grid.Height;y++)for(int x=0;x<grid.Width;x++)
                {
                    var approach=new CellCoord(x,y);
                    if(!routes.TryGetCost(approach,out long approachCost))continue;
                    for(int i=0;i<action.CandidateCount;i++)
                    {
                        var end=action.Candidate(approach,i);
                        if(!grid.Contains(end)||!action.TryGeometry(grid,navigation,traversal,approach,end,space,out int length)||
                            !action.TryReadCrossingCost(navigation,traversal,approach,end,out long crossingCost)||!navigation.TryGetPathCost(end,destination,traversal,out long afterCost))continue;
                        var candidate=new SiegeWorkPlan(faction,action,approach,end,length,0,null,traversal,policy.AcceptExternalSupplies);
                        projects.TryGetValue(candidate.Id,out var existing);
                        if(existing?.Owner!=null&&existing.Owner!=actor||!CanSupply(actor,candidate,existing))continue;
                        bool occupied=false;foreach(var other in projects.Values)if(other!=existing&&(!other.Completed||other.Plan.Action.OwnsTraversalLink)&&Overlaps(other.Plan,candidate)){occupied=true;break;}
                        if(occupied)continue;
                        double materialCost=0;foreach(var row in action.Materials)materialCost+=existing?.Site.RemainingNeed(row.Item)??checked(row.UnitsPerCell*length);
                        double remainingWork=existing==null?action.SecondsPerCell*length:Math.Max(0,existing.Site.WorkRequired-existing.Site.WorkDone);
                        double cost=((double)approachCost+crossingCost+afterCost)*.01/movementRate*policy.TravelWeight+remainingWork*policy.WorkWeight+materialCost*policy.MaterialWeight;
                        if(plan!=null&&plan.Cost<=cost)continue;
                        var path=navigation.FindPath(from,approach,traversal);if(path.Status!=PathStatus.Success)continue;
                        plan=new SiegeWorkPlan(faction,action,approach,end,length,cost,path,traversal,policy.AcceptExternalSupplies);
                    }
                }
            }
            bool hasTerrain=false;foreach(var action in policy.Actions)if(action.UsesTerrainWork){hasTerrain=true;break;}
            var terrain=new TerrainCosts(this,actor,faction,policy,movementRate,from);
            if(hasTerrain&&navigation.TryPlanTerrainPassage(from,destination,traversal,terrain,out var tunnel)&&terrain.Choices.TryGetValue(tunnel.Obstacle,out var first))
            {
                var workFrom=first.project?.Plan.From??(tunnel.Approach.Steps.Count==0?tunnel.Approach.Start:tunnel.Approach.Steps[tunnel.Approach.Steps.Count-1].To);
                var approach=navigation.FindPath(from,workFrom,traversal);
                bool supplied=true;var requirements=new Dictionary<string,int>(StringComparer.Ordinal);
                foreach(var cell in tunnel.WorkCells)
                {
                    if(!terrain.Choices.TryGetValue(cell,out var choice)){supplied=false;break;}
                    foreach(var row in choice.action.Materials)
                    {int need=choice.project?.Site.UnclaimedDelivery(row.Item)??row.UnitsPerCell;requirements.TryGetValue(row.Item,out int prior);requirements[row.Item]=checked(prior+need);}
                }
                foreach(var row in requirements)if(SuppliedUnits(actor,faction,workFrom,row.Key,policy.AcceptExternalSupplies,row.Value)<row.Value)supplied=false;
                double cost=((double)tunnel.TotalCost-tunnel.Approach.Cost+approach.Cost)*.01/movementRate*policy.TravelWeight;
                if(supplied&&approach.Status==PathStatus.Success&&first.action.TryGeometry(grid,navigation,traversal,workFrom,tunnel.Obstacle,space,out _)&&
                    (plan==null||cost<plan.Cost))plan=new SiegeWorkPlan(faction,first.action,workFrom,tunnel.Obstacle,1,cost,approach,traversal,policy.AcceptExternalSupplies);
            }
            if(plan==null)return false;reason=null;return true;
        }
        private static bool Overlaps(SiegeWorkPlan a,SiegeWorkPlan b)=>
            Math.Max(Math.Min(a.From.X,a.To.X),Math.Min(b.From.X,b.To.X))<=Math.Min(Math.Max(a.From.X,a.To.X),Math.Max(b.From.X,b.To.X)) &&
            Math.Max(Math.Min(a.From.Y,a.To.Y),Math.Min(b.From.Y,b.To.Y))<=Math.Min(Math.Max(a.From.Y,a.To.Y),Math.Max(b.From.Y,b.To.Y));
        public bool TryClaim(string actor,SiegeWorkPlan plan,out string reason)=>Claim(actor,plan,false,out reason);
        private bool Claim(string actor,SiegeWorkPlan plan,bool restoring,out string reason)
        {
            reason="Siege site or materials unavailable.";
            if(actor==null||deliveries.ContainsKey(actor)||recovering.ContainsKey(actor)||plan==null||plan.Traversal==null||!actions.TryGetValue(plan.Action.Id,out var action)||!action.Matches(plan.Action))return false;
            if(assigned.TryGetValue(actor,out var prior)){if(prior.Plan.Id!=plan.Id)return false;reason=null;return true;}
            projects.TryGetValue(plan.Id,out var project);
            if(project?.Completed==true||project?.Owner!=null||
                !(restoring&&project!=null&&plan.AcceptExternalSupplies)&&!CanSupply(actor,plan,project))return false;
            bool created=project==null;
            if(created)foreach(var other in projects.Values)if((!other.Completed||other.Plan.Action.OwnsTraversalLink)&&Overlaps(other.Plan,plan))return false;
            if(created)
            {
                project=new Project{Plan=plan};
                project.Site=new ConstructionSite<Blueprint>(plan.Id,plan.From,new Blueprint(plan),0,
                    stock=>bindStorage?.Invoke(stock,()=>plan.From,null),workArea:((WorkArea)plan.From).AtStandingCell(plan.From));
            }
            if(!ReserveOwnMaterials(actor,project,plan.AcceptExternalSupplies))
            {if(created){project.Site.Cancel();if(!project.Site.TryRetireEmptyStorage())throw new InvalidOperationException("Cannot retire rejected siege site.");}return false;}
            if(!action.TryAcquireWork(plan,actor,space))
            {
                ReleaseReservations(project);
                if(created){project.Site.Cancel();if(!project.Site.TryRetireEmptyStorage())throw new InvalidOperationException("Cannot retire rejected siege site.");}
                return false;
            }
            if(created)projects.Add(plan.Id,project);
            project.Plan=plan;project.Owner=actor;assigned.Add(actor,project);revision++;reason=null;return true;
        }
        private bool ReserveOwnMaterials(string actor,Project project,bool external)
        {
            foreach(var row in project.Plan.Action.Materials)
            {
                int units=project.Site.UnclaimedDelivery(row.Item);
                if(external)units=Math.Min(units,materials.Available(actor,row.Item));
                if(units==0)continue;
                if(!materials.TryReserve(actor,project.Plan.Id,row.Item,units,out var reservation)||!reservation.Holds(row.Item,units))
                {if(reservation.State!=StockReservationState.Closed)reservation.Release();ReleaseReservations(project);return false;}
                if(!((IHaulDestination)project.Site).TryReserve(row.Item,units,false))throw new InvalidOperationException("Siege material destination changed during claim.");
                project.Reserved.Add((row.Item,units,reservation));
            }
            return true;
        }
        public bool Advance(string actor,CellCoord position,BuilderQualifications qualifications,double seconds,out bool complete,out string reason,TraversalPolicy traversal=null)
        {
            complete=false;reason="No active siege assignment.";
            if(!double.IsFinite(seconds)||seconds<0)throw new ArgumentOutOfRangeException(nameof(seconds));
            if(!assigned.TryGetValue(actor,out var project)||position!=project.Plan.From)return false;
            traversal??=project.Plan.Traversal;
            if(traversal==null||!project.Plan.Action.TryGeometry(grid,navigation,traversal,project.Plan.From,project.Plan.To,space,out _))
            {reason="Siege work face or physical passage is no longer legal.";return false;}
            if(project.Plan.Action.Tool!=null&&!materials.HasTool(actor,project.Plan.Action.Tool)){Release(actor);reason="Required tool unavailable.";return false;}
            if(project.Plan.AcceptExternalSupplies&&!ReserveOwnMaterials(actor,project,true))
            {reason="The worker's replacement material reservation was rejected.";return false;}
            foreach(var row in project.Plan.Action.Materials)
            {
                int need=project.Site.RemainingNeed(row.Item);if(need==0)continue;
                foreach(var reservation in project.Reserved)
                {
                    if(reservation.item==row.Item&&reservation.units<=need&&reservation.claim.Holds(row.Item,reservation.units)&&
                        project.Site.TryDeliver(reservation.claim,row.Item,reservation.units))need-=reservation.units;
                }
                if(need>0&&!project.Plan.AcceptExternalSupplies){Release(actor);reason="Reserved siege material could not be delivered.";return false;}
            }
            ReleaseReservations(project);
            foreach(var row in project.Plan.Action.Materials)if(project.Site.RemainingNeed(row.Item)>0)
            {
                // The site retains delivered stock and labour ownership while a real carrier approaches.
                int unclaimed=project.Site.UnclaimedDelivery(row.Item);
                if(SuppliedUnits(actor,project.Plan.Faction,project.Plan.From,row.Item,true,unclaimed)<unclaimed)
                {reason="No reachable group member retains the remaining siege supplies.";return false;}
                reason=null;return true;
            }
            if(project.Site.WorkDone<project.Site.WorkRequired)
            {
                if(seconds<=0){reason=null;return true;}
                if(!project.Site.TryApplyLabour(qualifications??BuilderQualifications.None,seconds,out _)){reason="Construction labour unavailable.";return false;}
                if(project.Site.WorkDone<project.Site.WorkRequired||project.Plan.Action.UsesTerrainWork){reason=null;return true;}
            }
            if(project.Plan.Action.UsesTerrainWork)
            {
                if(!project.Plan.Action.AdvanceTerrain(project.Plan,actor,seconds,space,out complete)){reason="Excavation authority refused work.";return false;}
                if(!complete){reason=null;return true;}
            }
            if(!project.Plan.Action.TryComplete(project.Plan,space)){reason="Spatial construction commit refused.";return false;}
            complete=true;Release(actor);
            if(project.Plan.Action.OwnsTraversalLink||project.Plan.Action.Recovery!=null){project.Completed=true;project.Health=project.Plan.Action.OwnsTraversalLink?project.Plan.Action.HitPoints:0;}
            else projects.Remove(project.Plan.Id);
            if(!project.Site.TryRetireEmptyStorage())throw new InvalidOperationException("Completed siege site retained material.");
            reason=null;return true;
        }
        private static void ReleaseReservations(Project project)
        {
            foreach(var reservation in project.Reserved)
            {
                if(reservation.claim.State!=StockReservationState.Closed&&!reservation.claim.Release())throw new InvalidOperationException("Cannot release siege reservation.");
                ((IHaulDestination)project.Site).Release(reservation.item,reservation.units);
            }
            project.Reserved.Clear();
        }
        public void Release(string actor)
        {
            if(!assigned.Remove(actor,out var project))return;
            ReleaseReservations(project);project.Plan.Action.ReleaseWork(project.Plan,actor,space);project.Owner=null;revision++;
        }
        public bool TryReadDelivery(string actor,out SiegeDeliveryPlan plan)
        {
            plan=default;if(actor==null||!deliveries.TryGetValue(actor,out var delivery)||!delivery.Reservation.Holds(delivery.Item,delivery.Units))return false;
            plan=new SiegeDeliveryPlan(delivery.Project.Plan.Id,delivery.Item,delivery.Units,delivery.Project.Plan.From);return true;
        }
        public bool TryClaimDelivery(string actor,string group,CellCoord from,TraversalPolicy traversal,out SiegeDeliveryPlan plan)
        {
            plan=default;
            if(actor==null||group==null||traversal==null||assigned.ContainsKey(actor)||recovering.ContainsKey(actor)||
                materials is not IRaidSiegeSupplyDirectory directory||!directory.CanSupplyGroup(actor,group))return false;
            if(deliveries.TryGetValue(actor,out var current))
            {
                if(current.Project.Plan.Faction!=group||!current.Reservation.Holds(current.Item,current.Units))
                {ReleaseDelivery(actor);return false;}
                plan=new SiegeDeliveryPlan(current.Project.Plan.Id,current.Item,current.Units,current.Project.Plan.From);return true;
            }
            Project selected=null;string item=null;int units=0;long best=long.MaxValue;
            foreach(var project in projects.Values)
            {
                if(project.Completed||!project.Plan.AcceptExternalSupplies||project.Plan.Faction!=group)continue;
                foreach(var row in project.Plan.Action.Materials)
                {
                    int available=Math.Min(project.Site.UnclaimedDelivery(row.Item),materials.Available(actor,row.Item));
                    if(available<=0||!navigation.TryGetPathCost(from,project.Plan.From,traversal,out long cost)||cost>=best)continue;
                    selected=project;item=row.Item;units=available;best=cost;
                }
            }
            if(selected==null||!ReserveDelivery(actor,selected,item,units))return false;
            plan=new SiegeDeliveryPlan(selected.Plan.Id,item,units,selected.Plan.From);return true;
        }
        private bool ReserveDelivery(string actor,Project project,string item,int units)
        {
            if(actor==null||assigned.ContainsKey(actor)||deliveries.ContainsKey(actor)||recovering.ContainsKey(actor)||units<=0||project.Site.UnclaimedDelivery(item)<units||
                !materials.TryReserve(actor,project.Plan.Id,item,units,out var claim))return false;
            if(!claim.Holds(item,units)||!((IHaulDestination)project.Site).TryReserve(item,units,false))
            {if(claim.State!=StockReservationState.Closed&&!claim.Release())throw new InvalidOperationException("Cannot release rejected siege delivery.");return false;}
            deliveries.Add(actor,new Delivery{Actor=actor,Item=item,Units=units,Project=project,Reservation=claim});revision++;return true;
        }
        public bool TryDeliver(string actor,CellCoord position,out string reason)
        {
            reason="No deliverable siege reservation at this work face.";
            if(actor==null||!deliveries.TryGetValue(actor,out var delivery)||position!=delivery.Project.Plan.From||delivery.Project.Completed||
                !delivery.Project.Site.TryDeliver(delivery.Reservation,delivery.Item,delivery.Units))return false;
            ReleaseDelivery(actor);reason=null;return true;
        }
        public void ReleaseDelivery(string actor)
        {
            if(actor==null||!deliveries.Remove(actor,out var delivery))return;
            if(delivery.Reservation.State!=StockReservationState.Closed&&!delivery.Reservation.Release())throw new InvalidOperationException("Cannot release siege delivery.");
            ((IHaulDestination)delivery.Project.Site).Release(delivery.Item,delivery.Units);revision++;
        }
        public bool TryReadStructure(string id,out SiegeStructureView view)
        {
            view=default;
            if(id==null||!projects.TryGetValue(id,out var project)||!project.Completed||project.Health<=0)return false;
            foreach(var link in navigation.Links)if(link.Id==id&&link.From==project.Plan.From&&link.To==project.Plan.To)
            {
                var cell=new CellCoord(link.StairColumnAt((link.From.Y+link.To.Y)/2),(link.From.Y+link.To.Y)/2);
                view=new SiegeStructureView(id,link.From,link.To,cell,project.Health,project.Plan.Action.HitPoints);return true;
            }
            return false;
        }
        public void CollectStructuresAt(CellCoord cell,List<SiegeStructureView> output)
        {
            if(output==null)throw new ArgumentNullException(nameof(output));
            foreach(var project in projects.Values)if(project.Completed&&
                cell.Y>=Math.Min(project.Plan.From.Y,project.Plan.To.Y)&&cell.Y<=Math.Max(project.Plan.From.Y,project.Plan.To.Y)&&
                TryReadStructure(project.Plan.Id,out var value)&&cell.X==value.From.X)output.Add(value);
        }
        public bool TryDamageStructure(string id,double amount,out bool destroyed)
        {
            destroyed=false;
            if(!double.IsFinite(amount)||amount<=0)throw new ArgumentOutOfRangeException(nameof(amount));
            if(id==null||!projects.TryGetValue(id,out var project)||!project.Completed)return false;
            double health=Math.Max(0,project.Health-amount);
            if(health==0)
            {
                if(!space.TryRemoveLink(id))return false;
                if(project.RecoveryOwner!=null)ReleaseRecovery(project.RecoveryOwner);
                projects.Remove(id);destroyed=true;
            }
            project.Health=health;revision++;return true;
        }
        public SavedSiegeWork[] Capture()
        {
            var rows=new SavedSiegeWork[projects.Count];int i=0;
            foreach(var project in projects.Values)
            {
                var snapshot=project.Site.Delivered;var stock=new List<SiegeSavedMaterial>();
                var food=project.Site.CaptureFood();var foodItems=new HashSet<string>(StringComparer.Ordinal);foreach(var lot in food)foodItems.Add(lot.item);
                for(int j=0;j<snapshot.StackCount;j++){var row=snapshot.GetStack(j);if(!foodItems.Contains(row.Item))stock.Add(new SiegeSavedMaterial{item=row.Item,units=row.Count});}
                var plan=project.Plan;
                var pending=new List<SiegeSavedDelivery>();
                foreach(var delivery in deliveries.Values)if(delivery.Project==project)
                    pending.Add(new SiegeSavedDelivery{actor=delivery.Actor,item=delivery.Item,units=delivery.Units});
                rows[i++]=new SavedSiegeWork{action=plan.Action.Id,faction=plan.Faction,owner=project.Owner,fromX=plan.From.X,fromY=plan.From.Y,toX=plan.To.X,toY=plan.To.Y,length=plan.Length,
                    work=project.Site.WorkDone,stock=stock.ToArray(),food=food,completed=project.Completed,health=project.Health,
                    acceptExternalSupplies=plan.AcceptExternalSupplies,deliveries=pending.ToArray(),recoveryOwner=project.RecoveryOwner,recoveryWork=project.RecoveryWork,recoveryX=project.RecoveryFace.X,recoveryY=project.RecoveryFace.Y};
            }
            return rows;
        }
        public void Restore(SavedSiegeWork[] rows,Func<string,TraversalPolicy> traversal)
        {
            if(rows==null||traversal==null||projects.Count!=0||assigned.Count!=0)throw new ArgumentException("Invalid siege restoration context.");
            foreach(var row in rows)
            {
                if(row==null||row.stock==null||row.food==null||row.faction==null||!actions.TryGetValue(row.action,out var action))throw new ArgumentException("Invalid saved siege work.");
                var from=new CellCoord(row.fromX,row.fromY);var to=new CellCoord(row.toX,row.toY);
                if(!grid.Contains(from)||!grid.Contains(to)||row.length<=0||row.length>action.MaximumLength)throw new ArgumentException("Invalid siege work geometry.");
                bool candidate=false;for(int i=0;i<action.CandidateCount;i++)if(action.Candidate(from,i)==to){candidate=true;break;}
                int expectedLength=action.OwnsTraversalLink?Math.Abs(from.Y-to.Y):action.UsesTerrainWork?1:Math.Abs(from.X-to.X)-1;
                if((!action.UsesTerrainWork&&!candidate)||expectedLength!=row.length)throw new ArgumentException("Saved siege shape differs from its action.");
                // JsonUtility represents an absent optional string as an empty string.
                // Completed or unclaimed sites have no construction worker to restore.
                string owner=string.IsNullOrEmpty(row.owner)?null:row.owner;
                var restoredTraversal=owner==null?null:traversal(owner);
                var plan=new SiegeWorkPlan(row.faction,action,from,to,row.length,0,null,restoredTraversal,row.acceptExternalSupplies);var blueprint=new Blueprint(plan);
                var contents=new InventoryStack[row.stock.Length];for(int i=0;i<contents.Length;i++){var value=row.stock[i];if(value==null)throw new ArgumentException("Missing siege material.");contents[i]=new InventoryStack(value.item,value.units);}
                var project=new Project{Plan=plan,Completed=row.completed,Health=row.health};
                if(row.completed)
                {
                    if(row.work!=blueprint.Construction.Seconds||(!action.OwnsTraversalLink&&action.Recovery==null)||owner!=null||!double.IsFinite(row.health)||
                        (action.OwnsTraversalLink?row.health<=0||row.health>action.HitPoints:row.health!=0)||row.stock.Length!=0||row.food.Length!=0)
                        throw new ArgumentException("Invalid completed siege structure.");
                    if(!action.IsStructureCurrent(plan,grid,navigation))throw new ArgumentException("Saved siege provenance has no matching physical structure.");
                }
                else if(row.health!=0)throw new ArgumentException("Unfinished siege structure cannot own health.");
                if(!double.IsFinite(row.recoveryWork)||row.recoveryWork<0||row.recoveryWork>0&&(!row.completed||action.Recovery==null||row.recoveryWork>=action.Recovery.SecondsPerCell*row.length))
                    throw new ArgumentException("Invalid saved recovery progress.");
                project.RecoveryWork=row.recoveryWork;
                if(!string.IsNullOrEmpty(row.recoveryOwner))
                {
                    var face=new CellCoord(row.recoveryX,row.recoveryY);var recoveryTraversal=traversal(row.recoveryOwner);
                    if(!row.completed||action.Recovery==null||canRecover==null||!canRecover(row.recoveryOwner,plan)||recoveryTraversal==null||
                        face!=from&&face!=to||assigned.ContainsKey(row.recoveryOwner)||deliveries.ContainsKey(row.recoveryOwner)||recovering.ContainsKey(row.recoveryOwner))
                        throw new ArgumentException("Invalid saved recovery worker.");
                    project.RecoveryOwner=row.recoveryOwner;project.RecoveryFace=face;project.RecoveryTraversal=recoveryTraversal;
                    recovering.Add(row.recoveryOwner,project);
                }
                project.Site=ConstructionSite<Blueprint>.FromSaved(plan.Id,from,blueprint,0,row.work,false,contents,row.food,
                    stock=>bindStorage?.Invoke(stock,()=>from,row.food),workArea:((WorkArea)from).AtStandingCell(from));
                foreach(var other in projects.Values)
                {
                    bool sameDeck=false;
                    foreach(var edge in action.StructureBoundaries(plan))foreach(var occupied in other.Plan.Action.StructureBoundaries(other.Plan))if(edge.Edge.Equals(occupied.Edge))sameDeck=true;
                    if(sameDeck||(!project.Completed||action.OwnsTraversalLink)&&(!other.Completed||other.Plan.Action.OwnsTraversalLink)&&Overlaps(other.Plan,plan))
                        throw new ArgumentException("Overlapping siege work location.");
                }
                if(!projects.TryAdd(plan.Id,project))throw new ArgumentException("Duplicate siege work location.");
                if(row.deliveries==null)throw new ArgumentException("Missing siege delivery records.");
                foreach(var delivery in row.deliveries)
                {
                    if(row.completed||!row.acceptExternalSupplies||delivery==null||delivery.actor==owner||traversal(delivery.actor)==null||
                        materials is not IRaidSiegeSupplyDirectory directory)throw new ArgumentException("Invalid saved siege carrier.");
                    if(!directory.CanSupplyGroup(delivery.actor,row.faction)||!ReserveDelivery(delivery.actor,project,delivery.item,delivery.units))
                        throw new ArgumentException("Saved siege delivery cannot reserve its carrier's real stock.");
                }
                if(owner==null&&!row.completed&&!action.TryAcquireWork(plan,null,space))throw new ArgumentException("Cannot restore reserved siege worksite.");
                if(owner!=null)
                {
                    var policy=traversal(owner);
                    if(policy==null||!Claim(owner,plan,true,out _))
                        throw new ArgumentException("Invalid saved siege owner or material reservation.");
                }
            }
        }
    }
}
