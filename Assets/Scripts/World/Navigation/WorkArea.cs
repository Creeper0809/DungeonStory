using System.Collections.Generic;
using DungeonStory.World.Spatial;
using DungeonStory.World.Navigation;

namespace DungeonStory.World.Construction
{
    // Several boundary faces can share one standing cell around an irregular footprint.
    [DungeonStory.World.Loading.PrepareOnWorldLoad(nameof(Stand), nameof(AccessibleFrom), nameof(CanInteract))]
    public readonly struct WorkArea
    {
        private static readonly CellCoord[] sides = { new CellCoord(-1, 0), new CellCoord(1, 0), new CellCoord(0, -1), new CellCoord(0, 1) };
        public static System.ReadOnlySpan<CellCoord> Sides => sides;
        public readonly CellCoord Origin;
        private readonly (CellCoord stand, int faces)[] perimeter;
        private readonly CellCoord? excludedStand;
        private readonly bool upperSideApproaches;
        private readonly bool bodyHeightSideApproaches;
        private readonly CellCoord? requiredStand;
        private readonly bool unsupportedReach;
        private readonly BoundaryCoord? boundary;
        private readonly CellCoord[] footprintCells;
        private int DirectStandCount => boundary.HasValue ? 2 : perimeter?.Length ?? 4;
        public int StandCount => requiredStand.HasValue ? 1 : DirectStandCount + (upperSideApproaches ? 2 : 0);

        private WorkArea(CellCoord cell) { Origin = cell; perimeter = null; excludedStand = null; upperSideApproaches = false; bodyHeightSideApproaches = false; requiredStand = null; unsupportedReach = false; boundary = null; footprintCells = null; }
        private WorkArea(WorkArea area, CellCoord excluded)
        { Origin = area.Origin; perimeter = area.perimeter; excludedStand = excluded; upperSideApproaches = area.upperSideApproaches; bodyHeightSideApproaches = area.bodyHeightSideApproaches; requiredStand = area.requiredStand; unsupportedReach = area.unsupportedReach; boundary = area.boundary; footprintCells = area.footprintCells; }
        private WorkArea(WorkArea area, bool upperSides, bool requireIntermediateSupport)
        { Origin = area.Origin; perimeter = area.perimeter; excludedStand = area.excludedStand; upperSideApproaches = upperSides; bodyHeightSideApproaches = area.bodyHeightSideApproaches; requiredStand = area.requiredStand; unsupportedReach = !requireIntermediateSupport; boundary = area.boundary; footprintCells = area.footprintCells; }
        private WorkArea(WorkArea area, CellCoord stand, bool restrict)
        { Origin = area.Origin; perimeter = area.perimeter; excludedStand = area.excludedStand; upperSideApproaches = area.upperSideApproaches; bodyHeightSideApproaches = area.bodyHeightSideApproaches; requiredStand = stand; unsupportedReach = area.unsupportedReach; boundary = area.boundary; footprintCells = area.footprintCells; }
        private WorkArea(WorkArea area, bool bodySides)
        { Origin = area.Origin; perimeter = area.perimeter; excludedStand = area.excludedStand; upperSideApproaches = area.upperSideApproaches; bodyHeightSideApproaches = bodySides; requiredStand = area.requiredStand; unsupportedReach = area.unsupportedReach; boundary = area.boundary; footprintCells = area.footprintCells; }
        public WorkArea WithBodyHeightSideApproaches()
        {
            if (boundary.HasValue) throw new System.InvalidOperationException("Boundary work areas already define body-height approaches.");
            return new WorkArea(this, bodySides: true);
        }
        public static WorkArea ForBoundary(BoundaryCoord edge) => new WorkArea(edge);
        private WorkArea(BoundaryCoord edge)
        {
            Origin = new CellCoord(edge.X, edge.Y);
            perimeter = null; excludedStand = null; requiredStand = null;
            upperSideApproaches = false; bodyHeightSideApproaches = false; unsupportedReach = false;
            boundary = edge; footprintCells = null;
        }
        public int GetStandCount(TraversalPolicy policy) => boundary.HasValue
            ? requiredStand.HasValue ? 1 : boundary.Value.Axis == BoundaryAxis.Vertical
                ? checked(2 * policy.StandingHeightCells) : 4
            : StandCount +
            (bodyHeightSideApproaches && !requiredStand.HasValue ? perimeter == null ? checked(2 * (policy.StandingHeightCells - 1)) : MultiBodyStandCount(policy.StandingHeightCells) : 0);
        public CellCoord Stand(int index, TraversalPolicy policy)
        {
            if ((uint)index >= (uint)GetStandCount(policy)) throw new System.ArgumentOutOfRangeException(nameof(index));
            if (boundary.HasValue) return requiredStand ?? BoundaryStand(index, policy.StandingHeightCells);
            if (index < StandCount) return Stand(index);
            int extra = index - StandCount;
            if (perimeter != null) return MultiBodyStand(extra, policy.StandingHeightCells);
            return new CellCoord(Origin.X + (extra % 2 == 0 ? -1 : 1), Origin.Y - extra / 2 - 1);
        }
        public WorkArea AtStandingCell(CellCoord stand) => new WorkArea(this, stand, true);
        // The two approaches reach a single target cell through its immediately upper cell.
        public WorkArea WithUpperSideApproaches(bool requireIntermediateSupport = true)
        {
            if (perimeter != null || boundary.HasValue) throw new System.InvalidOperationException("Upper-side approaches require a single-cell work area.");
            return new WorkArea(this, true, requireIntermediateSupport);
        }
        public WorkArea ExcludingStand(CellCoord cell) => new WorkArea(this, cell);
        public static implicit operator WorkArea(CellCoord cell) => new WorkArea(cell);

        public WorkArea(CellCoord origin, Footprint shape)
        {
            Origin = origin;
            perimeter = null;
            excludedStand = null;
            upperSideApproaches = false; bodyHeightSideApproaches = false;
            requiredStand = null;
            unsupportedReach = false; boundary = null; footprintCells = null;
            if (shape.Count == 1)
            {
                var offset = shape.GetOffset(0);
                Origin = new CellCoord(origin.X + offset.X, origin.Y + offset.Y);
                return;
            }
            var occupied = new HashSet<CellCoord>();
            for (int i = 0; i < shape.Count; i++)
            {
                var offset = shape.GetOffset(i);
                occupied.Add(new CellCoord(origin.X + offset.X, origin.Y + offset.Y));
            }
            footprintCells = new CellCoord[occupied.Count]; occupied.CopyTo(footprintCells);
            var faces = new Dictionary<CellCoord, int>();
            for (int i = 0; i < shape.Count; i++)
            {
                var offset = shape.GetOffset(i);
                for (int side = 0; side < Sides.Length; side++)
                {
                    var delta = Sides[side];
                    var stand = new CellCoord(origin.X + offset.X + delta.X, origin.Y + offset.Y + delta.Y);
                    if (occupied.Contains(stand)) continue;
                    faces.TryGetValue(stand, out int mask);
                    faces[stand] = mask | (1 << side);
                }
            }
            perimeter = new (CellCoord, int)[faces.Count];
            int next = 0;
            foreach (var pair in faces) perimeter[next++] = (pair.Key, pair.Value);
        }

        public CellCoord Stand(int index)
        {
            if ((uint)index >= (uint)StandCount) throw new System.ArgumentOutOfRangeException(nameof(index));
            if (requiredStand.HasValue) return requiredStand.Value;
            if (boundary.HasValue) return BoundaryStand(index, 1);
            if (index >= DirectStandCount) return new CellCoord(Origin.X + (index == DirectStandCount ? -1 : 1), Origin.Y + 1);
            if (perimeter != null) return perimeter[index].stand;
            var delta = Sides[index];
            return new CellCoord(Origin.X + delta.X, Origin.Y + delta.Y);
        }

        public bool AccessibleFrom(NavigationService navigation, TraversalPolicy policy, int index, CellCoord stand)
        {
            if (requiredStand.HasValue && requiredStand.Value != stand) return false;
            if (excludedStand == stand) return false;
            if (boundary.HasValue) return CanReachBoundary(navigation, policy, stand);
            if (perimeter != null && bodyHeightSideApproaches) return CanInteractMulti(navigation, policy, stand);
            if (IsBodySide(stand, policy)) return CanReachFromBodySide(navigation, policy, stand);
            if (upperSideApproaches && stand.Y == Origin.Y + 1 && System.Math.Abs((long)stand.X - Origin.X) == 1)
                return CanReachFromUpperSide(navigation, policy, stand);
            if (perimeter == null) return navigation.CanInteractAcross(stand, Origin, policy);
            if (requiredStand.HasValue)
            {
                index = -1;
                for (int i = 0; i < perimeter.Length; i++) if (perimeter[i].stand == stand) { index = i; break; }
                if (index < 0) return false;
            }
            int faces = perimeter[index].faces;
            for (int side = 0; side < Sides.Length; side++)
            {
                if ((faces & (1 << side)) == 0) continue;
                var delta = Sides[side];
                if (navigation.CanInteractAcross(stand, new CellCoord(stand.X - delta.X, stand.Y - delta.Y), policy)) return true;
            }
            return false;
        }

        private bool IsMultiBodyStand(int faceIndex, int depth, int height)
        {
            var face = perimeter[faceIndex];
            if ((face.faces & 3) == 0) return false;
            var candidate = new CellCoord(face.stand.X, face.stand.Y - depth);
            for (int i = 0; i < footprintCells.Length; i++) if (footprintCells[i] == candidate) return false;
            for (int i = 0; i < perimeter.Length; i++) if (perimeter[i].stand == candidate) return false;
            // Multiple exposed rows can describe the same foot position; enumerate it once.
            for (int i = 0; i < faceIndex; i++)
                if ((perimeter[i].faces & 3) != 0 && perimeter[i].stand.X == candidate.X &&
                    (long)perimeter[i].stand.Y - candidate.Y > 0 && (long)perimeter[i].stand.Y - candidate.Y < height) return false;
            return true;
        }
        private int MultiBodyStandCount(int height)
        {
            int count = 0;
            for (int i = 0; i < perimeter.Length; i++)
                for (int depth = 1; depth < height; depth++) if (IsMultiBodyStand(i, depth, height)) count++;
            return count;
        }
        private CellCoord MultiBodyStand(int index, int height)
        {
            for (int i = 0; i < perimeter.Length; i++)
                for (int depth = 1; depth < height; depth++)
                    if (IsMultiBodyStand(i, depth, height) && index-- == 0)
                        return new CellCoord(perimeter[i].stand.X, perimeter[i].stand.Y - depth);
            throw new System.ArgumentOutOfRangeException(nameof(index));
        }
        private bool CanInteractMulti(NavigationService navigation, TraversalPolicy policy, CellCoord stand)
        {
            if (!navigation.CanOccupy(stand, policy)) return false;
            for (int i = 0; i < footprintCells.Length; i++) if (footprintCells[i] == stand) return false;
            foreach (var face in perimeter)
            {
                if (face.stand == stand)
                    for (int side = 0; side < Sides.Length; side++)
                        if ((face.faces & (1 << side)) != 0 && navigation.CanReachAcross(stand,
                            new CellCoord(stand.X - Sides[side].X, stand.Y - Sides[side].Y), policy)) return true;
                long depth = (long)face.stand.Y - stand.Y;
                if (face.stand.X != stand.X || depth <= 0 || depth >= policy.StandingHeightCells) continue;
                for (int side = 0; side < 2; side++)
                    if ((face.faces & (1 << side)) != 0 && navigation.CanReachAcross(face.stand,
                        new CellCoord(face.stand.X - Sides[side].X, face.stand.Y), policy)) return true;
            }
            return false;
        }

        private CellCoord BoundaryStand(int index, int height)
        {
            var edge = boundary.Value;
            if (edge.Axis == BoundaryAxis.Vertical)
                return new CellCoord(edge.X - (index % 2 == 0 ? 1 : 0), edge.Y - index / 2);
            return index switch
            {
                0 => new CellCoord(edge.X, edge.Y),
                1 => new CellCoord(edge.X, edge.Y - height),
                2 => new CellCoord(edge.X - 1, edge.Y),
                _ => new CellCoord(edge.X + 1, edge.Y)
            };
        }

        private bool CanReachBoundary(NavigationService navigation, TraversalPolicy policy, CellCoord stand)
        {
            var edge = boundary.Value;
            long below = (long)edge.Y - stand.Y;
            bool candidate = edge.Axis == BoundaryAxis.Vertical
                ? ((long)stand.X == (long)edge.X - 1 || stand.X == edge.X) && below >= 0 && below < policy.StandingHeightCells
                : stand.X == edge.X && (below == 0 || below == policy.StandingHeightCells) ||
                  below == 0 && System.Math.Abs((long)stand.X - edge.X) == 1 &&
                  navigation.CanReachAcross(stand, new CellCoord(edge.X, edge.Y), policy);
            // The actor touches the near face; it never reaches through the target boundary.
            // Full body clearance rejects intervening floors, roofs, blocked terrain and fixtures.
            return candidate && navigation.CanOccupy(stand, policy);
        }

        private bool IsBodySide(CellCoord stand, TraversalPolicy policy) => bodyHeightSideApproaches &&
            System.Math.Abs((long)stand.X - Origin.X) == 1 && (long)Origin.Y - stand.Y > 0 &&
            (long)Origin.Y - stand.Y < policy.StandingHeightCells;
        private bool CanReachFromBodySide(NavigationService navigation, TraversalPolicy policy, CellCoord stand) =>
            navigation.CanOccupy(stand, policy) && navigation.CanReachAcross(new CellCoord(stand.X, Origin.Y), Origin, policy);
        private bool CanReachFromUpperSide(NavigationService navigation, TraversalPolicy policy, CellCoord stand)
        {
            var upper = new CellCoord(Origin.X, Origin.Y + 1);
            return navigation.CanInteractAcross(stand, upper, policy)
                && (unsupportedReach ? navigation.CanReachAcross(upper, Origin, policy) : navigation.CanInteractAcross(upper, Origin, policy));
        }

        public bool CanInteract(NavigationService navigation, TraversalPolicy policy, CellCoord from)
        {
            if (requiredStand.HasValue && requiredStand.Value != from) return false;
            if (excludedStand == from) return false;
            if (boundary.HasValue) return CanReachBoundary(navigation, policy, from);
            if (perimeter != null && bodyHeightSideApproaches) return CanInteractMulti(navigation, policy, from);
            if (IsBodySide(from, policy)) return CanReachFromBodySide(navigation, policy, from);
            if (upperSideApproaches && from.Y == Origin.Y + 1 && System.Math.Abs((long)from.X - Origin.X) == 1)
                return CanReachFromUpperSide(navigation, policy, from);
            if (perimeter == null) return navigation.CanInteractAcross(from, Origin, policy);
            for (int i = 0; i < perimeter.Length; i++)
                if (perimeter[i].stand == from) return AccessibleFrom(navigation, policy, i, from);
            return false;
        }
    }
}
