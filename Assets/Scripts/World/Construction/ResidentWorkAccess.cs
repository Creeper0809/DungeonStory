using System;
using System.Collections.Generic;
using DungeonStory.World.Navigation;
using DungeonStory.World.Residents;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Construction
{
    // Resident routines can coordinate movement and jobs without access to mutable workers or cargo.
    [DungeonStory.World.Loading.PrepareOnWorldLoad(nameof(TryAssignAvailableWork), nameof(TryPlanEvacuation))]
    internal sealed class ResidentWorkAccess : IResidentWork, IResidentManualControl
    {
        private readonly ConstructionWorkforce workforce;
        private readonly List<(int Index, WorkplaceApproach Target, long Lower)> serviceCandidates = new();
        private static readonly Comparison<(int Index, WorkplaceApproach Target, long Lower)> CompareServiceCost =
            (a, b) => { int byCost = a.Lower.CompareTo(b.Lower); return byCost != 0 ? byCost : a.Index.CompareTo(b.Index); };
        internal ResidentWorkAccess(ConstructionWorkforce workforce) => this.workforce = workforce;
        public bool ContainsWorker(string id) => workforce.ContainsWorker(id);
        public bool HasWork => workforce.System.HasWorkForResidents();
        public long ExpandedNodes => workforce.System.Travel.Navigation.ExpandedNodes;
        private readonly Dictionary<(TraversalPolicy, CellCoord), (PathResult route, int firstStep)> escapeRoutes =
            new Dictionary<(TraversalPolicy, CellCoord), (PathResult, int)>();
        private Predicate<CellCoord> escapeCriterion;
        private (long layout, long links, long environment) escapeRevisions;
        private int cachedEscapeCells;
        public bool TryObserveForRoutine(string id, out IRoutineWorker view)
        {
            bool found = workforce.TryGet(id, out var worker);
            view = worker;
            return found;
        }

        public bool ClaimForRoutine(string id, bool restoring, Func<bool> acceptsCommands, Func<bool> mayBuildAfterDelivery) =>
            workforce.TryGet(id, out var worker) && worker.ClaimForRoutine(restoring, acceptsCommands, mayBuildAfterDelivery);

        public bool ReleaseFromRoutine(string id) => workforce.TryGet(id, out var worker) && worker.ReleaseFromRoutine();

        public bool InterruptForRoutine(string id) => workforce.TryGet(id, out var worker) && worker.InterruptForRoutine();

        public void ClearEvacuationRoutes()
        {
            escapeRoutes.Clear();
            cachedEscapeCells = 0;
            escapeCriterion = null;
        }

        public bool TryPlanEvacuation(string id, Predicate<CellCoord> isSafe, bool allowSearch, out CellCoord destination, out bool deferred)
        {
            if (isSafe == null) throw new ArgumentNullException(nameof(isSafe));
            destination = default;
            deferred = false;
            if (!workforce.TryGet(id, out var worker) || !worker.CanEvacuate || !worker.Navigation.CanWalk) return false;
            if(worker.Navigation.IsMovementHeld){deferred=true;return false;}
            var world = workforce.System.Travel;
            var revisions = (world.GridRevision, world.Navigation.Revision, world.EnvironmentRevision);
            if (!ReferenceEquals(isSafe, escapeCriterion) || escapeRevisions != revisions)
            {
                ClearEvacuationRoutes();
                escapeCriterion = isSafe;
                escapeRevisions = revisions;
            }
            var policy = worker.Navigation.Policy.WithCellAccess(TraversalAccessScope.Emergency);
            var key = (policy, worker.Cell);
            if (escapeRoutes.TryGetValue(key, out var oldEntry) && !world.Navigation.IsPathCurrent(oldEntry.route, policy))
                ClearEvacuationRoutes();
            if (!escapeRoutes.TryGetValue(key, out var entry))
            {
                if (!allowSearch) { deferred = true; return false; }
                var route = world.Navigation.FindNearest(worker.Cell, policy, isSafe, out _);
                // Keep at most one map's worth of route cells, including failures, across all policies.
                int cells = route.Steps.Count + 1;
                if (cachedEscapeCells > world.CellCount - cells)
                {
                    escapeRoutes.Clear();
                    cachedEscapeCells = 0;
                }
                cachedEscapeCells += cells;
                entry = (route, 0);
                escapeRoutes.Add(key, entry);
                // Each suffix is also a lowest-cost route to any safe cell under the same directed edges and costs.
                for (int i = 0; i < route.Steps.Count; i++)
                    escapeRoutes.TryAdd((policy, route.Steps[i].To), (route, i + 1));
            }
            if (entry.route.Status != PathStatus.Success)
            {
                worker.Navigation.StopActivityMovement();
                return false;
            }
            destination = worker.Navigation.BeginEvacuation(entry.route, entry.firstStep);
            return true;
        }

        public MovementResult MoveForEvacuation(string id, CellCoord destination, double seconds)
        {
            if (!double.IsFinite(seconds) || seconds < 0) throw new ArgumentOutOfRangeException(nameof(seconds));
            return workforce.TryGet(id, out var worker) && worker.CanEvacuate
                ? worker.Navigation.MoveForEvacuation(workforce.System.Travel, destination, seconds)
                : MovementResult.Interrupted;
        }

        public MovementResult TryMoveForActivity(string id, CellCoord destination, double seconds, bool acceptHeldCargo = false, TraversalAccessScope accessScope = TraversalAccessScope.GeneralWork)
        {
            if (!double.IsFinite(seconds) || seconds < 0) throw new ArgumentOutOfRangeException(nameof(seconds));
            return workforce.TryGet(id, out var worker) && worker.Navigation.CanWalk && worker.CanApproachActivity(acceptHeldCargo)
                ? worker.Navigation.MoveForActivity(workforce.System.Travel, destination, seconds, accessScope)
                : MovementResult.Interrupted;
        }

        public MovementResult TryMoveForActivityAvoiding(string id, CellCoord destination, double seconds,
            Predicate<CellCoord> allowed, bool acceptHeldCargo = false, TraversalAccessScope accessScope = TraversalAccessScope.GeneralWork)
        {
            if (!double.IsFinite(seconds) || seconds < 0) throw new ArgumentOutOfRangeException(nameof(seconds));
            if (allowed == null) throw new ArgumentNullException(nameof(allowed));
            return workforce.TryGet(id, out var worker) && worker.Navigation.CanWalk && worker.CanApproachActivity(acceptHeldCargo)
                ? worker.Navigation.MoveForActivityAvoiding(workforce.System.Travel, destination, seconds, allowed, accessScope)
                : MovementResult.Interrupted;
        }

        public bool TryPrepareControl(string actor,out string reason)
        {
            if(!workforce.TryGet(actor,out var worker) || workforce.System.Shipments.LoadedBy(actor)!=null || !worker.InterruptForRoutine())
            {reason="호송·환자 운반·특수 화물을 안전하게 인계한 뒤 징집합니다.";return false;}
            reason=null;return true;
        }
        public MovementResult MoveControlled(string actor,CellCoord destination,double seconds)
        {
            if(!double.IsFinite(seconds) || seconds<0)throw new ArgumentOutOfRangeException(nameof(seconds));
            return workforce.TryGet(actor,out var worker) && worker.CanApproachActivity(true)
                ? worker.Navigation.MoveForActivity(workforce.System.Travel,destination,seconds):MovementResult.Interrupted;
        }

        public bool CanStandForControl(string actor,CellCoord cell)=>workforce.TryGet(actor,out var worker) && workforce.System.Travel.Navigation.CanOccupy(cell,worker.Navigation.Policy);
        public bool TryFindActivityPosition(string actor, Predicate<CellCoord> matches, out CellCoord cell, TraversalAccessScope accessScope = TraversalAccessScope.GeneralWork)
        {
            cell = default;
            return workforce.TryGet(actor, out var worker) && workforce.System.Travel.Navigation.TryFindNearestPosition(
                worker.Cell, worker.Navigation.Policy.WithCellAccess(accessScope), matches, out cell);
        }

        public bool TryFindActivityPositionAvoiding(string id, Predicate<CellCoord> matches, Predicate<CellCoord> allowed, out CellCoord cell, TraversalAccessScope accessScope = TraversalAccessScope.GeneralWork)
        {
            if (matches == null || allowed == null) throw new ArgumentNullException(matches == null ? nameof(matches) : nameof(allowed));
            cell = default;
            return workforce.TryGet(id, out var worker) && workforce.System.Travel.Navigation.TryFindNearestPosition(
                worker.Cell, worker.Navigation.Policy.WithCellAccess(accessScope), matches, out cell, allowed);
        }

        public bool TryPlanActivityPositionAvoiding(string id, CellCoord destination, Predicate<CellCoord> allowed, out long cost, TraversalAccessScope accessScope = TraversalAccessScope.GeneralWork)
        {
            if(allowed==null)throw new ArgumentNullException(nameof(allowed));
            cost=0;
            if(!workforce.TryGet(id,out var worker))return false;
            var path=workforce.System.Travel.Navigation.FindPathAvoiding(worker.Cell,destination,worker.Navigation.Policy.WithCellAccess(accessScope),allowed);
            if(path.Status!=PathStatus.Success)return false;
            cost=path.Cost;return true;
        }

        public bool TryFindControlPosition(string actor,Predicate<CellCoord> matches,out CellCoord cell)
        {
            cell=default;
            return workforce.TryGet(actor,out var worker) && workforce.System.Travel.Navigation.TryFindNearestPosition(worker.Cell,worker.Navigation.Policy,matches,out cell);
        }

        public bool TryPlanActivityFacility(string workerId, string facilityId, out long cost, bool requireSameRoom = false, bool acceptHeldCargo = false, TraversalAccessScope accessScope = TraversalAccessScope.GeneralWork) =>
            PlanFacility(workerId, facilityId, false, out cost, acceptHeldCargo, requireSameRoom, accessScope);

        public bool TryBeginActivityFacility(string workerId, string facilityId, out long cost, bool acceptHeldCargo = false, TraversalAccessScope accessScope = TraversalAccessScope.GeneralWork) =>
            PlanFacility(workerId, facilityId, true, out cost, acceptHeldCargo, accessScope: accessScope);

        public void ReadActivityFacilityCosts(string workerId, IReadOnlyList<string> facilities, IList<long?> costs,
            bool requireSameRoom = false, bool acceptHeldCargo = false, TraversalAccessScope accessScope = TraversalAccessScope.GeneralWork)
        {
            if (facilities == null) throw new ArgumentNullException(nameof(facilities));
            if (costs == null) throw new ArgumentNullException(nameof(costs));
            costs.Clear();
            bool available = workforce.TryGet(workerId, out var worker) &&
                (acceptHeldCargo ? worker.CanYieldForSurvivalCare : worker.CanYieldForCare);
            var travel = workforce.System.Travel;
            var routes = available && facilities.Count > 1 ? new WorkerNavigation.RouteQuery(travel.Navigation, worker.Navigation.Policy.WithCellAccess(accessScope)) : null;
            for (int i = 0; i < facilities.Count; i++)
                costs.Add(available && travel.TryReadApproach(facilities[i], out var target) &&
                    worker.Navigation.TryPlanActivityFacility(travel, target, false, out long cost, requireSameRoom, routes, accessScope: accessScope)
                    ? cost : (long?)null);
        }

        public bool TrySelectActivityFacility(string workerId, IReadOnlyList<string> facilities, out int selected, bool acceptHeldCargo = false, TraversalAccessScope accessScope = TraversalAccessScope.GeneralWork)
        {
            if (facilities == null) throw new ArgumentNullException(nameof(facilities));
            selected = -1;
            if (facilities.Count == 0 || !workforce.TryGet(workerId, out var worker) ||
                !(acceptHeldCargo ? worker.CanYieldForSurvivalCare : worker.CanYieldForCare)) return false;
            var travel = workforce.System.Travel;
            var policy = worker.Navigation.Policy.WithCellAccess(accessScope);
            var routes = facilities.Count > 1 ? new WorkerNavigation.RouteQuery(travel.Navigation, policy, deferFirstSearch: true) : null;
            serviceCandidates.Clear();
            for (int i = 0; i < facilities.Count; i++)
            {
                if (!travel.TryReadApproach(facilities[i], out var target)) continue;
                var area = new WorkArea(target.Origin, target.Shape).WithBodyHeightSideApproaches();
                long lower = long.MaxValue;
                for (int stand = 0; stand < area.GetStandCount(policy); stand++)
                    lower = Math.Min(lower, travel.Navigation.MinimumRouteCost(worker.Cell, area.Stand(stand, policy), policy));
                serviceCandidates.Add((i, target, lower));
            }
            serviceCandidates.Sort(CompareServiceCost);
            long best = long.MaxValue;
            foreach (var candidate in serviceCandidates)
            {
                if (candidate.Lower > best) break;
                if (candidate.Lower == best && candidate.Index > selected) continue;
                // Preserve the original input-order tie break even though cheap bounds run first.
                long limit = best == long.MaxValue || candidate.Index > selected ? best : best + 1;
                if (!worker.Navigation.TryPlanActivityFacility(travel, candidate.Target, false, out long cost, routeQuery: routes, costLimit: limit, accessScope: accessScope) ||
                    cost > best || cost == best && candidate.Index > selected) continue;
                selected = candidate.Index; best = cost;
            }
            return selected >= 0;
        }

        private bool PlanFacility(string workerId, string facilityId, bool begin, out long cost, bool acceptHeldCargo = false, bool requireSameRoom = false, TraversalAccessScope accessScope = TraversalAccessScope.GeneralWork)
        {
            cost = 0;
            return workforce.TryGet(workerId, out var worker) &&
                (begin ? worker.CanApproachActivity(acceptHeldCargo) : acceptHeldCargo ? worker.CanYieldForSurvivalCare : worker.CanYieldForCare) &&
                workforce.System.Travel.TryReadApproach(facilityId, out var target) &&
                worker.Navigation.TryPlanActivityFacility(workforce.System.Travel, target, begin, out cost, requireSameRoom, accessScope: accessScope);
        }

        public bool TryPlanNearbyActivityFacility(string workerId, string facilityId, int maximumCells, out long cost,
            bool acceptHeldCargo = false, TraversalAccessScope accessScope = TraversalAccessScope.GeneralWork)
        {
            cost = 0;
            return maximumCells > 0 && workforce.TryGet(workerId, out var worker) &&
                (acceptHeldCargo ? worker.CanYieldForSurvivalCare : worker.CanApproachActivity(false)) &&
                workforce.System.Travel.TryReadApproach(facilityId, out var target) &&
                worker.Navigation.TryPlanActivityFacility(workforce.System.Travel, target, false, out cost,
                    costLimit: (long)maximumCells * worker.Navigation.Policy.WalkCost, accessScope: accessScope);
        }
        public MovementResult ApproachStationInRoom(string id, string facilityId, double seconds) =>
            ApproachFacility(id, facilityId, seconds, acceptHeldCargo: false, requireSameRoom: true);

        public MovementResult TryApproachFacilityForActivity(string id, string facilityId, double seconds, bool acceptHeldCargo = false, bool requireSameRoom = false, TraversalAccessScope accessScope = TraversalAccessScope.GeneralWork) =>
            ApproachFacility(id, facilityId, seconds, acceptHeldCargo, requireSameRoom, accessScope);

        private MovementResult ApproachFacility(string id, string facilityId, double seconds, bool acceptHeldCargo, bool requireSameRoom, TraversalAccessScope accessScope = TraversalAccessScope.GeneralWork)
        {
            if (!double.IsFinite(seconds) || seconds < 0) throw new ArgumentOutOfRangeException(nameof(seconds));
            if (!workforce.TryGet(id, out var worker) || !worker.CanApproachActivity(acceptHeldCargo)) return MovementResult.Interrupted;
            if (workforce.System.Travel.TryReadApproach(facilityId, out var facility))
                return worker.Navigation.ApproachForActivity(workforce.System.Travel, facility, seconds, requireSameRoom, accessScope);
            worker.Navigation.StopActivityMovement();
            return MovementResult.Unreachable;
        }

        public void StopActivityMovement(string id)
        {
            if (workforce.TryGet(id, out var worker) && worker.Escort == null) worker.Navigation.StopActivityMovement();
        }

        public bool TryAssignAvailableWork(string id, FieldWork allowed) =>
            TryAssignAvailableWork(id, allowed, long.MaxValue);

        public bool TryAssignAvailableWork(string id, FieldWork allowed, long haulCostLimit)
        {
#if DUNGEONSTORY_GRID_RENDERED_QA
            long begin = System.Diagnostics.Stopwatch.GetTimestamp();
            var navigation = workforce.System.Travel.Navigation;
            long route = navigation.RouteCpu.Ticks;
#endif
            bool assigned = workforce.TryGet(id, out var worker) && worker.AssignAvailableWork(allowed, haulCostLimit);
#if DUNGEONSTORY_GRID_RENDERED_QA
            workforce.System.RecordJobSelection(System.Diagnostics.Stopwatch.GetTimestamp() - begin, navigation.RouteCpu.Ticks - route);
#endif
            return assigned;
        }

    }
}
