using System;
using System.Collections.Generic;
using DungeonStory.World.Navigation;
using DungeonStory.World.Industry;
using DungeonStory.World.Residents;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Construction
{
#if DUNGEONSTORY_GRID_RENDERED_QA
    // A QA cohort counts the phase of the actor that actually completed a traversal.
    // A passenger moved by someone else does not take an independent navigation step.
    [Serializable]
    public sealed class WorkforceMovementSample
    {
        [Serializable]
        public struct ReasonCount { public string reason; public long steps; }
        public long walkedSteps;
        public ReasonCount[] stepsByReason;

        internal enum Additional { SiteApproachEmpty, RoutineToCell, RoutineToFacility, Evacuation, MedicalTravel, MedicalCarrying, CustodyTravel, CustodyCarrying }
        private static readonly string[] Stages = Enum.GetNames(typeof(ConstructionWorkerStage));
        private static readonly string[] Others = Enum.GetNames(typeof(Additional));
        internal static int Offset => Stages.Length;

        public static void Track(ConstructionWorkforce workforce)
        {
            foreach (var worker in workforce.Workers)
                worker.Navigation.TrackSteps(worker, Stages.Length + Others.Length);
        }

        public static WorkforceMovementSample Read(ConstructionWorkforce workforce)
        {
            var sample = new WorkforceMovementSample { stepsByReason = new ReasonCount[Stages.Length + Others.Length] };
            for (int i = 0; i < sample.stepsByReason.Length; i++)
                sample.stepsByReason[i].reason = i < Stages.Length ? Stages[i] : Others[i - Stages.Length];
            foreach (var worker in workforce.Workers)
            {
                var navigation = worker.Navigation;
                long counted = 0;
                if (navigation.StepsByReason != null)
                    for (int i = 0; i < navigation.StepsByReason.Length; i++)
                    {
                        long steps = navigation.StepsByReason[i];
                        sample.stepsByReason[i].steps += steps;
                        counted += steps;
                    }
                if (counted != navigation.WalkedSteps)
                    throw new InvalidOperationException($"Movement trace for {worker.Id} recorded {counted} of {navigation.WalkedSteps} steps.");
                sample.walkedSteps += counted;
            }
            return sample;
        }
    }
#endif
    public interface IActorTravelWorld
    {
        int CellCount { get; }
        long GridRevision { get; }
        long EnvironmentRevision { get; }
        bool Contains(CellCoord cell);
        CellBoundary GetBoundary(BoundaryCoord edge);
        IReadOnlyList<PlacementRecord> GetPlacements(CellCoord cell);
        bool SupportsTraversal(TraversalPolicy policy);
        bool TryReadApproach(string id, out WorkplaceApproach target);
        NavigationService Navigation { get; }
        bool TryOpenDoor(BoundaryCoord boundary);
        bool TryCloseDoor(BoundaryCoord boundary) => false;
        bool IsCurrent(WorkplaceApproach facility);
        bool IsInSameRoom(CellCoord stationOrigin, CellCoord stand);
    }

    [DungeonStory.World.Loading.PrepareOnWorldLoad(nameof(TryPlan), nameof(CanInteract), nameof(Follow), nameof(Walking), nameof(TryPlanActivityFacility), nameof(ApproachForActivity),
        nameof(Approach), nameof(MoveForActivity))]
    internal sealed class WorkerNavigation
    {
        internal readonly ForcedMotionState Motion = new();
        internal bool MotionConsumedTick;
        internal bool SteeringConsumedTick;
        private bool advancingCombatSteering;
        internal bool IsMovementHeld => Motion.Active || MotionConsumedTick || SteeringConsumedTick && !advancingCombatSteering;
        internal void AdvanceCombatSteering(IActorTravelWorld world,CellCoord destination,double seconds)
        {
            SteeringConsumedTick=true;
            advancingCombatSteering=true;
            try
            {
                if(destination!=actor.Cell)
                    MoveForActivity(world,destination,seconds,accessScope:TraversalAccessScope.Emergency);
            }
            finally{advancingCombatSteering=false;}
        }
        internal bool DetachRemovedLink(string id)
        {
            if(actor.IsVisiting||actor.OnExpedition||path==null||index>=end||duration<=0||path.Steps[index].Link?.Id!=id)return false;
            if(!Motion.TryDetachTraversal(path.Steps[index],elapsed/duration,next=>actor.CompleteStep(new TraversalStep(actor.Cell,next))))return false;
            elapsed=duration=0;completingCancelledStep=false;path=null;index=end=0;activityDestination=null;activityPlacementRevision=0;
            return true;
        }
        internal bool ApplyImpulse(double dx,double dy,double magnitude,double mass,double resistance,ForcedMotionProfile profile)
        {
            double fraction=Fraction;var next=NextCell??actor.Cell;
            double x=actor.Cell.X+(next.X-actor.Cell.X)*fraction;
            double y=actor.Cell.Y+(next.Y-actor.Cell.Y)*fraction+Lift;
            if(!Motion.TryApplyImpulse(dx,dy,magnitude,mass,resistance,x,y,profile,anchor=>{if(anchor!=actor.Cell)actor.CompleteStep(new TraversalStep(actor.Cell,anchor));}))return false;
            elapsed=duration=0;completingCancelledStep=false;path=null;index=end=0;activityDestination=null;activityPlacementRevision=0;
            return true;
        }
        internal void AdvanceMotion(IActorTravelWorld world,ForcedMotionProfile profile,double seconds,Action<double> landed,Func<CellCoord,double> iceCoverage=null)
        {
            MotionConsumedTick=false;
            if(profile==null || !Motion.Active && world.Navigation.HasMotionSupport(actor.Cell,Policy))return;
            var nextCell=NextCell??actor.Cell;double fraction=Fraction;
            double x=actor.Cell.X+(nextCell.X-actor.Cell.X)*fraction;
            double y=actor.Cell.Y+(nextCell.Y-actor.Cell.Y)*fraction+Lift;
            MotionConsumedTick=Motion.Advance(world.Navigation,Policy,profile,actor.Cell,seconds,
                next=>actor.CompleteStep(new TraversalStep(actor.Cell,next)),landed,x,y,iceCoverage);
            if(MotionConsumedTick){elapsed=duration=0;completingCancelledStep=false;path=null;index=end=0;activityDestination=null;activityPlacementRevision=0;}
        }
        private ItemHandlingPause itemHandling;
        internal bool IsHandlingItem => itemHandling.IsHolding;
        internal void PauseForItemHandling() => itemHandling.Hold();
        internal TraversalPolicy Definition { get; }
        private readonly TraversalPolicy residentPolicy;
        private TraversalAccessScope activityAccessScope, cancelledAccessScope;
        internal TraversalPolicy Policy => (actor.IsVisiting ? Definition : residentPolicy).WithCellAccess(completingCancelledStep ? cancelledAccessScope : activityAccessScope).ForMobility(carriesWithinLimit() ? Walking : 0);
        private readonly Func<bool> carriesWithinLimit;
        private readonly WorldActor actor;
        private bool traversalInvalidated;
        internal double Walking => actor.Walking;
        internal bool CanWalk => Walking > 0;
#if DUNGEONSTORY_GRID_RENDERED_QA
        internal long WalkedSteps { get; private set; }
        internal long[] StepsByReason { get; private set; }
        private ConstructionWorker trackedWorker;
        internal void TrackSteps(ConstructionWorker worker, int reasons)
        {
            trackedWorker = worker;
            StepsByReason ??= new long[reasons];
        }
        private int MovementReason(bool hasPassenger)
        {
            WorkforceMovementSample.Additional reason;
            if (trackedWorker.Escort is { } escort)
                reason = escort.Medical
                    ? hasPassenger ? WorkforceMovementSample.Additional.MedicalCarrying : WorkforceMovementSample.Additional.MedicalTravel
                    : hasPassenger ? WorkforceMovementSample.Additional.CustodyCarrying : WorkforceMovementSample.Additional.CustodyTravel;
            else if (Evacuating) reason = WorkforceMovementSample.Additional.Evacuation;
            else if (activityPlacementRevision != 0) reason = WorkforceMovementSample.Additional.RoutineToFacility;
            else if (activityDestination.HasValue) reason = WorkforceMovementSample.Additional.RoutineToCell;
            else if (trackedWorker.Stage == ConstructionWorkerStage.ToSite && !trackedWorker.HasCargo)
                reason = WorkforceMovementSample.Additional.SiteApproachEmpty;
            else return (int)trackedWorker.Stage;
            return WorkforceMovementSample.Offset + (int)reason;
        }
#endif
        internal WorkerNavigation(TraversalPolicy policy, WorldActor actor, Func<bool> carriesWithinLimit)
        {
            Definition = policy;
            residentPolicy = policy.ForResident(actor.Id);
            this.actor = actor;
            this.carriesWithinLimit = carriesWithinLimit;
        }
        internal void CopyMovementPath(List<TraversalStep> destination)
        {
            if (path == null) return;
            for (int i = index; i < end; i++) destination.Add(path.Steps[i]);
        }

        private PathResult path;
        private CellCoord? activityDestination;
        private Predicate<CellCoord> activityAllowed;
        internal bool Evacuating { get; private set; }
        private long activityPlacementRevision;
        private (string Id, CellCoord? StandingCell) activityApproach;
        private WorkArea activityArea;
        internal bool HasActivityRoute => activityDestination.HasValue || activityPlacementRevision != 0;
        private int index, end;
        private double duration, elapsed;
        private const double DoorBeatSeconds = 0.16;
        private double doorPauseRemaining, doorPauseConsumedThisStep;
        private BoundaryCoord? pendingOpenDoor, pendingCloseDoor;
        private bool openedCurrentStepDoor;
        private bool completingCancelledStep, advancingCancelledStep, cancelledStepConsumedTick;
        private CellCoord? replacementDestination;
        private MovementResult cancelledStepResult;
        private Predicate<CellCoord> cancelledStepAllowed;
        private long checkedGridRevision = -1, checkedLinkRevision;
        private TraversalPolicy checkedPolicy;
        private CellCoord PathDestination => replacementDestination ?? (path == null ? actor.Cell : end == 0 ? path.Start : path.Steps[end - 1].To);
        internal CellCoord? NextCell => Motion.Active ? new CellCoord(actor.Cell.X+Math.Sign(Motion.View.X-actor.Cell.X),actor.Cell.Y) : path != null && index < end ? path.Steps[index].To : (CellCoord?)null;
        internal float Fraction => Motion.Active ? (float)Math.Abs(Motion.View.X-actor.Cell.X) : duration > 0 ? (float)path.Steps[index].PositionFraction(elapsed / duration) : 0;
        internal float Lift => Motion.Active ? (float)(Motion.View.Y-actor.Cell.Y) : duration > 0 ? (float)path.Steps[index].PositionLift(elapsed / duration) : 0;

        internal void SetPath(PathResult route, int? steps = null)
        {
            if(IsMovementHeld)return;
            var previousAllowed=activityAllowed;
            var previousAccessScope=activityAccessScope;
            activityDestination = null; activityPlacementRevision = 0; activityApproach = default; Evacuating = false;
            activityAllowed = null; activityAccessScope = TraversalAccessScope.GeneralWork;
            if (path != null && index < end && elapsed > 0)
            {
                // Releasing a job/booking does not rewind its physical traversal.
                // Complete this already-started edge before planning from the reached cell.
                int count = steps ?? route?.Steps.Count ?? 0;
                replacementDestination = route == null ? null : count == 0 ? route.Start : route.Steps[count-1].To;
                end = index+1;
                if(!completingCancelledStep) { cancelledStepAllowed=previousAllowed; cancelledAccessScope=previousAccessScope; }
                completingCancelledStep = true;
                cancelledStepResult = MovementResult.Moving;
                cancelledStepConsumedTick = true;
                return;
            }
            completingCancelledStep = false; replacementDestination = null;cancelledStepAllowed=null;
            path = route; index = 0; end = steps ?? route?.Steps.Count ?? 0; elapsed = duration = 0;
            pendingOpenDoor = null; openedCurrentStepDoor = false;
            if (!pendingCloseDoor.HasValue) doorPauseRemaining = 0;
        }

        internal void TransferToExternalMovement()
        {
            // A carrier/shared escort now owns CompleteStep. Its passenger must not
            // resume an old independent stride after transport releases the body.
            path=null;index=end=0;duration=elapsed=0;
            pendingOpenDoor=pendingCloseDoor=null;openedCurrentStepDoor=false;doorPauseRemaining=doorPauseConsumedThisStep=0;
            activityDestination=null;activityPlacementRevision=0;activityApproach=default;activityAllowed=null;Evacuating=false;
            completingCancelledStep=false;replacementDestination=null;cancelledStepAllowed=null;
            activityAccessScope=cancelledAccessScope=TraversalAccessScope.GeneralWork;
            cancelledStepConsumedTick=true;cancelledStepResult=MovementResult.Moving;
        }

        internal void BeginWorkStep(IActorTravelWorld world, double seconds, bool canAdvance)
        {
            itemHandling.BeginStep(seconds);
            doorPauseConsumedThisStep = 0;
            if (canAdvance && !IsMovementHeld && pendingCloseDoor.HasValue)
            {
                double used = Math.Min(seconds, doorPauseRemaining);
                doorPauseRemaining -= used;
                doorPauseConsumedThisStep = used;
                if (doorPauseRemaining <= 1e-9)
                {
                    var closeEdge = pendingCloseDoor.Value;
                    pendingCloseDoor = null;
                    doorPauseRemaining = 0;
                    world.TryCloseDoor(closeEdge);
                }
            }
            cancelledStepConsumedTick = false;
            if (!completingCancelledStep || !canAdvance) return;
            advancingCancelledStep = true;
            try { cancelledStepResult = Follow(world, ref seconds); }
            finally { advancingCancelledStep = false; cancelledStepConsumedTick = true; }
        }

        internal bool CanInteract(IActorTravelWorld world, CellCoord from, CellCoord target)
            => !IsMovementHeld && !completingCancelledStep && world.Navigation.CanInteractAcross(from, target, Policy);

        internal bool HasMoreInteractionSides(IActorTravelWorld world, WorkArea area, int assigned)
        {
            var navigation = world.Navigation;
            var policy = Policy;
            int stands = area.GetStandCount(policy);
            for (int i = 0; i < stands && stands - i > assigned; i++)
            {
                if (!area.AccessibleFrom(navigation, policy, i, area.Stand(i, policy))) continue;
                if (assigned == 0) return true;
                assigned--;
            }
            return false;
        }

        private RouteQuery selectionRoutes;
        internal RouteQuery SelectionRoutes => selectionRoutes;

        // Only the synchronous assignment owns this lease. Never retain it during movement,
        // collection, or a later tick, when topology or the actor's load may have changed.
        internal RouteSelection BeginRouteSelection(IActorTravelWorld world) => new(this, world.Navigation);
        internal readonly struct RouteSelection : IDisposable
        {
            private readonly WorkerNavigation owner;
            private readonly RouteQuery previous;
            internal RouteSelection(WorkerNavigation owner, NavigationService navigation)
            {
                this.owner = owner;
                previous = owner.selectionRoutes;
                owner.selectionRoutes = new RouteQuery(navigation, owner.Policy, deferFirstSearch: true);
            }
            public void Dispose() => owner.selectionRoutes = previous;
        }

        // A single candidate selection may ask for many destinations from the same stand.
        // Its directed search trees live only for that synchronous selection, never across edits.
        internal sealed class RouteQuery
        {
            private readonly NavigationService navigation;
            private readonly TraversalPolicy policy;
            private readonly bool deferFirstSearch;
            private Dictionary<CellCoord, (CellCoord firstTarget, NavigationRoutes routes, long costLimit)> departures;
            internal RouteQuery(NavigationService navigation, TraversalPolicy policy, bool deferFirstSearch = false)
            { this.navigation = navigation; this.policy = policy; this.deferFirstSearch = deferFirstSearch; }
            private NavigationRoutes From(CellCoord from, long costLimit)
            {
                departures ??= new();
                if (!departures.TryGetValue(from, out var entry) || entry.routes == null || entry.costLimit < costLimit)
                {
                    var routes = navigation.MapRoutes(from, policy, false, costLimit);
                    departures[from] = (default, routes, costLimit);
                    return routes;
                }
                return entry.routes;
            }
            internal bool TryGetCost(CellCoord from, CellCoord to, out long cost, long costLimit = long.MaxValue)
            {
                if (deferFirstSearch)
                {
                    // A unique destination keeps the bounded targeted-path cache. Build a
                    // shared tree only once a second distinct destination needs this origin.
                    if (from == to) return navigation.TryGetPathCost(from, to, policy, out cost);
                    departures ??= new();
                    if (!departures.TryGetValue(from, out var entry))
                    {
                        departures.Add(from, (to, null, 0));
                        return navigation.TryGetPathCost(from, to, policy, out cost);
                    }
                    if (entry.routes == null && entry.firstTarget == to)
                        return navigation.TryGetPathCost(from, to, policy, out cost);
                }
                return From(from, costLimit).TryGetCost(to, out cost);
            }
            internal PathResult FindPath(CellCoord from, CellCoord to) =>
                departures != null && departures.TryGetValue(from, out var entry) && entry.routes != null && entry.routes.TryGetCost(to, out _)
                    ? entry.routes.PathToOrFrom(to) : navigation.FindPath(from, to, policy);
        }

        // Each pickup approach must also reach the delivery interaction point. In
        // particular, a one-way traversal link can make two sides of a store differ.
        internal bool TryPlan(IActorTravelWorld world, CellCoord from, WorkArea target, out PathResult best, WorkArea? delivery = null,
            CellCoord? returnTo = null)
        {
            return TryPlan(world, from, target, delivery, out best, out _, returnTo: returnTo);
        }

        internal bool TryPlan(IActorTravelWorld world, CellCoord from, WorkArea target, WorkArea? delivery,
            out PathResult best, out PathResult bestDelivery, CellCoord? requiredRoomAt = null, RouteQuery routeQuery = null,
            long costLimit = long.MaxValue, CellCoord? returnTo = null)
            => TryPlan(world, from, target, delivery, out best, out bestDelivery, out _, true,
                requiredRoomAt, routeQuery, costLimit, returnTo);

        internal bool TryApproachCost(IActorTravelWorld world, WorkArea target, long limit, out long cost) =>
            TryPlan(world, actor.Cell, target, null, out _, out _, out cost, false, costLimit: limit);

        private bool TryPlan(IActorTravelWorld world, CellCoord from, WorkArea target, WorkArea? delivery,
            out PathResult best, out PathResult bestDelivery, out long selectedCost, bool materialize,
            CellCoord? requiredRoomAt = null, RouteQuery routeQuery = null,
            long costLimit = long.MaxValue, CellCoord? returnTo = null, TraversalPolicy traversalPolicy = null)
        {
            routeQuery ??= traversalPolicy == null ? selectionRoutes : null;
            best = bestDelivery = null;
            selectedCost = 0;
            bool found = false;
            CellCoord selectedStand = default;
            long bestCost = costLimit;
            bool canWalk = CanWalk;
            var navigation = world.Navigation;
            var policy = traversalPolicy ?? Policy;
            int standCount = target.GetStandCount(policy);
            for (int i = 0; i < standCount; i++)
            {
                var stand = target.Stand(i, policy);
                if (bestCost != long.MaxValue)
                {
                    long lower = navigation.MinimumRouteCost(from, stand, policy);
                    if (lower >= bestCost) continue;
                    if (delivery is WorkArea next)
                    {
                        long onwardBound = long.MaxValue;
                        for (int j = 0; j < next.GetStandCount(policy); j++)
                            onwardBound = Math.Min(onwardBound, navigation.MinimumRouteCost(stand, next.Stand(j, policy), policy));
                        if (onwardBound >= bestCost - lower) continue;
                    }
                }
                if (requiredRoomAt.HasValue && !world.IsInSameRoom(requiredRoomAt.Value, stand)) continue;
                if ((!canWalk && stand != from) || !target.AccessibleFrom(navigation, policy, i, stand)) continue;
                PathResult first = null;
                long firstCost;
                if (routeQuery == null)
                {
                    if (materialize)
                    {
                        first = navigation.FindPath(from, stand, policy);
                        if (first.Status != PathStatus.Success) continue;
                        firstCost = first.Cost;
                    }
                    else if (!navigation.TryGetPathCost(from, stand, policy, out firstCost)) continue;
                }
                else if (!routeQuery.TryGetCost(from, stand, out firstCost, bestCost)) continue;
                if (firstCost >= bestCost) continue;
                if (returnTo.HasValue && stand != returnTo.Value && !(routeQuery == null
                    ? navigation.TryGetPathCost(stand, returnTo.Value, policy, out _)
                    : routeQuery.TryGetCost(stand, returnTo.Value, out _))) continue;
                long total = firstCost;
                PathResult onward = null;
                if (delivery.HasValue)
                {
                    if (!TryPlan(world, stand, delivery.Value, null, out onward, out _, out long onwardCost, materialize, routeQuery: routeQuery,
                        costLimit: bestCost - firstCost, traversalPolicy: traversalPolicy)) continue;
                    total = checked(total + onwardCost);
                }
                if (total < bestCost)
                {
                    found = true; selectedStand = stand; best = first;
                    bestDelivery = onward; bestCost = total;
                }
                if (bestCost == 0) break;
            }
            if (!found) return false;
            selectedCost = bestCost;
            if (materialize && best == null) best = routeQuery.FindPath(from, selectedStand);
            return true;
        }

        internal void StopActivityMovement()
        {
            if (HasActivityRoute) SetPath(null);
        }

        internal CellCoord BeginEvacuation(PathResult route, int firstStep)
        {
            if (Evacuating && ReferenceEquals(path, route) && index == firstStep)
                return activityDestination.Value;
            SetPath(route);
            if (!completingCancelledStep) index = firstStep;
            var destination = PathDestination;
            activityDestination = destination;
            Evacuating = true; activityAccessScope = TraversalAccessScope.Emergency;
            return destination;
        }

        internal MovementResult MoveForEvacuation(IActorTravelWorld world, CellCoord destination, double seconds)
        {
            if(IsMovementHeld)return MovementResult.Moving;
            if (!Evacuating || activityDestination != destination) return MovementResult.Interrupted;
            var result = Follow(world, ref seconds);
            if (result == MovementResult.Unreachable) StopActivityMovement();
            return result;
        }

        internal MovementResult MoveForActivity(IActorTravelWorld world, CellCoord destination, double seconds, TraversalAccessScope accessScope = TraversalAccessScope.GeneralWork)
            => MoveForActivity(world, destination, ref seconds, accessScope: accessScope);

        internal MovementResult MoveForActivityAvoiding(IActorTravelWorld world, CellCoord destination, double seconds,
            Predicate<CellCoord> allowed, TraversalAccessScope accessScope = TraversalAccessScope.GeneralWork)
        {
            if (allowed == null) throw new ArgumentNullException(nameof(allowed));
            if(IsMovementHeld)return MovementResult.Moving;
            if (!allowed(destination) || actor.Cell != destination && !CanWalk)
            {
                StopActivityMovement();
                return MovementResult.Unreachable;
            }
            if (activityDestination != destination || !ReferenceEquals(activityAllowed, allowed) || activityAccessScope != accessScope)
            {
                StopActivityMovement();
                var route = world.Navigation.FindPathAvoiding(actor.Cell, destination, Policy.WithCellAccess(accessScope), allowed);
                if (route.Status != PathStatus.Success) return MovementResult.Unreachable;
                BeginActivityRoute(route, destination);
                activityAllowed = allowed; activityAccessScope = accessScope;
            }
            var result = Follow(world, ref seconds);
            if (result == MovementResult.Unreachable) StopActivityMovement();
            return result;
        }

        internal void BeginActivityRoute(PathResult route, CellCoord destination)
        {
            if(IsMovementHeld)return;
            SetPath(route);
            activityDestination = destination;
        }

        internal MovementResult MoveForActivity(IActorTravelWorld world, CellCoord destination, ref double seconds,
            WorldActor passenger = null, bool externalDuty = false, TraversalAccessScope accessScope = TraversalAccessScope.GeneralWork)
        {
            if(IsMovementHeld)return MovementResult.Moving;
            if (actor.Cell != destination && !CanWalk) return MovementResult.Unreachable;
            var requiredScope = externalDuty ? TraversalAccessScope.Emergency : accessScope;
            if (activityDestination != destination || activityAllowed != null || activityAccessScope != requiredScope)
            {
                StopActivityMovement();
                if (actor.Cell == destination && !completingCancelledStep)
                    return world.Navigation.CanOccupy(destination, Policy.WithCellAccess(requiredScope)) ? MovementResult.Arrived : MovementResult.Unreachable;
                var route = world.Navigation.FindPath(actor.Cell, destination, Policy.WithCellAccess(requiredScope));
                if (route.Status != PathStatus.Success) return MovementResult.Unreachable;
                BeginActivityRoute(route, destination); activityAccessScope = requiredScope;
            }
            traversalInvalidated = false;
            var result = Follow(world, ref seconds, passenger: passenger, externalDuty: externalDuty);
            if (result != MovementResult.Unreachable) return result;
            // A receding swimming surface can invalidate the current edge while the
            // destination remains reachable. Keep the original command and replan from
            // the authoritative departure cell, without completing the rejected step.
            StopActivityMovement();
            if (!traversalInvalidated || !CanWalk) return MovementResult.Unreachable;
            var replacement = world.Navigation.FindPath(actor.Cell, destination, Policy.WithCellAccess(requiredScope));
            if (replacement.Status != PathStatus.Success) return MovementResult.Unreachable;
            BeginActivityRoute(replacement, destination); activityAccessScope = requiredScope;
            // At most one replacement search per advance. Its physical steps run next tick.
            return actor.Cell == destination ? MovementResult.Arrived : MovementResult.Moving;
        }

        internal bool TryPlanActivityFacility(IActorTravelWorld world, WorkplaceApproach facility, bool begin, out long cost,
            bool requireSameRoom = false, RouteQuery routeQuery = null, long costLimit = long.MaxValue, TraversalAccessScope accessScope = TraversalAccessScope.GeneralWork)
        {
            if(begin && IsMovementHeld){cost=0;return false;}
            var policy = Policy.WithCellAccess(accessScope);
            if (begin && path != null && activityApproach == (facility.Id, facility.StandingCell) &&
                activityPlacementRevision == facility.Revision && activityAccessScope == accessScope && CanWalk)
            {
                cost = path.Cost;
                return true;
            }
            cost = 0;
            var area = WorkArea.ForApproach(facility);
            var roomAt = facility.StandingCell ?? facility.Origin;
            if ((!requireSameRoom || world.IsInSameRoom(roomAt, actor.Cell)) &&
                area.CanInteract(world.Navigation, policy, actor.Cell))
            {
                if (begin)
                {
                    bool inProgress = path != null && index < end && elapsed > 0;
                    if (inProgress)
                    {
                        var currentEnd=path.Steps[index].To;
                        var stand=area.CanInteract(world.Navigation,policy,currentEnd)?currentEnd:actor.Cell;
                        var settlingRoute=world.Navigation.FindPath(actor.Cell,stand,policy);
                        if(settlingRoute.Status!=PathStatus.Success)return false;
                        SetPath(settlingRoute);
                        activityPlacementRevision=facility.Revision;activityApproach=(facility.Id,facility.StandingCell);activityArea=area;activityAccessScope=accessScope;
                    }
                    else StopActivityMovement();
                }
                return true;
            }
            if (!TryPlan(world, actor.Cell, area, null, out var route, out _, out cost, begin,
                requireSameRoom ? roomAt : (CellCoord?)null, routeQuery: routeQuery, costLimit: costLimit, traversalPolicy: policy)) return false;
            if (begin)
            {
                SetPath(route);
                activityPlacementRevision = facility.Revision;
                activityApproach = (facility.Id, facility.StandingCell);
                activityArea = area; activityAccessScope = accessScope;
            }
            return true;
        }

        internal MovementResult ApproachForActivity(IActorTravelWorld world, WorkplaceApproach facility, double seconds, bool requireSameRoom, TraversalAccessScope accessScope = TraversalAccessScope.GeneralWork)
        {
            if(IsMovementHeld)return MovementResult.Moving;
            var policy = Policy.WithCellAccess(accessScope);
            if (activityApproach != (facility.Id, facility.StandingCell) || activityPlacementRevision != facility.Revision || activityAccessScope != accessScope ||
                requireSameRoom && !world.IsInSameRoom(facility.StandingCell ?? facility.Origin, PathDestination))
            {
                StopActivityMovement();
                if (!TryPlanActivityFacility(world, facility, true, out _, requireSameRoom, accessScope: accessScope)) return MovementResult.Unreachable;
                if (activityPlacementRevision == 0) return MovementResult.Arrived;
            }
            var result = Follow(world, ref seconds);
            // A door-change observer may close an approach or remove the facility while we move.
            if (result != MovementResult.Interrupted && (!world.IsCurrent(facility) ||
                result == MovementResult.Arrived && (!activityArea.CanInteract(world.Navigation, policy, actor.Cell) ||
                    requireSameRoom && !world.IsInSameRoom(facility.StandingCell ?? facility.Origin, actor.Cell))))
                result = MovementResult.Unreachable;
            if (result == MovementResult.Unreachable) StopActivityMovement();
            return result;
        }

        internal MovementResult ApproachAnchor(IActorTravelWorld world, CellCoord anchor, ref double seconds)
        {
            if (path == null)
            {
                if (actor.Cell == anchor) return MovementResult.Arrived;
                var approach = world.Navigation.FindPath(actor.Cell, anchor, Policy);
                if (approach.Status != PathStatus.Success || !CanWalk) return MovementResult.Unreachable;
                SetPath(approach);
            }
            var result = Follow(world, ref seconds);
            return result == MovementResult.Arrived && actor.Cell != anchor ? MovementResult.Unreachable : result;
        }

        internal MovementResult Approach(IActorTravelWorld world, WorkArea target, ref double seconds, double walkingRate = 1, double capacityLimit = double.PositiveInfinity)
        {
            if(IsMovementHeld)return MovementResult.Moving;
            if (path == null)
            {
                if (target.CanInteract(world.Navigation, Policy, actor.Cell)) return MovementResult.Arrived;
                if (!TryPlan(world, actor.Cell, target, out var route)) return MovementResult.Unreachable;
                SetPath(route);
            }
            var result = Follow(world, ref seconds, walkingRate, capacityLimit);
            if (result == MovementResult.Arrived && !target.CanInteract(world.Navigation, Policy, actor.Cell)) return MovementResult.Unreachable;
            return result;
        }

        private MovementResult RejectInvalidStep(bool replanTraversal = false)
        {
            // Cancellation already promised to finish this stride before its replacement.
            // Keep that physical progress while a newly closed edge refuses traversal.
            if (completingCancelledStep) return MovementResult.Unreachable;
            // The authoritative cell is still the departure cell. No arrival occurred.
            // SetPath normally preserves an unfinished edge; an invalid edge cannot
            // complete, so discard its progress before releasing the old route.
            elapsed = duration = 0;
            SetPath(null);
            traversalInvalidated = replanTraversal;
            return MovementResult.Unreachable;
        }

        private MovementResult Follow(IActorTravelWorld world, ref double seconds, double walkingRate = 1,
            double capacityLimit = double.PositiveInfinity, WorldActor passenger = null, bool externalDuty = false)
        {
            if(IsMovementHeld)return MovementResult.Moving;
            seconds = itemHandling.MovementSeconds(seconds);
            if (doorPauseConsumedThisStep > 0)
            {
                double consumed = Math.Min(seconds, doorPauseConsumedThisStep);
                seconds -= consumed;
                doorPauseConsumedThisStep -= consumed;
            }
            if (pendingCloseDoor.HasValue)
            {
                double used = Math.Min(seconds, doorPauseRemaining);
                doorPauseRemaining -= used;
                seconds -= used;
                if (doorPauseRemaining > 1e-9) return MovementResult.Moving;
                var closeEdge = pendingCloseDoor.Value;
                pendingCloseDoor = null;
                doorPauseRemaining = 0;
                world.TryCloseDoor(closeEdge);
            }
            if (completingCancelledStep && !advancingCancelledStep)
            {
                if(!externalDuty)return cancelledStepResult;
                // The escort owner supplies its passenger; common workforce ticks must
                // never complete only the carrier half of a shared traversal.
                advancingCancelledStep=true;
                try{return Follow(world,ref seconds,walkingRate,capacityLimit,passenger);}
                finally{advancingCancelledStep=false;cancelledStepConsumedTick=true;}
            }
            if (cancelledStepConsumedTick && !advancingCancelledStep && path != null && index < end) return MovementResult.Moving;
            while (index < end)
            {
                double speed = Walking;
                if (speed <= 0) return MovementResult.Unreachable;
                if (seconds <= 0) return MovementResult.Moving;
                var step = path.Steps[index];
                var allowed=completingCancelledStep?cancelledStepAllowed:activityAllowed;
                if (allowed != null && !allowed(step.To)) return RejectInvalidStep();
                var navigation = world.Navigation;
                // Natural ledges and swimming use current body and cargo capability.
                var policy = Policy;
                if (duration == 0 || checkedGridRevision != world.GridRevision || checkedLinkRevision != navigation.GetTraversalRevision(policy) || checkedPolicy != policy)
                {
                    // A refused opening must be checked again even when the same route is retried.
                    checkedGridRevision = -1;
                    if (!completingCancelledStep && policy.CellAccessScope == TraversalAccessScope.CareReturn &&
                        (!navigation.CanOccupy(PathDestination, policy) || activityPlacementRevision != 0 &&
                            !activityArea.CanInteract(navigation, policy, PathDestination))) return RejectInvalidStep();
                    if (!TraversalProgress.TryReadDuration(navigation, step, policy, ref duration, refreshDuration: true))
                        return RejectInvalidStep(replanTraversal: true);
                    if (step.Kind == TraversalKind.Walk && !step.IsLedge && !step.IsFall && world.GetBoundary(step.WalkBoundary).Kind == BoundaryKind.ClosedDoor)
                    {
                        // Brief pause right before opening a closed door; once opened, walk through at full speed.
                        if (!pendingOpenDoor.HasValue || !pendingOpenDoor.Value.Equals(step.WalkBoundary))
                        {
                            pendingOpenDoor = step.WalkBoundary;
                            doorPauseRemaining = DoorBeatSeconds;
                        }
                        if (doorPauseRemaining > 1e-9)
                        {
                            double used = Math.Min(seconds, doorPauseRemaining);
                            doorPauseRemaining -= used;
                            seconds -= used;
                            if (doorPauseRemaining > 1e-9)
                            {
                                duration = 0;
                                return MovementResult.Moving;
                            }
                        }
                        pendingOpenDoor = null;
                        doorPauseRemaining = 0;
                        var openingPath = path;
                        if (!world.TryOpenDoor(step.WalkBoundary)) return RejectInvalidStep();
                        // Door observers can change the route, destination or body while the door opens.
                        if (path != openingPath) return MovementResult.Interrupted;
                        policy = Policy;
                        if (world.GetBoundary(step.WalkBoundary).Kind == BoundaryKind.ClosedDoor ||
                            !TraversalProgress.TryReadDuration(navigation, step, policy, ref duration, refreshDuration: true)) return RejectInvalidStep();
                        openedCurrentStepDoor = true;
                        speed = Walking;
                        if (speed <= 0) return MovementResult.Unreachable;
                    }
                    checkedGridRevision = world.GridRevision;
                    checkedLinkRevision = navigation.GetTraversalRevision(policy);
                    checkedPolicy = policy;
                }
                else if (!policy.EnvironmentLimits.IsEmpty && !TraversalProgress.TryReadDuration(navigation, step, policy, ref duration))
                    return RejectInvalidStep(replanTraversal: true);
                // elapsed measures progress at normal speed; seconds is the remaining simulation time.
                speed = step.UsesWalkingSpeed ? Math.Min(speed, capacityLimit) * walkingRate : 1;
                if (!TraversalProgress.Advance(duration, speed, ref elapsed, ref seconds, 1e-9))
                    return MovementResult.Moving;
                if (passenger != null && (passenger.IsVisiting || passenger.Cell != step.From))
                    return MovementResult.Interrupted;
                if (allowed != null && !allowed(step.To)) return RejectInvalidStep();
                actor.CompleteStep(step);
                passenger?.CompleteStep(step);
#if DUNGEONSTORY_GRID_RENDERED_QA
                WalkedSteps++;
                if (StepsByReason != null) StepsByReason[MovementReason(passenger != null)]++;
#endif
                bool shouldCloseDoor = step.Kind == TraversalKind.Walk && !step.IsLedge && !step.IsFall &&
                    !Evacuating && policy.CellAccessScope != TraversalAccessScope.Emergency &&
                    (openedCurrentStepDoor || world.GetBoundary(step.WalkBoundary).Kind == BoundaryKind.OpenDoor) &&
                    world.GetBoundary(step.WalkBoundary).Kind == BoundaryKind.OpenDoor;
                var crossedDoor = step.WalkBoundary;
                openedCurrentStepDoor = false;
                index++; elapsed = duration = 0;
                if (shouldCloseDoor)
                {
                    // Brief pause right after clearing the doorway, then shut the door behind.
                    pendingCloseDoor = crossedDoor;
                    doorPauseRemaining = DoorBeatSeconds;
                    double used = Math.Min(seconds, doorPauseRemaining);
                    doorPauseRemaining -= used;
                    seconds -= used;
                    if (doorPauseRemaining <= 1e-9)
                    {
                        pendingCloseDoor = null;
                        doorPauseRemaining = 0;
                        world.TryCloseDoor(crossedDoor);
                    }
                }
                if (completingCancelledStep)
                {
                    var destination=replacementDestination;
                    completingCancelledStep=false;replacementDestination=null;cancelledStepAllowed=null;path=null;index=end=0;
                    if (destination.HasValue && destination.Value!=actor.Cell)
                    {
                        var replacement=activityAllowed==null
                            ? world.Navigation.FindPath(actor.Cell,destination.Value,Policy)
                            : world.Navigation.FindPathAvoiding(actor.Cell,destination.Value,Policy,activityAllowed);
                        if(replacement.Status!=PathStatus.Success)return MovementResult.Unreachable;
                        path=replacement;end=replacement.Steps.Count;
                        return MovementResult.Moving;
                    }
                    return MovementResult.Arrived;
                }
                if (seconds <= 0 && index < end) return MovementResult.Moving;
            }
            SetPath(null);
            return MovementResult.Arrived;
        }
    }
}
