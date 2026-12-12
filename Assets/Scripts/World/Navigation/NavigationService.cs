using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using DungeonStory.World.Environment;
using DungeonStory.World.Spatial;
using WorldGrid = DungeonStory.World.Spatial.Grid;

namespace DungeonStory.World.Navigation
{
    //////////////////////////////
    // 타입 정의 영역
    //////////////////////////////
    [DungeonStory.World.Loading.PrepareOnWorldLoad(nameof(SearchRoutes), nameof(FindPath), nameof(FindNearest), nameof(MapRoutes), nameof(Search), nameof(BuildPath), nameof(Push), nameof(Pop), nameof(CheapestWaypoint), nameof(GetCurrentContext), nameof(IsPathCurrent), nameof(GetTraversalRevision))]
    public sealed class NavigationService
    {
#if DUNGEONSTORY_GRID_RENDERED_QA
        private static readonly Unity.Profiling.ProfilerMarker FindPathProfile = new("Navigation.FindPath");
        private static readonly Unity.Profiling.ProfilerMarker CostsProfile = new("Navigation.FindReachableCosts");
        private static readonly Unity.Profiling.ProfilerMarker MapRoutesProfile = new("Navigation.MapRoutes");
#endif
        private readonly WorldGrid grid;
        private ITraversalCellAccess cellAccess;
        public void BindCellAccess(ITraversalCellAccess access)
        {
            RequireIdleSearch();
            if (access == null) throw new ArgumentNullException(nameof(access));
            if (cellAccess != null && !ReferenceEquals(cellAccess, access)) throw new InvalidOperationException("Cell access is already bound.");
            if (cellAccess != null) return;
            cellAccess = access; Revision++; recentPaths.Clear(); retainedSteps = 0;
        }
        private bool AllowsCell(CellCoord cell, TraversalPolicy policy) => cellAccess == null || policy.ResidentId == null ||
            cellAccess.Allows(policy.ResidentId, cell, policy.CellAccessScope);
        private bool AllowsDestination(CellCoord cell, TraversalPolicy policy) => cellAccess == null || policy.ResidentId == null ||
            cellAccess.Allows(policy.ResidentId, cell, policy.CellAccessScope == TraversalAccessScope.CareReturn ? TraversalAccessScope.GeneralWork : policy.CellAccessScope);
        private bool AllowsStep(TraversalStep step, TraversalPolicy policy)
        {
            if (policy.CellAccessScope == TraversalAccessScope.CareReturn)
                return cellAccess == null || policy.ResidentId == null || cellAccess.Allows(policy.ResidentId, step.To, TraversalAccessScope.Survey);
            if (AllowsCell(step.To, policy)) return true;
            return policy.CellAccessScope == TraversalAccessScope.GeneralWork && !AllowsCell(step.From, policy) &&
                cellAccess.Allows(policy.ResidentId, step.To, TraversalAccessScope.Survey);
        }
        private readonly TraversalRules rules;
        private readonly HashSet<BoundaryCoord> stairOpenings = new();
        private readonly HashSet<CellCoord> slopeSupports = new();
        private readonly List<TraversalLink> slopes = new();
        private long slopeGridRevision = -1, slopeLinkRevision = -1;
        private bool HasSlopeSupport(CellCoord cell)
        {
            if (slopes.Count == 0) return false;
            if (slopeGridRevision != grid.StandingRevision || slopeLinkRevision != Revision)
            {
                slopeSupports.Clear();
                // Sorted bottom-up, each segment can be supported by ground or the previous segment.
                foreach (var slope in slopes)
                {
                    var lower = slope.From.Y < slope.To.Y ? slope.From : slope.To;
                    var upper = slope.From.Y > slope.To.Y ? slope.From : slope.To;
                    if (rules.HasGroundSupport(lower) || slopeSupports.Contains(lower)) slopeSupports.Add(upper);
                }
                slopeGridRevision = grid.StandingRevision; slopeLinkRevision = Revision;
            }
            return slopeSupports.Contains(cell);
        }
        public bool HasSlopeAt(CellCoord cell)
        {
            if (!grid.Contains(cell)) return false;
            var entries = linksFrom[Index(cell)];
            if (entries != null) foreach (var link in entries) if (link.IsSlope) return true;
            return false;
        }
        private bool HasSlopeBetween(CellCoord from, CellCoord to)
        {
            if (!grid.Contains(from)) return false;
            var entries = linksFrom[Index(from)];
            if (entries != null) foreach (var link in entries)
                if (link.IsSlope && (link.From == from && link.To == to || link.Bidirectional && link.To == from && link.From == to)) return true;
            return false;
        }
        public bool IsStairOpening(BoundaryCoord edge) => stairOpenings.Contains(edge);
        private void RebuildStairOpenings()
        {
            stairOpenings.Clear();
            foreach (var link in links.Values)
                if (link.Kind == TraversalKind.Stairs)
                    for (int y = Math.Min(link.From.Y, link.To.Y) + 1; y <= Math.Max(link.From.Y, link.To.Y); y++)
                    {
                        long start = (long)link.StairColumnAt(y) - (link.OpeningWidth - 1) / 2;
                        for (int x = (int)Math.Max(0, start); x < Math.Min(grid.Width, start + link.OpeningWidth); x++)
                            stairOpenings.Add(new BoundaryCoord(x, y, BoundaryAxis.Horizontal));
                    }
        }
        private readonly EnvironmentQuery environment;
        private readonly bool geometryOnly;
        private readonly Dictionary<string, TraversalLink> links = new Dictionary<string, TraversalLink>(StringComparer.Ordinal);
        private readonly List<TraversalLink>[] linksFrom;
        private readonly List<TraversalLink>[] incomingOneWay;
        private readonly long[] costs;
        private readonly List<int> touched = new List<int>();
        private readonly TraversalStep[] previous;
        private BoundaryCoord?[] passageObstacles;
        private readonly List<OpenNode> heap = new List<OpenNode>();
        private bool searching;
        private bool motionBound;
        public LedgeMotionDefinition LedgeMotion => rules.LedgeMotion;
        public void BindLedgeMotion(LedgeMotionDefinition definition)
        {
            RequireIdleSearch();
            if(definition==null)throw new ArgumentNullException(nameof(definition));
            if(motionBound && !ReferenceEquals(definition,rules.LedgeMotion))throw new InvalidOperationException("Ledge motion is already bound.");
            if(motionBound)return;
            rules.LedgeMotion=definition;motionBound=true;Revision++;
            recentPaths.Clear();retainedSteps=0;
        }
        private int UnitLowerBound(TraversalPolicy policy)
        {
            int walking = Math.Min(50, slopes.Count > 0 ? (int)(TraversalRules.SlopeCost(policy) / 2) : policy.WalkCost);
            return Math.Min(walking, Math.Min(Math.Min(policy.WalkCost, minimumLinkCostPerCell),
                policy.CanStepLedges ? (int)Math.Min(int.MaxValue, rules.LedgeCost(policy) / 2) : int.MaxValue));
        }
        private long[] waypointInbound = Array.Empty<long>();
        private readonly HashSet<int> pendingWaypoints = new();
        private readonly Predicate<CellCoord> reachedLastWaypoint;
        private bool selectingWaypoint;
        // A bounded pool of immutable A* results for repeated supply and worksite trips.
        // Count the path length as well as the entry so long routes cannot grow the pool unbounded.
        private const int RecentStepBudget = 4096;
        private readonly Dictionary<(int start, int end, TraversalPolicy policy), PathResult> recentPaths = new();
        private int retainedSteps;
        private long pathGridRevision = -1, pathLinkRevision = -1;
        // Weak policy keys bound tracker lifetime to actual policy users, including the bounded path pool.
        private readonly ConditionalWeakTable<TraversalPolicy, PolicyState> policyStates = new();
        private long contextRevision;
        private sealed class PathContext
        {
            internal readonly long Revision;
            internal PathContext(long revision) => Revision = revision;
        }
        private sealed class PolicyState
        {
            internal long Grid = -1, Links = -1, Medium = -1, Access = -1, AdditionalCost = -1;
            internal readonly long[] Channels;
            internal PathContext Context;
            internal PolicyState(int channels) => Channels = channels == 0 ? Array.Empty<long>() : new long[channels];
        }
#if DUNGEONSTORY_GRID_RENDERED_QA
        private long routeTicks, searchCount;
        public (long Ticks, long Searches) RouteCpu => (routeTicks, searchCount);
#endif
        private int minimumLinkCostPerCell = int.MaxValue;
        public long ExpandedNodes { get; private set; }
        public IReadOnlyCollection<TraversalLink> Links => links.Values;
        public long Revision { get; private set; }
        internal NavigationService(WorldGrid grid, EnvironmentQuery environment)
        {
            this.grid = grid; this.environment = environment; rules = new TraversalRules(grid, environment);
            rules.StairOpening = IsStairOpening;
            rules.SlopeSupport = HasSlopeSupport;
            rules.SlopeBetween = HasSlopeBetween;
            geometryOnly = environment == null;
            costs = new long[grid.CellCount]; Array.Fill(costs, -1L);
            previous = new TraversalStep[grid.CellCount];
            linksFrom = new List<TraversalLink>[grid.CellCount];
            incomingOneWay = new List<TraversalLink>[grid.CellCount];
            reachedLastWaypoint = ReachedLastWaypoint;
        }

        public void BindMedium(ITraversalMedium medium)
        {
            RequireIdleSearch();
            rules.BindMedium(medium);
            recentPaths.Clear(); retainedSteps = 0;
        }

        public bool TryGetSwimmingSurface(CellCoord cell, out float waterline) => rules.TryGetSwimmingSurface(cell, out waterline);

        internal bool TryAddLink(TraversalLink link, out GridFailure failure)
        {
            RequireIdleSearch();
            failure = GridFailure.None;
            if (link == null) { failure = GridFailure.InvalidRequest; return false; }
            if (!grid.Contains(link.From) || !grid.Contains(link.To)) { failure = GridFailure.OutOfBounds; return false; }
            if (links.ContainsKey(link.Id)) { failure = GridFailure.DuplicateId; return false; }
            if (link.IsSlope)
            {
                if (!grid.TryGetCell(link.From, out var fromCell) || !grid.TryGetCell(link.To, out var toCell) ||
                    fromCell.Area == CellArea.Blocked || toCell.Area == CellArea.Blocked)
                { failure = GridFailure.NotBuildable; return false; }
                foreach (var existing in slopes)
                    if (Math.Min(existing.From.X, existing.To.X) == Math.Min(link.From.X, link.To.X) &&
                        Math.Min(existing.From.Y, existing.To.Y) == Math.Min(link.From.Y, link.To.Y))
                    { failure = GridFailure.Occupied; return false; }
                slopes.Add(link);
                slopes.Sort((a, b) => Math.Min(a.From.Y, a.To.Y).CompareTo(Math.Min(b.From.Y, b.To.Y)));
            }
            links.Add(link.Id, link); Add(link.From); if (link.Bidirectional) Add(link.To);
            else
            {
                int destination = Index(link.To);
                var incoming = incomingOneWay[destination] ??= new List<TraversalLink>();
                incoming.Add(link);
            }
            minimumLinkCostPerCell = Math.Min(minimumLinkCostPerCell, LinkCostPerCell(link));
            RebuildStairOpenings(); Revision++; return true;
            void Add(CellCoord cell)
            {
                int index = Index(cell);
                var entries = linksFrom[index] ??= new List<TraversalLink>();
                entries.Add(link);
            }
        }
        internal bool TryRemoveLink(string id, out GridFailure failure)
        {
            RequireIdleSearch();
            failure = GridFailure.None;
            if (id == null || !links.TryGetValue(id, out var link)) { failure = GridFailure.NotFound; return false; }
            linksFrom[Index(link.From)].Remove(link); if (link.Bidirectional) linksFrom[Index(link.To)].Remove(link);
            else
            {
                var incoming = incomingOneWay[Index(link.To)];
                incoming.Remove(link);
                if (incoming.Count == 0) incomingOneWay[Index(link.To)] = null;
            }
            links.Remove(id);
            if (link.IsSlope) slopes.Remove(link);
            if (LinkCostPerCell(link) == minimumLinkCostPerCell)
            {
                minimumLinkCostPerCell = int.MaxValue;
                foreach (var remaining in links.Values) minimumLinkCostPerCell = Math.Min(minimumLinkCostPerCell, LinkCostPerCell(remaining));
            }
            RebuildStairOpenings(); Revision++; return true;
        }
        private static long Manhattan(CellCoord a, CellCoord b) => Math.Abs((long)a.X - b.X) + Math.Abs((long)a.Y - b.Y);
        private static int LinkCostPerCell(TraversalLink link) => link.IsSlope ? int.MaxValue : (int)(link.Cost / Manhattan(link.From, link.To));
        public bool CanPlanStairLink(TraversalLink link,TraversalPolicy policy) => rules.CanPlanStairLink(link,policy);
        public bool CanFitBody(CellCoord cell,TraversalPolicy policy) => rules.HasBodyClearance(cell,policy);
        public bool CanFitForcedBody(double x,double y,TraversalPolicy policy)=>rules.CanFitForcedBody(x,y,policy);
        public bool CanSweepForcedHorizontal(double fromX,double toX,double footY,TraversalPolicy policy)=>rules.CanSweepForcedHorizontal(fromX,toX,footY,policy);
        public bool IsInsideForcedMedium(double x,double y)=>rules.IsInsideForcedMedium(x,y);
        public bool TryReadForcedWaterLanding(double x,double fromY,double toY,out double surface,out double depth)=>rules.TryReadForcedWaterLanding(x,fromY,toY,out surface,out depth);
        public bool HasMotionSupport(CellCoord cell,TraversalPolicy policy) => rules.HasMotionSupport(cell,policy);
        public bool CanCrossForcedMotion(CellCoord from,CellCoord to,TraversalPolicy policy) => rules.CanCrossForcedMotion(from,to,policy);

        public bool CanOccupy(CellCoord cell, TraversalPolicy policy)
        {
            RequirePolicy(policy);
            return AllowsDestination(cell, policy) && rules.CanOccupy(cell, policy);
        }
        internal bool CanEnterFromOutside(CellCoord cell, TraversalPolicy policy)
        { RequirePolicy(policy); return rules.CanEnterFromOutside(cell, policy); }

        public bool TryPlanEntrance(CellCoord entry, TraversalPolicy policy, IBoundaryPassagePlan plan,
            out BoundaryCoord? obstacle, out long extraCost)
        {
            if (plan == null) throw new ArgumentNullException(nameof(plan));
            RequirePolicy(policy);
            RequireIdleSearch();
            obstacle = null; extraCost = 0;
            if (!grid.Contains(entry) || entry.X != 0 && entry.X != grid.Width - 1 ||
                !CanOccupy(entry, policy) || !rules.AllowsEnvironment(entry, policy)) return false;
            if (rules.CanEnterFromOutside(entry, policy)) return true;
            searching = true;
            try
            {
                long revision = grid.Revision, mediumRevision = rules.MediumRevision, accessRevision = cellAccess?.Revision ?? -1;
                bool accepted = rules.TryPlanBodyCrossing(entry.X == 0 ? 0 : grid.Width, entry.Y, policy, plan,
                    out _, out var blocked, out long cost);
                if (revision != grid.Revision || mediumRevision != rules.MediumRevision || accessRevision != (cellAccess?.Revision ?? -1))
                    throw new InvalidOperationException("Grid changed during an entrance passage query.");
                if (!accepted) return false;
                obstacle = blocked; extraCost = cost;
                return true;
            }
            finally { searching = false; }
        }

        public bool CanInteractAcross(CellCoord from, CellCoord target, TraversalPolicy policy)
        {
            RequirePolicy(policy);
            return CanOccupy(from, policy) && CanReachAcross(from, target, policy);
        }

        // An arm can reach through clear air without standing on the intermediate cell.
        internal bool CanReachAcross(CellCoord from, CellCoord target, TraversalPolicy policy)
        {
            if (!grid.Contains(from) || !grid.Contains(target) || !AllowsDestination(target, policy)) return false;
            if (!grid.TryGetCell(from, out var cell) || cell.Area == CellArea.Blocked) return false;
            long dx = (long)target.X - from.X, dy = (long)target.Y - from.Y;
            if (Math.Abs(dx) + Math.Abs(dy) != 1) return false;
            var edge = dx != 0 ? new BoundaryCoord(Math.Max(from.X, target.X), from.Y, BoundaryAxis.Vertical)
                : new BoundaryCoord(from.X, Math.Max(from.Y, target.Y), BoundaryAxis.Horizontal);
            var boundary = grid.GetBoundary(edge);
            return boundary.Kind == BoundaryKind.Open || boundary.Kind == BoundaryKind.OpenDoor &&
                policy.CanPass(boundary);
        }

        public bool TryGetStepCost(TraversalStep step, TraversalPolicy policy, out long cost)
        {
            cost = 0;
            if (!TryReadCurrentTravelTime(step, policy, out long travelTime)) return false;
            if (!rules.TryGetRouteCost(step.To, policy, travelTime, out cost)) throw new OverflowException("Traversal step cost exceeds Int64.");
            return true;
        }

        public bool TryGetStepDuration(TraversalStep step, TraversalPolicy policy, out double gameSeconds)
        {
            gameSeconds = 0;
            if (!TryReadCurrentTravelTime(step, policy, out long travelTime)) return false;
            gameSeconds = travelTime / 100.0;
            return true;
        }

        public bool IsStepCurrent(TraversalStep step, TraversalPolicy policy) => TryReadCurrentTravelTime(step, policy, out _);

        private bool TryReadCurrentTravelTime(TraversalStep step, TraversalPolicy policy, out long travelTime)
        {
            travelTime = 0;
            RequirePolicy(policy);
            if (step.Link != null && (!links.TryGetValue(step.Link.Id, out var current) || !ReferenceEquals(current, step.Link))) return false;
            return AllowsStep(step, policy) && rules.CanDepart(step.From, policy) && rules.TryReadTravelTimeFromOccupied(step, policy, out travelTime);
        }
        //////////////////////////////
        // 탐색 API 영역
        //////////////////////////////
        // The same admissible bound used by A*. A cheap portal may reduce it to zero.
        public long MinimumRouteCost(CellCoord from, CellCoord to, TraversalPolicy policy)
        {
            RequirePolicy(policy);
            return Manhattan(from, to) * UnitLowerBound(policy);
        }
        private void RequirePolicy(TraversalPolicy policy)
        {
            if (policy == null) throw new ArgumentNullException(nameof(policy));
            if (geometryOnly && (!policy.EnvironmentCosts.IsEmpty || !policy.EnvironmentLimits.IsEmpty))
                throw new ArgumentException("Geometry navigation requires a policy without environmental limits or costs.", nameof(policy));
        }

        // A query token scoped to this navigation owner and this immutable policy.
        // Unrelated environment channels never participate in its validity.
        public long GetTraversalRevision(TraversalPolicy policy) => GetCurrentContext(policy).Revision;
        public bool IsPathCurrent(PathResult path, TraversalPolicy policy) =>
            path != null && ReferenceEquals(path.Context, GetCurrentContext(policy));

        private PathContext GetCurrentContext(TraversalPolicy policy)
        {
            RequirePolicy(policy);
            if (!policyStates.TryGetValue(policy, out var state))
            {
                state = new PolicyState(policy.EnvironmentCosts.Length + policy.EnvironmentLimits.Length);
                policyStates.Add(policy, state);
            }
            bool changed = state.Context == null || state.Grid != grid.TraversalRevision || state.Links != Revision || state.Medium != rules.MediumRevision || state.Access != (policy.ResidentId == null ? -1 : cellAccess?.Revision ?? -1) || state.AdditionalCost != (policy.AdditionalCost?.Revision ?? 0);
            int index = 0;
            foreach (var band in policy.EnvironmentCosts)
                if (state.Channels[index++] != environment.GetChannelRevision(band.Channel)) changed = true;
            foreach (var limit in policy.EnvironmentLimits)
                if (state.Channels[index++] != environment.GetChannelRevision(limit.Channel)) changed = true;
            if (!changed) return state.Context;
            // An extension failure cannot leave a partially refreshed vector attached to an old token.
            state.Context = null;
            index = 0;
            foreach (var band in policy.EnvironmentCosts) state.Channels[index++] = environment.GetChannelRevision(band.Channel);
            foreach (var limit in policy.EnvironmentLimits) state.Channels[index++] = environment.GetChannelRevision(limit.Channel);
            state.Access = policy.ResidentId == null ? -1 : cellAccess?.Revision ?? -1;
            state.Grid = grid.TraversalRevision; state.Links = Revision; state.Medium = rules.MediumRevision; state.AdditionalCost = policy.AdditionalCost?.Revision ?? 0;
            return state.Context = new PathContext(++contextRevision);
        }

        // Returns the earliest minimum-cost stop on a directed start -> stop -> goal journey.
        // Distances are needed only for the offered stops. Do not allocate a path per pair.
        public int CheapestWaypoint(CellCoord start, CellCoord goal, TraversalPolicy policy, IReadOnlyList<CellCoord> stops)
        {
            if (policy == null || stops == null) throw new ArgumentNullException(policy == null ? nameof(policy) : nameof(stops));
            RequirePolicy(policy);
            // Check before reading candidates or touching scratch: a route predicate may call this API.
            RequireIdleSearch();
            if (selectingWaypoint) throw new InvalidOperationException("Cannot reenter waypoint selection.");
            selectingWaypoint = true;
            try { return SelectWaypoint(start, goal, policy, stops); }
            finally { pendingWaypoints.Clear(); selectingWaypoint = false; }
        }

        private int SelectWaypoint(CellCoord start, CellCoord goal, TraversalPolicy policy, IReadOnlyList<CellCoord> stops)
        {
            if (stops.Count == 0 || !rules.CanDepart(start, policy) || !CanOccupy(goal, policy)) return -1;
            int winner = -1;
            long best = long.MaxValue;
            if (stops.Count <= 2)
            {
                for (int i = 0; i < stops.Count; i++)
                {
                    var first = FindPath(start, stops[i], policy);
                    if (first.Status != PathStatus.Success || first.Cost >= best) continue;
                    var last = FindPath(stops[i], goal, policy);
                    if (last.Status == PathStatus.Success && BetterWaypointCost(first.Cost, last.Cost, best))
                    { best = first.Cost + last.Cost; winner = i; }
                }
                return winner;
            }
            if (waypointInbound.Length < stops.Count) Array.Resize(ref waypointInbound, stops.Count);
            for (int i = 0; i < stops.Count; i++)
                if (CanOccupy(stops[i], policy)) pendingWaypoints.Add(Index(stops[i]));
            if (pendingWaypoints.Count == 0) return -1;
            Search(start, null, policy, reachedLastWaypoint);
            pendingWaypoints.Clear();
            for (int i = 0; i < stops.Count; i++)
            {
                waypointInbound[i] = grid.Contains(stops[i]) ? costs[Index(stops[i])] : -1;
                if (waypointInbound[i] >= 0) pendingWaypoints.Add(Index(stops[i]));
            }
            if (pendingWaypoints.Count == 0) return -1;
            Search(goal, null, policy, reachedLastWaypoint, reverse: true);
            for (int i = 0; i < stops.Count; i++)
                if (waypointInbound[i] >= 0 && BetterWaypointCost(waypointInbound[i], costs[Index(stops[i])], best))
                { best = waypointInbound[i] + costs[Index(stops[i])]; winner = i; }
            return winner;
        }

        private bool ReachedLastWaypoint(CellCoord cell) => pendingWaypoints.Remove(Index(cell)) && pendingWaypoints.Count == 0;
        private static bool BetterWaypointCost(long first, long last, long best) => last >= 0 && first < best && last < best - first;

        private CellCoord?[] terrainObstacles;
        public bool TryReadPlannedWalkCost(TraversalStep step,TraversalPolicy policy,out long cost)
        {cost=0;return AllowsStep(step,policy)&&rules.TryReadSupportedWalk(step,policy,out cost);}
        public bool TryReadPlannedStairCost(TraversalLink link,TraversalPolicy policy,out long cost)
        {cost=0;return rules.CanPlanStairLink(link,policy)&&rules.TryGetRouteCost(link.To,policy,link.Cost,out cost);}
        public bool TryPlanTerrainPassage(CellCoord start,CellCoord goal,TraversalPolicy policy,ITerrainPassagePlan plan,out TerrainPassageRoute result)
        {
            result=null;if(plan==null)throw new ArgumentNullException(nameof(plan));RequirePolicy(policy);RequireIdleSearch();
            if(!grid.Contains(start)||!grid.Contains(goal)||!rules.CanDepart(start,policy)||!CanOccupy(goal,policy))return false;
            terrainObstacles??=new CellCoord?[grid.CellCount];
            Search(start,goal,policy,terrainPlan:plan);
            long total=costs[Index(goal)];if(total<0)return false;
            CellCoord? obstacle=null;CellCoord approachEnd=default;var work=new HashSet<CellCoord>();
            for(var cell=goal;cell!=start;)
            {
                int index=Index(cell);var step=previous[index];
                if(terrainObstacles[index].HasValue)
                {
                    obstacle=terrainObstacles[index];approachEnd=step.From;
                    for(int h=0;h<policy.StandingHeightCells&&step.To.Y+h<grid.Height;h++)
                    {var body=new CellCoord(step.To.X,step.To.Y+h);if(grid.TryGetCell(body,out var data)&&data.Area==CellArea.Blocked&&plan.TryRead(body,out _,out _))work.Add(body);}
                }
                cell=step.From;
            }
            if(!obstacle.HasValue)return false;
            var approach=FindPath(start,approachEnd,policy);if(approach.Status!=PathStatus.Success)return false;
            result=new TerrainPassageRoute(approach,obstacle.Value,goal,total,new List<CellCoord>(work).ToArray());return true;
        }

        public PathResult FindPath(CellCoord start, CellCoord goal, TraversalPolicy policy)
        {
#if DUNGEONSTORY_GRID_RENDERED_QA
            using var profile = FindPathProfile.Auto();
#endif
            RequirePolicy(policy);
            var context = GetCurrentContext(policy);
            if (!grid.Contains(start) || !grid.Contains(goal)) return new PathResult(PathStatus.OutOfBounds, start, context: context);
            if (start == goal) return new PathResult(CanOccupy(start, policy) ? PathStatus.Success : PathStatus.Blocked, start, context: context);
            var key = (start: Index(start), end: Index(goal), policy);
            if (TryReadRecentPath(key, context, out var known)) return known;
            // A cached route already verified both endpoints under these grid/link revisions.
            if (!rules.CanDepart(start, policy) || !CanOccupy(goal, policy)) return new PathResult(PathStatus.Blocked, start, context: context);
            Search(start, goal, policy);
            var result = costs[key.end] < 0 ? new PathResult(PathStatus.Unreachable, start, context: context) : BuildPath(start, goal, context);
            if (result.Steps.Count < RecentStepBudget)
            {
                int size = result.Steps.Count + 1;
                if (size > RecentStepBudget - retainedSteps) { recentPaths.Clear(); retainedSteps = 0; }
                recentPaths.Add(key, result);
                retainedSteps += size;
            }
            return result;
        }

        // Returns false when the selected route needs no virtual opening or the destination is unreachable.
        public bool TryPlanBoundaryPassage(CellCoord start, CellCoord goal, TraversalPolicy policy, IBoundaryPassagePlan plan,
            out BoundaryPassageRoute result)
        {
            if (plan == null) throw new ArgumentNullException(nameof(plan));
            RequirePolicy(policy);
            RequireIdleSearch();
            result = null;
            if (!grid.Contains(start) || !grid.Contains(goal) || start == goal ||
                !rules.CanDepart(start, policy) || !CanOccupy(goal, policy)) return false;
            passageObstacles ??= new BoundaryCoord?[grid.CellCount];
            Search(start, goal, policy, passagePlan: plan);
            long total = costs[Index(goal)];
            if (total < 0) return false;

            BoundaryCoord? obstacle = null;
            CellCoord approachEnd = default;
            // Walking backward leaves the first blocked crossing as the final selected obstacle.
            // The virtual steps stay in search scratch and never enter a public PathResult.
            for (CellCoord cell = goal; cell != start;)
            {
                int index = Index(cell);
                var step = previous[index];
                if (passageObstacles[index].HasValue)
                { obstacle = passageObstacles[index]; approachEnd = step.From; }
                cell = step.From;
            }
            if (!obstacle.HasValue) return false;
            var approach = FindPath(start, approachEnd, policy);
            if (approach.Status != PathStatus.Success) return false;
            result = new BoundaryPassageRoute(approach, obstacle.Value, goal, total);
            return true;
        }

        private bool TryReadRecentPath((int start, int end, TraversalPolicy policy) key, object context, out PathResult known)
        {
            known = null;
            if (searching) return false;
            if (pathGridRevision != grid.TraversalRevision || pathLinkRevision != Revision)
            {
                recentPaths.Clear(); retainedSteps = 0;
                pathGridRevision = grid.TraversalRevision; pathLinkRevision = Revision;
            }
            if (!recentPaths.TryGetValue(key, out known)) return false;
            if (ReferenceEquals(known.Context, context)) return true;
            recentPaths.Remove(key); retainedSteps -= known.Steps.Count + 1;
            known = null; return false;
        }

        public bool TryGetPathCost(CellCoord start, CellCoord goal, TraversalPolicy policy, out long cost)
        {
            // Repeated activity probes also rely on cached failures. A bare cost
            // search discarded that cache and repeated unreachable searches every tick.
            // Share the existing bounded path cache, including the subsequent move.
            var path = FindPath(start, goal, policy);
            cost = path.Status == PathStatus.Success ? path.Cost : 0;
            return path.Status == PathStatus.Success;
        }

        public bool TryFindNearestPosition(CellCoord start, TraversalPolicy policy, Predicate<CellCoord> matches,
            out CellCoord destination, Predicate<CellCoord> allowed = null) =>
            FindNearestPosition(start, policy, matches, out destination, allowed) == PathStatus.Success;

        private PathStatus FindNearestPosition(CellCoord start, TraversalPolicy policy, Predicate<CellCoord> matches,
            out CellCoord destination, Predicate<CellCoord> allowed)
        {
            RequirePolicy(policy);
            if (matches == null) throw new ArgumentNullException(nameof(matches));
            destination = default;
            if (!grid.Contains(start)) return PathStatus.OutOfBounds;
            if (!rules.CanDepart(start, policy)) return PathStatus.Blocked;
            var reached = allowed == null ? Search(start, null, policy, matches) :
                SearchNearestRestricted(start, policy, matches, allowed);
            if (!reached.HasValue) return PathStatus.Unreachable;
            destination = reached.Value; return PathStatus.Success;
        }

        private CellCoord? SearchNearestRestricted(CellCoord start, TraversalPolicy policy,
            Predicate<CellCoord> matches, Predicate<CellCoord> allowed) =>
            Search(start, null, policy, cell => allowed(cell) && matches(cell), allowed: allowed);

        // Read-only exit condition, evaluated in ascending traversable cost. Do not edit the world from the predicate.
        public PathResult FindNearest(CellCoord start, TraversalPolicy policy, Predicate<CellCoord> matches, out CellCoord destination)
        {
            RequirePolicy(policy);
            if (policy == null || matches == null) throw new ArgumentNullException(policy == null ? nameof(policy) : nameof(matches));
            var context = GetCurrentContext(policy);
            var status = FindNearestPosition(start, policy, matches, out destination, null);
            if (status != PathStatus.Success) return new PathResult(status, start, context: context);
            return BuildPath(start, destination, context);
        }

        // Query-local restrictions never enter the shared path cache. The departure cell may be forbidden,
        // so an actor can leave it; every subsequent arrival must satisfy the current predicate.
        public PathResult FindPathAvoiding(CellCoord start, CellCoord goal, TraversalPolicy policy, Predicate<CellCoord> allowed)
        {
            if (allowed == null) throw new ArgumentNullException(nameof(allowed));
            RequirePolicy(policy);
            var context = GetCurrentContext(policy);
            if (!grid.Contains(start) || !grid.Contains(goal)) return new PathResult(PathStatus.OutOfBounds, start, context: context);
            if (!allowed(goal) || !rules.CanDepart(start, policy) || !CanOccupy(goal, policy))
                return new PathResult(PathStatus.Blocked, start, context: context);
            Search(start, goal, policy, allowed: allowed);
            return costs[Index(goal)] < 0 ? new PathResult(PathStatus.Unreachable, start, context: context) : BuildPath(start, goal, context);
        }

        public PathResult FindNearestAvoiding(CellCoord start, TraversalPolicy policy, Predicate<CellCoord> matches,
            Predicate<CellCoord> allowed, out CellCoord destination)
        {
            if (matches == null || allowed == null) throw new ArgumentNullException(matches == null ? nameof(matches) : nameof(allowed));
            RequirePolicy(policy);
            var context = GetCurrentContext(policy);
            var status = FindNearestPosition(start, policy, matches, out destination, allowed);
            if (status != PathStatus.Success) return new PathResult(status, start, context: context);
            return BuildPath(start, destination, context);
        }

        private PathResult BuildPath(CellCoord start, CellCoord goal, object context)
        {
            if (start == goal) return new PathResult(PathStatus.Success, start, context: context);
            var steps = new List<TraversalStep>();
            for (CellCoord cell = goal; cell != start;)
            { TraversalStep step = previous[Index(cell)]; steps.Add(step); cell = step.From; }
            steps.Reverse(); return new PathResult(PathStatus.Success, start, steps, costs[Index(goal)], context);
        }
        public ReachableCosts FindReachableCosts(CellCoord start, TraversalPolicy policy)
        {
#if DUNGEONSTORY_GRID_RENDERED_QA
            using var profile = CostsProfile.Auto();
#endif
            RequirePolicy(policy);
            var result = new Dictionary<CellCoord, long>();
            if (!grid.Contains(start)) return new ReachableCosts(PathStatus.OutOfBounds, result);
            if (!rules.CanDepart(start, policy)) return new ReachableCosts(PathStatus.Blocked, result);
            Search(start, null, policy);
            foreach (int i in touched) { var cell = new CellCoord(i % grid.Width, i / grid.Width); if (AllowsDestination(cell, policy)) result.Add(cell, costs[i]); }
            return new ReachableCosts(PathStatus.Success, result);
        }
        // A snapshot for many trips sharing one endpoint. Edge costs always use the actual travel direction.
        public NavigationRoutes MapRoutes(CellCoord anchor, TraversalPolicy policy, bool towardAnchor)
            => MapRoutes(anchor, policy, towardAnchor, long.MaxValue);

        // A selection with an existing best cost only needs strictly cheaper routes.
        // Missing destinations in this snapshot can also be outside the exclusive cost limit.
        public NavigationRoutes MapRoutes(CellCoord anchor, TraversalPolicy policy, bool towardAnchor, long costLimit)
        {
#if DUNGEONSTORY_GRID_RENDERED_QA
            using var routeProfile = MapRoutesProfile.Auto();
#endif
            if (policy == null) throw new ArgumentNullException(nameof(policy));
            if (costLimit <= 0) throw new ArgumentOutOfRangeException(nameof(costLimit));
            var context = GetCurrentContext(policy);
            bool reachable = towardAnchor ? CanOccupy(anchor, policy) : rules.CanDepart(anchor, policy);
            if (reachable) Search(anchor, null, policy, reverse: towardAnchor, costLimit: costLimit);
            return new NavigationRoutes(anchor, towardAnchor, grid.Width, grid.Height,
                reachable ? touched : null, costs, previous, context,
                !towardAnchor && cellAccess != null && policy.ResidentId != null ? cell => AllowsDestination(cell, policy) : null);
        }

        private int Index(CellCoord cell) => cell.Y * grid.Width + cell.X;
        private CellCoord? Search(CellCoord start, CellCoord? goal, TraversalPolicy policy, Predicate<CellCoord> matches = null, bool reverse = false,
            Predicate<CellCoord> allowed = null, IBoundaryPassagePlan passagePlan = null, long costLimit = long.MaxValue,ITerrainPassagePlan terrainPlan=null)
        {
            RequireIdleSearch();
            searching = true;
#if DUNGEONSTORY_GRID_RENDERED_QA
            long begin = System.Diagnostics.Stopwatch.GetTimestamp();
            searchCount++;
#endif
            try
            {
                long revision = grid.Revision, mediumRevision = rules.MediumRevision, accessRevision = cellAccess?.Revision ?? -1;
                var reached = SearchRoutes(start, goal, policy, matches, reverse, allowed, passagePlan, costLimit,terrainPlan);
                if (revision != grid.Revision || mediumRevision != rules.MediumRevision || accessRevision != (cellAccess?.Revision ?? -1)) throw new InvalidOperationException("Grid changed during a route search.");
                return reached;
            }
            finally
            {
#if DUNGEONSTORY_GRID_RENDERED_QA
                routeTicks += System.Diagnostics.Stopwatch.GetTimestamp() - begin;
#endif
                searching = false;
            }
        }
        private void RequireIdleSearch()
        {
            if (searching) throw new InvalidOperationException("Cannot start a search or change traversal links during a route search.");
        }
        private CellCoord? SearchRoutes(CellCoord start, CellCoord? goal, TraversalPolicy policy, Predicate<CellCoord> matches, bool reverse,
            Predicate<CellCoord> allowed, IBoundaryPassagePlan passagePlan, long costLimit,ITerrainPassagePlan terrainPlan)
        {
            foreach (int i in touched) { costs[i] = -1; previous[i] = default; }
            touched.Clear(); heap.Clear();
            int first = Index(start); touched.Add(first); costs[first] = 0;
            if (passagePlan != null) passageObstacles[first] = null;
            if(terrainPlan!=null)terrainObstacles[first]=null;
            // Every edge pays at least this amount for each cell of Manhattan displacement.
            // A sufficiently cheap long-distance portal yields zero and ordinary Dijkstra ordering.
            int unitCost = goal.HasValue ? UnitLowerBound(policy) : 0;
            bool hasCostBands = !policy.EnvironmentCosts.IsEmpty || policy.AdditionalCost != null;
            int expanded = 0;
            HashSet<int> oversized = null;
            CellCoord? reached = null;
            Push(new OpenNode(start, 0, Heuristic(start)));
            while (heap.Count > 0)
            {
                OpenNode node = Pop();
                int index = Index(node.Cell);
                if (node.Cost != costs[index]) continue;
                expanded++;
                if (goal.HasValue && node.Cell == goal.Value || matches != null && AllowsDestination(node.Cell, policy) && matches(node.Cell) &&
                    (node.Cell != start || rules.CanOccupy(start, policy) && rules.AllowsEnvironment(start, policy)))
                {
                    reached = node.Cell;
                    break;
                }
                // A receding surface can leave an actor one cell above its support.
                // Only that unsupported departure may descend; this does not add climbing.
                var support = new CellCoord(node.Cell.X, node.Cell.Y + (reverse ? 1 : -1));
                bool falling = reverse ? rules.CanFallToSupport(support, node.Cell, policy) : rules.CanFallToSupport(node.Cell, support, policy);
                if (falling) Relax(new TraversalStep(node.Cell, support), node.Cost);
                if (!reverse && falling) continue;
                Relax(new TraversalStep(node.Cell, new CellCoord(node.Cell.X - 1, node.Cell.Y)), node.Cost);
                Relax(new TraversalStep(node.Cell, new CellCoord(node.Cell.X + 1, node.Cell.Y)), node.Cost);
                if (policy.CanStepLedges && (policy.AllowedKinds & TraversalKind.Walk) != 0 || policy.CanSwim && (policy.AllowedKinds & TraversalKind.Swim) != 0)
                {
                    Relax(new TraversalStep(node.Cell, new CellCoord(node.Cell.X - 1, node.Cell.Y - 1)), node.Cost);
                    Relax(new TraversalStep(node.Cell, new CellCoord(node.Cell.X + 1, node.Cell.Y - 1)), node.Cost);
                    Relax(new TraversalStep(node.Cell, new CellCoord(node.Cell.X - 1, node.Cell.Y + 1)), node.Cost);
                    Relax(new TraversalStep(node.Cell, new CellCoord(node.Cell.X + 1, node.Cell.Y + 1)), node.Cost);
                }
                var outgoing = linksFrom[index];
                if (outgoing != null)
                    foreach (var link in outgoing)
                        if (!reverse || link.Bidirectional) Relax(new TraversalStep(node.Cell, node.Cell == link.From ? link.To : link.From, link), node.Cost);
                var incoming = reverse ? incomingOneWay[index] : null;
                if (incoming != null)
                    foreach (var link in incoming) Relax(new TraversalStep(node.Cell, link.From, link), node.Cost);
            }
            ExpandedNodes += expanded;
            if (oversized != null && !reached.HasValue)
                foreach (int cell in oversized)
                    if (costs[cell] < 0) throw new OverflowException("Route search exceeded the representable cost range.");
            return reached;
            long Heuristic(CellCoord cell) => unitCost == 0 ? 0 : Manhattan(cell, goal.GetValueOrDefault()) * unitCost;
            void Relax(TraversalStep step, long fromCost)
            {
                if (!grid.Contains(step.To)) return;
                if (allowed != null && !allowed(step.To)) return;
                int index = Index(step.To);
                long known = costs[index];
                if (step.Link == null && step.From.X != step.To.X && policy.CanSwim &&
                    (rules.TryGetSwimmingSurface(step.From, out _) || rules.TryGetSwimmingSurface(step.To, out _)))
                    step = new TraversalStep(step.From, step.To, swimming: true);
                else if (step.IsLedge)
                    step = new TraversalStep(step.From, step.To, motion: rules.LedgeMotion);
                // Compare the physical entry lower bound after choosing the movement kind.
                long minimumStep = step.Link == null && step.From.X == step.To.X ? 50 : step.Link?.IsSlope == true ? TraversalRules.SlopeCost(policy) : step.Link?.Cost ?? (step.Kind == TraversalKind.Swim ? 3L * policy.WalkCost :
                    step.IsLedge ? rules.LedgeCost(policy) : policy.WalkCost);
                if (known >= 0 && (known <= fromCost || known - fromCost <= minimumStep)) return;
                var travel = reverse ? new TraversalStep(step.To, step.From, step.Link, step.Kind == TraversalKind.Swim,step.Motion) : step;
                if (!AllowsStep(travel, policy) || reverse && !rules.CanDepart(travel.From, policy)) return;
                BoundaryCoord? obstacle = null;
                CellCoord? terrainObstacle=null;
                if (!rules.TryReadTravelTimeFromOccupied(travel, policy, out long edgeCost))
                {
                    if(passagePlan!=null&&!reverse&&rules.TryReadPassageTravelTime(travel,policy,passagePlan,out edgeCost,out obstacle)) { }
                    else if(terrainPlan!=null&&!reverse&&rules.TryReadTerrainPassage(travel,policy,terrainPlan,out edgeCost,out terrainObstacle)) { }
                    else return;
                }
                if (hasCostBands && !rules.TryGetRouteCost(travel.To, policy, edgeCost, out edgeCost) || fromCost > long.MaxValue - edgeCost)
                {
                    if (costLimit != long.MaxValue) return;
                    if (known < 0) (oversized ??= new HashSet<int>()).Add(index);
                    return;
                }
                long candidate = fromCost + edgeCost;
                if (costLimit != long.MaxValue && candidate >= costLimit) return;
                if (known >= 0 && candidate >= known) return;
                if (known < 0) touched.Add(index);
                costs[index] = candidate; previous[index] = travel;
                if (passagePlan != null) passageObstacles[index] = obstacle;
                if(terrainPlan!=null)terrainObstacles[index]=terrainObstacle;
                long estimate = Heuristic(step.To);
                long priority = candidate > long.MaxValue - estimate ? long.MaxValue : candidate + estimate;
                Push(new OpenNode(step.To, candidate, priority));
            }
        }
        private readonly struct OpenNode
        {
            public readonly CellCoord Cell;
            public readonly long Cost, Priority;
            public OpenNode(CellCoord cell, long cost, long priority) { Cell = cell; Cost = cost; Priority = priority; }
        }
        private void Push(OpenNode value)
        {
            int index = heap.Count; heap.Add(value);
            while (index > 0)
            {
                int parent = (index - 1) / 2;
                if (heap[parent].Priority <= value.Priority) break;
                heap[index] = heap[parent]; index = parent;
            }
            heap[index] = value;
        }
        private OpenNode Pop()
        {
            OpenNode result = heap[0], last = heap[heap.Count - 1]; heap.RemoveAt(heap.Count - 1);
            if (heap.Count == 0) return result;
            int index = 0;
            while (index * 2 + 1 < heap.Count)
            {
                int child = index * 2 + 1;
                if (child + 1 < heap.Count && heap[child + 1].Priority < heap[child].Priority) child++;
                if (last.Priority <= heap[child].Priority) break;
                heap[index] = heap[child]; index = child;
            }
            heap[index] = last; return result;
        }
    }
}
