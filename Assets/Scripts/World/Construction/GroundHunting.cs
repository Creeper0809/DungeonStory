using System;
using DungeonStory.World.Spatial;
using DungeonStory.World.Inventory;

namespace DungeonStory.World.Construction
{
    public sealed partial class GroundResourceField
    {
        private long lastWildId;
        private Grid huntingGrid;
        private double huntClock;
        internal IWildlifeCombat Combat { get; private set; }

        public void BindHunting(Grid grid, IWildlifeCombat combat)
        {
            if (Combat != null || grid == null || combat == null) throw new ArgumentException("Invalid wildlife combat binding.");
            huntingGrid = grid; Combat = combat;
        }

        public bool TryReadWildlifeAt(CellCoord cell, out GroundNodeSnapshot snapshot)
        {
            if (FindAnimal(cell, out var animal)) { snapshot = new GroundNodeSnapshot(animal); return true; }
            snapshot = default;
            return false;
        }

        public string HuntOrderBlockReason(CellCoord cell) =>
            FindAnimal(cell, out var node) ? HuntOrderBlockReason(node) : "사냥 대상 없음";

        private string HuntOrderBlockReason(GroundResourceNode node)
        {
            if (!CanSeeWild(node.Cell)) return "현재 보이지 않음";
            if (node.OrderedUnits > 0) return node.Wild.Mood == WildlifeMood.Dead ? "이미 도축 지정됨" : "이미 사냥 지정됨";
            if (node.Wild.Busy) return "공격 진행 중";
            if (!HuntArea(node.Cell)) return "작업 금지 구역";
            return HabitatWaitReason(node.Definition.Life, node.Cell);
        }

        public bool TryOrderHunt(long id)
        {
            if (id <= 0) return false;
            foreach (var n in living)
                if (n.Wild?.Id == id)
                    return HuntOrderBlockReason(n).Length == 0 && OrderNode(n, n.Units);
            return false;
        }

        public bool TryCancelHunt(long id)
        {
            if (id <= 0) return false;
            foreach (var n in living)
                if (n.Wild?.Id == id && n.ManualOrderedUnits > 0)
                {
                    n.Wild.Reason = null;
                    if (!n.Wild.Busy) n.Wild.End();
                    n.CancelOrder(); ChangedHunt(); return true;
                }
            return false;
        }

        public bool TryReadWildlife(long id, out GroundNodeSnapshot snapshot)
        {
            if (id > 0)
                foreach (var n in living)
                    if (n.Wild?.Id == id) { snapshot = new GroundNodeSnapshot(n); return true; }
            snapshot = default;
            return false;
        }

        private bool TryChargeHit(string workerId, double damage, CellCoord source) =>
            Combat != null && Combat.Charge(workerId, damage, source);
        internal bool HuntArea(CellCoord cell) => system.Travel.Contains(cell) && (excavationWorkAllowed == null || excavationWorkAllowed(cell));
        internal bool DryStand(CellCoord cell) => HuntArea(cell) && (depthAt == null || depthAt(cell) <= .08);
        internal bool CanSeeWild(CellCoord target) => Combat != null && Combat.Visible(target);
        internal bool IsShallow(CellCoord fish)
        {
            if (!IsSwimmingWater(fish)) return false;
            double depth = depthAt(fish) * .5;
            for (int y = fish.Y + 1; y <= fish.Y + 2; y++)
            {
                var next = new CellCoord(fish.X, y);
                if (!system.Travel.Contains(next) || !isWater(next)) break;
                depth += depthAt(next);
            }
            return depth <= 1.5;
        }

        private bool WildSight(CellCoord from, CellCoord to) => ClearShot(from, to, null);
        internal bool ClearShot(CellCoord from, CellCoord to, string shooter)
        {
            if (huntingGrid == null || !huntingGrid.Contains(from) || !huntingGrid.Contains(to)) return false;
            int dx = to.X - from.X, dy = to.Y - from.Y;
            int steps = Math.Max(Math.Abs(dx), Math.Abs(dy));
            var prev = from;
            for (int i = 1; i <= steps; i++)
            {
                var point = new CellCoord(from.X + (int)Math.Round((double)i*dx/steps), from.Y + (int)Math.Round((double)i*dy/steps));
                if (point.X != prev.X && point.Y != prev.Y)
                {
                    var a = new CellCoord(point.X, prev.Y);
                    var b = new CellCoord(prev.X, point.Y);
                    if (!(OpenForShot(prev,a) && OpenForShot(a,point) || OpenForShot(prev,b) && OpenForShot(b,point))) return false;
                }
                else if (!OpenForShot(prev, point)) return false;
                if (shooter != null)
                    foreach (var worker in system.Workforce.Workers)
                        if (worker.Id != shooter && worker.Cell.X == point.X &&
                            (worker.Cell.Y == point.Y || worker.Cell.Y + 1 == point.Y)) return false;
                prev = point;
            }
            return true;
        }
        private bool OpenForShot(CellCoord a, CellCoord b)
        {
            if (!huntingGrid.TryGetCell(b, out var tile) || tile.Area == CellArea.Blocked) return false;
            return !huntingGrid.GetBoundary(new BoundaryCoord(Math.Max(a.X, b.X), Math.Max(a.Y, b.Y),
                a.X == b.X ? BoundaryAxis.Horizontal : BoundaryAxis.Vertical)).IsSolid;
        }

        internal double HuntClock => huntClock;
        internal void ChangedHunt() { Revision++; system.MarkChanged(); }

        private void AdvanceHunts(Grid grid, double delta, double now)
        {
            huntClock = now;
            for (int i = living.Count - 1; i >= 0; --i)
            {
                var node = living[i];
                var wild = node.Wild;
                if (wild == null) continue;
                if (double.IsNaN(wild.Start)) wild.Start = now - delta - wild.Elapsed;
                if (wild.Retry > 0 && (wild.Retry -= delta) <= 0 && !wild.AwaitingChange) ChangedHunt();
                if (wild.AwaitingChange && wild.Retry <= 0 &&
                    (wild.StalledGrid != system.Travel.GridRevision ||
                     CanSeeWild(node.Cell) && node.Cell != wild.StalledAt))
                { wild.AwaitingChange = false; ChangedHunt(); }
                if (wild.Mood == WildlifeMood.Dead || wild.Mood == WildlifeMood.Hooked) wild.CorpseAge += delta;
                if (node.OrderedUnits > 0 && CanSeeWild(node.Cell)) wild.LastSeen = node.Cell;
                if (!wild.Busy) continue;
                wild.Elapsed += delta;
                if (wild.Phase == HuntPhase.Flight)
                {
                    // A new obstruction matters only ahead of the projectile.
                    double fraction = Math.Min(1, wild.Elapsed / wild.Duration);
                    var tip = new CellCoord(wild.Origin.X + (int)Math.Round((wild.Aim.X - wild.Origin.X) * fraction),
                        wild.Origin.Y + (int)Math.Round((wild.Aim.Y - wild.Origin.Y) * fraction));
                    if (!ClearShot(wild.Trace, tip, wild.Hunter)) wild.Blocked = true;
                    wild.Trace = tip;
                }
                if (wild.Elapsed + 1e-8 < wild.Duration) continue;
                if (wild.Phase == HuntPhase.Flight)
                {
                    bool swims = node.Definition.Life.Swims;
                    wild.Hit = wild.RolledHit && !wild.Blocked && node.Cell == wild.Aim &&
                        (!swims || IsShallow(node.Cell));
                    bool struck = wild.Hit;
                    if (wild.Hit)
                    {
                        wild.Health = Math.Max(0, wild.Health - wild.Damage);
                        if (wild.Health <= 0)
                        {
                            wild.Mood = swims ? WildlifeMood.Hooked : WildlifeMood.Dead;
                            wild.CorpseAge = 0;
                            BindCarcass(node);
                            if (!swims)
                            {
                                // The order stays on the carcass. The shot can also land after cancellation.
                                string hunter = wild.Hunter;
                                wild.LastSeen = node.Cell;
                                wild.End();
                                node.Release(hunter);
                                if (system.Workforce.TryGet(hunter, out var worker)) worker.FinishHunt(node);
                                Combat.RecordKill(hunter, node.Cell);
                            }
                        }
                        else { wild.Hit = false; Scare(node, wild.Origin, true); }
                    }
                    if (!struck && node.Cell == wild.Aim) Scare(node, wild.Origin, false);
                    AlarmWildlife(wild.Aim, swims ? 3 : 5, node.Cell == wild.Aim ? wild.Id : 0);
                    if (swims) wild.Begin(HuntPhase.Reel, now, .85);
                    else if (wild.Mood != WildlifeMood.Dead)
                    {
                        if (node.WorkerId != null && node.OrderedUnits > 0) wild.Begin(HuntPhase.Approach, now);
                        else wild.End();
                    }
                }
                else
                {
                    if (wild.Hit)
                    {
                        if (system.Workforce.TryGet(wild.Hunter, out var angler) && angler.Cell == wild.Origin &&
                            !angler.IsCarried && angler.BagAvailableForRecovery(node.Definition.Life.Wildlife.Tool) && DryStand(wild.Origin) && WildSight(wild.Origin, node.Cell) &&
                            TryLand(node, wild.Origin, wild.Hunter)) continue;
                        // Interrupted recovery keeps the dead catch in the world for a later retrieval.
                        wild.Mood = WildlifeMood.Hooked;
                        wild.Reason = "회수 대기";

                    }
                    if (node.OrderedUnits == 0) node.Release(wild.Hunter);
                    if (node.WorkerId != null) wild.Begin(HuntPhase.Approach, now);
                    else wild.End();
                }
                ChangedHunt();
            }
        }

        internal bool TryLand(IHarvestNode target, CellCoord cell, string actor)
        {
            if (target is not GroundResourceNode node || !FindAnimal(node.Cell, out var current) || current != node ||
                node.Wild.Mood is not (WildlifeMood.Dead or WildlifeMood.Hooked)) return false;
            int amount = node.Units;
            if (!HarvestToGround(node, amount, cell)) return false;
            Harvested?.Invoke(actor, node.Item, amount, cell);
            ChangedHunt();
            return true;
        }
    }
}
