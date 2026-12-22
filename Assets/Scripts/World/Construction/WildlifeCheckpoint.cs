using System;
using System.Collections.Generic;
using DungeonStory.World.Inventory;
using DungeonStory.World.Construction;
using DungeonStory.World.Persistence;

namespace DungeonStory.World.Persistence
{
    [Serializable]
    public sealed class SavedWildlife
    {
        public long id;
        public SavedStockLot[] food;
        public bool stalled;
        public SavedCell stalledAt;
        public uint random;
        public int heading, mood, phase, attempts, charge;
        public double health, alert, moodSeconds, move, age, elapsed, duration, damage, retry, search, outing, wait, dressing;
        public string hunter, threatWorker;
        public SavedCell cell, origin, aim, seen, threat, trace;
        public bool provoked, hit, onTarget, blocked;

        internal static SavedWildlife Capture(IHarvestNode node)
        {
            var x = node.Wild;
            return new SavedWildlife
            {
                cell = new SavedCell(node.Cell), food = x.Carcass?.CaptureLots(), stalled = x.AwaitingChange,
                stalledAt = new SavedCell(x.StalledAt), id = x.Id, random = x.Random, heading = x.Heading,
                mood = (int)x.Mood, phase = (int)x.Phase, attempts = x.Attempts, charge = x.ChargeSteps,
                health = x.Health, alert = x.Alertness, moodSeconds = x.MoodSeconds, move = x.MoveSeconds,
                age = x.CorpseAge, elapsed = x.Elapsed, duration = x.Duration, damage = x.Damage,
                retry = Math.Max(0,x.Retry), search = x.Search, outing = x.Outing, wait = x.Wait, dressing = x.DressWork,
                hunter = x.Hunter, threatWorker = x.ThreatWorker, provoked = x.Provoked, hit = x.Hit,
                onTarget = x.RolledHit, blocked = x.Blocked, origin = new SavedCell(x.Origin), aim = new SavedCell(x.Aim),
                seen = new SavedCell(x.LastSeen), threat = new SavedCell(x.Threat), trace = new SavedCell(x.Trace)
            };
        }
    }
}

namespace DungeonStory.World.Construction
{
    public sealed partial class GroundResourceField
    {
        internal long LastWildId => lastWildId;
        internal void RestoreWildlife(SavedWildlife[] records, long highest)
        {
            // Old v125 worlds did not yet have a wildlife table. TryAddNode assigned stable identities.
            if (highest == 0 && (records == null || records.Length == 0)) return;
            if (records == null || highest < 0) throw new ArgumentException("Missing wildlife table.");
            var ids = new HashSet<long>();
            var cells = new HashSet<DungeonStory.World.Spatial.CellCoord>();
            foreach (var r in records)
            {
                if (r == null || r.id < 1 || r.id > highest || !ids.Add(r.id) || !cells.Add(r.cell.Coordinate) ||
                    !FindAnimal(r.cell.Coordinate, out var n) || n.Wild == null ||
                    (uint)r.mood > (int)WildlifeMood.Hooked || (uint)r.phase > (int)HuntPhase.Dress ||
                    !double.IsFinite(r.health+r.alert+r.moodSeconds+r.move+r.age+r.elapsed+r.duration+r.damage+
                        r.retry+r.search+r.outing+r.wait+r.dressing) ||
                    r.health < 0 || r.health > n.Definition.Life.Wildlife.Health || r.age < 0 || r.elapsed < 0 ||
                    r.duration < 0 || r.damage < 0 || r.retry < 0 || r.dressing < 0 || r.attempts < 0 ||
                    Math.Abs((long)r.heading) > 1 || !system.Travel.Contains(r.seen.Coordinate))
                    throw new ArgumentException("Invalid wildlife state or duplicate identity.");
                var x = n.Wild;
                x.Id=r.id; x.Random=r.random; x.Heading=r.heading; x.Mood=(WildlifeMood)r.mood; x.Phase=(HuntPhase)r.phase;
                x.Hunter=string.IsNullOrEmpty(r.hunter)?null:r.hunter;
                if ((x.Phase == HuntPhase.None) != (x.Hunter == null) ||
                    (r.health == 0) != (x.Mood is WildlifeMood.Dead or WildlifeMood.Hooked) ||
                    x.Mood == WildlifeMood.Dead && (n.Definition.Life.Swims || r.dressing > WildlifeState.ButcheryWork(n.Definition) + 1e-6) ||
                    x.Mood != WildlifeMood.Dead && (r.dressing > 0 || x.Phase == HuntPhase.Dress) ||
                    x.Mood == WildlifeMood.Hooked && !n.Definition.Life.Swims ||
                    x.Phase == HuntPhase.Reel && !n.Definition.Life.Swims ||
                    x.Busy && (r.duration <= 0 || r.elapsed > r.duration || !system.Travel.Contains(r.origin.Coordinate) ||
                        !system.Travel.Contains(r.aim.Coordinate) || !system.Travel.Contains(r.trace.Coordinate)))
                    throw new ArgumentException("Invalid hunt phase or projectile.");
                x.Attempts=r.attempts; x.ChargeSteps=r.charge; x.Health=r.health; x.Alertness=r.alert;
                x.MoodSeconds=r.moodSeconds; x.MoveSeconds=r.move; x.CorpseAge=r.age; x.Elapsed=r.elapsed;
                x.Duration=r.duration; x.Damage=r.damage; x.Retry=r.retry; x.Search=r.search; x.Outing=r.outing;
                x.Wait=r.wait; x.DressWork=r.dressing; x.ThreatWorker=r.threatWorker; x.Provoked=r.provoked;
                x.Hit=r.hit; x.RolledHit=r.onTarget; x.Blocked=r.blocked; x.Origin=r.origin.Coordinate;
                x.Aim=r.aim.Coordinate; x.LastSeen=r.seen.Coordinate; x.Threat=r.threat.Coordinate;
                x.Trace=r.trace.Coordinate; x.Start=double.NaN;
                x.StalledAt=r.stalledAt.Coordinate; x.StalledGrid=system.Travel.GridRevision; x.AwaitingChange=r.stalled;
                if (x.Mood is WildlifeMood.Dead or WildlifeMood.Hooked)
                    BindCarcass(n, r.food ?? Array.Empty<SavedStockLot>());
                else if (r.food is { Length: > 0 }) throw new ArgumentException("Living animal has carcass contents.");
            }
            foreach (var n in living)
                if (n.Wild != null && !cells.Contains(n.Cell)) throw new ArgumentException("Missing wildlife identity.");
            lastWildId=highest;
        }

        internal void ValidateHunts()
        {
            foreach (var n in living)
                if (n.Wild != null && !n.Wild.Busy && n.Wild.Hunter != n.WorkerId)
                    throw new ArgumentException("Hunt assignment mismatch.");
        }
    }
}
