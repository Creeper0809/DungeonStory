using System;
using System.Collections.Generic;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Construction
{
    public sealed partial class GroundResourceField
    {
        private readonly Dictionary<CellCoord, List<ConstructionWorker>> wildlifeNeighbours = new();
        private double wildlifeSenseElapsed = .25;
        private static CellCoord WildlifeBucket(CellCoord cell) => new(cell.X / 8, cell.Y / 8);

        private void RefreshWildlifeNeighbours(double delta)
        {
            wildlifeSenseElapsed += delta;
            if (wildlifeSenseElapsed < .25) return;
            wildlifeSenseElapsed = 0;
            foreach (var bucket in wildlifeNeighbours.Values) bucket.Clear();
            foreach (var worker in system.Workforce.Workers)
            {
                if (worker.IsCarried) continue;
                var key = WildlifeBucket(worker.Cell);
                if (!wildlifeNeighbours.TryGetValue(key, out var bucket))
                    wildlifeNeighbours.Add(key, bucket = new List<ConstructionWorker>());
                bucket.Add(worker);
            }
        }

        private static double WildlifeDistance(CellCoord a, CellCoord b)
        { double x = a.X - b.X, y = a.Y - b.Y; return Math.Sqrt(x * x + y * y); }

        internal void AlarmWildlife(CellCoord from, double radius, long directlyHit = 0)
        {
            if (!double.IsFinite(radius) || radius <= 0) return;
            // Query occupied cells in the local sound area, rather than every resource node.
            int reach = checked((int)Math.Ceiling(radius));
            for (int x = from.X - reach; x <= from.X + reach; x++)
                for (int y = from.Y - reach; y <= from.Y + reach; y++)
                {
                    var cell = new CellCoord(x, y);
                    if (WildlifeDistance(cell, from) <= radius && FindAnimal(cell, out var node) && node.Wild.Id != directlyHit)
                        Scare(node, from, false);
                }
        }

        private void Scare(GroundResourceNode node, CellCoord from, bool hit, bool spread = true)
        {
            var wild = node.Wild;
            if (wild == null || wild.Mood is WildlifeMood.Dead or WildlifeMood.Hooked) return;
            bool wasCalm = wild.Mood is WildlifeMood.Calm or WildlifeMood.Alert;
            wild.Threat = from;
            if (wasCalm) wild.MoveSeconds = 0;
            if (hit) { wild.Provoked = true; wild.ThreatWorker = wild.Hunter; }
            wild.Alertness = Math.Max(1, wild.Alertness);
            if (wild.Mood is WildlifeMood.Charge or WildlifeMood.Threat) return;
            if (hit && node.Definition.Life.Wildlife.Retaliates && WildlifeDistance(node.Cell, from) <= 3)
                BeginWildThreat(node);
            else { wild.Mood = WildlifeMood.Flee; wild.MoodSeconds = 4; }
            if (spread && wasCalm) SignalWildlifeFlight(node);
        }

        private void SignalWildlifeFlight(GroundResourceNode source)
        {
            for (int dx = -3; dx <= 3; dx++)
                for (int dy = -3; dy <= 3; dy++)
                {
                    if (dx * dx + dy * dy > 9 || dx == 0 && dy == 0) continue;
                    var cell = new CellCoord(source.Cell.X + dx, source.Cell.Y + dy);
                    if (FindAnimal(cell, out var other) &&
                        other.Wild.Mood is WildlifeMood.Calm or WildlifeMood.Alert)
                        Scare(other, source.Cell, false, false);
                }
        }

        private void BeginWildThreat(GroundResourceNode node)
        {
            var wild = node.Wild;
            wild.Mood = WildlifeMood.Threat; wild.MoodSeconds = .8;
            wild.Heading = Math.Sign(wild.Threat.X - node.Cell.X);
            if (wild.Heading == 0) wild.Heading = node.PreviousHeading == 0 ? 1 : node.PreviousHeading;
            wild.MoveSeconds = 0;
        }

        private bool SenseWildlife(GroundResourceNode node, double elapsed)
        {
            var wild = node.Wild; var profile = node.Definition.Life.Wildlife;
            int radius = (int)Math.Ceiling(profile.AlertRange / 8) + 1;
            var centre = WildlifeBucket(node.Cell);
            ConstructionWorker nearest = null; double best = double.MaxValue, stimulus = 0;
            for (int x = centre.X - radius; x <= centre.X + radius; x++)
                for (int y = centre.Y - radius; y <= centre.Y + radius; y++)
                {
                    if (!wildlifeNeighbours.TryGetValue(new CellCoord(x, y), out var bucket)) continue;
                    foreach (var worker in bucket)
                    {
                        worker.ReadExpeditionCondition(out bool downed, out _);
                        if (downed) continue;
                        double distance = WildlifeDistance(node.Cell, worker.Cell);
                        if (distance > profile.AlertRange || distance >= best || !WildSight(node.Cell, worker.Cell)) continue;
                        bool ahead = wild.Heading == 0 || Math.Sign(worker.Cell.X - node.Cell.X) == wild.Heading;
                        double speed = worker.Navigation.Walking * 100 / worker.Navigation.Definition.WalkCost;
                        double moving = worker.NextCell.HasValue ? .8 + Math.Min(3, speed) * .4 : .45;
                        double strength = moving * (ahead ? 1 : .65) * (1 - distance / profile.AlertRange);
                        if (strength <= .08) continue;
                        nearest = worker; best = distance; stimulus = strength;
                    }
                }
            if (nearest == null) { wild.Alertness = Math.Max(0, wild.Alertness - elapsed * .3); return false; }
            wild.Threat = nearest.Cell; wild.ThreatWorker = nearest.Id;
            wild.Alertness = Math.Min(2, wild.Alertness + elapsed * stimulus);
            if (wild.Mood is WildlifeMood.Calm or WildlifeMood.Alert)
            {
                if (wild.Alertness >= .8 || best < (node.Definition.Life.Swims ? 1 : 1.5))
                { wild.MoveSeconds = 0; wild.Mood = WildlifeMood.Flee; wild.MoodSeconds = 4; SignalWildlifeFlight(node); }
                else if (wild.Alertness >= .2) wild.Mood = WildlifeMood.Alert;
            }
            else if (wild.Mood == WildlifeMood.Flee && best < profile.AlertRange * .7) wild.MoodSeconds = 4;
            return true;
        }

        private bool WildlifeOpen(Grid grid, CellCoord cell) =>
            grid.TryGetCell(cell, out var tile) && tile.Area != CellArea.Blocked && grid.GetPlacements(cell).Count == 0;

        private static bool WildlifeEdge(Grid grid, CellCoord from, CellCoord to) =>
            !grid.GetBoundary(new BoundaryCoord(Math.Max(from.X, to.X), Math.Max(from.Y, to.Y),
                from.X == to.X ? BoundaryAxis.Horizontal : BoundaryAxis.Vertical)).IsSolid;

        private bool WildlifeConstructionCell(CellCoord cell)
        {
            foreach (var site in system.Sites)
            {
                if (site.IsCancelled || site.Kind != ConstructionProjectKind.Build) continue;
                var shape = site.Definition.ShapeAt(site.Rotation);
                if (shape.Layer != OccupancyLayer.Structure) continue;
                for (int i = 0; i < shape.Count; i++)
                {
                    var offset = shape.GetOffset(i);
                    if (site.Cell.X + offset.X == cell.X && site.Cell.Y + offset.Y == cell.Y) return true;
                }
            }
            return false;
        }

        private bool LandPassage(Grid grid, GroundResourceNode node, int heading, out CellCoord destination)
        {
            var from = node.Cell;
            for (int option = 0; option < 3; option++)
            {
                int rise = option == 0 ? 0 : option == 1 ? 1 : -1;
                var to = new CellCoord(from.X + heading, from.Y + rise);
                if (animalSlots.ContainsKey(to) || WildlifeConstructionCell(to) || !DryGround(grid, to)) continue;
                var corner = rise > 0 ? new CellCoord(from.X, to.Y) : new CellCoord(to.X, from.Y);
                if (!WildlifeOpen(grid, corner) || !WildlifeEdge(grid, from, corner)) continue;
                if (rise != 0 && !WildlifeEdge(grid, corner, to)) continue;
                destination = to; return true;
            }
            destination = default; return false;
        }

        private double EscapeScore(Grid grid, GroundResourceNode node, CellCoord to)
        {
            var wild = node.Wild;
            double score = WildlifeDistance(to, wild.Threat);
            if (!WildSight(wild.Threat, to)) score += 2;
            if (node.Definition.Life.Swims && depthAt != null) score += Math.Min(2, depthAt(to)) * .5;
            if (!node.Definition.Life.Swims && nodeSlots.ContainsKey(to))
                score += Math.Min(1, node.Definition.Life.Wildlife.Evasion * .1);
            if (to.Equals(node.PreviousCell)) score -= .3;
            int away = Math.Sign(to.X - wild.Threat.X);
            var exit = new CellCoord(to.X + away, to.Y);
            if (away != 0 && WildlifeOpen(grid, exit) && WildlifeEdge(grid, to, exit)) score += .25;
            return score;
        }

        private bool TryWildEscape(Grid grid, GroundResourceNode node, double now)
        {
            bool swims = node.Definition.Life.Swims;
            bool found = false; CellCoord best = default; double score = double.NegativeInfinity;
            for (int dx = -1; dx <= 1; dx++)
                for (int dy = -1; dy <= 1; dy++)
                {
                    if (dx == 0 && dy == 0 || !swims && (dx == 0 || dy != 0)) continue;
                    var to = new CellCoord(node.Cell.X + dx, node.Cell.Y + dy);
                    if (swims)
                    {
                        if (!SwimPassage(grid, node.Cell, to)) continue;
                        if (dx != 0 && dy != 0)
                        {
                            var side = new CellCoord(to.X, node.Cell.Y);
                            var up = new CellCoord(node.Cell.X, to.Y);
                            if (!SwimPassage(grid, node.Cell, side) || !SwimPassage(grid, node.Cell, up) ||
                                !SwimPassage(grid, side, to) || !SwimPassage(grid, up, to)) continue;
                        }
                    }
                    else if (!LandPassage(grid, node, dx, out to)) continue;
                    double candidate = EscapeScore(grid, node, to);
                    if (candidate <= score) continue;
                    best = to; score = candidate; found = true;
                }
            if (!found) return false;
            // At a dead end, hold cover instead of bouncing into and away from the threat.
            if ((!swims || IsSwimmingWater(node.Cell)) &&
                WildlifeDistance(best, node.Wild.Threat) < WildlifeDistance(node.Cell, node.Wild.Threat) &&
                WildSight(node.Wild.Threat, best)) return false;
            node.Wild.Heading = Math.Sign(best.X - node.Cell.X);
            MoveWildlife(node, best, now); return true;
        }

        private bool ChargeContact(GroundResourceNode node)
        {
            var centre = WildlifeBucket(node.Cell);
            for (int x = centre.X - 1; x <= centre.X + 1; x++)
                for (int y = centre.Y - 1; y <= centre.Y + 1; y++)
                {
                    if (!wildlifeNeighbours.TryGetValue(new CellCoord(x, y), out var bucket)) continue;
                    foreach (var worker in bucket)
                        if (worker.Cell.X == node.Cell.X && Math.Abs(worker.Cell.Y - node.Cell.Y) <= 1 && WildSight(node.Cell, worker.Cell) &&
                            TryChargeHit(worker.Id, node.Definition.Life.Wildlife.StrikeDamage, node.Cell)) return true;
                }
            return false;
        }

        private void AdvanceWildlife(Grid grid, GroundResourceNode node, double delta, double now)
        {
            var wild = node.Wild; var life = node.Definition.Life; var profile = life.Wildlife;
            if (wild.Mood is WildlifeMood.Dead or WildlifeMood.Hooked) return;
            wild.SenseSeconds += delta;
            if (wild.SenseSeconds >= .25)
            {
                double elapsed = wild.SenseSeconds; wild.SenseSeconds = 0;
                SenseWildlife(node, elapsed);
                if (wild.Mood == WildlifeMood.Alert && wild.Alertness < .1) wild.Mood = WildlifeMood.Calm;
            }
            if (node.Clearing && wild.Mood is WildlifeMood.Calm or WildlifeMood.Alert)
            { wild.MoveSeconds = 0; wild.Threat = node.Cell; wild.Mood = WildlifeMood.Flee; wild.MoodSeconds = 4; }
            // Decide at the moment the boar detects that it is cornered. Smaller animals
            // can leave before its next running step and open up the very same tile.
            if (profile.Retaliates && wild.Mood == WildlifeMood.Flee && wild.ThreatWorker != null &&
                WildlifeDistance(node.Cell, wild.Threat) < 2 &&
                !LandPassage(grid, node, -1, out _) && !LandPassage(grid, node, 1, out _))
                BeginWildThreat(node);
            if (wild.Mood == WildlifeMood.Threat)
            {
                wild.MoodSeconds -= delta;
                if (wild.MoodSeconds > 0) return;
                wild.Mood = WildlifeMood.Charge; wild.ChargeSteps = 4; wild.MoveSeconds = 0;
            }
            else if (wild.Mood is WildlifeMood.Flee or WildlifeMood.Recover)
            {
                wild.MoodSeconds -= delta;
                if (wild.MoodSeconds <= 0)
                { wild.Mood = WildlifeMood.Calm; wild.Provoked = false; wild.MoveSeconds = 0; }
            }
            // Alert animals can still be stranded when their pool drains.
            if (life.Swims && !IsSwimmingWater(node.Cell))
            {
                if (!TryWildEscape(grid, node, now)) { RemoveNode(node); ChangedHunt(); }
                return;
            }
            if (wild.Mood is WildlifeMood.Alert or WildlifeMood.Recover) return;
            bool fleeing = wild.Mood == WildlifeMood.Flee, charge = wild.Mood == WildlifeMood.Charge;
            double period = fleeing || charge ? profile.FleeSeconds : life.RoamSeconds;
            if (period <= 0) return;
            // Wounds reduce speed without changing the definition shared by other animals.
            period /= .5 + .5 * Math.Clamp(wild.Health / profile.Health, 0, 1);
            wild.MoveSeconds += delta;
            while (wild.MoveSeconds >= period)
            {
                wild.MoveSeconds -= period; node.SwimDuration = period;
                double movedAt = now - wild.MoveSeconds;
                if (charge)
                {
                    if (ChargeContact(node) || !LandPassage(grid, node, wild.Heading, out var to))
                    { wild.Mood = WildlifeMood.Recover; wild.MoodSeconds = 2; break; }
                    MoveWildlife(node, to, movedAt);
                    if (ChargeContact(node) || --wild.ChargeSteps <= 0)
                    { wild.Mood = WildlifeMood.Recover; wild.MoodSeconds = 2; break; }
                }
                else if (fleeing)
                {
                    if (TryWildEscape(grid, node, movedAt)) continue;
                    if (profile.Retaliates && (wild.Provoked || WildlifeDistance(node.Cell, wild.Threat) < 2)) BeginWildThreat(node);
                    break;
                }
                else if (life.Swims) TrySwim(grid, node, movedAt);
                else
                {
                    uint turn = unchecked((uint)(now / period) * 2654435761u + (uint)wild.Id * 2246822519u);
                    int heading = wild.Heading == 0 || (turn & 7) == 0 ? ((turn & 16) == 0 ? -1 : 1) : wild.Heading;
                    for (int side = 0; side < 2; side++, heading = -heading)
                        if (LandPassage(grid, node, heading, out var to))
                        { wild.Heading = heading; MoveWildlife(node, to, movedAt); break; }
                }
            }
        }
    }
}
