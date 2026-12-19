using System;
using System.Collections.Generic;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Construction
{
    public sealed partial class GroundResourceField
    {
        private readonly List<GroundResourceNode> living = new();
        private Func<CellCoord, double> depthAt;
        private double surfaceElapsed;
        public event Action<string, string, string, int, CellCoord> DiscoveryCompleted;

        private Predicate<CellCoord> isWater;
        internal void BindWater(Func<CellCoord, double> depth, Predicate<CellCoord> water)
        {
            depthAt = depth; isWater = water;
        }

        private static bool Timed(HarvestDefinition definition) =>
            definition.Life is { } life && (life.GrowthSeconds > 0 || life.RoamSeconds > 0 || life.RequiresShore || life.Wildlife != null);

        private void RegisterNode(GroundResourceNode node)
        {
            Slots(node).Add(node.Cell, nodes.Count);
            nodes.Add(node);
            if (Timed(node.Definition)) living.Add(node);
        }

        public string HarvestWaitReason(CellCoord cell) =>
            FindNode(cell, out var node) ? HabitatWaitReason(node.Definition.Life, cell) : string.Empty;

        private string HabitatWaitReason(HarvestLife life, CellCoord cell)
        {
            if (life?.Swims == true && !IsSwimmingWater(cell)) return "물고기가 머물 수 있는 물이 없습니다.";
            return life?.RequiresShore == true && !IsBank(cell) ? "물이 부족해 낚시를 할 수 없습니다." : string.Empty;
        }

        public bool IsSwimmingWater(CellCoord cell) =>
            depthAt != null && system.Travel.Contains(cell) && depthAt(cell) >= .5 && isWater(cell);

        public bool IsBank(CellCoord cell) => TryReadBankWater(cell, out _);

        public bool TryReadBankWater(CellCoord cell, out CellCoord water)
        {
            water = default;
            if (depthAt == null || !system.Travel.Contains(cell) || depthAt(cell) > .08) return false;
            for (int dx = -1; dx <= 1; dx += 2)
                for (int dy = 0; dy >= -2; dy--)
                {
                    var next = new CellCoord(cell.X + dx, cell.Y + dy);
                    if (system.Travel.Contains(next) && depthAt(next) > .15 && isWater(next)) { water = next; return true; }
                }
            return false;
        }

        private bool DryGround(Grid grid, CellCoord cell)
        {
            return grid.TryGetCell(cell, out var open) && open.Area == CellArea.Exterior &&
                grid.TryGetCell(new CellCoord(cell.X, cell.Y - 1), out var support) &&
                support.Area == CellArea.Blocked && support.IsNaturalTerrain &&
                grid.GetPlacements(cell).Count == 0 && (depthAt == null || depthAt(cell) <= .08);
        }

        private void ReplaceLiving(int index, GroundResourceNode node, HarvestDefinition next, int units)
        {
            var replacement = new GroundResourceNode(node.Cell, next, units);
            replacement.SetClearingRequired(node.Clearing);
            nodes[nodeSlots[node.Cell]] = replacement;
            if (Timed(next)) living[index] = replacement;
            else living.RemoveAt(index);
            Revision++; system.MarkChanged();
        }

        internal bool RestoreGrowth(CellCoord cell, string definition, double elapsed)
        {
            if (!FindSavedNode(cell, definition, out var node) || !double.IsFinite(elapsed) || elapsed < 0 ||
                elapsed > (node.Definition.Life?.GrowthSeconds ?? 0)) return false;
            node.GrowthElapsed = elapsed;
            return true;
        }

        private void MoveWildlife(GroundResourceNode node, CellCoord destination, double now)
        {
            var origin = node.Cell;
            var slots = Slots(node);
            int slot = slots[origin];
            slots.Remove(origin); slots.Add(destination, slot);
            if (origin.X != node.PreviousCell.X) node.PreviousHeading = Math.Sign(origin.X - node.PreviousCell.X);
            node.Relocate(destination);
            node.SetClearingRequired(false);
            if (node.Wild != null && origin.X != destination.X) node.Wild.Heading = Math.Sign(destination.X - origin.X);
            node.PreviousCell = origin; node.MovedAt = now;
            Revision++;
            if (node.OrderedUnits > 0 || node.Wild == null) system.MarkChanged();
        }

        private bool SwimPassage(Grid grid, CellCoord from, CellCoord to)
        {
            if (!IsSwimmingWater(to) || animalSlots.ContainsKey(to) || nodeSlots.ContainsKey(to) || WildlifeConstructionCell(to) || !grid.TryGetCell(to, out var tile) ||
                tile.Area == CellArea.Blocked || grid.GetPlacements(to).Count != 0) return false;
            var edge = grid.GetBoundary(new BoundaryCoord(Math.Max(from.X, to.X), Math.Max(from.Y, to.Y),
                from.X == to.X ? BoundaryAxis.Horizontal : BoundaryAxis.Vertical));
            return edge.TransmitsLiquid && !edge.IsSolid;
        }

        private bool TrySwim(Grid grid, GroundResourceNode node, double now)
        {
            var from = node.Cell;
            uint turn = unchecked((uint)(now / node.Definition.Life.RoamSeconds) * 2654435761u +
                (uint)from.X * 2246822519u + (uint)from.Y * 3266489917u);
            turn ^= turn >> 16;
            int heading = from.X - node.PreviousCell.X;
            if (heading == 0) heading = (turn & 16) == 0 ? -1 : 1;
            int depth = (turn & 64) == 0 ? -1 : 1;
            bool changeDepth = from.Y == node.PreviousCell.Y && (turn & 3) == 0;
            for (int side = 0; side < 2; side++, heading = -heading)
            {
                var ahead = new CellCoord(from.X + heading, from.Y);
                if (!SwimPassage(grid, from, ahead)) continue;
                // The whole turn must be submerged. Both paths around a corner must be clear.
                if (changeDepth)
                {
                    for (int i = 0; i < 2; i++, depth = -depth)
                    {
                        var beside = new CellCoord(from.X, from.Y + depth);
                        var diagonal = new CellCoord(ahead.X, beside.Y);
                        if (!SwimPassage(grid, from, beside) || !SwimPassage(grid, beside, diagonal) ||
                            !SwimPassage(grid, ahead, diagonal)) continue;
                        MoveWildlife(node, diagonal, now);
                        return true;
                    }
                }
                MoveWildlife(node, ahead, now);
                return true;
            }
            // A narrow pool can require returning through its only vertical opening.
            for (int i = 0; i < 2; i++, depth = -depth)
            {
                var to = new CellCoord(from.X, from.Y + depth);
                if (!SwimPassage(grid, from, to)) continue;
                MoveWildlife(node, to, now);
                return true;
            }
            return false;
        }

        // Wildlife and attacks advance every world tick. Plant growth keeps its coarse clock.
        internal void AdvanceSurface(Grid grid, double delta, double now)
        {
            AdvanceHunts(grid, delta, now);
            if (living.Count == 0) return;
            RefreshWildlifeNeighbours(delta);
            for (int i = living.Count - 1; i >= 0; i--)
            {
                var wildlife = living[i];
                if (wildlife.Wild != null) AdvanceWildlife(grid, wildlife, delta, now);
            }
            surfaceElapsed += delta;
            if (surfaceElapsed < 1) return;
            double elapsed = surfaceElapsed;
            surfaceElapsed = 0;
            for (int i = living.Count - 1; i >= 0; i--)
            {
                var node = living[i];
                var life = node.Definition.Life;
                if (node.Wild != null || node.WorkerId != null) continue;
                if (life.Swims)
                {
                    bool stranded = !IsSwimmingWater(node.Cell);
                    if (!stranded)
                    {
                        if (node.OrderedUnits != 0) continue;
                        node.Waited += elapsed;
                        if (node.Waited < life.RoamSeconds) continue;
                    }
                    node.Waited = 0;
                    // Surface updates are quantized to whole passes of the wildlife clock.
                    node.SwimDuration = Math.Ceiling(life.RoamSeconds / elapsed) * elapsed;
                    if (!TrySwim(grid, node, now) && stranded)
                    {
                        // An isolated, drained pool can no longer sustain its wildlife.
                        RemoveNode(node);
                        Revision++; system.MarkChanged();
                    }
                    continue;
                }
                // A dry bank can still be cleared for construction. Never issue fish for that work.
                if (life.RequiresShore && life.Remains != null && (node.OrderedUnits == 0 || node.Clearing) && !IsBank(node.Cell))
                {
                    ReplaceLiving(i, node, definitions[life.Remains], life.RemainsUnits);
                    continue;
                }
                if (node.OrderedUnits != 0) continue;
                if (life.GrowthSeconds > 0 && DryGround(grid, node.Cell))
                {
                    node.GrowthElapsed = Math.Min(life.GrowthSeconds, node.GrowthElapsed + elapsed);
                    if (node.GrowthElapsed >= life.GrowthSeconds)
                    {
                        var next = definitions[life.GrowsInto];
                        if (next.Life?.RequiresShore == true && !IsBank(node.Cell)) continue;
                        ReplaceLiving(i, node, next, life.MatureUnits);
                        continue;
                    }
                }
                if (life.RoamSeconds <= 0) continue;
                node.Waited += elapsed;
                if (node.Waited < life.RoamSeconds) continue;
                node.Waited = 0;
                var origin = node.Cell;
                int heading = (unchecked((uint)(now / life.RoamSeconds) * 2654435761u +
                    (uint)origin.X * 2246822519u + (uint)origin.Y) & 4u) == 0 ? -1 : 1;
                for (int side = 0; side < 2; side++, heading = -heading)
                {
                    var dest = new CellCoord(origin.X + heading, origin.Y);
                    if (!DryGround(grid, dest) || nodeSlots.ContainsKey(dest) ||
                        grid.GetBoundary(new BoundaryCoord(Math.Max(dest.X, origin.X), origin.Y, BoundaryAxis.Vertical)).IsSolid)
                        continue;
                    MoveWildlife(node, dest, now);
                    break;
                }
            }
        }
    }
}
