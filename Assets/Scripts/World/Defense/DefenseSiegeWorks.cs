using System;
using System.Collections.Generic;
using DungeonStory.World.Spatial;
using DungeonStory.World.Navigation;
namespace DungeonStory.World.Industry
{
    public sealed partial class DefenseSystem
    {
        private IRaidSiegeWorks siegeWorks;
        private readonly Dictionary<string,SiegeWorkPlan> siegeAssignments=new(StringComparer.Ordinal);
        private readonly Dictionary<string,string> siegeDeliverySites=new(StringComparer.Ordinal);
        private readonly List<string> siegeReleaseBuffer=new();
        private readonly Dictionary<string,(long grid,long navigation,long supplies,long boundaries,CellCoord cell,string target,RaidActivity activity,double rate)> failedSiegePlans=new(StringComparer.Ordinal);
        private readonly Dictionary<string,(long grid,long navigation,long supplies,long boundaries,string target,RaidActivity activity)> siegeRouteChoices=new(StringComparer.Ordinal);
        public void ConnectSiegeWorks(IRaidSiegeWorks works)
        {
            if(works==null||siegeWorks!=null||incoming.Count!=0)throw new InvalidOperationException("Bind siege works before admitting raiders.");
            siegeWorks=works;
        }
        public bool TryReadSiegeTraversal(string actor,out TraversalPolicy policy)
        {
            policy=null;int i=CombatIndex(actor);
            if(i<0||!incoming[i].Active||characters.IsDowned(actor)||incoming[i].Motion.Active)return false;
            policy=InvaderPolicy(incoming[i]);return true;
        }
        public void ReconcileSiegeAssignments()
        {
            bool Live(string actor)
            {int i=CombatIndex(actor);return i>=0&&incoming[i].Active&&!characters.IsDowned(actor)&&!incoming[i].Motion.Active;}
            bool Available(string actor)=>Live(actor)&&incoming[CombatIndex(actor)].Objective?.IsScout!=true&&incoming[CombatIndex(actor)].Aggressor==null;
            siegeWorks?.Reconcile(Available);
            siegeReleaseBuffer.Clear();
            foreach(var pair in siegeAssignments)
            {
                int index=CombatIndex(pair.Key);
                if(index<0||!incoming[index].Active||characters.IsDowned(pair.Key)||incoming[index].Motion.Active||incoming[index].Aggressor!=null)
                    siegeReleaseBuffer.Add(pair.Key);
            }
            foreach(var actor in siegeReleaseBuffer)ReleaseSiegeWork(actor);
            siegeReleaseBuffer.Clear();foreach(var actor in failedSiegePlans.Keys)if(!Live(actor))siegeReleaseBuffer.Add(actor);
            foreach(var actor in siegeReleaseBuffer)failedSiegePlans.Remove(actor);
            siegeReleaseBuffer.Clear();foreach(var actor in siegeRouteChoices.Keys)if(!Available(actor))siegeReleaseBuffer.Add(actor);
            foreach(var actor in siegeReleaseBuffer)siegeRouteChoices.Remove(actor);
            siegeReleaseBuffer.Clear();foreach(var actor in siegeDeliverySites.Keys)if(!Available(actor))siegeReleaseBuffer.Add(actor);
            foreach(var actor in siegeReleaseBuffer){siegeDeliverySites.Remove(actor);(siegeWorks as IRaidSiegeDeliveries)?.ReleaseDelivery(actor);}
        }
        internal void ReleaseSiegeWork(string actor)
        {
            siegeAssignments.Remove(actor);siegeWorks?.Release(actor);
            siegeDeliverySites.Remove(actor);
            (siegeWorks as IRaidSiegeDeliveries)?.ReleaseDelivery(actor);
        }
        public bool CanSupplySiegeGroup(string actor,string group)
        {
            int index=CombatIndex(actor);if(index<0)return false;var value=incoming[index];
            return value.Active&&value.ArrivalOffset==0&&value.Activity!=RaidActivity.Retreating&&value.Kind.Siege?.SupplyOtherSites==true&&
                value.Aggressor==null&&!characters.IsDowned(actor)&&!value.Motion.Active&&SiegeWorkGroup(value)==group;
        }
        public bool TryReadSiegeDelivery(string actor,out SiegeDeliveryPlan plan)
        {plan=default;return siegeWorks is IRaidSiegeDeliveries delivery&&delivery.TryReadDelivery(actor,out plan);}
        public void CollectSiegeSuppliers(string group,string worker,CellCoord workFace,List<string> output)
        {
            if(output==null)throw new ArgumentNullException(nameof(output));
            foreach(var value in incoming)if(value.CharacterId!=worker&&CanSupplySiegeGroup(value.CharacterId,group)&&
                siegeWorks?.TryReadAssignment(value.CharacterId,out _)!=true&&navigation.TryGetPathCost(value.Cell,workFace,InvaderPolicy(value),out _))
                output.Add(value.CharacterId);
        }
        private bool TryAdvanceSiegeDelivery(int index,double seconds)
        {
            var actor=incoming[index];
            if(siegeWorks is not IRaidSiegeDeliveries delivery||actor.Kind.Siege?.SupplyOtherSites!=true||
                !CanSupplySiegeGroup(actor.CharacterId,SiegeWorkGroup(actor))||siegeAssignments.ContainsKey(actor.CharacterId))return false;
            if(!delivery.TryClaimDelivery(actor.CharacterId,SiegeWorkGroup(actor),actor.Cell,InvaderPolicy(actor),out var plan))
            {siegeDeliverySites.Remove(actor.CharacterId);return false;}
            if(!siegeDeliverySites.TryGetValue(actor.CharacterId,out var site)||site!=plan.Site)
            {
                siegeDeliverySites[actor.CharacterId]=plan.Site;InvalidateRoute(actor);
                actor.BlockedGrid=actor.BlockedLinks=-1;
            }
            EndWork(actor);failedSiegePlans.Remove(actor.CharacterId);siegeRouteChoices.Remove(actor.CharacterId);
            if(actor.Cell!=plan.WorkFace||TraversalInProgress(actor))
            {
                Move(index,seconds,plan.WorkFace);
                if(actor.BlockedGrid>=0){delivery.ReleaseDelivery(actor.CharacterId);siegeDeliverySites.Remove(actor.CharacterId);InvalidateRoute(actor);return false;}
                return true;
            }
            if(!delivery.TryDeliver(actor.CharacterId,actor.Cell,out var reason))
            {delivery.ReleaseDelivery(actor.CharacterId);actor.SiegeFailure=reason;}
            siegeDeliverySites.Remove(actor.CharacterId);InvalidateRoute(actor,preserveStep:false);actor.BlockedGrid=actor.BlockedLinks=-1;return true;
        }
        // Planned raiders share a real departure group, not every hostile actor in the world.
        // Directly admitted standalone actors have no source/formation contract and own their own sites.
        private static string SiegeWorkGroup(Invader actor)=>actor.PlanId>0?
            "raid-plan:"+actor.PlanId.ToString(System.Globalization.CultureInfo.InvariantCulture):"raid-actor:"+actor.CharacterId;
        public string ReadSiegeFailure(string actor)
        {int i=CombatIndex(actor);return i<0?null:incoming[i].SiegeFailure;}
        private (long,long,long,long,CellCoord,string,RaidActivity,double) SiegeAttempt(Invader actor)=>
            (grid.Revision,navigation.GetTraversalRevision(InvaderPolicy(actor)),siegeWorks.ReadRevision(actor.CharacterId),boundaries?.Revision??-1,
                actor.Cell,actor.TargetId,actor.Activity,actor.Kind.Speed*characters.Walking(actor.CharacterId));
        private bool ApplySiegeFailure(Invader actor,double seconds)
        {
            // A failed escape keeps the existing blocked-retreat state until its topology changes.
            if(actor.Activity==RaidActivity.Retreating)return false;
            foreach(var action in actor.Kind.Siege.FailureActions)
            {
                if(action==SiegeFailureAction.AttackKnownTargetAtRange)
                {
                    if(actor.Aggressor!=null&&PersonalCombat?.AdvanceKnownRangedTarget(actor.CharacterId,actor.Aggressor,seconds)==true)return true;
                    continue;
                }
                if(action==SiegeFailureAction.Retreat){PersonalCombat?.Stop(actor.CharacterId);Retreat(actor);return true;}
                EndWork(actor);
                if(TraversalInProgress(actor)&&navigation.IsStepCurrent(actor.Path.Steps[actor.Step],InvaderPolicy(actor)))
                    Move(CombatIndex(actor.CharacterId),seconds,actor.Path.Steps[actor.Step].To);
                return true;
            }
            throw new InvalidOperationException("Siege failure policy has no terminal action.");
        }
        private bool TryHandleCachedSiegeFailure(int index,double seconds)
        {
            var actor=incoming[index];
            return siegeWorks!=null&&actor.Kind.Siege!=null&&failedSiegePlans.TryGetValue(actor.CharacterId,out var failed)&&
                failed.Equals(SiegeAttempt(actor))&&ApplySiegeFailure(actor,seconds);
        }
        private bool FailSiege(Invader actor,string reason,double seconds)
        {
            actor.SiegeFailure=reason??"No legal supplied siege approach.";
            failedSiegePlans[actor.CharacterId]=SiegeAttempt(actor);
            return ApplySiegeFailure(actor,seconds);
        }
        private bool TryAdvanceSiege(int index,double seconds)
        {
            var actor=incoming[index];
            if(siegeWorks==null||actor.Kind.Siege==null||actor.Kind.Siege.Actions.Count==0||actor.ArrivalOffset!=0)return false;
            if(!siegeAssignments.TryGetValue(actor.CharacterId,out var plan) && siegeWorks.TryReadAssignment(actor.CharacterId,out plan))
            {
                siegeAssignments.Add(actor.CharacterId,plan);
                InvalidateRoute(actor,preserveStep:false);actor.BlockedGrid=actor.BlockedLinks=-1;
            }
            if(plan==null)
            {
                var strategy=actor.Kind.Siege;var policy=InvaderPolicy(actor);
                double movementRate=actor.Kind.Speed*characters.Walking(actor.CharacterId);
                if(movementRate<=0)return FailSiege(actor,"Current mobility cannot reach a siege work face.",seconds);
                long traversalRevision=navigation.GetTraversalRevision(policy),supplies=siegeWorks.ReadRevision(actor.CharacterId);
                var state=(grid.Revision,traversalRevision,supplies,boundaries?.Revision??-1,actor.TargetId,actor.Activity);
                if(actor.Path!=null&&actor.Path.Status==PathStatus.Success&&actor.BlockedGrid<0&&
                    siegeRouteChoices.TryGetValue(actor.CharacterId,out var chosen)&&chosen.Equals(state))return false;
                if(strategy.PreferOpenRoutes&&(actor.Breach!=null||actor.Path!=null&&actor.Path.Status==PathStatus.Success&&actor.BlockedGrid<0))return false;
                var attempt=(grid.Revision,traversalRevision,supplies,boundaries?.Revision??-1,actor.Cell,actor.TargetId,actor.Activity,movementRate);
                if(failedSiegePlans.TryGetValue(actor.CharacterId,out var failed)&&failed.Equals(attempt))return ApplySiegeFailure(actor,seconds);
                SiegeWorkPlan bestWork=null;PathResult bestPath=null;BoundaryPassageRoute bestBreach=null;CellCoord bestGoal=default;
                double best=double.PositiveInfinity;bool openFound=false;string failure="No legal route to the current siege objective.";
                void Consider(CellCoord destination)
                {
                    var ordinary=navigation.FindPath(actor.Cell,destination,policy);
                    if(ordinary.Status==PathStatus.Success)
                    {
                        double cost=ordinary.Cost*.01/movementRate*strategy.TravelWeight;
                        if(strategy.PreferOpenRoutes&&!openFound){best=double.PositiveInfinity;bestWork=null;bestBreach=null;}
                        openFound=true;
                        if(cost<best){best=cost;bestPath=ordinary;bestBreach=null;bestWork=null;bestGoal=destination;}
                    }
                    if(strategy.PreferOpenRoutes&&openFound)return;
                    if(boundaries!=null&&actor.Kind.Breach!=null)
                    {
                        for(int stage=0;stage<2;stage++)
                        {
                            bool walls=stage==1;if(walls?!actor.Kind.Breach.Walls:!actor.Kind.Breach.Doors)continue;
                            var costs=new BoundaryCosts(grid,boundaries,actor.Kind,walls,movementRate,strategy.WorkWeight/strategy.TravelWeight);
                            if(!navigation.TryPlanBoundaryPassage(actor.Cell,destination,policy,costs,out var breach))continue;
                            double cost=breach.TotalCost*.01/movementRate*strategy.TravelWeight;
                            if(cost<best){best=cost;bestBreach=breach;bestPath=breach.Approach;bestWork=null;bestGoal=destination;}
                        }
                    }
                    if(siegeWorks.TryPlan(actor.CharacterId,SiegeWorkGroup(actor),actor.Cell,destination,policy,strategy,out var candidate,out var rejected,movementRate))
                    {if(candidate.Cost<best){best=candidate.Cost;bestWork=candidate;bestPath=null;bestBreach=null;bestGoal=destination;}}
                    else if(rejected!=null)failure=rejected;
                }
                if(actor.Activity==RaidActivity.Retreating)Consider(actor.Entry);
                else if(actor.Notice!=null)
                {
                    var perimeter=actor.Notice.Perimeter;
                    for(int i=0;i<perimeter.StandCount;i++)
                    {
                        var destination=perimeter.Stand(i);
                        if(perimeter.AccessibleFrom(navigation,policy,i,destination))Consider(destination);
                    }
                }
                if(bestWork==null)
                {
                    if(bestPath==null)return FailSiege(actor,failure,seconds);
                    if(actor.Activity!=RaidActivity.Working||actor.Cell!=bestGoal||bestBreach!=null)EndWork(actor);
                    InstallMissionRoute(actor,bestGoal,(bestPath,0),bestBreach);
                    siegeRouteChoices[actor.CharacterId]=state;failedSiegePlans.Remove(actor.CharacterId);actor.SiegeFailure=null;return false;
                }
                if(!siegeWorks.TryClaim(actor.CharacterId,bestWork,out var rejectedClaim))return FailSiege(actor,rejectedClaim,seconds);
                failedSiegePlans.Remove(actor.CharacterId);siegeRouteChoices.Remove(actor.CharacterId);actor.SiegeFailure=null;
                plan=bestWork;siegeAssignments.Add(actor.CharacterId,plan);
                EndWork(actor);InvalidateRoute(actor,preserveStep:false);
                actor.Path=plan.Approach;actor.Step=0;actor.BlockedGrid=actor.BlockedLinks=-1;
            }
            if(actor.Cell!=plan.From||TraversalInProgress(actor))
            {
                Move(index,seconds,plan.From);
                if(actor.BlockedGrid>=0){ReleaseSiegeWork(actor.CharacterId);InvalidateRoute(actor);return FailSiege(actor,"The reserved siege work face is no longer reachable.",seconds);}
                return true;
            }
            if(!siegeWorks.Advance(actor.CharacterId,actor.Cell,actor.Kind.HumanSkills,seconds,out bool complete,out var workFailure,InvaderPolicy(actor)))
            {ReleaseSiegeWork(actor.CharacterId);InvalidateRoute(actor);actor.BlockedGrid=actor.BlockedLinks=-1;return FailSiege(actor,workFailure,seconds);}
            if(complete)
            {
                siegeAssignments.Remove(actor.CharacterId);actor.ApproachCheckedAt=-1;actor.BlockedGrid=actor.BlockedLinks=-1;
                InvalidateRoute(actor,preserveStep:false);
            }
            return true;
        }
    }
}
