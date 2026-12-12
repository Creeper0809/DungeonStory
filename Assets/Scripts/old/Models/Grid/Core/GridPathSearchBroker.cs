using System;
using System.Collections.Generic;
using System.Diagnostics;
using DungeonStory.Foundation;
using Unity.Profiling;
using UnityEngine;

public enum GridPathSearchPriority
{
    Normal,
    Urgent
}

public enum GridPathRequestStatus
{
    Pending,
    Reachable,
    Unreachable
}

public interface IGridPathSearchBroker
{
    int SearchesThisFrame { get; }
    int UrgentOverdraftSearchesThisFrame { get; }
    int UnboundedSearchesThisFrame { get; }
    int CacheHitsThisFrame { get; }
    int BudgetDeferralsThisFrame { get; }
    double SearchMillisecondsThisFrame { get; }

    void BeginFrame(
        int searchBudget,
        bool enforceBudget,
        double searchTimeBudgetMilliseconds = double.PositiveInfinity);
    bool TryGetSearch(
        Grid grid,
        Vector2Int start,
        out GridPathSearchResult result,
        GridPathSearchPriority priority = GridPathSearchPriority.Normal,
        GridTraversalContext traversalContext = default);
    Queue<GridMoveStep> GetMovePath(
        Grid grid,
        Vector2Int start,
        Func<Vector2Int, bool> terminateEndCondition,
        GridPathSearchPriority priority = GridPathSearchPriority.Normal,
        GridTraversalContext traversalContext = default);
    Queue<GridMoveStep> GetMovePathTo(
        Grid grid,
        Vector2Int start,
        Vector2Int destination,
        GridPathSearchPriority priority = GridPathSearchPriority.Normal,
        GridTraversalContext traversalContext = default);
    GridPathRequestStatus RequestMovePathTo(
        Grid grid,
        Vector2Int start,
        Vector2Int destination,
        out Queue<GridMoveStep> path,
        GridPathSearchPriority priority = GridPathSearchPriority.Normal,
        GridTraversalContext traversalContext = default);
    void Clear();
}

public sealed class GridPathSearchBroker : IGridPathSearchBroker
{
    private static readonly ProfilerMarker IncrementalCreateProfilerMarker =
        new ProfilerMarker("GridPath.IncrementalCreate");
    private static readonly ProfilerMarker IncrementalAdvanceProfilerMarker =
        new ProfilerMarker("GridPath.IncrementalAdvance");
    private static readonly ProfilerMarker IncrementalResultProfilerMarker =
        new ProfilerMarker("GridPath.IncrementalResult");

    private sealed class CacheEntry
    {
        public GridPathSearchResult Result;
        public int LastAccessFrame;
    }

    private sealed class IncrementalExactSearch
    {
        private readonly Grid grid;
        private readonly Vector2Int start;
        private readonly Vector2Int destination;
        private readonly GridTraversalContext traversalContext;
        private readonly IGridTraversalAccessQuery doorAccessQuery;
        private readonly IGridTraversalCostPolicy costPolicy;
        private GridSearchPriorityQueue queue;
        private SparseGridSearchWorkspace workspace;
        private List<GridTraversalStepData> nextSteps;
        private readonly int startIndex;
        private int sequence;
        private int expandedNodeCount;
        private bool completed;
        private bool scratchReleased;
        private int destinationCost = int.MaxValue;

        public IncrementalExactSearch(
            Grid grid,
            Vector2Int start,
            Vector2Int destination,
            GridTraversalContext traversalContext,
            IGridTraversalAccessQuery doorAccessQuery,
            IGridTraversalCostPolicy costPolicy,
            int accessFrame)
        {
            using ProfilerMarker.AutoScope profile =
                IncrementalCreateProfilerMarker.Auto();
            this.grid = grid;
            this.start = start;
            this.destination = destination;
            this.traversalContext = traversalContext;
            this.doorAccessQuery = doorAccessQuery;
            this.costPolicy =
                costPolicy ?? DefaultGridTraversalCostPolicy.Instance;
            TraversalVersion = grid != null ? grid.TraversalVersion : -1;
            LastAccessFrame = accessFrame;
            queue = GridSearchScratch.RentPriorityQueue();
            nextSteps = GridSearchScratch.RentTraversalStepList();

            if (grid == null
                || !grid.TryGetCellIndex(start, out int resolvedStartIndex)
                || !grid.IsValidGridPos(destination))
            {
                startIndex = -1;
                completed = true;
                return;
            }

            startIndex = resolvedStartIndex;
            workspace = GridSearchScratch.RentSparseWorkspace();
            workspace.SetStart(startIndex);
            queue.Enqueue(new GridSearchQueueNode(
                startIndex,
                0,
                grid.EstimatePathHeuristicCost(
                    start,
                    destination,
                    this.costPolicy),
                sequence++));
        }

        public int TraversalVersion { get; }
        public long FairnessSequence { get; set; }
        public int LastAdvancedFrame { get; set; } = int.MinValue;
        public int LastAccessFrame { get; set; }
        public bool IsComplete => completed;
        public int ExpandedNodeCountForDiagnostics => expandedNodeCount;
        public int PendingNodeCountForDiagnostics => queue?.Count ?? 0;
        public int RequestCountForDiagnostics { get; private set; }
        public int AdvanceCountForDiagnostics { get; private set; }
        public int SameFrameDeferralCountForDiagnostics { get; private set; }
        public int BudgetDeferralCountForDiagnostics { get; private set; }

        public void RecordRequestForDiagnostics() =>
            RequestCountForDiagnostics++;

        public void RecordAdvanceForDiagnostics() =>
            AdvanceCountForDiagnostics++;

        public void RecordSameFrameDeferralForDiagnostics() =>
            SameFrameDeferralCountForDiagnostics++;

        public void RecordBudgetDeferralForDiagnostics() =>
            BudgetDeferralCountForDiagnostics++;

        public int Advance(double budgetMilliseconds)
        {
            if (completed)
            {
                return 0;
            }

            long started = Stopwatch.GetTimestamp();
            int expandedThisSlice = 0;
            double budget = Math.Max(0.02, budgetMilliseconds);
            while (queue.Count > 0)
            {
                GridSearchQueueNode current = queue.Dequeue();
                int currentCost =
                    workspace.GetMoveCost(current.CellIndex);
                if (current.Cost != currentCost)
                {
                    continue;
                }

                Vector2Int position =
                    grid.GetPositionFromCellIndex(current.CellIndex);
                expandedNodeCount++;
                expandedThisSlice++;
                if (position == destination)
                {
                    destinationCost = current.Cost;
                    completed = true;
                    break;
                }

                GridCell cell = grid.GetGridCell(position);
                if (cell != null)
                {
                    nextSteps.Clear();
                    IReadOnlyList<GridTraversalLink> links =
                        cell.TraversalLinks;
                    for (int index = 0; index < links.Count; index++)
                    {
                        GridTraversalLink link = links[index];
                        nextSteps.Add(new GridTraversalStepData(
                            position,
                            link.To,
                            link.Through,
                            link.MoveType));
                    }

                    nextSteps.Add(new GridTraversalStepData(
                        position,
                        position + Vector2Int.left,
                        null,
                        GridMoveType.Walk));
                    nextSteps.Add(new GridTraversalStepData(
                        position,
                        position + Vector2Int.right,
                        null,
                        GridMoveType.Walk));
                    for (int index = 0; index < nextSteps.Count; index++)
                    {
                        GridTraversalStepData step = nextSteps[index];
                        ExpandStep(
                            current.CellIndex,
                            currentCost,
                            in step);
                    }
                }

                if (expandedThisSlice >= 16
                    && ElapsedMilliseconds(started) >= budget)
                {
                    break;
                }
            }

            if (queue.Count == 0)
            {
                completed = true;
            }

            return expandedThisSlice;
        }

        public GridPathSearchResult CreateResult()
        {
            if (!completed)
            {
                return null;
            }

            Queue<GridMoveStep> path = BuildOwnedPath();
            return new GridPathSearchResult(
                grid,
                start,
                TraversalVersion,
                destination,
                path,
                destinationCost,
                expandedNodeCount);
        }

        public void ReleaseScratch()
        {
            if (scratchReleased)
            {
                return;
            }

            scratchReleased = true;
            GridSearchScratch.Return(queue);
            GridSearchScratch.ReturnTraversalStepList(nextSteps);
            GridSearchScratch.Return(workspace);
            queue = null;
            nextSteps = null;
            workspace = null;
        }

        private void ExpandStep(
            int currentIndex,
            int currentCost,
            in GridTraversalStepData step)
        {
            Vector2Int nextPosition = step.To;
            GridCell nextCell = grid.GetGridCell(nextPosition);
            bool passesFilter = !traversalContext.HasSubject
                || doorAccessQuery == null
                || doorAccessQuery.CanTraverse(
                    grid,
                    nextPosition,
                    traversalContext,
                    out _);
            bool allowedTerminal = nextPosition == destination
                && !grid.IsMovementBlockedByWallCell(nextCell)
                && passesFilter;
            if (nextCell == null
                || !passesFilter
                || (!grid.IsWalkableCell(nextCell) && !allowedTerminal)
                || !grid.TryGetCellIndex(nextPosition, out int nextIndex))
            {
                return;
            }

            int stepCost = costPolicy.GetTraversalCost(
                grid,
                in step,
                traversalContext);
            if (stepCost == int.MaxValue
                || currentCost > int.MaxValue - stepCost)
            {
                return;
            }

            int candidateCost = currentCost + stepCost;
            if (candidateCost >= workspace.GetMoveCost(nextIndex))
            {
                return;
            }

            workspace.SetNode(
                nextIndex,
                candidateCost,
                currentIndex,
                step.MovementOccupant,
                step.MoveType);
            int priority = candidateCost
                + grid.EstimatePathHeuristicCost(
                    nextPosition,
                    destination,
                    costPolicy);
            queue.Enqueue(new GridSearchQueueNode(
                nextIndex,
                candidateCost,
                priority,
                sequence++));
        }

        private Queue<GridMoveStep> BuildOwnedPath()
        {
            if (destinationCost == int.MaxValue
                || !grid.TryGetCellIndex(
                    destination,
                    out int destinationIndex))
            {
                return GridSearchScratch.RentMovePath();
            }

            if (destinationIndex == startIndex)
            {
                return GridSearchScratch.RentMovePath();
            }

            List<Vector2Int> reversePositions =
                GridSearchScratch.RentPositionList();
            int currentIndex = destinationIndex;
            int guard = expandedNodeCount + 1;
            while (currentIndex != startIndex && guard-- > 0)
            {
                int parentIndex = workspace.GetParentIndex(currentIndex);
                if (workspace.GetMoveCost(currentIndex) == int.MaxValue
                    || parentIndex < 0)
                {
                    destinationCost = int.MaxValue;
                    GridSearchScratch.ReturnPositionList(reversePositions);
                    return GridSearchScratch.RentMovePath();
                }

                reversePositions.Add(
                    grid.GetPositionFromCellIndex(currentIndex));
                currentIndex = parentIndex;
            }

            if (currentIndex != startIndex)
            {
                destinationCost = int.MaxValue;
                GridSearchScratch.ReturnPositionList(reversePositions);
                return GridSearchScratch.RentMovePath();
            }

            Queue<GridMoveStep> path =
                GridSearchScratch.RentMovePath(reversePositions.Count);
            for (int pathIndex = reversePositions.Count - 1;
                 pathIndex >= 0;
                 pathIndex--)
            {
                Vector2Int to = reversePositions[pathIndex];
                int toIndex = grid.GetCellIndexUnchecked(to);
                int parentIndex = workspace.GetParentIndex(toIndex);
                Vector2Int from =
                    grid.GetPositionFromCellIndex(parentIndex);
                path.Enqueue(new GridMoveStep(
                    from,
                    to,
                    grid.GetGridCell(to)?.GetTopOccupant(),
                    workspace.GetParentMovementOccupant(toIndex),
                    workspace.GetParentMoveType(toIndex)));
            }

            GridSearchScratch.ReturnPositionList(reversePositions);
            return path;
        }

        private static double ElapsedMilliseconds(long started)
        {
            return (Stopwatch.GetTimestamp() - started)
                * 1000.0
                / Stopwatch.Frequency;
        }
    }

    private readonly struct PathKey : IEquatable<PathKey>
    {
        private readonly Grid grid;
        private readonly int gridVersion;
        private readonly Vector2Int start;
        private readonly GridTraversalContext traversalContext;
        private readonly int doorAccessVersion;
        private readonly int costPolicyVersion;
        private readonly Vector2Int destination;
        private readonly bool hasDestination;
        private readonly bool liveVisitability;

        public PathKey(
            Grid grid,
            Vector2Int start,
            GridTraversalContext traversalContext,
            int doorAccessVersion,
            int costPolicyVersion,
            Vector2Int? destination,
            bool liveVisitability = false)
        {
            this.grid = grid;
            gridVersion = grid != null ? grid.TraversalVersion : -1;
            this.start = start;
            this.traversalContext = traversalContext.HasSubject
                ? traversalContext
                : default;
            this.doorAccessVersion = traversalContext.HasSubject
                ? doorAccessVersion
                : 0;
            this.costPolicyVersion = costPolicyVersion;
            this.destination = destination ?? default;
            hasDestination = destination.HasValue;
            this.liveVisitability = liveVisitability;
        }

        public bool Equals(PathKey other)
        {
            return ReferenceEquals(grid, other.grid)
                && gridVersion == other.gridVersion
                && start == other.start
                && traversalContext.Equals(other.traversalContext)
                && doorAccessVersion == other.doorAccessVersion
                && costPolicyVersion == other.costPolicyVersion
                && destination == other.destination
                && hasDestination == other.hasDestination
                && liveVisitability == other.liveVisitability;
        }

        public override bool Equals(object obj)
        {
            return obj is PathKey other && Equals(other);
        }

        public override int GetHashCode()
        {
            unchecked
            {
                int hash = grid != null ? grid.GetHashCode() : 0;
                hash = (hash * 397) ^ gridVersion;
                hash = (hash * 397) ^ start.GetHashCode();
                hash = (hash * 397) ^ traversalContext.GetHashCode();
                hash = (hash * 397) ^ doorAccessVersion;
                hash = (hash * 397) ^ costPolicyVersion;
                hash = (hash * 397) ^ destination.GetHashCode();
                hash = (hash * 397) ^ (hasDestination ? 1 : 0);
                hash = (hash * 397) ^ (liveVisitability ? 1 : 0);
                return hash;
            }
        }
    }

    private const int DefaultSearchBudget = 8;
    public const int MaximumUrgentContinuationOverdraft = 4;
    private const int MaxCacheEntries = 512;
    private const int MaxCacheAgeFrames = 120;
    private const int CachePruneIntervalFrames = 30;
    private readonly IGameClock gameClock;
    private readonly IGridTraversalAccessQuery doorAccessQuery;
    private readonly IGridPathPerformanceRecorder performanceRecorder;
    private readonly IGridTraversalCostPolicy costPolicy;
    private readonly Dictionary<PathKey, CacheEntry> pathCache =
        new Dictionary<PathKey, CacheEntry>();
    private readonly Dictionary<PathKey, IncrementalExactSearch>
        incrementalExactSearches =
            new Dictionary<PathKey, IncrementalExactSearch>();
    private readonly HashSet<PathKey> deferredKeys = new HashSet<PathKey>();
    private readonly List<PathKey> staleKeys = new List<PathKey>();

    private int cacheFrame = -1;
    private int nextPruneFrame;
    private int urgentOverdraftSearchesThisFrame;
    private int searchBudget = DefaultSearchBudget;
    private bool enforceBudget = true;
    private double searchTimeBudgetMilliseconds = double.PositiveInfinity;
    private double searchMillisecondsThisFrame;
    private bool deterministicSearchForDiagnostics;
    private long nextIncrementalFairnessSequence;

    public GridPathSearchBroker(
        IGameClock gameClock,
        IGridTraversalAccessQuery doorAccessQuery,
        IGridPathPerformanceRecorder performanceRecorder,
        IGridTraversalCostPolicy costPolicy)
    {
        this.gameClock = gameClock ?? throw new ArgumentNullException(nameof(gameClock));
        this.doorAccessQuery = doorAccessQuery;
        this.performanceRecorder = performanceRecorder;
        this.costPolicy = costPolicy ?? DefaultGridTraversalCostPolicy.Instance;
        GridSearchScratch.EnsureIncrementalSearchCapacity(64);
    }

    public int SearchesThisFrame { get; private set; }
    public int UrgentOverdraftSearchesThisFrame =>
        urgentOverdraftSearchesThisFrame;
    public int UnboundedSearchesThisFrame { get; private set; }
    public int CacheHitsThisFrame { get; private set; }
    public int BudgetDeferralsThisFrame { get; private set; }
    public double SearchMillisecondsThisFrame => searchMillisecondsThisFrame;
    public bool DeterministicSearchForDiagnostics =>
        deterministicSearchForDiagnostics;
    public int IncrementalExactSearchCountForDiagnostics =>
        incrementalExactSearches.Count;
    public int CacheFrameForDiagnostics => cacheFrame;
    public int DoorAccessVersionForDiagnostics =>
        doorAccessQuery?.DoorAccessVersion ?? 0;
    public int CostPolicyVersionForDiagnostics => costPolicy.Version;
    public int GetCostPolicyVersionForDiagnostics(GridTraversalContext context) => costPolicy.GetVersion(context);
    public int SearchBudgetForDiagnostics => searchBudget;
    public double SearchTimeBudgetMillisecondsForDiagnostics => searchTimeBudgetMilliseconds;

    public void ConfigureDeterministicSearchForDiagnostics(bool enabled)
    {
        deterministicSearchForDiagnostics = enabled;
        Clear();
    }

    public string DescribeExactSearchForDiagnostics(
        Grid grid,
        Vector2Int start,
        Vector2Int destination,
        GridTraversalContext traversalContext)
    {
        int doorAccessVersion = traversalContext.HasSubject
            ? doorAccessQuery?.DoorAccessVersion ?? 0
            : 0;
        PathKey key = new PathKey(
            grid,
            start,
            traversalContext,
            doorAccessVersion,
            costPolicy.GetVersion(traversalContext),
            destination);
        if (!incrementalExactSearches.TryGetValue(
                key,
                out IncrementalExactSearch search)
            || search == null)
        {
            return $"continuation=missing;frame={cacheFrame};"
                + $"gridVersion={grid?.TraversalVersion ?? -1};"
                + $"doorVersion={doorAccessVersion};"
                + $"searches={SearchesThisFrame};"
                + $"urgentOverdraft={urgentOverdraftSearchesThisFrame};"
                + $"deferrals={BudgetDeferralsThisFrame};"
                + $"continuations={incrementalExactSearches.Count}";
        }

        return $"continuation=present;frame={cacheFrame};"
            + $"gridVersion={grid?.TraversalVersion ?? -1};"
            + $"doorVersion={doorAccessVersion};"
            + $"lastAccess={search.LastAccessFrame};"
            + $"lastAdvanced={search.LastAdvancedFrame};"
            + $"expanded={search.ExpandedNodeCountForDiagnostics};"
            + $"pendingNodes={search.PendingNodeCountForDiagnostics};"
            + $"requests={search.RequestCountForDiagnostics};"
            + $"advances={search.AdvanceCountForDiagnostics};"
            + $"sameFrameDeferrals={search.SameFrameDeferralCountForDiagnostics};"
            + $"budgetDeferrals={search.BudgetDeferralCountForDiagnostics};"
            + $"searches={SearchesThisFrame};"
            + $"urgentOverdraft={urgentOverdraftSearchesThisFrame};"
            + $"deferrals={BudgetDeferralsThisFrame};"
            + $"continuations={incrementalExactSearches.Count}";
    }

    public void BeginFrame(
        int searchBudget,
        bool enforceBudget,
        double searchTimeBudgetMilliseconds = double.PositiveInfinity)
    {
        ResetWindow(gameClock.FrameCount);
        this.searchBudget = Mathf.Max(0, searchBudget);
        this.enforceBudget = enforceBudget;
        this.searchTimeBudgetMilliseconds =
            double.IsNaN(searchTimeBudgetMilliseconds)
            || searchTimeBudgetMilliseconds <= 0.0
                ? double.PositiveInfinity
                : searchTimeBudgetMilliseconds;
    }

    public bool TryGetSearch(
        Grid grid,
        Vector2Int start,
        out GridPathSearchResult result,
        GridPathSearchPriority priority = GridPathSearchPriority.Normal,
        GridTraversalContext traversalContext = default)
    {
        return TryGetSearchInternal(
            grid,
            start,
            null,
            out result,
            priority,
            traversalContext);
    }

    // Custom brokers retain their existing query contract; shipping AI uses
    // this broker's geometry snapshot and evaluates requested occupants live.
    public static bool TryGetSearchWithLiveVisitability(
        IGridPathSearchBroker broker, Grid grid, Vector2Int start, out GridPathSearchResult result,
        GridPathSearchPriority priority = GridPathSearchPriority.Normal,
        GridTraversalContext traversalContext = default) =>
        broker is GridPathSearchBroker shared
            ? shared.TryGetSearchWithLiveVisitability(grid, start, out result, priority, traversalContext)
            : broker.TryGetSearch(grid, start, out result, priority, traversalContext);

    public bool TryGetSearchWithLiveVisitability(
        Grid grid, Vector2Int start, out GridPathSearchResult result,
        GridPathSearchPriority priority = GridPathSearchPriority.Normal,
        GridTraversalContext traversalContext = default) =>
        TryGetSearchInternal(grid, start, null, out result, priority, traversalContext, liveVisitability: true);

    public Queue<GridMoveStep> GetMovePath(
        Grid grid,
        Vector2Int start,
        Func<Vector2Int, bool> terminateEndCondition,
        GridPathSearchPriority priority = GridPathSearchPriority.Normal,
        GridTraversalContext traversalContext = default)
    {
        if (terminateEndCondition == null)
        {
            throw new ArgumentNullException(nameof(terminateEndCondition));
        }

        return TryGetSearchWithLiveVisitability(
                grid,
                start,
                out GridPathSearchResult search,
                priority,
                traversalContext)
            ? search.GetMovePath(terminateEndCondition)
            : null;
    }

    public Queue<GridMoveStep> GetMovePathTo(
        Grid grid,
        Vector2Int start,
        Vector2Int destination,
        GridPathSearchPriority priority = GridPathSearchPriority.Normal,
        GridTraversalContext traversalContext = default)
    {
        GridPathRequestStatus status = RequestMovePathTo(
            grid,
            start,
            destination,
            out Queue<GridMoveStep> path,
            priority,
            traversalContext);
        return status == GridPathRequestStatus.Pending ? null : path;
    }

    public GridPathRequestStatus RequestMovePathTo(
        Grid grid,
        Vector2Int start,
        Vector2Int destination,
        out Queue<GridMoveStep> path,
        GridPathSearchPriority priority = GridPathSearchPriority.Normal,
        GridTraversalContext traversalContext = default)
    {
        path = null;
        if (grid == null)
        {
            return GridPathRequestStatus.Unreachable;
        }

        if (!TryGetSearchInternal(
                grid,
                start,
                destination,
                out GridPathSearchResult search,
                priority,
                traversalContext))
        {
            return GridPathRequestStatus.Pending;
        }

        if (search == null
            || search.GetMoveCostTo(destination) == int.MaxValue)
        {
            path = new Queue<GridMoveStep>();
            return GridPathRequestStatus.Unreachable;
        }

        path = search.TakeOwnedExactMovePath(destination);
        return GridPathRequestStatus.Reachable;
    }

    public void Clear()
    {
        pathCache.Clear();
        foreach (IncrementalExactSearch search
                 in incrementalExactSearches.Values)
        {
            search?.ReleaseScratch();
        }
        incrementalExactSearches.Clear();
        deferredKeys.Clear();
        staleKeys.Clear();
        cacheFrame = -1;
        nextPruneFrame = 0;
        SearchesThisFrame = 0;
        UnboundedSearchesThisFrame = 0;
        CacheHitsThisFrame = 0;
        BudgetDeferralsThisFrame = 0;
        urgentOverdraftSearchesThisFrame = 0;
        searchTimeBudgetMilliseconds = double.PositiveInfinity;
        searchMillisecondsThisFrame = 0.0;
    }

    private void BeginFrameIfNeeded()
    {
        int frame = gameClock.FrameCount;
        if (cacheFrame == frame)
        {
            return;
        }

        ResetWindow(frame);
    }

    private void ResetWindow(int frame)
    {
        cacheFrame = frame;
        deferredKeys.Clear();
        SearchesThisFrame = 0;
        UnboundedSearchesThisFrame = 0;
        CacheHitsThisFrame = 0;
        BudgetDeferralsThisFrame = 0;
        urgentOverdraftSearchesThisFrame = 0;
        searchMillisecondsThisFrame = 0.0;
        PruneCache(frame);
    }

    private bool TryGetSearchInternal(
        Grid grid,
        Vector2Int start,
        Vector2Int? destination,
        out GridPathSearchResult result,
        GridPathSearchPriority priority,
        GridTraversalContext traversalContext,
        bool liveVisitability = false)
    {
        BeginFrameIfNeeded();
        result = null;
        if (grid == null)
        {
            return false;
        }

        int doorAccessVersion = traversalContext.HasSubject
            ? doorAccessQuery?.DoorAccessVersion ?? 0
            : 0;
        PathKey key = new PathKey(
            grid,
            start,
            traversalContext,
            doorAccessVersion,
            costPolicy.GetVersion(traversalContext),
            destination,
            liveVisitability);
        bool cacheAllowed = !traversalContext.SafetyAuthorization.IsValid;
        CacheEntry entry = null;
        if (cacheAllowed
            && pathCache.TryGetValue(key, out entry)
            && IsValidCachedResult(entry, grid, start))
        {
            entry.LastAccessFrame = cacheFrame;
            result = entry.Result;
            CacheHitsThisFrame++;
            return true;
        }

        if (cacheAllowed && entry != null)
        {
            pathCache.Remove(key);
        }

        IncrementalExactSearch pendingExactSearch = null;
        bool hasIncrementalContinuation = destination.HasValue
            && incrementalExactSearches.TryGetValue(
                key,
                out pendingExactSearch)
            && pendingExactSearch != null
            && pendingExactSearch.TraversalVersion == grid.TraversalVersion;
        if (hasIncrementalContinuation)
        {
            // Request activity is authoritative even when this same key was
            // already deferred earlier in the frame or the frame budget is
            // exhausted below. Without refreshing access here, a continuously
            // requested urgent continuation loses its next-frame fairness
            // reservation precisely because it was starved.
            pendingExactSearch.LastAccessFrame = cacheFrame;
            pendingExactSearch.RecordRequestForDiagnostics();
        }

        if (deferredKeys.Contains(key))
        {
            pendingExactSearch?.RecordSameFrameDeferralForDiagnostics();
            return false;
        }

        bool usesUrgentOverdraftWindow = priority == GridPathSearchPriority.Urgent
            && SearchesThisFrame >= searchBudget;
        bool continuationOwnsUrgentOverdraft = usesUrgentOverdraftWindow
            && hasIncrementalContinuation
            && IsScheduledActiveUrgentContinuation(
                key,
                pendingExactSearch,
                grid.TraversalVersion);
        bool freshUrgentMustReserveActiveContinuationCapacity =
            usesUrgentOverdraftWindow
            && !hasIncrementalContinuation
            && CountRemainingUrgentOverdraftSlots()
                <= CountActiveUnadvancedUrgentContinuations(
                    grid.TraversalVersion);
        bool urgentContinuationNotScheduled = usesUrgentOverdraftWindow
            && hasIncrementalContinuation
            && !continuationOwnsUrgentOverdraft;
        bool canResumeUrgentContinuation = priority == GridPathSearchPriority.Urgent
            && hasIncrementalContinuation
            && urgentOverdraftSearchesThisFrame
                < MaximumUrgentContinuationOverdraft
            && (!usesUrgentOverdraftWindow
                || continuationOwnsUrgentOverdraft);

        int hardSearchLimit = searchBudget
            + MaximumUrgentContinuationOverdraft;
        bool normalBudgetExhausted =
            priority != GridPathSearchPriority.Urgent
            && SearchesThisFrame >= searchBudget;
        bool hardBudgetExhausted = SearchesThisFrame >= hardSearchLimit;
        bool timeBudgetExhausted = !deterministicSearchForDiagnostics
            && SearchesThisFrame > 0
            && searchMillisecondsThisFrame >= searchTimeBudgetMilliseconds;
        if (enforceBudget
            && (normalBudgetExhausted
                || hardBudgetExhausted
                || timeBudgetExhausted
                || freshUrgentMustReserveActiveContinuationCapacity
                || urgentContinuationNotScheduled)
            && !canResumeUrgentContinuation)
        {
            pendingExactSearch?.RecordBudgetDeferralForDiagnostics();
            // Reserve an exact urgent request even when ordinary AI scans have
            // already consumed this frame's budget. On a following frame the
            // bounded continuation allowance below can advance it ahead of
            // fresh candidate searches, preventing urgent self-care and other
            // committed actions from being starved forever by scan ordering.
            if (priority == GridPathSearchPriority.Urgent
                && destination.HasValue
                && !hasIncrementalContinuation)
            {
                incrementalExactSearches[key] = new IncrementalExactSearch(
                    grid,
                    start,
                    destination.Value,
                    traversalContext,
                    doorAccessQuery,
                    costPolicy,
                    cacheFrame)
                {
                    FairnessSequence = nextIncrementalFairnessSequence++
                };
            }
            BudgetDeferralsThisFrame++;
            deferredKeys.Add(key);
            return false;
        }

        bool usesUrgentOverdraft = priority == GridPathSearchPriority.Urgent
            && SearchesThisFrame >= searchBudget;
        if (usesUrgentOverdraft)
        {
            urgentOverdraftSearchesThisFrame++;
        }

        bool recordSearch = performanceRecorder?.DetailedCollectionEnabled == true;
        long searchStarted = Stopwatch.GetTimestamp();
        if (destination.HasValue)
        {
            if (!incrementalExactSearches.TryGetValue(
                    key,
                    out IncrementalExactSearch incremental)
                || incremental.TraversalVersion != grid.TraversalVersion)
            {
                incremental?.ReleaseScratch();
                incremental = new IncrementalExactSearch(
                    grid,
                    start,
                    destination.Value,
                    traversalContext,
                    doorAccessQuery,
                    costPolicy,
                    cacheFrame)
                {
                    FairnessSequence = nextIncrementalFairnessSequence++
                };
                incrementalExactSearches[key] = incremental;
            }

            incremental.LastAccessFrame = cacheFrame;
            incremental.LastAdvancedFrame = cacheFrame;
            incremental.RecordAdvanceForDiagnostics();
            using (IncrementalAdvanceProfilerMarker.Auto())
            {
                incremental.Advance(deterministicSearchForDiagnostics
                    ? double.MaxValue
                    : ResolveExactSearchSliceMilliseconds(priority));
            }
            using (IncrementalResultProfilerMarker.Auto())
            {
                result = incremental.CreateResult();
            }
            if (result != null)
            {
                incremental.ReleaseScratch();
            }
        }
        else
        {
            Func<Vector2Int, bool> traversalFilter =
                traversalContext.HasSubject
                    && doorAccessQuery != null
                    ? position => doorAccessQuery.CanTraverse(
                        grid,
                        position,
                        traversalContext,
                        out _)
                    : null;
            result = grid.SearchPathWeighted(
                start,
                traversalFilter,
                costPolicy,
                traversalContext,
                liveVisitability);
        }

        double elapsedSearchMilliseconds =
            (Stopwatch.GetTimestamp() - searchStarted)
            * 1000.0
            / Stopwatch.Frequency;
        searchMillisecondsThisFrame += elapsedSearchMilliseconds;
        if (recordSearch)
        {
            performanceRecorder.RecordGridPathSearch(elapsedSearchMilliseconds);
        }

        SearchesThisFrame++;
        if (destination.HasValue && result == null)
        {
            BudgetDeferralsThisFrame++;
            return false;
        }

        if (destination.HasValue)
        {
            incrementalExactSearches.Remove(key);
        }

        if (destination.HasValue)
        {
            return true;
        }

        pathCache[key] = new CacheEntry
        {
            Result = result,
            LastAccessFrame = cacheFrame
        };
        TrimCacheToLimit();
        if (!destination.HasValue)
        {
            UnboundedSearchesThisFrame++;
        }

        return true;
    }

    private double ResolveExactSearchSliceMilliseconds(
        GridPathSearchPriority priority)
    {
        double remaining = double.IsPositiveInfinity(
                searchTimeBudgetMilliseconds)
            ? 0.45
            : Math.Max(
                0.02,
                searchTimeBudgetMilliseconds
                    - searchMillisecondsThisFrame);
        double maximum = priority == GridPathSearchPriority.Urgent
            ? 0.85
            : 0.55;
        return Math.Clamp(remaining, 0.02, maximum);
    }

    private int CountRemainingUrgentOverdraftSlots()
    {
        return Math.Max(
            0,
            MaximumUrgentContinuationOverdraft
                - urgentOverdraftSearchesThisFrame);
    }

    private int CountActiveUnadvancedUrgentContinuations(
        int traversalVersion)
    {
        int count = 0;
        foreach (IncrementalExactSearch search
                 in incrementalExactSearches.Values)
        {
            if (IsActiveUnadvancedContinuation(search, traversalVersion))
            {
                count++;
            }
        }

        return count;
    }

    private bool IsActiveUnadvancedContinuation(
        IncrementalExactSearch search,
        int traversalVersion)
    {
        return search != null
            && !search.IsComplete
            && search.TraversalVersion == traversalVersion
            && search.LastAccessFrame >= cacheFrame - 1
            && search.LastAdvancedFrame < cacheFrame;
    }

    private bool IsScheduledActiveUrgentContinuation(
        PathKey key,
        IncrementalExactSearch candidate,
        int traversalVersion)
    {
        int remainingSlots = CountRemainingUrgentOverdraftSlots();
        if (remainingSlots <= 0
            || !IsActiveUnadvancedContinuation(
                candidate,
                traversalVersion))
        {
            return false;
        }

        int earlierCount = 0;
        foreach (KeyValuePair<PathKey, IncrementalExactSearch> pair
                 in incrementalExactSearches)
        {
            IncrementalExactSearch other = pair.Value;
            if (pair.Key.Equals(key)
                || !IsActiveUnadvancedContinuation(
                    other,
                    traversalVersion))
            {
                continue;
            }

            if (other.LastAdvancedFrame < candidate.LastAdvancedFrame
                || other.LastAdvancedFrame == candidate.LastAdvancedFrame
                    && other.FairnessSequence < candidate.FairnessSequence)
            {
                earlierCount++;
                if (earlierCount >= remainingSlots)
                {
                    return false;
                }
            }
        }

        return true;
    }

    private static bool IsValidCachedResult(
        CacheEntry entry,
        Grid grid,
        Vector2Int start)
    {
        GridPathSearchResult result = entry?.Result;
        return result != null
            && result.sourceGrid == grid
            && result.start == start
            && result.traversalVersion == grid.TraversalVersion;
    }

    private void PruneCache(int frame)
    {
        if (frame < nextPruneFrame && pathCache.Count <= MaxCacheEntries)
        {
            return;
        }

        nextPruneFrame = frame + CachePruneIntervalFrames;
        staleKeys.Clear();
        foreach (KeyValuePair<PathKey, CacheEntry> pair in pathCache)
        {
            CacheEntry entry = pair.Value;
            if (entry?.Result == null
                || frame - entry.LastAccessFrame > MaxCacheAgeFrames)
            {
                staleKeys.Add(pair.Key);
            }
        }

        foreach (PathKey key in staleKeys)
        {
            pathCache.Remove(key);
        }

        staleKeys.Clear();
        foreach (KeyValuePair<PathKey, IncrementalExactSearch> pair
                 in incrementalExactSearches)
        {
            IncrementalExactSearch search = pair.Value;
            if (search == null
                || frame - search.LastAccessFrame > MaxCacheAgeFrames)
            {
                staleKeys.Add(pair.Key);
            }
        }

        foreach (PathKey key in staleKeys)
        {
            if (incrementalExactSearches.Remove(
                    key,
                    out IncrementalExactSearch search))
            {
                search?.ReleaseScratch();
            }
        }

        staleKeys.Clear();
        TrimCacheToLimit();
    }

    private void TrimCacheToLimit()
    {
        while (pathCache.Count > MaxCacheEntries)
        {
            bool found = false;
            PathKey oldestKey = default;
            int oldestFrame = int.MaxValue;
            foreach (KeyValuePair<PathKey, CacheEntry> pair in pathCache)
            {
                int accessFrame = pair.Value?.LastAccessFrame ?? int.MinValue;
                if (found && accessFrame >= oldestFrame)
                {
                    continue;
                }

                found = true;
                oldestKey = pair.Key;
                oldestFrame = accessFrame;
            }

            if (!found)
            {
                break;
            }

            pathCache.Remove(oldestKey);
        }
    }
}
