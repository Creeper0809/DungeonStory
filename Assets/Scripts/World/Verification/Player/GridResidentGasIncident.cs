#if DUNGEONSTORY_GRID_RENDERED_QA
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using DungeonStory.World.Environment;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using UnityEngine;

namespace DungeonStory.World.Presentation
{
    internal sealed class GridResidentGasIncident
    {
        private const int WestRefuge = 0, EastRefuge = 30;
        private const double StartSeconds = 6, ReleaseSeconds = 18, PurgeSeconds = 4;
        private const float EmissionRate = 64, VentilationRate = 100, TriggerConcentration = 10, ClearConcentration = 3;

        [Serializable] public sealed class Outcome
        {
            public double gasOnGameSeconds = -1, gasOffGameSeconds = -1, purgeEndGameSeconds = -1;
            public int residentsInReleaseAreaAtOnset, maxSimultaneouslyExposed, pendingSitesAtOnset, residentsRecovered, stillEvacuating;
            public long workOrdersAtOnset, detected, startedMoving, completed, actorCompletions;
            public long detectedAtGasOn, completedAtGasOn;
            public PendingRefuge[] pendingAtGasOff = Array.Empty<PendingRefuge>();
            public float maxToxicInDistrictAfterPurge;
            public float maxToxicInDistrictAtEnd;
            public bool ventilationKeptOnAfterPurge;
            public double detectionToFirstMovementP50GameSeconds, detectionToFirstMovementP99GameSeconds, detectionToFirstMovementMaxGameSeconds;
            public int residentsAtSafeRefugeWhileGasOn;
            public int residentsShelteredOutsideSideExits;
            public double lastSafeRefugeArrivalSecondsAfterOnset = -1;
            public int incidentFrames;
            public double incidentFrameP99Ms, incidentFrameMaxMs;
            public double evacuationCpuWindowEndGameSeconds;
            public ActiveFrameCost detectionCpu = new ActiveFrameCost(), refugeSearchCpu = new ActiveFrameCost(), behaviorTreeExecutionCpu = new ActiveFrameCost();
            public List<TimelineSample> timeline;
        }

        [Serializable] private sealed class TimelineReport
        {
            public List<TimelineSample> timeline;
        }

        [Serializable] public sealed class TimelineSample
        {
            public double milestoneGameSeconds, observedGameSeconds;
            public ResidentObservation[] residents;
        }

        [Serializable] public sealed class ResidentObservation
        {
            public string id, stage, action, activityId, targetId, breakdownId, selfCareStatus;
            public int cellX, cellY, bagTotal, evacuations, breakdownPhase;
            public bool paused, evacuating, hasVitals, isConscious, isDowned;
            public double consciousness = -1;
            public float toxicConcentration, flameConcentration;
            public BagObservation[] bag;
            public IllnessObservation[] illnesses;
        }

        [Serializable] public sealed class BagObservation
        {
            public string item;
            public int count, available, usable;
        }

        [Serializable] public sealed class IllnessObservation
        {
            public string id, sourceSlot;
            public bool active;
            public double progress;
        }

        [Serializable] public sealed class PendingRefuge
        {
            public string id, currentAction;
            public int originX, originY, currentX, currentY, evacuations;
            public bool evacuating;
            public float currentToxic, originToxic;
            public double firstObservedClearAfterGasOffGameSeconds = -1;
        }

        [Serializable] public sealed class ActiveFrameCost
        {
            public int activeFrames;
            public double p99MsPerActiveFrame, maxMs;
            private readonly List<long> samples = new List<long>(256);

            internal void Add(long ticks)
            {
                if (ticks > 0) samples.Add(ticks);
            }

            internal void Finish()
            {
                activeFrames = samples.Count;
                if (activeFrames == 0) return;
                samples.Sort();
                double scale = 1000.0 / Stopwatch.Frequency;
                p99MsPerActiveFrame = samples[(int)Math.Ceiling(activeFrames * .99) - 1] * scale;
                maxMs = samples[activeFrames - 1] * scale;
            }
        }

        private readonly Outcome result = new Outcome();
        private readonly List<double> incidentFrames = new List<double>(4096);
        private EnvironmentStepInputs release, purge;
        private long sampledRevision = -1, lastRefugeStep = -1;
        private long lastPendingClearStep = -1;
        private readonly Dictionary<string, CellCoord> originsAwaitingRefuge = new Dictionary<string, CellCoord>(StringComparer.Ordinal);
        private (long Detection, long Search, long Execution) previousCpu;
        private bool cpuComplete;
        private readonly double[] timelineMilestones;
        private int nextTimelineMilestone;

        internal GridResidentGasIncident()
        {
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_GAS_TIMELINE") != "1") return;
            timelineMilestones = new double[] { 30, 60, 90, 120, 180, 230 };
            result.timeline = new List<TimelineSample>(timelineMilestones.Length);
        }

        // Each physical workshop floor includes the sanitation annex and has a
        // ventilated refuge at both ends during the leak.
        internal static void AppendRefugeFloors(List<BoundaryEdit> layout)
        {
            for (int row = 0; row < GridCrowdConstructionTrial.FloorCount; row++)
            {
                int y = GridCrowdConstructionTrial.FloorAt(row);
                layout.Add(new BoundaryEdit(new BoundaryCoord(WestRefuge, y, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Floor)));
                layout.Add(new BoundaryEdit(new BoundaryCoord(EastRefuge, y, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Floor)));
            }
        }

        internal void Prepare(EnvironmentStepInputs inputs)
        {
            var leakSources = new List<EnvironmentSource>();
            var purgeSources = new List<EnvironmentSource>();
            for (int i = 0; i < inputs.SourceCount; i++)
            {
                leakSources.Add(inputs.GetSource(i));
                purgeSources.Add(inputs.GetSource(i));
            }
            for (int row = 0; row < GridCrowdConstructionTrial.FloorCount; row++)
            for (int x = WestRefuge; x <= EastRefuge; x++)
            {
                var cell = new CellCoord(x, GridCrowdConstructionTrial.FloorAt(row));
                var vent = new EnvironmentSource(cell, EnvironmentChannels.Ventilation, VentilationRate);
                leakSources.Add(x == WestRefuge || x == EastRefuge ? vent : new EnvironmentSource(cell, EnvironmentChannels.ToxicGas, EmissionRate));
                purgeSources.Add(vent);
            }
            release = inputs.WithSources(leakSources);
            purge = inputs.WithSources(purgeSources);
        }

        internal void Observe(GridWorldBehaviour host, double game, double frameMs)
        {
            // These six diagnostic snapshots intentionally continue after the CPU
            // window closes. They are not frame-time acceptance measurements.
            if (timelineMilestones != null) CaptureTimeline(host.World, game);
            if (game < StartSeconds || cpuComplete) return;
            var world = host.World;
            if (result.gasOnGameSeconds < 0)
            {
                result.gasOnGameSeconds = game;
                result.pendingSitesAtOnset = world.Construction.SiteSnapshots.Count;
                result.workOrdersAtOnset = world.Residents.Metrics.WorkOrders;
                var evacuation = world.Residents.EvacuationMetrics;
                result.detectedAtGasOn = evacuation.Detected;
                result.completedAtGasOn = evacuation.Completed;
                foreach (var worker in world.Construction.Workforce.WorkerSnapshots)
                {
                    if (worker.Cell.X <= WestRefuge || worker.Cell.X >= EastRefuge || !IsWorkshopFloor(worker.Cell.Y)) continue;
                    originsAwaitingRefuge.Add(worker.Id, worker.Cell);
                }
                result.residentsInReleaseAreaAtOnset = originsAwaitingRefuge.Count;
                lastRefugeStep = world.CompletedWorkSteps;
                host.SetEnvironmentInputs(release);
                previousCpu = world.Residents.EvacuationCpuTicks;
                return;
            }

            var cpu = world.Residents.EvacuationCpuTicks;
            result.detectionCpu.Add(cpu.Detection - previousCpu.Detection);
            result.refugeSearchCpu.Add(cpu.Search - previousCpu.Search);
            result.behaviorTreeExecutionCpu.Add(cpu.Execution - previousCpu.Execution);
            previousCpu = cpu;
            result.evacuationCpuWindowEndGameSeconds = game;
            if (result.purgeEndGameSeconds >= 0)
            {
                cpuComplete = world.Residents.EvacuationMetrics.Completed >= result.residentsInReleaseAreaAtOnset;
                return;
            }
            incidentFrames.Add(frameMs);
            if (result.gasOffGameSeconds >= 0) ObservePendingClear(world, game);
            if (result.gasOffGameSeconds < 0)
            {
                if (result.maxSimultaneouslyExposed < result.residentsInReleaseAreaAtOnset &&
                    world.Environment.GetChannelRevision(EnvironmentChannels.ToxicGas) != sampledRevision)
                {
                    sampledRevision = world.Environment.GetChannelRevision(EnvironmentChannels.ToxicGas);
                    int exposed = 0;
                    foreach (var worker in world.Construction.Workforce.WorkerSnapshots)
                        if (ReadToxic(world, worker.Cell) >= TriggerConcentration) exposed++;
                    result.maxSimultaneouslyExposed = Math.Max(result.maxSimultaneouslyExposed, exposed);
                }
                ObserveSafeArrivals(world, game);
                // Keep the leak live until the exposed cohort has physically sheltered.
                // A fixed purge before the last arrival makes that arrival unobservable:
                // its origin is no longer hazardous. The overall trial deadline is unchanged.
                if (game - result.gasOnGameSeconds >= ReleaseSeconds && originsAwaitingRefuge.Count == 0)
                {
                    CapturePendingRefuges(world, game);
                    host.SetEnvironmentInputs(purge);
                    result.gasOffGameSeconds = game;
                }
            }
            else if (game - result.gasOffGameSeconds >= PurgeSeconds)
            {
                for (int row = 0; row < GridCrowdConstructionTrial.FloorCount; row++)
                for (int x = WestRefuge; x <= EastRefuge; x++)
                    result.maxToxicInDistrictAfterPurge = Math.Max(result.maxToxicInDistrictAfterPurge,
                        ReadToxic(world, new CellCoord(x, GridCrowdConstructionTrial.FloorAt(row))));
                // These are cell-local exhaust sources, not a room-wide reset. Keep
                // ventilation running while the residual cloud diffuses down into it.
                // Turning it off after only the walking row clears causes a second leak.
                result.ventilationKeptOnAfterPurge = true;
                result.purgeEndGameSeconds = game;
            }
        }

        private void CaptureTimeline(GridWorld world, double game)
        {
            while (nextTimelineMilestone < timelineMilestones.Length && game >= timelineMilestones[nextTimelineMilestone])
            {
                var workers = world.Construction.Workforce.WorkerSnapshots;
                var rows = new ResidentObservation[workers.Count];
                for (int i = 0; i < workers.Count; i++)
                {
                    var worker = workers[i];
                    if (!world.Residents.TryRead(worker.Id, out var resident))
                        throw new InvalidOperationException("Missing resident in gas timeline: " + worker.Id);
                    var bag = new BagObservation[worker.Bag.StackCount];
                    for (int stack = 0; stack < bag.Length; stack++)
                    {
                        var item = worker.Bag.GetStack(stack);
                        bag[stack] = new BagObservation { item = item.Item, count = item.Count, available = item.Available, usable = item.Usable };
                    }
                    var illnesses = new List<IllnessObservation>();
                    for (int illnessIndex = 0; world.Bodies.TryReadIllness(worker.Id, illnessIndex, out var illness); illnessIndex++)
                        illnesses.Add(new IllnessObservation { id = illness.Id, sourceSlot = illness.SourceSlot, active = illness.Active, progress = illness.Progress });
                    bool hasVitals = world.Bodies.TryReadVitals(worker.Id, out var vitals);
                    if (!world.Environment.Query.TryGetValue(EnvironmentChannels.Flame, worker.Cell, out float flame))
                        throw new InvalidOperationException("Missing flame field in gas timeline at " + worker.Cell);
                    rows[i] = new ResidentObservation {
                        id = worker.Id, cellX = worker.Cell.X, cellY = worker.Cell.Y,
                        stage = worker.Stage.ToString(), paused = worker.Paused, bagTotal = worker.Bag.Total, bag = bag,
                        evacuating = resident.Evacuating, evacuations = resident.Evacuations,
                        action = resident.Action, activityId = resident.ActivityId, targetId = resident.TargetId,
                        breakdownId = resident.BreakdownId, breakdownPhase = resident.BreakdownPhase, selfCareStatus = resident.SelfCareStatus,
                        toxicConcentration = ReadToxic(world, worker.Cell), flameConcentration = flame,
                        hasVitals = hasVitals, isConscious = hasVitals && vitals.IsConscious, isDowned = hasVitals && vitals.IsDowned,
                        consciousness = hasVitals ? vitals.Consciousness : -1, illnesses = illnesses.ToArray()
                    };
                }
                result.timeline.Add(new TimelineSample {
                    milestoneGameSeconds = timelineMilestones[nextTimelineMilestone], observedGameSeconds = game, residents = rows
                });
                nextTimelineMilestone++;
                if (nextTimelineMilestone == timelineMilestones.Length) WriteTimeline();
            }
        }

        private void WriteTimeline()
        {
            string folder = Path.GetDirectoryName(Application.consoleLogPath);
            if (string.IsNullOrEmpty(folder)) throw new InvalidOperationException("Gas timeline requires a Player log directory.");
            string path = Path.Combine(folder, "gas-operation-timeline.json");
            // CreateNew refuses an existing diagnostic artifact, including a race
            // with another Player, and this milestone is written only once.
            using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
            using var writer = new StreamWriter(stream);
            writer.Write(JsonUtility.ToJson(new TimelineReport { timeline = result.timeline }, true));
        }

        private void CapturePendingRefuges(GridWorld world, double game)
        {
            var rows = new PendingRefuge[originsAwaitingRefuge.Count];
            int index = 0;
            foreach (var entry in originsAwaitingRefuge)
            {
                if (!world.Construction.Workforce.TryReadWorker(entry.Key, out var worker) ||
                    !world.Residents.TryRead(entry.Key, out var resident))
                    throw new InvalidOperationException("Missing resident in the gas-off refuge snapshot: " + entry.Key);
                float toxic = ReadToxic(world, worker.Cell);
                rows[index++] = new PendingRefuge {
                    id = entry.Key, originX = entry.Value.X, originY = entry.Value.Y,
                    currentX = worker.Cell.X, currentY = worker.Cell.Y, currentAction = resident.Action,
                    evacuating = resident.Evacuating, evacuations = resident.Evacuations,
                    currentToxic = toxic, originToxic = ReadToxic(world, entry.Value),
                    firstObservedClearAfterGasOffGameSeconds = toxic <= ClearConcentration ? game : -1
                };
            }
            result.pendingAtGasOff = rows;
        }

        private void ObservePendingClear(GridWorld world, double game)
        {
            long step = world.CompletedWorkSteps;
            if (step == lastPendingClearStep) return;
            lastPendingClearStep = step;
            foreach (var row in result.pendingAtGasOff)
                if (row.firstObservedClearAfterGasOffGameSeconds < 0 &&
                    world.Construction.Workforce.TryReadWorker(row.id, out var worker) &&
                    ReadToxic(world, worker.Cell) <= ClearConcentration)
                    row.firstObservedClearAfterGasOffGameSeconds = game;
        }

        private void ObserveSafeArrivals(GridWorld world, double game)
        {
            long step = world.CompletedWorkSteps;
            if (step == lastRefugeStep || originsAwaitingRefuge.Count == 0) return;
            lastRefugeStep = step;
            var workers = world.Construction.Workforce.WorkerSnapshots;
            for (int i = 0; i < workers.Count; i++)
            {
                var worker = workers[i];
                var cell = worker.Cell;
                if (!originsAwaitingRefuge.TryGetValue(worker.Id, out var origin) ||
                    !world.Residents.TryRead(worker.Id, out var resident) || !resident.Evacuating ||
                    cell == origin || resident.Action != "Sheltering" ||
                    ReadToxic(world, cell) > ClearConcentration || ReadToxic(world, origin) < TriggerConcentration) continue;
                // WaitForAllClear clears the route destination and keeps the resident at their actual refuge.
                originsAwaitingRefuge.Remove(worker.Id);
                result.residentsAtSafeRefugeWhileGasOn++;
                if ((cell.X != WestRefuge && cell.X != EastRefuge) || !IsWorkshopFloor(cell.Y))
                    result.residentsShelteredOutsideSideExits++;
                result.lastSafeRefugeArrivalSecondsAfterOnset = game - result.gasOnGameSeconds;
            }
        }

        private static bool IsWorkshopFloor(int y) => y >= GridCrowdConstructionTrial.FloorAt(0) &&
            y <= GridCrowdConstructionTrial.FloorAt(GridCrowdConstructionTrial.FloorCount - 1) &&
            (y - GridCrowdConstructionTrial.FirstFloor) % GridCrowdConstructionTrial.FloorPitch == 0;

        private static float ReadToxic(GridWorld world, CellCoord cell)
        {
            if (world.Environment.Query.TryGetValue(EnvironmentChannels.ToxicGas, cell, out float value)) return value;
            throw new InvalidOperationException("Missing toxic-gas field at " + cell);
        }

        internal Outcome Complete(GridWorld world, int expectedResidents, List<string> errors)
        {
            for (int row = 0; row < GridCrowdConstructionTrial.FloorCount; row++)
            for (int x = WestRefuge; x <= EastRefuge; x++)
                result.maxToxicInDistrictAtEnd = Math.Max(result.maxToxicInDistrictAtEnd,
                    ReadToxic(world, new CellCoord(x, GridCrowdConstructionTrial.FloorAt(row))));
            var timing = world.Residents.EvacuationMetrics;
            result.detected = timing.Detected;
            result.startedMoving = timing.StartedMoving;
            result.completed = timing.Completed;
            result.detectionToFirstMovementP50GameSeconds = timing.P50StartSeconds;
            result.detectionToFirstMovementP99GameSeconds = timing.P99StartSeconds;
            result.detectionToFirstMovementMaxGameSeconds = timing.MaxStartSeconds;
            foreach (var worker in world.Construction.Workforce.WorkerSnapshots)
            {
                if (!world.Residents.TryRead(worker.Id, out var resident)) continue;
                if (resident.Evacuations > 0) result.residentsRecovered++;
                result.actorCompletions += resident.Evacuations;
                if (resident.Evacuating) result.stillEvacuating++;
            }
            incidentFrames.Sort();
            result.incidentFrames = incidentFrames.Count;
            if (incidentFrames.Count != 0)
            {
                result.incidentFrameP99Ms = incidentFrames[(int)Math.Ceiling(incidentFrames.Count * .99) - 1];
                result.incidentFrameMaxMs = incidentFrames[incidentFrames.Count - 1];
            }
            if (result.residentsInReleaseAreaAtOnset != expectedResidents || result.maxSimultaneouslyExposed == 0 ||
                result.workOrdersAtOnset == 0 || result.pendingSitesAtOnset == 0)
                errors.Add($"Gas exposure during construction was incomplete: {result.residentsInReleaseAreaAtOnset} in district, {result.maxSimultaneouslyExposed} observed above threshold, {result.workOrdersAtOnset} work orders and {result.pendingSitesAtOnset} pending sites.");
            if (result.residentsAtSafeRefugeWhileGasOn != expectedResidents)
                errors.Add($"Only {result.residentsAtSafeRefugeWhileGasOn}/{expectedResidents} residents physically reached clear refuges while their original cells were hazardous.");
            if (result.purgeEndGameSeconds < 0 || result.maxToxicInDistrictAfterPurge > ClearConcentration ||
                result.maxToxicInDistrictAtEnd > ClearConcentration)
                errors.Add($"The gas incident did not clear. District peak after purge: {result.maxToxicInDistrictAfterPurge:F2}.");
            // A resident can complete another real evacuation after re-entering danger.
            // Event totals must agree, while every distinct resident must still recover.
            if (result.detected < expectedResidents || result.startedMoving != result.detected || result.completed != result.detected ||
                result.actorCompletions != result.completed || result.residentsRecovered != expectedResidents || result.stillEvacuating != 0)
                errors.Add($"Evacuation totals disagree: detected {result.detected}, moved {result.startedMoving}, completed {result.completed}, distinct recovered {result.residentsRecovered}, still evacuating {result.stillEvacuating}.");
            if (!(result.detectionToFirstMovementP50GameSeconds > 0 &&
                result.detectionToFirstMovementP99GameSeconds >= result.detectionToFirstMovementP50GameSeconds &&
                result.detectionToFirstMovementMaxGameSeconds >= result.detectionToFirstMovementP99GameSeconds))
                errors.Add("Physical movement latency samples are missing or inconsistent.");
            result.detectionCpu.Finish();
            result.refugeSearchCpu.Finish();
            result.behaviorTreeExecutionCpu.Finish();
            if (result.detectionCpu.activeFrames == 0 || result.refugeSearchCpu.activeFrames == 0 || result.behaviorTreeExecutionCpu.activeFrames == 0)
                errors.Add("An evacuation CPU phase had no active rendering frames.");
            return result;
        }
    }
}
#endif
