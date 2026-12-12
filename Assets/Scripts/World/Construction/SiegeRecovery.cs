using System;
using System.Collections.Generic;
using DungeonStory.World.Industry;
using DungeonStory.World.Inventory;
using DungeonStory.World.Navigation;
using DungeonStory.World.Spatial;
namespace DungeonStory.World.Construction
{
    public sealed partial class SiegeWorks
    {
        private IGroundProduction recoveryOutputs;
        private Func<string,SiegeWorkPlan,bool> canRecover;
        private readonly Dictionary<string,Project> recovering=new(StringComparer.Ordinal);
        private Project removingForRecovery;
        public void ConfigureRecovery(GroundResourceField ground,Func<string,SiegeWorkPlan,bool> authorize)=>
            ConfigureRecovery(ground?.Production??throw new ArgumentNullException(nameof(ground)),authorize);
        public void ConfigureRecovery(IGroundProduction outputs,Func<string,SiegeWorkPlan,bool> authorize)
        {
            if(recoveryOutputs!=null||outputs==null||authorize==null)throw new ArgumentException("Recovery needs one actual output owner and explicit actor permission.");
            recoveryOutputs=outputs;canRecover=authorize;
        }
        private bool Recoverable(string actor,Project project,out string reason)
        {
            reason="No recoverable temporary structure or authorized worker.";
            if(recoveryOutputs==null||canRecover==null||project==null||!project.Completed||project.Plan.Action.Recovery==null||!canRecover(actor,project.Plan))return false;
            if(!project.Plan.Action.IsStructureCurrent(project.Plan,grid,navigation)){reason="The original siege structure has been removed or replaced.";return false;}
            if(project.Plan.Action.Tool!=null&&!materials.HasTool(actor,project.Plan.Action.Tool)){reason="The required recovery tool is unavailable.";return false;}
            reason=null;return true;
        }
        private static SiegeRecoveryPlan RecoveryView(Project project)=>new(project.Plan.Id,project.RecoveryFace,
            project.Plan.Action.Recovery.SecondsPerCell*project.Plan.Length,project.RecoveryWork);
        public bool TryFindRecoveryStructure(CellCoord cell,out string id)
        {
            id=null;
            foreach(var project in projects.Values)if(project.Completed&&project.Plan.Action.Recovery!=null)
                foreach(var edge in project.Plan.Action.StructureBoundaries(project.Plan))if(edge.Edge.X==cell.X&&edge.Edge.Y==cell.Y){id=project.Plan.Id;return true;}
            return false;
        }
        public bool TryPlanRecovery(string actor,string structure,CellCoord from,TraversalPolicy traversal,out SiegeRecoveryPlan plan,out string reason)
        {
            plan=default;reason="No recovery target or traversal capability.";
            if(actor==null||structure==null||traversal==null||!projects.TryGetValue(structure,out var project)||!Recoverable(actor,project,out reason))return false;
            if(project.RecoveryOwner!=null&&project.RecoveryOwner!=actor){reason="Another worker owns this recovery.";return false;}
            long best=long.MaxValue;CellCoord face=default;bool found=false;
            foreach(var candidate in new[]{project.Plan.From,project.Plan.To})
                if((project.RecoveryOwner==null||candidate==project.RecoveryFace)&&navigation.CanOccupy(candidate,traversal)&&
                    navigation.TryGetPathCost(from,candidate,traversal,out long cost)&&cost<best){found=true;best=cost;face=candidate;}
            if(!found){reason="No reachable supported recovery work face.";return false;}
            if(!project.Plan.Action.CanRemoveStructure(project.Plan,space)){reason="Removing this structure would invalidate occupied construction support.";return false;}
            plan=new SiegeRecoveryPlan(structure,face,project.Plan.Action.Recovery.SecondsPerCell*project.Plan.Length,project.RecoveryWork);reason=null;return true;
        }
        public bool TryClaimRecovery(string actor,string structure,CellCoord from,TraversalPolicy traversal,out SiegeRecoveryPlan plan,out string reason)
        {
            if(!TryPlanRecovery(actor,structure,from,traversal,out plan,out reason))return false;
            if(assigned.ContainsKey(actor)||deliveries.ContainsKey(actor)||recovering.TryGetValue(actor,out var prior)&&prior.Plan.Id!=structure)
            {reason="The actor already owns another siege task.";return false;}
            var project=projects[structure];project.RecoveryOwner=actor;project.RecoveryFace=plan.WorkFace;project.RecoveryTraversal=traversal;
            recovering[actor]=project;revision++;return true;
        }
        public bool TryReadRecovery(string actor,out SiegeRecoveryPlan plan)
        {plan=default;if(actor==null||!recovering.TryGetValue(actor,out var project))return false;plan=RecoveryView(project);return true;}
        public void ReleaseRecovery(string actor)
        {
            if(actor==null||!recovering.Remove(actor,out var project))return;
            project.RecoveryOwner=null;project.RecoveryTraversal=null;revision++;
        }
        public void ReconcileRecovery()
        {
            if(recovering.Count==0)return;
            var removed=new List<string>();foreach(var pair in recovering)if(canRecover==null||!canRecover(pair.Key,pair.Value.Plan))removed.Add(pair.Key);
            foreach(var actor in removed)ReleaseRecovery(actor);
        }
        public bool AdvanceRecovery(string actor,CellCoord position,double seconds,out bool complete,out string reason,TraversalPolicy traversal=null)
        {
            complete=false;reason="No active recovery at the actual work face.";
            if(!double.IsFinite(seconds)||seconds<0)throw new ArgumentOutOfRangeException(nameof(seconds));
            if(actor==null||!recovering.TryGetValue(actor,out var project)||position!=project.RecoveryFace||!Recoverable(actor,project,out reason))return false;
            traversal??=project.RecoveryTraversal;
            if(traversal==null||!navigation.CanOccupy(position,traversal)||!project.Plan.Action.CanRemoveStructure(project.Plan,space))
            {reason="Recovery support or removal permission changed.";return false;}
            double required=project.Plan.Action.Recovery.SecondsPerCell*project.Plan.Length;
            double progress=Math.Min(required,project.RecoveryWork+seconds);
            if(progress<required){project.RecoveryWork=progress;revision++;reason=null;return true;}
            var outputs=StockLoad.FromRequirements(project.Plan.Action.Recovery.Materials,row=>(row.Item,checked(row.UnitsPerCell*project.Plan.Length)));
            if(!recoveryOutputs.TryReserve("siege-recovery:"+project.Plan.Id,position,outputs,out var claim))
            {reason="Recovery outputs cannot be reserved at this work face.";return false;}
            bool removed=false;
            removingForRecovery=project;
            try
            {
                if(!project.Plan.Action.TryRemoveStructure(project.Plan,space)){reason="The physical structure removal was refused.";return false;}
                removed=true;
                if(!claim.Consume())throw new InvalidOperationException("Reserved recovery output became invalid after structural removal.");
                ReleaseRecovery(actor);projects.Remove(project.Plan.Id);revision++;complete=true;reason=null;return true;
            }
            finally
            {
                removingForRecovery=null;
                if(!removed&&claim.State!=StockReservationState.Closed&&!claim.Release())throw new InvalidOperationException("Cannot release rejected recovery output reservation.");
            }
        }
        public void ObserveRemovedLink(string id)
        {
            if(id==null||!projects.TryGetValue(id,out var project)||!project.Completed||project==removingForRecovery)return;
            if(project.RecoveryOwner!=null)ReleaseRecovery(project.RecoveryOwner);
            projects.Remove(id);revision++;
        }
        // Construction provenance ends when any original deck segment changes. A later same-profile floor is not the old structure.
        public void ObserveBoundaryChanges(IReadOnlyList<BoundaryDelta> changes)
        {
            if(changes==null)throw new ArgumentNullException(nameof(changes));
            if(changes.Count==0||projects.Count==0)return;
            var removed=new List<string>();
            foreach(var project in projects.Values)
            {
                if(!project.Completed||project==removingForRecovery)continue;
                foreach(var edge in project.Plan.Action.StructureBoundaries(project.Plan))
                    foreach(var change in changes)if(change.Edge.Equals(edge.Edge)&&!change.After.Equals(edge.Value)){removed.Add(project.Plan.Id);goto Next;}
                Next:;
            }
            foreach(var id in removed)
            {
                if(!projects.TryGetValue(id,out var project))continue;
                if(project.RecoveryOwner!=null)ReleaseRecovery(project.RecoveryOwner);
                projects.Remove(id);revision++;
            }
        }
    }
}
