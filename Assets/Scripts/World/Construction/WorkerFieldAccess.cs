using System;
using DungeonStory.World.Hauling;
using DungeonStory.World.Inventory;
using DungeonStory.World.Navigation;
using DungeonStory.World.Persistence;
using DungeonStory.World.Residents;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Construction
{
    public sealed partial class ConstructionWorkforce
    {
        public bool TryReadAccessInstallation(string id, out CellCoord landing, out float progress)
        {
            if (TryGet(id, out var worker)) return worker.ReadInstallation(out landing, out progress);
            landing = default; progress = 0; return false;
        }
    }

    internal sealed partial class ConstructionWorker
    {
        // A tool is either held at its real source, in this worker's bag, or installed in a link.
        private sealed class AccessOrder
        {
            internal FieldAccessTool Tool;
            internal CellCoord Start, End, Goal;
            internal string Site;
            internal PickupReservation Claim;
            internal double Work;
        }
        private AccessOrder access;

        internal bool ReadInstallation(out CellCoord landing, out float progress)
        {
            landing = default;
            progress = 0;
            if (access == null || access.Work <= 0 || SourceId != null || Cell != access.Start ||
                NextCell.HasValue || Stage != ConstructionWorkerStage.InstallingAccess) return false;
            landing = access.End;
            progress = (float)(access.Work / access.Tool.Seconds);
            return true;
        }

        private bool TryEquipAccess(WorkArea work, string site = null)
        {
            var kit = workforce.FieldPolicy;
            if (kit == null || kit.Tools.Count == 0 || !Navigation.CanWalk || HasCargo || dispatchOwner == DispatchOwner.Manual) return false;
            foreach (var other in workforce.Workers)
                if (other.access != null && other.access.Goal == work.Origin && other.access.Site == site) return false;
            var travel = system.Travel;
            var nav = travel.Navigation;
            var policy = Navigation.Policy;
            AccessOrder best = null;
            ConstructionSupply stock = null;
            PathResult pickup = null;
            double score = double.MaxValue;
            foreach (var tool in kit.Tools)
            {
                if (FreeCarryUnits(tool.Item) == 0) continue;
                foreach (var supply in system.Supplies)
                {
                    if (supply.Available(tool.Item) <= 0 || !Navigation.TryPlan(travel, Cell, supply.Area, out var toStock)) continue;
                    var origin = toStock.Steps.Count == 0 ? Cell : toStock.Steps[toStock.Steps.Count - 1].To;
                    var reachable = nav.MapRoutes(origin, policy, false);
                    // Work may be several steps back from the lip. Test actual stands, not the solid target.
                    for (int i = 0; i < work.GetStandCount(policy); i++)
                    {
                        var stand = work.Stand(i, policy);
                        if (!travel.Contains(stand) || !work.AccessibleFrom(nav, policy, i, stand) ||
                            reachable.TryGetCost(stand, out _)) continue;
                        for (int offset = -tool.Reach; offset <= tool.Reach; offset++)
                        {
                            var end = new CellCoord(stand.X + offset, stand.Y);
                            if (!travel.Contains(end) || !nav.CanOccupy(end, policy) || reachable.TryGetCost(end, out _)) continue;
                            for (int rise = 1; rise <= tool.Reach; rise++)
                            for (int side = -1; side <= 1; side++)
                            {
                                var start = new CellCoord(end.X + side, end.Y + (tool.Descend ? rise : -rise));
                                if (!travel.Contains(start) || !reachable.TryGetCost(start, out var toStart)) continue;
                                var link = tool.Create(start, end, "access-preview");
                                if (!nav.TryReadPlannedStairCost(link, policy, out var cross) ||
                                    !ClearVerticalRun(link) || !nav.TryGetPathCost(end, stand, policy, out var tail) ||
                                    !nav.TryGetPathCost(stand, end, policy, out _) || !nav.TryGetPathCost(start, Cell, policy, out _)) continue;
                                double cost = (double)toStock.Cost + toStart + cross + tail + tool.Seconds * 100;
                                if (cost >= score || AccessClaimed(start, end)) continue;
                                score = cost;
                                best = new AccessOrder { Tool = tool, Start = start, End = end, Site = site, Goal = work.Origin };
                                stock = supply;
                                pickup = toStock;
                            }
                        }
                    }
                }
            }
            if (best == null || !stock.TryReserve(Id, best.Tool.Item, 1, out best.Claim)) return false;
            access = best;
            Stage = ConstructionWorkerStage.InstallingAccess;
            Item = best.Tool.Item;
            SourceId = stock.Id;
            Units = 1;
            targetArea = stock.Area;
            Navigation.SetPath(pickup);
            system.MarkChanged();
            return true;
        }

        private bool AccessClaimed(CellCoord start, CellCoord end)
        {
            foreach (var other in workforce.Workers)
                if (other.access is { } a && (a.Start == start && a.End == end || a.Start == end && a.End == start))
                    return true;
            return false;
        }

        private bool ClearVerticalRun(TraversalLink link)
        {
            int column = link.From.Y < link.To.Y ? link.From.X : link.To.X;
            for (int y = Math.Min(link.From.Y, link.To.Y) + 1; y <= Math.Max(link.From.Y, link.To.Y); y++)
                if (system.Travel.GetBoundary(new BoundaryCoord(column, y, BoundaryAxis.Horizontal)).Kind != BoundaryKind.Open)
                    return false;
            return true;
        }

        private bool ReadAccessGoal(out WorkArea goal)
        {
            goal = default;
            if (access.Site != null)
            {
                if (!system.TryGetSite(access.Site, out var site) || site.IsCancelled || site.Area.Origin != access.Goal) return false;
                goal = site.Area;
                return true;
            }
            if (!system.Ground.TryGetNode(access.Goal, out var node) || node.OrderedUnits <= 0 ||
                node.WorkerId != null || !system.Ground.CanWorkHarvest(node)) return false;
            goal = node.Area;
            return true;
        }

        private void AdvanceAccess(double seconds)
        {
            if (!ReadAccessGoal(out var goal)) { ResetJob(); return; }
            var travel = system.Travel;
            if (SourceId != null)
            {
                if (!access.Claim.IsUsable) { ResetJob(); return; }
                var result = Navigation.Approach(travel, targetArea, ref seconds);
                if (result == MovementResult.Unreachable) { ResetJob(); return; }
                if (result != MovementResult.Arrived) return;
                if (!access.Claim.Collect(cargo, CarryFactor)) { ResetJob(); return; }
                access.Claim = default;
                if (access.Site == null && system.TryGetSupply(SourceId, out var store) &&
                    travel.Navigation.TryGetPathCost(Cell, access.Start, Navigation.Policy, out var approach) &&
                    Navigation.TryPlan(travel, access.End, goal, out var tail))
                {
                    var climb = access.Tool.Create(access.Start, access.End, "approach");
                    PackAt(store, tail, approach + (double)climb.Cost);
                }
                SourceId = null;
                Navigation.SetPath(null);
                system.RecordMaterialCollected(Id, Item, 1, StockUse.Usable, Cell);
                PauseForItemHandling();
                system.MarkChanged();
                return;
            }
            var move = Navigation.ApproachAnchor(travel, access.Start, ref seconds);
            if (move == MovementResult.Unreachable) { ResetJob(); return; }
            if (move != MovementResult.Arrived || (access.Work += seconds) < access.Tool.Seconds) return;
            var link = access.Tool.Create(access.Start, access.End, Guid.NewGuid().ToString("N"));
            if (travel.Navigation.CanPlanStairLink(link, Navigation.Policy) && ClearVerticalRun(link) &&
                !Navigation.TryPlan(travel, Cell, goal, out _) &&
                Navigation.TryPlan(travel, access.End, goal, out _, returnTo: access.End) &&
                cargo.TryReserve(Id, Item, 1, out var spent))
            {
                if (spent.TryConsumeIf(() => workforce.Deploy(link)))
                {
                    workforce.Installed(Id, Item);
                    bool retain = PackedForWork;
                    ResetJob();
                    packedForWork = retain;
                    return;
                }
                spent.Release();
            }
            ResetJob();
        }

        internal void CaptureAccess(SavedConstructionWorker row)
        {
            if (access == null) return;
            row.accessStart = new SavedCell(access.Start);
            row.accessEnd = new SavedCell(access.End);
            row.accessSite = access.Site;
            row.groundCell = new SavedCell(access.Goal);
            row.accessWork = access.Work;
        }

        internal bool RestoreAccess(SavedConstructionWorker row)
        {
            if (Stage != ConstructionWorkerStage.InstallingAccess) return true;
            if (workforce.FieldPolicy == null || !double.IsFinite(row.accessWork) || row.accessWork < 0) return false;
            foreach (var tool in workforce.FieldPolicy.Tools)
            {
                if (tool.Item != Item) continue;
                var order = new AccessOrder { Tool = tool, Start = row.accessStart.Coordinate, End = row.accessEnd.Coordinate,
                    Site = string.IsNullOrEmpty(row.accessSite) ? null : row.accessSite, Goal = row.groundCell.Coordinate, Work = row.accessWork };
                if (!tool.Supports(order.Start, order.End) || !system.Travel.Contains(order.Start) ||
                    !system.Travel.Contains(order.End) || !system.Travel.Contains(order.Goal) ||
                    order.Work >= tool.Seconds || AccessClaimed(order.Start, order.End)) return false;
                if (SourceId != null)
                {
                    if (HasCargo || order.Work != 0 || !system.TryGetSupply(SourceId, out var source) ||
                        !source.TryReserve(Id, Item, 1, out order.Claim)) return false;
                    targetArea = source.Area;
                }
                else if ((!PackedForWork && cargo.CountedTotal != 1) || cargo.Available(Item) != 1) return false;
                access = order;
                return true;
            }
            return false;
        }
    }
}
