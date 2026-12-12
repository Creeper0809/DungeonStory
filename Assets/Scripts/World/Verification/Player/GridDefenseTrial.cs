#if DUNGEONSTORY_GRID_RENDERED_QA
using System;
using System.Collections.Generic;
using DungeonStory.World.Construction;
using DungeonStory.World.Industry;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Presentation
{
    internal sealed class GridDefenseTrial
    {
        private const int Invaders = 200, TowerX = 48, SouthTowerY = 18, NorthTowerY = 26;
        private const string WatchId = "crowd-site-watch", BurstId = "crowd-site-burst";
        private const string PrisonId = "escort-prison";
        private static readonly CellCoord PrisonCell = new CellCoord(23, 16);
        private const double FrameBudget = 1000.0 / 144;

        [Serializable] public sealed class FrameWindow
        {
            public int frames, overBudgetFrames, over13_89ms, over16_67ms;
            public double wallSeconds, meanFps, p99Ms, p999Ms, maxMs;
            private readonly List<double> samples = new List<double>(32768);

            internal void Add(double ms)
            {
                samples.Add(ms);
                wallSeconds += ms / 1000;
                if (ms > FrameBudget) overBudgetFrames++;
                if (ms > 13.89) over13_89ms++;
                if (ms > 16.67) over16_67ms++;
            }

            internal void Finish()
            {
                frames = samples.Count;
                if (frames == 0) return;
                samples.Sort();
                meanFps = frames / wallSeconds;
                p99Ms = samples[(int)Math.Ceiling(.99 * frames) - 1];
                p999Ms = samples[(int)Math.Ceiling(.999 * frames) - 1];
                maxMs = samples[frames - 1];
            }
        }

        [Serializable] public sealed class Report
        {
            public int enrolledAtEntry, pendingSitesAtEntry, haulersAtEntry, buildersAtEntry;
            public long initialConstructionMaterials, deliveredAtEntry;
            public string admissionGate;
            public List<FireEvent> firing = new List<FireEvent>();
            public int entered, downed, escaped, shots, hits, operationalTowers, peakActive, peakDrawnInvaders, peakDrawnShots, damagedInvadersObserved;
            public int shotsBeforeFirstLoss, hitsBeforeFirstLoss, shotsWithHaulersAndBuilders, hitsWithHaulersAndBuilders;
            public long deliveredWithAllInvaders, walkedWithAllInvaders;
            public double labourWithAllInvaders, allInvadersGameSeconds, entryGameSeconds = -1, resolvedGameSeconds = -1;
            public FrameWindow entireRaid = new FrameWindow(), all200Present = new FrameWindow();
            public FrameWindow firingDuringConstruction = new FrameWindow();
            public GridAreaDefenseTrial.Facility[] areaFacilities;
            public GridRaidObjectiveTrial.Report raidObjectives;
            public EscortReport escort;
            public double lastAdmissionGameSeconds = -1;
            public AdmissionTiming admission = new AdmissionTiming();
            public bool pacedAdmissions;
            public int drawnBeforeFirstShot;
            public double admissionCommandMs, admissionFrameMs, all200WorldTickP99Ms, all200WorldTickMaxMs;
            public DefenseTiming defenseTiming;
        }

        [Serializable] public struct FireEvent
        {
            public double gameSeconds, labour;
            public int shots, hits, haulers, builders, pendingSites;
            public long delivered;
        }

        [Serializable] public sealed class DefenseTiming
        {
            public bool diagnosticOnly = true;
            public string phases = "exclusive wall time; entry-trigger firing is charged to towers";
            public List<DefenseTimingSample> ticks = new List<DefenseTimingSample>(16384);
        }

        [Serializable] public sealed class DefenseTimingSample
        {
            public int frame, sampleFrame;
            public long completedWorkStepsAtTick;
            public double gameSecondsAtTick, frameMs, worldTickMs;
            public DefenseTickTimingForQa defense;
        }

        [Serializable] public sealed class EscortReport
        {
            public string prisonerId, residentId, lastCaptureRejection;
            public double entryReadiness;
            public int activeAtCapture, captured, sharedCellsMoved, completedSitesDuringCustodyTransfer;
            public long deliveredDuringCustodyTransfer;
            public double capturedAt = -1, detainedAt = -1, labourDuringCustodyTransfer;
            public double joinedAt = -1, sharedWalkLabour;
            public long sharedWalkDelivered;
            public int sharedWalkCompletedSites;
        }

        private struct Work
        {
            internal long delivered, walked;
            internal double labour;
            internal int hauling, building;

            internal static Work Read(GridWorld world)
            {
                var value = new Work();
                var workers = world.Construction.Workforce.WorkerSnapshots;
                for (int i = 0; i < workers.Count; i++)
                {
                    var worker = workers[i];
                    value.delivered += worker.DeliveredUnits;
                    value.walked += worker.WalkedSteps;
                    value.labour += worker.LabourSeconds;
                    if (worker.Stage == ConstructionWorkerStage.ToSupply || worker.Stage == ConstructionWorkerStage.ToSite) value.hauling++;
                    if (worker.Stage == ConstructionWorkerStage.Building) value.building++;
                }
                return value;
            }
        }

        internal Report Results { get; } = new Report();
        private readonly GridAreaDefenseTrial area;
        internal GridRaidObjectiveTrial Objectives { get; }
        private readonly List<double> fullWaveCpu;
        private int DefenseCount => area?.Facilities.Length ?? 2;
        internal int OrderCount => DefenseCount + (Objectives == null ? 0 : GridRaidObjectiveTrial.TargetOrders);
        private readonly ArrivalCadence cadence;
        private readonly bool baseline;
        private readonly Dictionary<long, double> arrivalReadiness = new();
        private readonly HashSet<long> damagedInvaders = new();
        private int waveAdmitted;
        private double lastAdmissionClock;
        internal GridDefenseTrial(bool paced = false, bool escort = false, bool baseline = false)
        {
            this.baseline = baseline;
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_DEFENSE_TIMING") == "1")
                Results.defenseTiming = new DefenseTiming();
            Results.pacedAdmissions = paced;
            if (paced) cadence = new ArrivalCadence(10);
            bool objectives = System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_RAID_OBJECTIVES") == "1";
            if (escort)
            {
                if (!paced || System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_AREA_DEFENSE") == "1")
                    throw new InvalidOperationException("The escort workload uses the two-turret workshop and paced arrivals.");
                Results.escort = new EscortReport();
            }
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_AREA_DEFENSE") != "1")
            {
                if (objectives) throw new InvalidOperationException("Raid objectives require the area defense workload.");
                return;
            }
            if (!string.IsNullOrEmpty(hitAudit)) throw new InvalidOperationException("Area defense and target-retention audit require separate runs.");
            area = new GridAreaDefenseTrial();
            Results.areaFacilities = area.Facilities;
            if (objectives)
            {
                Objectives = new GridRaidObjectiveTrial();
                Results.raidObjectives = Objectives.Results;
            }
            fullWaveCpu = new List<double>(32768);
        }
        internal bool RaidFinished => Results.resolvedGameSeconds >= 0 && (Results.escort == null || Results.escort.detainedAt >= 0);
        private long lastStep = -1;
        private Work entryWork;
        private Work captureWork, joinedWork;
        private int sitesAtCapture, sitesAtJoin;
        private CellCoord lastSharedCell;
        private int previousActive, previousShots, previousHits;
        private bool workshopGatesOpened;
        private int timingFramesStamped;
        private bool timingStarted;
        private List<string> auditRows;
        private readonly string hitAudit = System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_RAID_HITS");
        internal void WriteHitAudit(int speed, string folder)
        {
            if (auditRows == null) return;
            System.IO.File.WriteAllLines(System.IO.Path.Combine(folder, $"hits-{speed}.tsv"), auditRows);
        }

        private int approachGoalX;
        internal bool IsApproachLane(int x, int y) => area?.IsApproachLane(x, y) ??
            (x >= TowerX && (y >= SouthTowerY && y < SouthTowerY + 3 || y >= NorthTowerY && y < NorthTowerY + 3));

        internal void AppendFloors(List<BoundaryEdit> layout, int width, GridWorld world)
        {
            if (area != null) { area.AppendFloors(layout, width); return; }
            int extent = 0;
            foreach (var definition in world.Facilities.Definitions)
                if (definition.Id == "watch-turret" || definition.Id == "burst-turret")
                    extent = Math.Max(extent, definition.Shape.MaxX);
            approachGoalX = TowerX + extent + 1;
            var floor = new CellBoundary(BoundaryKind.Floor);
            var roof = new CellBoundary(BoundaryKind.Roof);
            foreach (int y in new[] { SouthTowerY, NorthTowerY })
            {
                for (int x = 24; x < width; x++)
                {
                    layout.Add(new BoundaryEdit(new BoundaryCoord(x, y, BoundaryAxis.Horizontal), floor));
                    layout.Add(new BoundaryEdit(new BoundaryCoord(x, y + 3, BoundaryAxis.Horizontal), roof));
                }
                for (int dy = 0; dy < 3; dy++)
                    layout.Add(new BoundaryEdit(new BoundaryCoord(width, y + dy, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.Open)));
            }
        }

        internal void CheckApproaches(GridWorld world)
        {
            if (area != null) return;
            var policy = new DungeonStory.World.Navigation.TraversalPolicy(standingHeightCells: 3);
            var entrance = new DungeonStory.World.Navigation.WorldEntrance(world.Grid, world.Navigation);
            foreach (int y in new[] { SouthTowerY, NorthTowerY })
            {
                var entry = new CellCoord(world.Grid.Width - 1, y);
                var goal = new CellCoord(approachGoalX, y);
                if (!entrance.CanEnter(entry, policy) || world.Navigation.FindPath(entry, goal, policy).Status != DungeonStory.World.Navigation.PathStatus.Success)
                    throw new InvalidOperationException($"Workshop exterior approach is obstructed: {entry.X},{entry.Y} to {goal.X},{goal.Y}.");
            }
        }

        internal void PlaceOrders(GridWorld world)
        {
            if (Results.escort != null && !world.Facilities.TryPlaceForSetup(PrisonId, "prison-workshop", PrisonCell, 0, out var prisonError))
                throw new InvalidOperationException("Workshop prison placement failed: " + prisonError);
            if (area != null)
            {
                area.PlaceOrders(world);
                Objectives?.PlaceOrders(world);
                return;
            }
            if (!world.Construction.TryStart(WatchId, "watch-turret", new CellCoord(TowerX, SouthTowerY), 0, out var error) ||
                !world.Construction.TryStart(BurstId, "burst-turret", new CellCoord(TowerX, NorthTowerY), 0, out error))
                throw new InvalidOperationException("Could not order the workshop's defenses: " + error);
        }

        internal void Observe(GridWorld world, GridFacilityView view, double game, double frameMs, double worldTickMs, int width,
            bool canAdmitInvaders)
        {
            if (Results.defenseTiming != null)
            {
                var samples = Results.defenseTiming.ticks;
                for (; timingFramesStamped < samples.Count; timingFramesStamped++)
                {
                    // The existing benchmark samples the interval after the host's ticks have completed.
                    samples[timingFramesStamped].sampleFrame = UnityEngine.Time.frameCount;
                    samples[timingFramesStamped].frameMs = frameMs;
                    samples[timingFramesStamped].worldTickMs = worldTickMs;
                }
            }
            Results.admission.RecordFollowingFrame(frameMs, worldTickMs);
            if (RaidFinished) return;
            var defense = world.Defense;
            int active = defense.ActiveCount;
            bool workStep = lastStep != world.CompletedWorkSteps;
            lastStep = world.CompletedWorkSteps;
            if (workStep && Results.escort?.prisonerId != null && Results.escort.detainedAt < 0)
                ObserveEscort(world, game);
            if (Results.resolvedGameSeconds >= 0) return;
            if (Results.entryGameSeconds < 0)
            {
                if (!workStep || !baseline && world.Residents.EvacuationMetrics.Completed < GridCrowdConstructionTrial.WorkerCount) return;
                bool materialGate = baseline && area == null && Objectives == null;
                if (materialGate && Results.initialConstructionMaterials == 0)
                    foreach (var site in world.Construction.SiteSnapshots)
                        foreach (var item in site.MaterialItems)
                            Results.initialConstructionMaterials += site.RemainingNeed(item) + site.Delivered.Count(item) + site.Consumed(item);
                if (!workshopGatesOpened)
                {
                    if (area != null) area.OpenWorkshop(world);
                    else OpenTurretWorkshop(world);
                    workshopGatesOpened = true;
                }
                // Normal preparation is observed through real delivered materials.
                // Neither a fixed arrival second nor a finished tower guarantees
                // that hauling, construction and firing overlap after the walk in.
                // Gas/area/objective trials retain their commissioned entry gate.
                if (!canAdmitInvaders || !materialGate && defense.OperationalTowers < (area == null ? 1 : DefenseCount) ||
                    (Objectives != null && !Objectives.TargetsCommissioned(world))) return;
                var work = Work.Read(world);
                if (materialGate && work.delivered * 2 < Results.initialConstructionMaterials) return;
                if (work.hauling == 0 || work.building == 0) return;
                Results.admissionGate = materialGate ? "half of initial construction materials delivered; live hauling and building"
                    : "commissioned defense; live hauling and building; evacuation complete when scripted";
                Results.deliveredAtEntry = work.delivered;
                var workers = world.Construction.Workforce.WorkerSnapshots;
                for (int i = 0; i < workers.Count; i++)
                    if (world.Residents.TryRead(workers[i].Id, out _)) Results.enrolledAtEntry++;
                Results.haulersAtEntry = work.hauling;
                Results.buildersAtEntry = work.building;
                Results.pendingSitesAtEntry = world.Construction.SiteSnapshots.Count;
                entryWork = work;
                Results.entryGameSeconds = game;
                if (Results.defenseTiming != null && !timingStarted)
                {
                    timingStarted = true;
                    defense.SetTickTimingForQa(sample => Results.defenseTiming.ticks.Add(new DefenseTimingSample {
                        frame = UnityEngine.Time.frameCount, completedWorkStepsAtTick = world.CompletedWorkSteps,
                        gameSecondsAtTick = world.Facilities.SimulatedSeconds, defense = sample }));
                }
                if (!string.IsNullOrEmpty(hitAudit))
                {
                    if (hitAudit != "current") throw new InvalidOperationException("Unknown hit audit.");
                    auditRows = new List<string>(1200) { "event\ttick\tshot\ttower\tprimaryId\tenemyId\tkind\treadinessBefore\treadinessAfter\tinjuryFraction\tpreviousInRange" };
                    defense.BeginHitAuditForQa(auditRows.Add);
                }
                lastAdmissionClock = game - world.Facilities.SecondsSinceLastStep;
                Admit(world, width, game, cadence == null ? Invaders : 1);
                Objectives?.Observe(world, game);
                Results.peakActive = previousActive = defense.ActiveCount;
                previousShots = defense.Shots;
                previousHits = defense.Hits;
                return;
            }
            Results.peakDrawnInvaders = Math.Max(Results.peakDrawnInvaders, view.DrawnInvaderCount);
            Results.peakDrawnShots = Math.Max(Results.peakDrawnShots, view.DrawnShotCount);
            Results.entireRaid.Add(frameMs);
            if (Results.admissionFrameMs == 0) Results.admissionFrameMs = frameMs;
            bool fullWave = previousActive == Invaders && active == Invaders;
            int shots = defense.Shots - previousShots, hits = defense.Hits - previousHits;
            if (hits > 0)
                for (int i = 0; i < defense.ActiveCount; i++)
                {
                    var invader = defense.ReadInvader(i);
                    if (arrivalReadiness.TryGetValue(invader.Id, out double before) && invader.Readiness < before - 1e-9)
                        damagedInvaders.Add(invader.Id);
                }
            Results.damagedInvadersObserved = damagedInvaders.Count;
            if (workStep) Objectives?.Observe(world, game);
            if (previousShots == 0 && shots == 0)
                Results.drawnBeforeFirstShot = Math.Max(Results.drawnBeforeFirstShot, view.DrawnInvaderCount);
            // A projectile can hit on a later tick than its launch. Sample work
            // at the actual hit as well, rather than losing that overlap evidence.
            var workAfterTick = (fullWave && workStep || shots > 0 || hits > 0) ? Work.Read(world) : default;
            if (shots > 0 || hits > 0)
                Results.firing.Add(new FireEvent { gameSeconds = game, shots = shots, hits = hits,
                    haulers = workAfterTick.hauling, builders = workAfterTick.building,
                    delivered = workAfterTick.delivered, labour = workAfterTick.labour,
                    pendingSites = world.Construction.SiteSnapshots.Count });
            if (shots > 0) area?.ObserveFire(world, game, fullWave, workAfterTick.hauling > 0 && workAfterTick.building > 0);
            if ((shots > 0 || hits > 0) && workAfterTick.hauling > 0 && workAfterTick.building > 0)
            {
                Results.shotsWithHaulersAndBuilders += shots;
                Results.hitsWithHaulersAndBuilders += hits;
                Results.firingDuringConstruction.Add(frameMs);
            }
            if (fullWave)
            {
                Results.all200Present.Add(frameMs);
                fullWaveCpu?.Add(worldTickMs);
                Results.allInvadersGameSeconds = game - Results.lastAdmissionGameSeconds;
                Results.shotsBeforeFirstLoss += shots;
                Results.hitsBeforeFirstLoss += hits;
                if (workStep)
                {
                    Results.deliveredWithAllInvaders = workAfterTick.delivered - entryWork.delivered;
                    Results.labourWithAllInvaders = workAfterTick.labour - entryWork.labour;
                    Results.walkedWithAllInvaders = workAfterTick.walked - entryWork.walked;
                }
            }
            if (waveAdmitted < Invaders)
            {
                int due = cadence.TakeDue(game - world.Facilities.SecondsSinceLastStep - lastAdmissionClock, Invaders - waveAdmitted);
                lastAdmissionClock = game - world.Facilities.SecondsSinceLastStep;
                if (due > 0)
                {
                    Admit(world, width, game, due);
                    if (defense.ActiveCount == Invaders) entryWork = Work.Read(world);
                }
            }
            if (Results.escort != null && Results.escort.prisonerId == null && Results.peakDrawnInvaders == Invaders &&
                hits > 0 && Results.allInvadersGameSeconds > 0)
                TryCaptureWoundedRaider(world, game);
            previousActive = defense.ActiveCount;
            Results.peakActive = Math.Max(Results.peakActive, previousActive);
            previousShots = defense.Shots;
            previousHits = defense.Hits;
            if (workStep && waveAdmitted == Invaders && previousActive == defense.DownedCount)
            {
                Results.resolvedGameSeconds = game;
                if (timingStarted) defense.SetTickTimingForQa(null);
            }
        }

        private void Admit(GridWorld world, int width, double game, int count)
        {
            long start = System.Diagnostics.Stopwatch.GetTimestamp();
            if (waveAdmitted == 0) Objectives?.Announce(world);
            if (Objectives != null) Objectives.Admit(world, waveAdmitted, count);
            else if (area != null) area.Admit(world, waveAdmitted, count);
            else AdmitTurretWave(world, width, waveAdmitted, count);
            double ms = (System.Diagnostics.Stopwatch.GetTimestamp() - start) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            for (int i = 0; i < world.Defense.ActiveCount; i++)
            {
                var invader = world.Defense.ReadInvader(i);
                arrivalReadiness.TryAdd(invader.Id, invader.Readiness);
            }
            Results.admission.RecordCommand(ms, count);
            Results.admissionCommandMs += ms;
            Results.lastAdmissionGameSeconds = game;
            waveAdmitted += count;
        }

        private void OpenTurretWorkshop(GridWorld world)
        {
            var gates = new List<BoundaryEdit>();
            foreach (int floor in new[] { SouthTowerY, NorthTowerY })
                for (int dy = 0; dy < 3; dy++)
                    gates.Add(new BoundaryEdit(new BoundaryCoord(TowerX, floor + dy, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.Open)));
            if (!world.TryChangeBoundaries(gates, out _, out var failure))
                throw new InvalidOperationException("Could not reopen the workshop gates: " + failure);
        }

        private void TryCaptureWoundedRaider(GridWorld world, double game)
        {
            var result = Results.escort;
            var defense = world.Defense;
            for (int i = 0; i < defense.ActiveCount; i++)
            {
                var raider = defense.ReadInvader(i);
                if (raider.Readiness >= 1) continue;
                int active = defense.ActiveCount;
                if (!world.TryCaptureInvader(raider.CharacterId, PrisonId, out result.lastCaptureRejection)) continue;
                if (!world.Captivity.TryRead(raider.CharacterId, out var captive) || !captive.InTransit)
                    throw new InvalidOperationException("A wounded raider must enter custody outside the prison.");
                result.prisonerId = raider.CharacterId;
                result.activeAtCapture = active;
                result.entryReadiness = raider.Readiness;
                result.capturedAt = game;
                lastSharedCell = captive.Cell;
                sitesAtCapture = world.Construction.SiteSnapshots.Count;
                captureWork = Work.Read(world);
                return;
            }
        }

        internal int WorkshopInputBudget(GridWorld world, string item)
        {
            if (Results.escort == null) return 0;
            if (!world.Facilities.TryGetSnapshot(PrisonId, out var workshop))
                throw new InvalidOperationException("Escort workshop must be placed before stocking the trial.");
            int inputUnits = 0, outputUnits = 0;
            foreach (var input in workshop.Definition.PrisonWorkInputs)
                if (input.item == item) inputUnits += input.units;
            if (inputUnits == 0) return 0;
            foreach (var output in workshop.Definition.PrisonWorkOutputs) outputUnits += output.units;
            if (outputUnits == 0) throw new InvalidOperationException("The trial requires a workshop that retains its products.");

            // This workshop has no outgoing shipments. After each batch its products occupy
            // outputUnits slots, and the input buffer fits only in the remaining slots.
            int capacity = workshop.Inventory.Capacity;
            int batches = capacity / outputUnits;
            return capacity + batches * Math.Max(0, inputUnits - outputUnits);
        }

        internal void ReadWorkshopStock(GridWorld world, GridCrowdConstructionTrial.Snapshot sample)
        {
            if (Results.escort == null || !world.Facilities.TryGetSnapshot(PrisonId, out var workshop)) return;
            sample.workshopWood = workshop.Inventory.Count("wood");
            sample.workshopStone = workshop.Inventory.Count("stone");
            if (Results.escort.prisonerId == null || !world.Captivity.TryRead(Results.escort.prisonerId, out var prisoner)) return;
            sample.workshopBatches = prisoner.CompletedWork;
            foreach (var input in workshop.Definition.PrisonWorkInputs) Count(input.item, input.units * sample.workshopBatches);
            foreach (var output in workshop.Definition.PrisonWorkOutputs) Count(output.item, -output.units * sample.workshopBatches);

            void Count(string item, long netUsed)
            {
                if (item == "wood") sample.workshopNetWoodUsed += netUsed;
                if (item == "stone") sample.workshopNetStoneUsed += netUsed;
            }
        }

        private void ObserveEscort(GridWorld world, double game)
        {
            var result = Results.escort;
            if (!world.Captivity.TryRead(result.prisonerId, out var captive) || captive.PrisonId != PrisonId)
                throw new InvalidOperationException("The captured raider lost the reserved prison.");
            if (captive.InTransit)
            {
                if (!captive.EscortTogether)
                {
                    if (result.joinedAt >= 0) throw new InvalidOperationException("The measured shared walk was interrupted before detention.");
                    return;
                }
                if (captive.EscortResidentId == null || !world.Residents.TryRead(captive.EscortResidentId, out _) ||
                    !world.TryReadActorCell(captive.EscortResidentId, out var guardCell) || guardCell != captive.Cell)
                    throw new InvalidOperationException("The escort must be an enrolled resident walking with the prisoner.");
                if (result.joinedAt < 0)
                {
                    result.residentId = captive.EscortResidentId;
                    result.joinedAt = game;
                    joinedWork = Work.Read(world);
                    sitesAtJoin = world.Construction.SiteSnapshots.Count;
                }
                else if (result.residentId != captive.EscortResidentId)
                    throw new InvalidOperationException("The resident changed during the measured shared walk.");
                if (lastSharedCell != guardCell) result.sharedCellsMoved++;
                lastSharedCell = guardCell;
                return;
            }
            if (captive.Cell != PrisonCell || captive.EscortResidentId != null || world.Captivity.Occupied(PrisonId) != 1)
                throw new InvalidOperationException("Detention must release the resident and retain the prisoner's place.");
            var work = Work.Read(world);
            result.detainedAt = game;
            result.deliveredDuringCustodyTransfer = work.delivered - captureWork.delivered;
            result.labourDuringCustodyTransfer = work.labour - captureWork.labour;
            result.completedSitesDuringCustodyTransfer = sitesAtCapture - world.Construction.SiteSnapshots.Count;
            if (result.joinedAt >= 0)
            {
                result.sharedWalkDelivered = work.delivered - joinedWork.delivered;
                result.sharedWalkLabour = work.labour - joinedWork.labour;
                result.sharedWalkCompletedSites = sitesAtJoin - world.Construction.SiteSnapshots.Count;
            }
        }

        private void AdmitTurretWave(GridWorld world, int width, int first, int count)
        {
            for (int i = first; i < first + count; i++)
            {
                int y = i % 2 == 0 ? SouthTowerY : NorthTowerY;
                int x = width - 1;
                if(CombatCompositionPerformanceInput.Requested)
                {CombatCompositionPerformanceInput.RequireInput().Admit(world,i,new CellCoord(x,y),new CellCoord(approachGoalX,y));continue;}
                string definition = i % 4 < 2 ? "invader:scout" : "invader:brute";
                if (!world.Defense.TryEnter(definition, new CellCoord(x, y), new CellCoord(approachGoalX, y)))
                    throw new InvalidOperationException($"Could not admit invader {i} ({definition}) from ({x},{y}).");
            }
        }

        internal List<string> Complete(GridWorld world, GridCrowdConstructionTrial.Snapshot crowd, bool homeVisible = true)
        {
            var errors = new List<string>();
            var defense = world.Defense;
            if (timingStarted) defense.SetTickTimingForQa(null);
            Results.entered = defense.Entered;
            Results.downed = defense.DownedCount;
            Results.escaped = defense.Escaped;
            Results.shots = defense.Shots;
            Results.hits = defense.Hits;
            Results.operationalTowers = defense.OperationalTowers;
            Results.admission.Finish();
            Results.entireRaid.Finish();
            Results.all200Present.Finish();
            Results.firingDuringConstruction.Finish();
            if (fullWaveCpu != null && fullWaveCpu.Count > 0)
            {
                fullWaveCpu.Sort();
                Results.all200WorldTickP99Ms = fullWaveCpu[(int)Math.Ceiling(.99 * fullWaveCpu.Count) - 1];
                Results.all200WorldTickMaxMs = fullWaveCpu[fullWaveCpu.Count - 1];
            }
            int expectedCaptures = Results.escort == null ? 0 : 1;
            if (!RaidFinished || Results.enrolledAtEntry != GridCrowdConstructionTrial.WorkerCount || Results.entered != Invaders ||
                defense.Captured != expectedCaptures || Results.downed + Results.escaped + defense.Captured != Invaders ||
                (!baseline ? Results.downed == 0 : Results.downed == 0 && Results.damagedInvadersObserved == 0) || Results.shots == 0 || Results.hits == 0)
                errors.Add("The full resident raid must enter, fight and resolve through the defense simulation.");
            if (Results.escort != null)
            {
                var escort = Results.escort;
                escort.captured = defense.Captured;
                if (Results.peakActive != Invaders || Results.peakDrawnInvaders != Invaders || escort.sharedCellsMoved == 0 ||
                    escort.detainedAt <= escort.capturedAt || escort.completedSitesDuringCustodyTransfer <= 0 ||
                    escort.deliveredDuringCustodyTransfer <= 0 || escort.labourDuringCustodyTransfer <= 0)
                    errors.Add("Expected a live resident escort, deliveries and completed construction orders during the custody transfer. " + escort.lastCaptureRejection);
                if (escort.joinedAt < 0 || escort.detainedAt <= escort.joinedAt || escort.sharedWalkDelivered <= 0 || escort.sharedWalkLabour <= 0)
                    errors.Add("Expected deliveries and construction labour while the resident and prisoner walked together.");
            }
            bool paced = cadence != null;
            if (!homeVisible && (paced || Results.escort != null || area != null || Objectives != null))
                throw new InvalidOperationException("Hidden-home map workload supports the ordinary full invasion only.");
            if (paced)
            {
                if (Results.peakActive <= 0 || Results.peakDrawnInvaders <= 0 || Results.peakDrawnShots == 0 ||
                    Results.lastAdmissionGameSeconds <= Results.entryGameSeconds)
                    errors.Add("Missing rendered raiders or distributed admissions.");
                if (Results.pendingSitesAtEntry <= 0 || Results.hitsWithHaulersAndBuilders <= 0)
                    errors.Add("No live defense hit while residents hauled and built during the raid.");
            }
            else
            {
                if (Results.peakActive != Invaders || Results.all200Present.frames == 0 || Results.allInvadersGameSeconds <= 0)
                    errors.Add("Missing active invaders or frame intervals at full invasion load.");
                if (homeVisible && (Results.peakDrawnInvaders != Invaders || Results.peakDrawnShots == 0))
                    errors.Add("Missing rendered invaders or shots at full invasion load.");
                if (!homeVisible && (Results.peakDrawnInvaders != 0 || Results.peakDrawnShots != 0))
                    errors.Add("Hidden home should not update invader or shot presentation behind the map.");
                if (Results.pendingSitesAtEntry <= 0 || Results.deliveredWithAllInvaders <= 0 || Results.labourWithAllInvaders <= 0 ||
                    Results.walkedWithAllInvaders <= 0 || Results.hitsWithHaulersAndBuilders <= 0)
                    errors.Add("Missing active resident delivery, labour or movement during the full wave.");
            }
            double requiredLabour = 0;
            foreach (var facility in world.Facilities.Snapshots)
                if (facility.Id.StartsWith("crowd-site-", StringComparison.Ordinal)) requiredLabour += facility.Definition.Construction.Seconds;
            area?.Validate(world, errors, paced);
            Objectives?.Validate(world, errors, paced);
            if (area != null && !paced && Results.drawnBeforeFirstShot != Invaders)
                errors.Add("The full invasion must render before area defenses start firing.");
            bool commissioned = area != null || (world.Facilities.TryGetSnapshot(WatchId, out _) && world.Facilities.TryGetSnapshot(BurstId, out _));
            if (Results.operationalTowers != DefenseCount || !commissioned ||
                crowd.deliveredUnits != crowd.completedWood + crowd.completedStone + crowd.maintenanceConsumedWood + crowd.maintenanceConsumedStone ||
                Math.Abs(crowd.acceptedWorkUnits - requiredLabour - crowd.maintenanceWorkUnits) > .001)
                errors.Add("The workshop's deliveries and building labour must account for every completed order, including all defense facilities.");
            return errors;
        }
    }
}
#endif
