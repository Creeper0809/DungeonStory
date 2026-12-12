using System;
using System.Collections.Generic;
#if DUNGEONSTORY_GRID_RENDERED_QA
using System.Diagnostics;
#endif
using DungeonStory.World.Environment;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Residents
{
    internal abstract class ResidentHazard
    {
        internal abstract bool IsDangerous(EnvironmentQuery environment, CellCoord cell);
        internal abstract bool IsClear(EnvironmentQuery environment, CellCoord cell);
        internal virtual bool IsDangerousFor(EnvironmentQuery environment, CellCoord cell, string actor, IResidentSwimming swimming) => IsDangerous(environment, cell);
    }

    internal class HighEnvironmentalExposure : ResidentHazard
    {
        private readonly string channel;
        private readonly float dangerAt, safeAt;
        private readonly bool missingIsClear;

        internal HighEnvironmentalExposure(string channel, float dangerAt, float safeAt, bool missingIsClear = false)
        { this.channel = channel; this.dangerAt = dangerAt; this.safeAt = safeAt; this.missingIsClear = missingIsClear; }

        internal override bool IsDangerous(EnvironmentQuery environment, CellCoord cell) =>
            environment.TryGetValue(channel, cell, out float value) && value >= dangerAt;

        internal override bool IsClear(EnvironmentQuery environment, CellCoord cell) =>
            environment.TryGetValue(channel, cell, out float value) ? value <= safeAt : missingIsClear;
    }

    internal readonly struct ResidentEmergencyRule
    {
        internal readonly ResidentHazard Condition;
        internal readonly ResidentActivity Response;
        internal ResidentEmergencyRule(ResidentHazard condition, ResidentActivity response)
        { Condition = condition; Response = response; }
    }

    // Per-incident blackboard. Paths, dispatch reservations and physical cargo belong to the worker.
    internal sealed class EvacuationState
    {
        internal readonly CellCoord Origin;
        internal readonly int SavedOrigin;
        internal CellCoord? Destination;
        internal bool Sheltering;
        internal double Retry;
#if DUNGEONSTORY_GRID_RENDERED_QA
        internal double ResponseTime;
        internal bool Moved;
#endif
        internal EvacuationState(CellCoord origin, int width)
        { Origin = origin; SavedOrigin = checked(origin.Y * width + origin.X + 1); }
    }

    public sealed partial class ResidentSystem
    {
        private const int RefugeSearchNodeBudget = 256;
        private readonly Predicate<CellCoord> clearRefuge;
        private int activeEmergencies, firstSearch, nextSearch, processingIndex;
        private long initialSearchNodes;

        private ResidentActivity TriggeredResponse(CellCoord cell, string actor = null)
        {
            foreach (var rule in routine.Emergencies)
                if (rule.Condition.IsDangerousFor(fields, cell, actor, Swimming)) return rule.Response;
            return null;
        }
        internal bool IsClear(CellCoord cell)
        {
            foreach (var rule in routine.Emergencies)
                if (!rule.Condition.IsClear(fields, cell)) return false;
            return true;
        }
        internal bool IsDangerous(CellCoord cell) => TriggeredResponse(cell) != null;

        internal void DetectEmergencies()
        {
            if (routine == null || routine.Emergencies.Length == 0 || order.Count == 0) return;
#if DUNGEONSTORY_GRID_RENDERED_QA
            long begin = Stopwatch.GetTimestamp();
#endif
            advancing = true;
            try
            {
                foreach (var actor in order)
                {
                    if (actor.Responding || actor.Worker.Paused && !actor.ReceivingAssistedRest) continue;
                    var response = TriggeredResponse(actor.Worker.Cell, actor.Id);
                    if (response == null) continue;
                    if (actor.ReceivingAssistedRest) EndAttendedRest(actor.Id);
                    if (actor.Worker.Paused || !actor.CanAct(response.Executor)) continue;
                    ReleaseBreakdownOwnership(actor);
                    EndActivity(actor);
                    if (!response.Executor.Start(this, actor))
                        throw new InvalidOperationException("Could not interrupt enrolled worker " + actor.Id);
                    actor.Activity = response;
                    actor.Responding = true;
                    activeEmergencies++;
#if DUNGEONSTORY_GRID_RENDERED_QA
                    detected++;
#endif
                }
            }
            finally
            {
                advancing = false;
#if DUNGEONSTORY_GRID_RENDERED_QA
                detectionTicks += Stopwatch.GetTimestamp() - begin;
#endif
            }
        }

        // Rotate deferred searches, while following an existing path never waits for the search budget.
        private void AdvanceEmergencyResponses(double seconds)
        {
            if (activeEmergencies == 0) return;
#if DUNGEONSTORY_GRID_RENDERED_QA
            long begin = Stopwatch.GetTimestamp(), oldSearch = refugeSearchTicks;
#endif
            initialSearchNodes = Workers.ExpandedNodes;
            nextSearch = -1;
            int count = order.Count;
            for (int offset = 0; offset < count; offset++)
            {
                processingIndex = (firstSearch + offset) % count;
                var actor = order[processingIndex];
                if (!actor.Responding || actor.Worker.Paused) continue;
#if DUNGEONSTORY_GRID_RENDERED_QA
                if (actor.Escape != null && !actor.Escape.Moved) actor.Escape.ResponseTime += seconds;
#endif
                if (!actor.CanAct(actor.Activity.Executor) || !actor.Activity.Executor.Step(this, actor, seconds)) EndActivity(actor);
            }
            firstSearch = nextSearch >= 0 ? nextSearch : (firstSearch + 1) % count;
#if DUNGEONSTORY_GRID_RENDERED_QA
            treeTicks += Stopwatch.GetTimestamp() - begin - (refugeSearchTicks - oldSearch);
#endif
        }

        internal bool FindRefuge(ResidentAgent actor, out CellCoord cell, out bool deferred)
        {
#if DUNGEONSTORY_GRID_RENDERED_QA
            long begin = Stopwatch.GetTimestamp();
#endif
            bool allowSearch = Workers.ExpandedNodes - initialSearchNodes < RefugeSearchNodeBudget;
            bool found = Workers.TryPlanEvacuation(actor.Id, clearRefuge, allowSearch, out cell, out deferred);
            if (deferred && nextSearch < 0) nextSearch = processingIndex;
#if DUNGEONSTORY_GRID_RENDERED_QA
            refugeSearchTicks += Stopwatch.GetTimestamp() - begin;
#endif
            return found;
        }
        internal void BeginEscape(ResidentAgent actor, CellCoord origin, bool sheltering)
        {
            actor.Escape = new EvacuationState(origin, grid.Width) { Sheltering = sheltering };
            actor.Phase = sheltering ? "Sheltering" : "Finding refuge";
        }
        internal bool RestoreEscape(ResidentAgent actor, SavedResident row)
        {
            if (row.HasMeal || row.evacuationOrigin <= 0 || row.evacuationOrigin > grid.CellCount ||
                actor.Worker.HasAssignedWork)
                throw new ArgumentException("Invalid saved evacuation: " + actor.Id);
            int index = row.evacuationOrigin - 1;
            BeginEscape(actor, new CellCoord(index % grid.Width, index / grid.Width), row.sheltering);
            return true;
        }
        internal void ReleaseEscape(ResidentAgent actor)
        {
            Workers.StopActivityMovement(actor.Id);
            actor.Escape = null;
        }
        internal void Recovered(ResidentAgent actor)
        {
            actor.Evacuations++; actor.Retry = 0;
#if DUNGEONSTORY_GRID_RENDERED_QA
            recovered++;
#endif
        }
#if DUNGEONSTORY_GRID_RENDERED_QA
        private long detected, recovered, detectionTicks, refugeSearchTicks, treeTicks;
        public (long Detection, long Search, long Execution) EvacuationCpuTicks => (detectionTicks, refugeSearchTicks, treeTicks);
        private readonly List<double> responseTimes = new List<double>();
        internal void RecordEscapeMotion(EvacuationState state)
        {
            if (state.Moved) return;
            state.Moved = true;
            int index = responseTimes.BinarySearch(state.ResponseTime);
            responseTimes.Insert(index < 0 ? ~index : index, state.ResponseTime);
        }
        private double StartPercentile(double fraction) => responseTimes.Count == 0 ? 0 :
            responseTimes[(int)Math.Ceiling(responseTimes.Count * fraction) - 1];
        public (long Detected, long StartedMoving, long Completed, double P50StartSeconds, double P99StartSeconds, double MaxStartSeconds) EvacuationMetrics =>
            (detected, responseTimes.Count, recovered, StartPercentile(.5), StartPercentile(.99), StartPercentile(1));
#endif
    }
}
