using System;
using System.Collections.Generic;
using System.Globalization;
using DungeonStory.World.Combat;
using DungeonStory.World.Construction;
using DungeonStory.World.Industry;
using DungeonStory.World.Inventory;
using DungeonStory.World.Navigation;
using DungeonStory.World.Spatial;
namespace DungeonStory.World.Runtime
{
    public sealed partial class GridWorld
    {
        private SiegeWorks siegeWorks;
        private SiegeActionDefinition[] siegeDefinitions=Array.Empty<SiegeActionDefinition>();
        private void ConfigureSiegeWorks(InvaderDefinition[] invaders)
        {
            var definitions=new List<SiegeActionDefinition>();
            foreach(var invader in invaders)if(invader.Siege!=null)foreach(var action in invader.Siege.Actions)definitions.Add(action);
            ConfigureSiegeDefinitions(definitions.ToArray());
        }
        private void ConfigureSiegeDefinitions(SiegeActionDefinition[] definitions)
        {
            if(siegeWorks!=null)throw new InvalidOperationException("Siege works are already configured.");
            siegeDefinitions=(SiegeActionDefinition[])definitions.Clone();
            if(definitions.Length==0)return;
            siegeWorks=new SiegeWorks(Grid,Navigation,new WorldSiegeSpace(this),new WorldSiegeMaterials(this),definitions,
                (stock,position,food)=>preservation.BindMoving(stock,()=>position(),food));
            siegeWorks.ConfigureRecovery(Construction.Ground,(actor,plan)=>
                TryReadRecoveryActor(actor,out _,out _,out _)&&Array.Exists(siegeDefinitions,definition=>definition.Matches(plan.Action)));
            Changed+=change=>siegeWorks.ObserveBoundaryChanges(change.Boundaries);
            Defense.ConnectSiegeWorks(siegeWorks);
        }
        internal void ValidateSiegeDefinitions()
        {
            // A deck is the same registered construction definition as an ordinary floor.
            foreach(var action in siegeDefinitions)if(action is SiegeDeckDefinition deck)
            {
                bool registered=false;
                foreach(var boundary in Construction.BoundaryDefinitions)if(boundary.Profile.Equals(deck.Profile)&&boundary.HitPoints==deck.HitPoints){registered=true;break;}
                if(!registered)throw new ArgumentException("A siege deck must use a registered boundary definition: "+deck.Profile.Id);
            }
            foreach(var action in siegeDefinitions)if(action is SiegeExcavationDefinition excavation)
            {
                bool registered=false;
                foreach(var source in Construction.Ground.HarvestDefinitions)if(source.Id==excavation.Source&&source.ExcavatesTerrain){registered=true;break;}
                if(!registered)throw new ArgumentException("Siege excavation requires a registered terrain source: "+excavation.Source);
            }
        }
        private void CopySiegeDefinitionsTo(GridWorld candidate)
        {candidate.ConfigureSiegeDefinitions(siegeDefinitions);candidate.ValidateSiegeDefinitions();}
        private SavedSiegeWork[] CaptureSiegeWorks()
        {
            ReconcileSiegeWorks();
            return siegeWorks?.Capture()??Array.Empty<SavedSiegeWork>();
        }
        private void RestoreSiegeWorks(SavedSiegeWork[] rows)
        {
            if(rows==null)throw new ArgumentException("Missing siege work records.");
            if(siegeWorks==null)
            {if(rows.Length!=0)throw new ArgumentException("Saved siege work has no configured definitions.");return;}
            siegeWorks.Restore(rows,actor=>Defense.TryReadSiegeTraversal(actor,out var traversal)||Construction.Workforce.TryReadTraversalPolicy(actor,out traversal)?traversal:null);
        }
        private void ReconcileSiegeWorks(){Defense.ReconcileSiegeAssignments();siegeWorks?.ReconcileRecovery();}
        internal void ObserveRemovedSiegeLink(string id)=>siegeWorks?.ObserveRemovedLink(id);
        private bool TryReadRecoveryActor(string actor,out CellCoord cell,out TraversalPolicy traversal,out string reason)
        {
            cell=default;traversal=null;reason="A conscious local resident with an independent physical body is required.";
            if(actor==null||!Residents.TryRead(actor,out _)||!actors.TryFind(actor,out var person)||person.IsDowned||person.OnExpedition||person.IsVisiting||person.CapturedAway||
                !Construction.Workforce.TryReadWorker(actor,out var worker)||worker.IsCarried||worker.Paused||actors.Bodies.AreCombatActionsBlocked(actor)||
                Construction.Workforce.TryReadMotion(actor,out var motion)&&motion.Active||!Construction.Workforce.TryReadTraversalPolicy(actor,out traversal))return false;
            cell=worker.Cell;reason=null;return true;
        }
        public bool TryPlanSiegeRecovery(string actor,string target,out SiegeRecoveryPlan plan,out string reason)
        {
            plan=default;reason="Siege recovery is not configured.";
            if(siegeWorks==null||!TryReadRecoveryActor(actor,out var cell,out var traversal,out reason))return false;
            if(siegeWorks.TryPlanRecovery(actor,target,cell,traversal,out plan,out reason))return true;
            if(TryReadSiegeStructure(target,out var structure)&&siegeWorks.TryFindRecoveryStructure(structure.Cell,out var id))
                return siegeWorks.TryPlanRecovery(actor,id,cell,traversal,out plan,out reason);
            return false;
        }
        public bool TryClaimSiegeRecovery(string actor,string target,out string reason)
        {
            if(!TryPlanSiegeRecovery(actor,target,out var plan,out reason)||!TryReadRecoveryActor(actor,out var cell,out var traversal,out reason))return false;
            return siegeWorks.TryClaimRecovery(actor,plan.Structure,cell,traversal,out _,out reason);
        }
        public bool TryReadSiegeRecovery(string actor,out SiegeRecoveryPlan plan)
        {plan=default;return siegeWorks?.TryReadRecovery(actor,out plan)==true;}
        public bool AdvanceSiegeRecovery(string actor,double seconds,out bool complete,out string reason)
        {
            if(!double.IsFinite(seconds)||seconds<0)throw new ArgumentOutOfRangeException(nameof(seconds));
            complete=false;reason="No active siege recovery.";
            if(siegeWorks==null||!TryReadRecoveryActor(actor,out var cell,out var traversal,out reason))return false;
            if(Construction.Workforce.TryReadWorker(actor,out var worker)&&worker.NextCell.HasValue&&worker.TravelFraction>0){reason=null;return true;}
            return siegeWorks.AdvanceRecovery(actor,cell,seconds,out complete,out reason,traversal);
        }
        public void ReleaseSiegeRecovery(string actor)=>siegeWorks?.ReleaseRecovery(actor);


        private readonly List<SiegeStructureView> siegeTargets=new();
        private static string SiegeBoundaryKey(BoundaryCoord edge)=>FormattableString.Invariant($"siege-boundary/{(int)edge.Axis}/{edge.X}/{edge.Y}");
        public bool TryReadSiegeStructure(string id,out SiegeStructureView view)
        {
            view=default;if(siegeWorks?.TryReadStructure(id,out view)==true)return true;
            var parts=id?.Split('/');
            if(parts?.Length!=4||parts[0]!="siege-boundary"||!int.TryParse(parts[1],NumberStyles.Integer,CultureInfo.InvariantCulture,out int axis)||axis!=1||
                !int.TryParse(parts[2],NumberStyles.Integer,CultureInfo.InvariantCulture,out int x)||!int.TryParse(parts[3],NumberStyles.Integer,CultureInfo.InvariantCulture,out int y))return false;
            var edge=new BoundaryCoord(x,y,BoundaryAxis.Horizontal);
            if(!Grid.ContainsBoundary(edge)||!Construction.TryReadBoundaryIntegrity(edge,out var health)||health.Health<=0)return false;
            bool deck=false;foreach(var action in siegeDefinitions)if(action is SiegeDeckDefinition definition&&definition.Profile.Id==health.DefinitionId){deck=true;break;}
            if(!deck)return false;
            var cell=new CellCoord(x,y);view=new SiegeStructureView(id,cell,cell,cell,health.Health,health.MaximumHealth);return true;
        }
        private void CollectSiegeStructuresAt(CellCoord cell,List<SiegeStructureView> output)
        {
            output.Clear();siegeWorks?.CollectStructuresAt(cell,output);
            if(TryReadSiegeStructure(SiegeBoundaryKey(new BoundaryCoord(cell.X,cell.Y,BoundaryAxis.Horizontal)),out var boundary))output.Add(boundary);
        }
        internal CombatantStats? ReadSiegeCombatant(string id)=>TryReadSiegeStructure(id,out var value)?
            new CombatantStats(false,health:value.Health/value.MaximumHealth,walking:0,construct:true,canAct:false,hasBody:false):(CombatantStats?)null;
        internal bool DamageSiegeCombatant(string id,uint seed,WeaponDamage damage)
        {
            if(!TryReadSiegeStructure(id,out var value))return false;
            if(damage.Amount==0)return true;
            if(id.StartsWith("siege-boundary/",StringComparison.Ordinal))return Construction.TryDamageBoundary(new BoundaryCoord(value.Cell.X,value.Cell.Y,BoundaryAxis.Horizontal),damage.Amount,out _,out _);
            return siegeWorks.TryDamageStructure(id,damage.Amount,out _);
        }

        private sealed class WorldSiegeMaterials : IRaidSiegeMaterials,IRaidSiegeSupplyDirectory
        {
            private readonly GridWorld world;
            private readonly List<ItemInstanceView> tools=new();
            private long revision,itemsRevision=-1,equipmentRevision=-1;
            internal WorldSiegeMaterials(GridWorld world)=>this.world=world;
            public bool CanSupplyGroup(string actor,string group)=>world.Defense.CanSupplySiegeGroup(actor,group);
            public void CollectSuppliers(string group,string worker,CellCoord workFace,List<string> output)=>world.Defense.CollectSiegeSuppliers(group,worker,workFace,output);
            public long Revision
            {
                get
                {
                    long items=world.individualItems.Revision,equipment=world.equipment.Query.Revision;
                    if(items!=itemsRevision||equipment!=equipmentRevision){itemsRevision=items;equipmentRevision=equipment;revision++;}
                    return revision;
                }
            }
            public long ReadRevision(string actor)=>world.individualItems.ReadContentsRevision(IndividualContainerKey.Character(actor));
            public int Available(string actor,string item)=>world.individualItems.AvailableContents(IndividualContainerKey.Character(actor),item);
            public bool TryReserve(string actor,string owner,string item,int units,out StockReservation reservation)
            {
                reservation=default;
                if(units<=0||Available(actor,item)<units)return false;
                if(!world.individualItems.TryReserveContents(IndividualContainerKey.Character(actor),owner,item,units,out reservation,out int held))return false;
                if(held==units)return true;
                if(reservation.State!=StockReservationState.Closed&&!reservation.Release())throw new InvalidOperationException("Cannot release a short siege material reservation.");
                reservation=default;return false;
            }
            public bool HasTool(string actor,string item)
            {
                if(Available(actor,item)>0)return true;
                foreach(var worn in world.equipment.Query.ReadLoadout(actor))if(worn.Definition.Item==item&&worn.Usable)return true;
                tools.Clear();world.individualItems.Query.Collect(IndividualContainerKey.Character(actor),tools);
                foreach(var tool in tools)if(tool.Item==item&&tool.Condition>0&&!tool.Spoiled&&!tool.Reserved)return true;
                return false;
            }
        }
        private sealed class WorldSiegeSpace : ISiegeConstructionSpace
        {
            private readonly GridWorld world;
            internal WorldSiegeSpace(GridWorld world)=>this.world=world;
            public bool CanBuildDeck(IReadOnlyList<BoundaryEdit> edits)=>world.Grid.CanChangeBoundaries(edits,out _);
            public bool TryBuildDeck(IReadOnlyList<BoundaryEdit> edits)=>world.TryChangeBoundaries(edits,out _,out _);
            public bool TryInstallLink(TraversalLink link)=>world.TryAddTraversalLink(link,out _);
            public bool TryRemoveLink(string id)=>world.TryRemoveTraversalLink(id,out _);
            public bool TryReadExcavationWork(CellCoord cell,string source,out double seconds)=>world.Construction.Ground.TryReadSiegeExcavationWork(cell,source,out seconds);
            public bool CanExcavate(CellCoord cell,string source,CellCoord from,TraversalPolicy policy)=>world.Construction.Ground.CanSiegeExcavate(cell,source,from,policy);
            public bool TryClaimExcavation(CellCoord cell,string source,string worksite,string actor)=>world.Construction.Ground.TryClaimSiegeExcavation(cell,source,worksite,actor);
            public bool TryWorkExcavation(CellCoord cell,string source,string worksite,string actor,double seconds,out bool complete)=>world.Construction.Ground.WorkSiegeExcavation(cell,source,worksite,actor,seconds,out complete);
            public void ReleaseExcavation(CellCoord cell,string source,string worksite,string actor)=>world.Construction.Ground.ReleaseSiegeExcavation(cell,source,worksite,actor);
        }
    }
}
