#if DUNGEONSTORY_GRID_RENDERED_QA
using System;
using System.Collections.Generic;

namespace DungeonStory.World.Industry
{
    [Serializable]
    public struct DefenseTickTimingForQa
    {
        public long tick;
        public int activeBefore, activeAfter;
        public double needsBodyMs, behaviorTreeMs, movementObjectiveMs, towersMs, totalMs;
    }

    internal sealed class DefenseHitAudit
    {
        private readonly Action<string> record;
        private readonly Dictionary<IDefenseEmplacement, int> lastPrimary = new();
        private int tick, shot, primary;
        private string towerId;

        // Observation only: the audit records the target chosen by DefenseTarget and never changes it.
        internal DefenseHitAudit(Action<string> record)
        {
            this.record = record ?? throw new ArgumentNullException(nameof(record));
        }

        internal void AdvanceTick() => tick++;
        internal void RecordMovement(string movement, int id, string kind, double readiness) =>
            record($"{movement}\t{tick}\t0\t\t0\t{id}\t{kind}\t{readiness:R}\t{readiness:R}\t0\t");
        internal bool TryGetPrevious(IDefenseEmplacement tower, out int id) => lastPrimary.TryGetValue(tower, out id);

        internal void RecordShot(IDefenseEmplacement tower, int nextShot, int id, string kind, double readiness, bool previousInRange)
        {
            lastPrimary[tower] = primary = id;
            towerId = tower.Id;
            shot = nextShot;
            record($"shot\t{tick}\t{shot}\t{towerId}\t{primary}\t{primary}\t{kind}\t{readiness:R}\t{readiness:R}\t0\t{(previousInRange ? 1 : 0)}");
        }

        internal void RecordDamage(int id, string kind, double readinessBefore, double readinessAfter, double injuryFraction) =>
            record($"hit\t{tick}\t{shot}\t{towerId}\t{primary}\t{id}\t{kind}\t{readinessBefore:R}\t{readinessAfter:R}\t{injuryFraction:R}\t");
    }

    public sealed partial class DefenseSystem
    {
        private DefenseHitAudit hitAudit;
        private Action<DefenseTickTimingForQa> timingRecord;
        private long[] timingTicks;
        private DefenseTimingPhase[] timingStack;
        private int timingDepth, timingActiveBefore;
        private long timingTick, timingStarted, timingBoundary;

        public void SetTickTimingForQa(Action<DefenseTickTimingForQa> record)
        {
            timingRecord = record;
            if (record == null) return;
            timingTicks ??= new long[(int)DefenseTimingPhase.Count];
            timingStack ??= new DefenseTimingPhase[(int)DefenseTimingPhase.Count];
            timingTick = 0;
        }

        partial void BeginDefenseTimingTick()
        {
            if (timingRecord == null) return;
            Array.Clear(timingTicks, 0, timingTicks.Length);
            timingDepth = 0;
            timingActiveBefore = incoming.Count;
            timingStarted = timingBoundary = System.Diagnostics.Stopwatch.GetTimestamp();
        }

        partial void BeginDefenseTimingPhase(DefenseTimingPhase phase)
        {
            if (timingRecord == null) return;
            long now = System.Diagnostics.Stopwatch.GetTimestamp();
            if (timingDepth > 0) timingTicks[(int)timingStack[timingDepth - 1]] += now - timingBoundary;
            timingStack[timingDepth++] = phase;
            timingBoundary = now;
        }

        partial void EndDefenseTimingPhase()
        {
            if (timingRecord == null) return;
            long now = System.Diagnostics.Stopwatch.GetTimestamp();
            timingTicks[(int)timingStack[--timingDepth]] += now - timingBoundary;
            timingBoundary = now;
        }

        partial void EndDefenseTimingTick()
        {
            if (timingRecord == null) return;
            long now = System.Diagnostics.Stopwatch.GetTimestamp();
            const double milliseconds = 1000.0;
            double factor = milliseconds / System.Diagnostics.Stopwatch.Frequency;
            // Nested entry-trigger firing pauses the movement phase, so these four costs are exclusive.
            timingRecord(new DefenseTickTimingForQa { tick = ++timingTick, activeBefore = timingActiveBefore,
                activeAfter = incoming.Count, needsBodyMs = timingTicks[(int)DefenseTimingPhase.NeedsBody] * factor, behaviorTreeMs = timingTicks[(int)DefenseTimingPhase.BehaviorTree] * factor,
                movementObjectiveMs = timingTicks[(int)DefenseTimingPhase.MovementObjective] * factor, towersMs = timingTicks[(int)DefenseTimingPhase.Towers] * factor,
                totalMs = (now - timingStarted) * factor });
        }

        public void BeginHitAuditForQa(Action<string> record)
        {
            if (ActiveCount != 0 || Entered != 0 || hitAudit != null)
                throw new InvalidOperationException("Begin the hit audit before the first entry.");
            hitAudit = new DefenseHitAudit(record);
        }

        partial void TraceRaidTick() => hitAudit?.AdvanceTick();
        partial void TraceArrival(Invader actor) => hitAudit?.RecordMovement("enter", actor.Id, actor.Kind.Id, characters.Readiness(actor.CharacterId));
        partial void TraceEscape(Invader actor) => hitAudit?.RecordMovement("escape", actor.Id, actor.Kind.Id, characters.Readiness(actor.CharacterId));

        partial void TraceAim(IDefenseEmplacement tower, int index)
        {
            if (hitAudit == null) return;
            bool previousInRange = false;
            if (hitAudit.TryGetPrevious(tower, out int previous))
            {
                for (int i = 0; i < incoming.Count; i++)
                {
                    if (incoming[i].Id != previous) continue;
                    int candidate = emplacements.FindOccupant(incoming[i].CharacterId);
                    previousInRange = candidate >= 0 && emplacements.IsInRange(tower, candidate, -1, out _, out _);
                    break;
                }
            }
            int raidIndex = CombatIndex(emplacements.ReadOccupant(index).CharacterId);
            if (raidIndex < 0) return;
            var target = incoming[raidIndex];
            hitAudit.RecordShot(tower, Shots + 1, target.Id, target.Kind.Id, characters.Readiness(target.CharacterId), previousInRange);
        }

        partial void TraceDamage(Invader actor, double injuryFraction, double readinessBefore) =>
            hitAudit?.RecordDamage(actor.Id, actor.Kind.Id, readinessBefore, characters.Readiness(actor.CharacterId), injuryFraction);
    }
}
#endif
