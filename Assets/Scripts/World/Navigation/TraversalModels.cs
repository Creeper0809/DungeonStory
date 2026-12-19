using System;
using System.Collections.Generic;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Navigation
{
    //////////////////////////////
    // 타입 정의 영역
    //////////////////////////////
    [Flags] public enum TraversalKind { Walk = 1, Stairs = 2, Elevator = 4, Portal = 8, Swim = 16, All = 31 }
    public enum PathStatus { Success, OutOfBounds, Blocked, Unreachable }
    public sealed class TraversalLink
    {
        public string Id { get; }
        public CellCoord From { get; }
        public CellCoord To { get; }
        public TraversalKind Kind { get; }
        public int Cost { get; }
        public uint RequiredAccess { get; }
        public bool Bidirectional { get; }
        public int OpeningWidth { get; }
        public string InstalledItem { get; }
        public bool IsSlope => Kind == TraversalKind.Walk;
        public const int StairWidthCells = 3;
        // Floors crossed by the stair have an opening behind their front walking rim.
        public int StairColumnAt(int floorY)
        {
            if (From.Y == To.Y) return From.X;
            // The line hangs on the low side of the cliff. Cross the lip only at its top.
            if (InstalledItem != null)
            {
                var upper = From.Y > To.Y ? From : To;
                return floorY >= upper.Y ? upper.X : From.Y < To.Y ? From.X : To.X;
            }
            double t = (floorY - From.Y) / (double)(To.Y - From.Y);
            return (int)Math.Round(From.X + (To.X - From.X) * t, MidpointRounding.AwayFromZero);
        }
        public TraversalLink(string id, CellCoord from, CellCoord to, TraversalKind kind, int cost, bool bidirectional = true, uint requiredAccess = 0, int openingWidth = 3, string installedItem = null)
        {
            if (string.IsNullOrWhiteSpace(id) || from == to || cost <= 0 || openingWidth <= 0
                || (kind != TraversalKind.Stairs && kind != TraversalKind.Elevator && kind != TraversalKind.Portal && kind != TraversalKind.Walk)
                || (kind == TraversalKind.Walk && (Math.Abs((long)from.X - to.X) != 1 || Math.Abs((long)from.Y - to.Y) != 1)))
                throw new ArgumentException("Invalid traversal link.");
            Id = id; From = from; To = to; Kind = kind; Cost = cost; Bidirectional = bidirectional; RequiredAccess = requiredAccess;
            if (installedItem != null && (string.IsNullOrWhiteSpace(installedItem) || kind != TraversalKind.Stairs ||
                from.Y == to.Y || openingWidth != 1 || !bidirectional || requiredAccess != 0))
                throw new ArgumentException("Invalid installed climbing equipment.");
            InstalledItem = installedItem;
            OpeningWidth = openingWidth;
        }
    }
    public readonly struct TraversalStep
    {
        public CellCoord From { get; }
        public CellCoord To { get; }
        public TraversalLink Link { get; }
        private readonly bool swimming;
        internal LedgeMotionDefinition Motion => motion ?? LedgeMotionDefinition.Default;
        private readonly LedgeMotionDefinition motion;
        public TraversalKind Kind => Link == null ? (swimming ? TraversalKind.Swim : TraversalKind.Walk) : Link.Kind;
        public bool IsFall => Link == null && !swimming && From.X == To.X && (long)From.Y - To.Y == 1;
        public bool UsesWalkingSpeed => !IsFall && (Kind == TraversalKind.Walk || Kind == TraversalKind.Stairs || Kind == TraversalKind.Swim);
        public bool IsLedge => Link == null && !swimming && Math.Abs((long)From.X - To.X) == 1 && Math.Abs((long)From.Y - To.Y) == 1;
        public double PositionLift(double progress)
        {
            if (!IsLedge) return 0;
            return Motion.Height(progress);
        }
        // A portal keeps the actor at its departure cell until the caller commits arrival.
        public double PositionFraction(double progress)
        {
            double t = Math.Clamp(progress, 0, 1);
            return Kind == TraversalKind.Portal ? 0 : IsFall ? t * t : t;
        }
        public TraversalStep(CellCoord from, CellCoord to, TraversalLink link = null, bool swimming = false,LedgeMotionDefinition motion=null) { From = from; To = to; Link = link; this.swimming = swimming;this.motion=motion; }
        public BoundaryCoord WalkBoundary => new BoundaryCoord(Math.Max(From.X, To.X), From.Y, BoundaryAxis.Vertical);
    }
    public sealed class PathResult
    {
        public PathStatus Status { get; }
        public CellCoord Start { get; }
        public IReadOnlyList<TraversalStep> Steps { get; }
        public long Cost { get; }
        internal readonly object Context;
        internal PathResult(PathStatus status, CellCoord start, List<TraversalStep> steps = null, long cost = 0, object context = null)
        { Status = status; Start = start; Steps = steps == null ? System.Array.Empty<TraversalStep>() : (IReadOnlyList<TraversalStep>)steps.AsReadOnly(); Cost = cost; Context = context; }
    }
    [DungeonStory.World.Loading.PrepareOnWorldLoad(nameof(PathToOrFrom))]
    public sealed class NavigationRoutes
    {
        private readonly CellCoord anchor;
        private readonly bool towardAnchor;
        // One bit per cell in the reached page range; payloads contain reached cells only.
        // These arrays belong to this snapshot, never to NavigationService's search scratch.
        private readonly int width, height, firstPage;
        private readonly uint[] reached;
        private readonly int[] offsets;
        private readonly long[] costs;
        private readonly TraversalStep[] steps;
        private readonly object context;
        private readonly bool[] destinationAllowed;
        internal NavigationRoutes(CellCoord anchor, bool towardAnchor, int width, int height,
            List<int> cells, long[] searchCosts, TraversalStep[] searchSteps, object context, Predicate<CellCoord> allowsDestination = null)
        {
            this.anchor = anchor; this.towardAnchor = towardAnchor;
            this.width = width; this.height = height; this.context = context;
            int count = cells?.Count ?? 0;
            if (count == 0)
            {
                reached = Array.Empty<uint>(); offsets = Array.Empty<int>();
                costs = Array.Empty<long>(); steps = Array.Empty<TraversalStep>();
                return;
            }
            int first = int.MaxValue, last = 0;
            foreach (int cell in cells) { first = Math.Min(first, cell); last = Math.Max(last, cell); }
            firstPage = first >> 5;
            int pages = (last >> 5) - firstPage + 1;
            reached = new uint[pages]; offsets = new int[pages];
            costs = new long[count]; steps = new TraversalStep[count];
            if (allowsDestination != null) destinationAllowed = new bool[count];
            foreach (int cell in cells) reached[(cell >> 5) - firstPage] |= 1u << (cell & 31);
            int offset = 0;
            for (int page = 0; page < pages; page++)
            { offsets[page] = offset; offset += CountBits(reached[page]); }
            foreach (int cell in cells)
            {
                int slot = Slot(cell);
                costs[slot] = searchCosts[cell]; steps[slot] = searchSteps[cell];
                if (destinationAllowed != null) destinationAllowed[slot] = allowsDestination(new CellCoord(cell % width, cell / width));
            }
        }

        private int Slot(int cell)
        {
            int page = (cell >> 5) - firstPage;
            return offsets[page] + CountBits(reached[page] & ((1u << (cell & 31)) - 1));
        }
        private bool TryFind(CellCoord cell, out int slot)
        {
            slot = -1;
            if (reached.Length == 0 || (uint)cell.X >= (uint)width || (uint)cell.Y >= (uint)height) return false;
            int index = cell.Y * width + cell.X;
            int page = (index >> 5) - firstPage;
            if ((uint)page >= (uint)reached.Length || (reached[page] & (1u << (index & 31))) == 0) return false;
            slot = Slot(index); return destinationAllowed == null || destinationAllowed[slot];
        }
        private static int CountBits(uint bits)
        {
            bits -= (bits >> 1) & 0x55555555u;
            bits = (bits & 0x33333333u) + ((bits >> 2) & 0x33333333u);
            return (int)(unchecked(((bits + (bits >> 4)) & 0x0f0f0f0fu) * 0x01010101u) >> 24);
        }

        public bool TryGetCost(CellCoord other, out long cost)
        {
            cost = 0;
            if (!TryFind(other, out int slot)) return false;
            cost = costs[slot]; return true;
        }

        public PathResult PathToOrFrom(CellCoord other)
        {
            var start = towardAnchor ? other : anchor;
            if (!TryFind(other, out int slot)) return new PathResult(PathStatus.Unreachable, start, context: context);
            if (other == anchor) return new PathResult(PathStatus.Success, start, context: context);
            var path = new List<TraversalStep>();
            long cost = costs[slot];
            while (other != anchor)
            {
                var step = steps[Slot(other.Y * width + other.X)];
                path.Add(step);
                other = towardAnchor ? step.To : step.From;
            }
            if (!towardAnchor) path.Reverse();
            return new PathResult(PathStatus.Success, start, path, cost, context);
        }
    }

    public sealed class ReachableCosts
    {
        public PathStatus Status { get; }
        public IReadOnlyDictionary<CellCoord, long> Costs { get; }
        internal ReachableCosts(PathStatus status, Dictionary<CellCoord, long> costs)
        { Status = status; Costs = new System.Collections.ObjectModel.ReadOnlyDictionary<CellCoord, long>(costs); }
    }
}
