#if DUNGEONSTORY_GRID_RENDERED_QA
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using DungeonStory.World.Construction;
using DungeonStory.World.Inventory;
using DungeonStory.World.Industry;
using DungeonStory.World.Liquids;
using DungeonStory.World.Residents;
using DungeonStory.World.Persistence;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Presentation
{
    internal sealed class GridResidentRoutineTrial
    {
        internal const int Floors = GridCrowdConstructionTrial.FloorCount, FirstFloor = GridCrowdConstructionTrial.FirstFloor;
        private const int TablesPerFloor = 2, MealsPerTable = 128, WaterPerTable = 128;
        private const int ExpectedResidents = 100;
        private const double ReferenceGameSeconds = 180;
        private readonly string[] tables = new string[TablesPerFloor * Floors];
        private readonly string[] washbasins = new string[Floors];
        private readonly List<(string facility, string reservoir, string item)> washWaterSources = new();
        private readonly HashSet<string> showers = new(StringComparer.Ordinal);
        private readonly List<string> hygieneActors = new(ExpectedResidents);
        private readonly Dictionary<(string actor, long serial), double> bodyWashElapsed = new();
        private readonly HashSet<(string actor, long serial)> bodyWashCompleted = new();
        private GridWorld bodyHygieneWorld;
        private double bodyWashUseSeconds;
        private long bodyWashRecovered, duplicateBodyWashCompletions;
        private long bodyWashRequiredWater;
        private readonly List<FrameSample> frames = new List<FrameSample>(320000);
        private readonly bool delayedFood;
        private readonly bool requireLeisure, baseline;
        private int suppliedMeals, suppliedWashWater;
        private const double RestockAt = 105;
        private readonly GridResidentBodyTrial bodies;
        internal GridResidentRoutineTrial(bool delayedFood, bool bodyTrial, bool bodyInjury, bool requireLeisure = true, bool baseline = false)
        {
            this.delayedFood = delayedFood;
            this.requireLeisure = requireLeisure;
            this.baseline = baseline;
            GasIncident = baseline ? null : new GridResidentGasIncident();
            if (bodyTrial)
            {
                bodies = new GridResidentBodyTrial(bodyInjury);
                Results.body = bodies.Results;
            }
        }
        private long previousScore, previousTarget, previousExecution;

        [Serializable] public sealed class CpuSummary
        {
            public int activeFrames;
            public double totalMs, meanMsPerFrame, p99MsPerFrame, p99MsPerActiveFrame, maxMs;
        }

        [Serializable] public sealed class Window
        {
            public WorkforceMovementSample movement;
            public int frames, completedConstruction, enrolled, residentsWhoAte, residentsWhoPlayed, residentsWhoWorked, residentsWithNoOutcomes;
            public int initialTableMeals, remainingTableMeals, initialTableWater, remainingTableWater;
            public int initialWashWater, remainingWashWater;
            public int residentsWalkingToReservedBeds;
            public long sleepCompletions, toiletCompletions, washCompletions;
            public long recoveredBodyWashCompletions, duplicateBodyWashCompletions;
            public long bodyWashRequiredWater;
            public long terrainLiquidUnits;
            public double terrainPollutionMass;
            public double sleepUseSeconds, toiletUseSeconds, washUseSeconds;
            public NeedSatisfaction[] needSatisfaction;
            public long breakdownStarts, breakdownRecoveries;
            public List<BreakdownState> breakdownStates = new List<BreakdownState>();
            public long selfCareStarts, selfCareInterruptions, selfCareMeals;
            public long decisions, meals, sharedPlaySessions, workOrders, failedStarts, actorMeals, actorPlaySessions;
            public long mealsFromTables, foodPickupsFromTables;
            public long mealsWhileSitesPending, playSessionsWhileSitesPending;
            public double wallSeconds, gameSeconds, frameP99Ms, meanFps;
            public double mealsPerGameMinute, playSessionsPerGameMinute, workOrdersPerGameMinute, completedSitesPerGameMinute;
            public CpuSummary decisionScoreCpu, targetAndPathCpu, actionExecutionCpu;
        }

        [Serializable] public sealed class NeedSatisfaction
        {
            public string needId;
            public double lowest = 1, mean;
            public int fullyDepletedResidents;
        }

        [Serializable] public sealed class BreakdownState
        {
            public string actor, definition, action, activity, target;
            public int phase, x, y;
            public bool completed;
            public int cargoUnits;
            public string cargo;
        }

        [Serializable] public sealed class Report
        {
            public int enrolledResidents, diningTables, mealsPerTable, waterPerTable;
            public int initiallySoiledResidents;
            public double initialBodySoil;
            public string bodyHygieneInput, bodyWashUseSecondsObservation;
            public double restockedAtGameSeconds;
            public double referenceGameSeconds, allConstructionFinishedAtGameSeconds = -1;
            public Window reference, overall;
            public GridResidentGasIncident.Outcome gasIncident;
            public GridResidentBodyTrial.Outcome body;
            public List<string> errors = new List<string>();
        }

        private readonly struct FrameSample
        {
            public readonly double Milliseconds;
            public readonly long Score, Target, Execution;
            public FrameSample(double milliseconds, long score, long target, long execution)
            { Milliseconds = milliseconds; Score = score; Target = target; Execution = execution; }
        }

        public Report Results { get; } = new Report { referenceGameSeconds = ReferenceGameSeconds };
        public GridResidentGasIncident GasIncident { get; }
        public bool HasReferenceWindow => Results.reference != null;
        internal bool HasObservedAllFacilityCompletions(GridWorld world) =>
            HasReferenceWindow && world.Residents.CompletedFacilityUsesForQa("need:sleep") > 0 &&
            world.Residents.CompletedFacilityUsesForQa("need:excretion") > 0 &&
            (bodyHygieneWorld != null ? bodyWashCompleted.Count > 0 && bodyWashRecovered == bodyWashCompleted.Count :
                world.Residents.CompletedFacilityUsesForQa("need:hygiene") > 0);
        private long mealsWhileBuilding, playWhileBuilding;

        public void SetUpResidentFacilities(GridWorld world)
        {
            Require(world.Liquids is ILiquidPollutionQuery,
                "Resident sanitation requires the natural liquid/pollution owner before the world's first tick.");
            // Sixteen one-cell sites and ten service cells require more than the original
            // 24-cell room; the sanitation annex preserves every site and service count.
            var serviceFloor = new List<BoundaryEdit>(Floors * 25);
            for (int row = 0; row < Floors; row++)
            {
                int y = GridCrowdConstructionTrial.FloorAt(row);
                serviceFloor.Add(new BoundaryEdit(new BoundaryCoord(0, y, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Floor)));
                serviceFloor.Add(new BoundaryEdit(new BoundaryCoord(23, y, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Floor)));
                for (int x = 24; x <= 46; x++)
                    serviceFloor.Add(new BoundaryEdit(new BoundaryCoord(x, y, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Floor)));
            }
            Require(world.TryChangeBoundaries(serviceFloor, out _, out var floorError), "Resident service floor rejected: " + floorError);
            const string definition = "resident-trial-dining-table";
            Require(world.Facilities.TryDefineTable(definition, 8, MealsPerTable + WaterPerTable, new BuildSpecification(8, new[] { new ConstructionMaterial("wood", 16) })), "Could not define the trial dining tables.");
            for (int i = 0; i < tables.Length; i++)
            {
                var cell = new CellCoord(i % TablesPerFloor == 0 ? 0 : 23, GridCrowdConstructionTrial.FloorAt(i / TablesPerFloor));
                string id = tables[i] = "resident-dining-" + i;
                Require(world.Facilities.TryPlaceForSetup(id, definition, cell, 0, out var error), error);
                Require(world.Facilities.TryDepositItem(id, "drinking-water", WaterPerTable), "Could not stock drinking water at " + id);
            }
            for (int row = 0; row < Floors; row++)
            {
                int y = GridCrowdConstructionTrial.FloorAt(row);
                PlaceService("bed", 1, y);
                string toiletId = PlaceService("toilet", 31, y);
                PrepareSanitation(world, toiletId, false);
                string basinId = washbasins[row] = PlaceService("washbasin", 37, y);
                PrepareSanitation(world, basinId, true);
                // Hand washing and body washing are distinct authored services.
                // Give body care its actual shower and finite pipe supply/drain.
                string showerId = PlaceService("shower", 43, y);
                PrepareSanitation(world, showerId, true);
                showers.Add(showerId);
            }
            if (!delayedFood) StockTables(world);
            Results.diningTables = tables.Length;
            Results.mealsPerTable = MealsPerTable;
            Results.waterPerTable = WaterPerTable;

            string PlaceService(string service, int x, int y)
            {
                string id = $"resident-{service}-{y}";
                Require(world.Facilities.TryPlaceForSetup(id, service, new CellCoord(x, y), 0, out string error),
                    $"Could not place {id} at ({x}, {y}): {error}");
                return id;
            }
        }

        private void PrepareSanitation(GridWorld world, string id, bool washing)
        {
            Require(world.Facilities.TryGetSnapshot(id, out var service), "Missing " + id);
            var resources = service.Definition.ServiceResources;
            if (resources?.Fluid != null)
            {
                // Same actual source -> pipe -> separated service tanks -> pipe ->
                // sink layout as the public plumbed-sanitation contracts.
                Require(service.TryGetPortCell(PortMedium.Pipe, 2, out _) && service.TryGetPortCell(PortMedium.Pipe, 0, out _),
                    "Piped sanitation requires the authored left inlet and right outlet: " + id);
                string source = Place("source", "source-tank", -2);
                string inlet = Place("inlet", "pipe", -1);
                Place("outlet", "pipe", 1);
                string sink = Place("waste", "tank", 2);
                Require(world.Facilities.TryGetSnapshot(source, out var supply), "Missing clean supply: " + source);
                int initial = supply.Definition.FluidCapacity;
                Require(initial >= resources.Units && world.Facilities.TryFillFluid(source, resources.Fluid, initial), "Could not fill finite clean supply: " + source);
                int local = TankCapacity(service, resources.InputReservoir);
                Require(local >= resources.Units && world.Facilities.TryFillReservoir(id, resources.InputReservoir, resources.Fluid, local), "Could not prime actual service supply: " + id);
                Require(world.Facilities.TryGetSnapshot(sink, out var waste) && waste.FluidUnits == 0 && waste.Definition.FluidCapacity >= initial,
                    "Missing empty finite wastewater sink: " + sink);
                Require(world.Facilities.TryGetSnapshot(id, out var primed) &&
                    TankUnits(primed, resources.InputReservoir) >= resources.Units &&
                    TankCapacity(primed, resources.OutputReservoir) - TankUnits(primed, resources.OutputReservoir) >= resources.Units,
                    "Actual separated service tanks cannot complete their first authored exchange: " + id);
                if (washing)
                {
                    suppliedWashWater += initial + local;
                    washWaterSources.Add((source, FluidExchange.PrimaryReservoir, resources.Fluid));
                    washWaterSources.Add((inlet, FluidExchange.PrimaryReservoir, resources.Fluid));
                    washWaterSources.Add((id, resources.InputReservoir, resources.Fluid));
                }
                return;
            }
            if (resources?.Product != null)
            {
                Require(!washing && service.Inventory.Capacity - service.Inventory.Total >= resources.ProductUnits,
                    "Stored sanitation waste cannot accept its first use: " + id);
                // The authored emptying/hauling job moves the actual latrine output.
                // This is a real finite destination, not a periodic QA drain.
                Place("waste", "sealed-waste-bin", 2);
                return;
            }
            var discharge = service.Definition.ServiceDischarge;
            if (discharge != null)
            {
                Require(!discharge.ToTank && !discharge.RequiresFlushWater,
                    "Legacy tank/terrain-flush sanitation needs an explicitly authored supply layout: " + id);
                var outlet = service.Definition.Network.WorldCell(service.Cell, service.Rotation, discharge.Offset);
                Require(world.Liquids.DepositCapacity(outlet, discharge.Fluid) >= discharge.Units,
                    "The actual wastewater outlet cannot accept its first use: " + id + " at " + outlet);
            }
            else Require(washing, "Sanitation service has neither an authored output nor resource exchange: " + id);
            if (washing)
            {
                int water = service.Inventory.Capacity;
                Require(water > 0 && world.Facilities.TryDepositItem(id, "drinking-water", water), "Could not stock washing water at " + id);
                suppliedWashWater += water;
                washWaterSources.Add((id, null, "drinking-water"));
            }

            string Place(string suffix, string definition, int dx)
            {
                string utility = id + "-" + suffix;
                Require(world.Facilities.TryPlaceForSetup(utility, definition, new CellCoord(service.Cell.X + dx, service.Cell.Y), 0, out var reason),
                    "Could not place actual sanitation utility " + utility + ": " + reason);
                return utility;
            }
        }
        private static int TankCapacity(FacilitySnapshot service, string key)
        {
            if (key == FluidExchange.PrimaryReservoir) return service.Definition.FluidCapacity;
            foreach (var reservoir in service.Reservoirs) if (reservoir.Key == key) return reservoir.Capacity;
            throw new InvalidOperationException("Missing authored sanitation reservoir: " + service.Id + "/" + key);
        }
        private static int TankUnits(FacilitySnapshot service, string key)
        {
            if (key == FluidExchange.PrimaryReservoir) return service.FluidUnits;
            foreach (var reservoir in service.Reservoirs) if (reservoir.Key == key) return reservoir.Units;
            throw new InvalidOperationException("Missing actual sanitation reservoir: " + service.Id + "/" + key);
        }

        private void StockTables(GridWorld world)
        {
            foreach (string id in tables)
            {
                Require(world.Facilities.TryDepositItem(id, "meal", MealsPerTable), "Could not stock " + id);
                suppliedMeals += MealsPerTable;
            }
        }

        // A growing contiguous array copied tens of thousands of observations inside a timed tick.
        private sealed class DecisionLog
        {
            private const int BlockSize = 1024;
            private readonly List<ResidentSystem.DecisionTrace[]> blocks = new();
            private ResidentSystem.DecisionTrace[] current;
            private int used = BlockSize;

            internal void Add(ResidentSystem.DecisionTrace decision)
            {
                if (used == BlockSize)
                {
                    current = new ResidentSystem.DecisionTrace[BlockSize];
                    blocks.Add(current);
                    used = 0;
                }
                current[used++] = decision;
            }

            internal IEnumerable<ResidentSystem.DecisionTrace> Rows()
            {
                for (int block = 0; block < blocks.Count; block++)
                {
                    var rows = blocks[block];
                    int count = block == blocks.Count - 1 ? used : BlockSize;
                    for (int i = 0; i < count; i++) yield return rows[i];
                }
            }
        }

        private DecisionLog decisionLog;
        private float traceSpeed;

        public void Enroll(GridWorld world, bool calendarWorkCycle = false)
        {
            var workers = world.Construction.Workforce.WorkerSnapshots;
            Require(workers.Count == ExpectedResidents, "Resident trial needs 100 construction workers.");
            for (int i = 0; i < workers.Count; i++)
            {
                string id = workers[i].Id;
                Require(world.Residents.TryEnroll(id), "Could not enroll resident " + id);
                if (calendarWorkCycle)
                {
                    Require(world.Residents.TrySetSchedule(id, 0, 14, ResidentScheduleSlot.Work), "Cannot set the rain trial's work period.");
                    Require(world.Residents.TrySetSchedule(id, 14, 10, ResidentScheduleSlot.Leisure), "Cannot set the rain trial's leisure period.");
                }
                Results.enrolledResidents++;
            }
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_RESIDENT_DECISIONS") == "1")
            {
                decisionLog = new DecisionLog();
                // This trial follows sleep and samples the reference window used by its sleep-pressure report.
                world.Residents.ObserveDecisionsForQa(decisionLog.Add, "need:sleep", "activity:sleep", 180, 230);
            }
            var baseline = world.Residents.Metrics;
            previousScore = baseline.ScoreTicks;
            previousTarget = baseline.TargetPathTicks;
            previousExecution = baseline.ExecutionTicks;
        }

        internal GridWorld PrepareBodyHygieneInput(GridWorld world)
        {
            Require(bodyHygieneWorld == null, "Body hygiene input may only be prepared once per trial.");
            var workers = world.Construction.Workforce.WorkerSnapshots;
            Require(workers.Count == ExpectedResidents && Results.enrolledResidents == ExpectedResidents,
                "Body hygiene input requires all 100 residents to be enrolled first.");
            foreach (var worker in workers)
            {
                Require(world.Residents.TryRead(worker.Id, out _) &&
                    world.Residents.TryReadHygiene(worker.Id, out var hygiene) && hygiene.Enabled,
                    "The actual resident routine must enable body hygiene: " + worker.Id);
                hygieneActors.Add(worker.Id);
            }
            var saved = GridWorldPersistence.CaptureForSceneReload(world);
            // Explicit QA initial condition, not evidence that a work contact occurred.
            // Only one representative per floor starts dirty; all other saved state survives.
            for (int i = 0; i < hygieneActors.Count; i += ExpectedResidents / Floors)
            {
                string actor = hygieneActors[i];
                saved.residents.actors.Single(row => row.id == actor).hygiene = new SavedHygiene { soil = .9, hands = false };
                Results.initiallySoiledResidents++;
            }
            Require(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out var restored, out var reason),
                "Initial body hygiene fixture restore failed: " + reason);
            foreach (string actor in hygieneActors)
            {
                Require(restored.Residents.TryReadHygiene(actor, out var hygiene) && hygiene.Enabled,
                    "Restored resident lost the actual body hygiene profile: " + actor);
            }
            for (int i = 0; i < hygieneActors.Count; i += ExpectedResidents / Floors)
            {
                Require(restored.Residents.TryReadHygiene(hygieneActors[i], out var hygiene) &&
                    hygiene.Body == BodyCleanliness.Foul && Math.Abs(hygiene.Soil - .9) < 1e-8 && !hygiene.DirtyHands,
                    "Initial body hygiene was not preserved for " + hygieneActors[i]);
            }
            bodyHygieneWorld = restored;
            restored.Residents.ActivityCompleted += ObserveBodyWashCompletion;
            if (decisionLog != null)
                restored.Residents.ObserveDecisionsForQa(decisionLog.Add, "need:sleep", "activity:sleep", 180, 230);
            var metrics = restored.Residents.Metrics;
            previousScore = metrics.ScoreTicks; previousTarget = metrics.TargetPathTicks; previousExecution = metrics.ExecutionTicks;
            Results.initialBodySoil = .9;
            Results.bodyHygieneInput = "Public save/restore initial soil on worker indices 0,10,...90; not observed work contact.";
            Results.bodyWashUseSecondsObservation = "Positive deltas of public FacilityUseSeconds per actor/activity serial, including completion. An interrupted use can lose its final unsampled fraction; not elapsed wall time.";
            return restored;
        }

        private bool IsBodyShower(GridWorld world, string facility) => facility != null && showers.Contains(facility) &&
            world.Facilities.TryGetSnapshot(facility, out var service) && service.Definition.Id == "shower";

        private void ObserveBodyWashElapsed(string actor, ResidentSnapshot resident)
        {
            if (!resident.UsingFacility || resident.ActivityId != "activity:wash" || !IsBodyShower(bodyHygieneWorld, resident.TargetId)) return;
            var key = (actor, resident.ActivitySerial);
            bodyWashElapsed.TryGetValue(key, out double previous);
            if (resident.FacilityUseSeconds <= previous) return;
            bodyWashUseSeconds += resident.FacilityUseSeconds - previous;
            bodyWashElapsed[key] = resident.FacilityUseSeconds;
        }

        private void ObserveBodyWashCompletion(ResidentActivityKind kind, string actor, string activity, string facility, long serial, CellCoord cell)
        {
            if (kind != ResidentActivityKind.FacilityUse || activity != "activity:wash" || !hygieneActors.Contains(actor) ||
                !IsBodyShower(bodyHygieneWorld, facility)) return;
            if (!bodyWashCompleted.Add((actor, serial)))
            {
                duplicateBodyWashCompletions++;
                Results.errors.Add("Duplicate actual body wash completion: " + actor + "/" + serial);
                return;
            }
            if (bodyHygieneWorld.Residents.TryRead(actor, out var resident)) ObserveBodyWashElapsed(actor, resident);
            Require(bodyHygieneWorld.Facilities.TryGetSnapshot(facility, out var shower) && shower.Definition.ServiceResources?.Fluid != null,
                "Body washing must consume its authored finite fluid supply: " + facility);
            bodyWashRequiredWater += shower.Definition.ServiceResources.Units;
            if (bodyHygieneWorld.Residents.TryReadHygiene(actor, out var hygiene) && hygiene.Enabled &&
                hygiene.Body == BodyCleanliness.Fresh && hygiene.Soil <= 1e-6) bodyWashRecovered++;
            else Results.errors.Add("Actual shower completion did not clean the same resident: " + actor + "/" + serial);
        }

        public void Observe(GridWorldBehaviour host, double wall, double game, double frameMs, int orders)
        {
            var world = host.World;
            if (bodyHygieneWorld != null)
            {
                Require(ReferenceEquals(world, bodyHygieneWorld), "Body hygiene observation must follow the restored fixture world.");
                foreach (string actor in hygieneActors)
                    if (world.Residents.TryRead(actor, out var resident)) ObserveBodyWashElapsed(actor, resident);
            }
            if (decisionLog != null) traceSpeed = host.SimulationSpeed;
            if (delayedFood && suppliedMeals == 0 && game >= RestockAt)
            {
                StockTables(world);
                Results.restockedAtGameSeconds = game;
            }
            var metrics = world.Residents.Metrics;
            frames.Add(new FrameSample(frameMs, metrics.ScoreTicks - previousScore, metrics.TargetPathTicks - previousTarget,
                metrics.ExecutionTicks - previousExecution));
            previousScore = metrics.ScoreTicks;
            previousTarget = metrics.TargetPathTicks;
            previousExecution = metrics.ExecutionTicks;
            if (world.Construction.SiteSnapshots.Count > 0)
            {
                mealsWhileBuilding = metrics.MealsCompleted;
                playWhileBuilding = metrics.SharedPlaySessions;
            }
            else if (Results.allConstructionFinishedAtGameSeconds < 0) Results.allConstructionFinishedAtGameSeconds = game;
            GasIncident?.Observe(host, game, frameMs);
            bodies?.Observe(world, game);
            if (game >= ReferenceGameSeconds && !HasReferenceWindow)
                Results.reference = Capture(world, wall, game, orders);
        }

        private Window Capture(GridWorld world, double wall, double game, int orders)
        {
            var metrics = world.Residents.Metrics;
            var care = world.Residents.SelfCareMetrics;
            var snapshot = new Window
            {
                movement = WorkforceMovementSample.Read(world.Construction.Workforce),
                wallSeconds = wall, gameSeconds = game, frames = frames.Count, meanFps = frames.Count / wall,
                completedConstruction = orders - world.Construction.SiteSnapshots.Count,
                breakdownStarts = world.Residents.BreakdownMetrics.Started, breakdownRecoveries = world.Residents.BreakdownMetrics.Recovered,
                selfCareStarts = care.Starts, selfCareInterruptions = care.Interruptions, selfCareMeals = care.Meals,
                decisions = metrics.Decisions, meals = metrics.MealsCompleted, sharedPlaySessions = metrics.SharedPlaySessions,
                sleepUseSeconds = world.Residents.FacilityUseSecondsForQa("need:sleep"),
                toiletUseSeconds = world.Residents.FacilityUseSecondsForQa("need:excretion"),
                washUseSeconds = bodyHygieneWorld != null ? bodyWashUseSeconds : world.Residents.FacilityUseSecondsForQa("need:hygiene"),
                sleepCompletions = world.Residents.CompletedFacilityUsesForQa("need:sleep"),
                toiletCompletions = world.Residents.CompletedFacilityUsesForQa("need:excretion"),
                washCompletions = bodyHygieneWorld != null ? bodyWashCompleted.Count : world.Residents.CompletedFacilityUsesForQa("need:hygiene"),
                recoveredBodyWashCompletions = bodyWashRecovered, duplicateBodyWashCompletions = duplicateBodyWashCompletions,
                bodyWashRequiredWater = bodyWashRequiredWater,
                terrainLiquidUnits = world.Liquids.TotalUnits,
                terrainPollutionMass = ((ILiquidPollutionQuery)world.Liquids).TotalPollutionMass,
                needSatisfaction = new NeedSatisfaction[world.Residents.NeedCount],
                workOrders = metrics.WorkOrders, failedStarts = metrics.FailedStarts,
                mealsWhileSitesPending = mealsWhileBuilding, playSessionsWhileSitesPending = playWhileBuilding,
                initialTableMeals = suppliedMeals, initialTableWater = tables.Length * WaterPerTable,
                initialWashWater = suppliedWashWater
            };
            for (int i = 0; i < snapshot.needSatisfaction.Length; i++)
                snapshot.needSatisfaction[i] = new NeedSatisfaction { needId = world.Residents.GetNeedId(i) };
            foreach (string id in tables)
            {
                Require(world.Facilities.TryGetSnapshot(id, out var table), "Dining table disappeared: " + id);
                snapshot.remainingTableMeals += table.Inventory.Count("meal");
                snapshot.mealsFromTables += world.Residents.ReadMealsAtSourceForQa(id,"meal");
                snapshot.foodPickupsFromTables += world.ReadFoodPickupsAtSourceForQa(id,"meal");
                snapshot.remainingTableWater += table.Inventory.Count("drinking-water");
            }
            foreach (var source in washWaterSources)
            {
                Require(world.Facilities.TryGetSnapshot(source.facility, out var basin), "Missing " + source.facility);
                snapshot.remainingWashWater += source.reservoir == null ? basin.Inventory.Count(source.item) : TankUnits(basin, source.reservoir);
            }
            foreach (var worker in world.Construction.Workforce.WorkerSnapshots)
            {
                if (!world.Residents.TryRead(worker.Id, out var actor)) continue;
                snapshot.enrolled++;
                if (actor.BreakdownId != null)
                    snapshot.breakdownStates.Add(new BreakdownState {
                        actor = worker.Id, definition = actor.BreakdownId, action = actor.Action,
                        activity = actor.ActivityId, target = actor.TargetId, phase = actor.BreakdownPhase,
                        x = worker.Cell.X, y = worker.Cell.Y, completed = actor.BreakdownCompleted,
                        cargoUnits = worker.Bag.Total, cargo = ReadCargo(worker.Bag) });
                if (actor.ActivityId == "activity:sleep" && !actor.UsingFacility && actor.TargetId != null &&
                    world.Facilities.TryGetSnapshot(actor.TargetId, out var bed))
                    for (int slot = 0; slot < bed.Definition.Seats; slot++)
                        if (bed.SeatHolder(slot) == worker.Id) { snapshot.residentsWalkingToReservedBeds++; break; }
                snapshot.actorMeals += actor.Meals;
                snapshot.actorPlaySessions += actor.PlaySessions;
                if (actor.Meals > 0) snapshot.residentsWhoAte++;
                if (actor.PlaySessions > 0) snapshot.residentsWhoPlayed++;
                if (actor.WorkOrders > 0) snapshot.residentsWhoWorked++;
                if (actor.Meals == 0 && actor.PlaySessions == 0 && actor.WorkOrders == 0) snapshot.residentsWithNoOutcomes++;
                foreach (var need in snapshot.needSatisfaction)
                {
                    if (!world.Residents.TryReadSatisfaction(worker.Id, need.needId, out double value))
                        throw new InvalidOperationException($"Could not read {need.needId} on {worker.Id}.");
                    need.lowest = Math.Min(need.lowest, value);
                    need.mean += value;
                    if (value <= 0) need.fullyDepletedResidents++;
                }
            }
            if (snapshot.enrolled > 0)
                foreach (var need in snapshot.needSatisfaction) need.mean /= snapshot.enrolled;
            double minute = 60.0 / game;
            snapshot.mealsPerGameMinute = snapshot.meals * minute;
            snapshot.playSessionsPerGameMinute = snapshot.sharedPlaySessions * minute;
            snapshot.workOrdersPerGameMinute = snapshot.workOrders * minute;
            snapshot.completedSitesPerGameMinute = snapshot.completedConstruction * minute;
            return snapshot;
        }

        private static string ReadCargo(InventorySnapshot bag)
        {
            var parts = new List<string>();
            for (int i = 0; i < bag.StackCount; i++)
            {
                var stack = bag.GetStack(i);
                if (stack.Count > 0) parts.Add(stack.Item + ":" + stack.Count);
            }
            return string.Join(",", parts);
        }

        public void Complete(GridWorld world, double wall, double game, int orders)
        {
            if (decisionLog != null)
            {
                var name = $"resident-decisions-{traceSpeed:0}x.tsv";
                using var log = new StreamWriter(Path.Combine(Path.GetDirectoryName(UnityEngine.Application.consoleLogPath), name));
                log.WriteLine("seconds\tresident\tevent\tactivity\ttarget\tphase\tsleepSatisfaction\tselectedScore\tsleepScore\tassignedWork\thasCargo\tcanYield");
                foreach (var row in decisionLog.Rows())
                    log.WriteLine(FormattableString.Invariant($"{row.Seconds:F3}\t{row.Actor}\t{row.Kind}\t{row.Activity}\t{row.Target}\t{row.Phase}\t{row.TrackedNeedSatisfaction:F6}\t{row.Score:F6}\t{row.TrackedActivityScore:F6}\t{row.HoldingWork}\t{row.Carrying}\t{row.Yieldable}"));
                decisionLog = null;
            }
            Results.gasIncident = GasIncident?.Complete(world, ExpectedResidents, Results.errors);
            bodies?.Complete(Results.errors);
            Results.overall = Capture(world, wall, game, orders);
            if (bodyHygieneWorld != null) bodyHygieneWorld.Residents.ActivityCompleted -= ObserveBodyWashCompletion;
            if (!HasReferenceWindow) Results.errors.Add("The 180-game-second measurement window was not reached.");
            else Summarize(Results.reference);
            Summarize(Results.overall);
            if (delayedFood && (Results.overall.breakdownStarts == 0 || Results.overall.breakdownRecoveries != Results.overall.breakdownStarts))
                Results.errors.Add("Food deprivation and restocking must produce a real fixation and recovery.");
        }

        private void Summarize(Window window)
        {
            var intervals = new double[window.frames];
            for (int i = 0; i < intervals.Length; i++) intervals[i] = frames[i].Milliseconds;
            Array.Sort(intervals);
            window.frameP99Ms = intervals[PercentileIndex(intervals.Length)];
            window.decisionScoreCpu = SummarizeCpu(window.frames, f => f.Score);
            window.targetAndPathCpu = SummarizeCpu(window.frames, f => f.Target);
            window.actionExecutionCpu = SummarizeCpu(window.frames, f => f.Execution);

            if (window.enrolled != ExpectedResidents || window.decisions < ExpectedResidents)
                Results.errors.Add($"Only {window.enrolled} residents and {window.decisions} decisions at {window.gameSeconds:F1}s.");
            if (window.initialTableMeals - window.remainingTableMeals != window.mealsFromTables + window.foodPickupsFromTables || window.actorMeals != window.meals)
                Results.errors.Add($"Food inventory and resident meals disagree at {window.gameSeconds:F1}s.");
            if (window.remainingTableWater >= window.initialTableWater)
                Results.errors.Add($"Residents consumed no stocked drinking water by {window.gameSeconds:F1}s.");
            // The fixed reference window compares CPU/work. Needs choose their own time
            // to request care; the whole operating window must demonstrate actual use.
            if (window == Results.overall && (window.sleepUseSeconds <= 0 || window.toiletUseSeconds <= 0 || window.washUseSeconds <= 0))
                Results.errors.Add($"Missing actual facility use at {window.gameSeconds:F1}s: sleep {window.sleepUseSeconds:F1}, toilet {window.toiletUseSeconds:F1}, wash {window.washUseSeconds:F1} person-seconds.");
            // Urgent food/drink may interrupt an effective sleep. Its completed duration
            // remains a reported outcome, while real rest time proves that sleep operated.
            if (window == Results.overall && (window.toiletCompletions == 0 || window.washCompletions == 0))
                Results.errors.Add($"Resident sanitation completions at {window.gameSeconds:F1}s: toilet {window.toiletCompletions}, wash {window.washCompletions}.");
            if (window.initialWashWater - window.remainingWashWater < window.washCompletions)
                Results.errors.Add($"Completed washes exceed washbasin water consumed at {window.gameSeconds:F1}s.");
            if (bodyHygieneWorld != null && (window.recoveredBodyWashCompletions != window.washCompletions || window.duplicateBodyWashCompletions != 0))
                Results.errors.Add($"Body wash completion/recovery disagrees at {window.gameSeconds:F1}s.");
            if (bodyHygieneWorld != null && window.initialWashWater - window.remainingWashWater < window.bodyWashRequiredWater)
                Results.errors.Add($"Actual body washes exceed their authored water consumption at {window.gameSeconds:F1}s.");
            // The baseline lets the authored needs choose their timing. The incident
            // profile additionally requires care to finish while construction remains.
            bool inspectBaselineOutcomes = baseline && window == Results.overall;
            if (!baseline && (window.mealsWhileSitesPending == 0 || window.workOrders == 0 || window.completedConstruction == 0) ||
                inspectBaselineOutcomes && (window.meals == 0 || window.workOrders == 0 || window.completedConstruction == 0))
                Results.errors.Add($"Missing meal or construction during operation at {window.gameSeconds:F1}s.");
            // A fixed midday Work schedule intentionally forbids play. The original mixed-duty
            // fixture still requires actual play; weather rendering uses the normal work shift.
            if (requireLeisure && (!baseline && window.playSessionsWhileSitesPending == 0 || inspectBaselineOutcomes && window.sharedPlaySessions == 0))
                Results.errors.Add($"Missing play during the mixed work/leisure window at {window.gameSeconds:F1}s.");
            if (window.actorPlaySessions != 2 * window.sharedPlaySessions)
                Results.errors.Add($"Shared play completions disagree with participant outcomes at {window.gameSeconds:F1}s.");
            if (window.decisionScoreCpu.activeFrames == 0 || window.targetAndPathCpu.activeFrames == 0 || window.actionExecutionCpu.activeFrames == 0)
                Results.errors.Add("One or more resident CPU phases had no timing samples.");
        }

        private CpuSummary SummarizeCpu(int count, Func<FrameSample, long> select)
        {
            var ticks = new long[count];
            var result = new CpuSummary();
            double ms = 1000.0 / Stopwatch.Frequency;
            for (int i = 0; i < count; i++)
            {
                long value = ticks[i] = select(frames[i]);
                if (value > 0) result.activeFrames++;
                result.totalMs += value * ms;
            }
            Array.Sort(ticks);
            result.meanMsPerFrame = result.totalMs / count;
            result.p99MsPerFrame = ticks[PercentileIndex(count)] * ms;
            if (result.activeFrames > 0)
                result.p99MsPerActiveFrame = ticks[count - result.activeFrames + PercentileIndex(result.activeFrames)] * ms;
            result.maxMs = ticks[count - 1] * ms;
            return result;
        }

        private static int PercentileIndex(int count) => (int)Math.Ceiling(count * .99) - 1;
        private static void Require(bool valid, string message)
        {
            if (!valid) throw new InvalidOperationException(message);
        }
    }
}
#endif
