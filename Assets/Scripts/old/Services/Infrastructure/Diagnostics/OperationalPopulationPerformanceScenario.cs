using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DungeonStory.Foundation;
using DungeonStory.Rooms;
using DungeonStory.ServiceRooms;
using Newtonsoft.Json;
using UnityEngine;
using VContainer;
using Unity.Profiling;

internal sealed class OperationalPopulationPerformanceScenario
{
    internal static int ConfiguredResidentCount
    {
        get
        {
            string value = Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_OPERATIONAL_RESIDENTS");
            if (value == null) return GameplayPerformanceOptions.DefaultOperationalResidentCount;
            if (!int.TryParse(value, System.Globalization.NumberStyles.Integer,
                    System.Globalization.CultureInfo.InvariantCulture, out int count) || count < 60)
                throw new ArgumentException("Operational resident count must be an integer of at least 60 for the existing staffing fixture.");
            return count;
        }
    }

    private static readonly ProfilerMarker ObserveMarker = new("Audit.OperationalWorld.Observe");
    private const int InitialNeedAssignmentSeed = 0x44534E;
    private static readonly CharacterCondition[] InitialNeedConditions = {
        CharacterCondition.HUNGER, CharacterCondition.THIRST, CharacterCondition.SLEEP,
        CharacterCondition.FUN, CharacterCondition.EXCRETION, CharacterCondition.HYGIENE
    };
    private readonly IObjectResolver services;
    private readonly string output;
    private readonly Action<Grid, CharacterActor[]> verifySetup;
    private readonly bool canonicalCity = Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_CANONICAL_CITY") == "1";
    private readonly List<BuildableObject> facilities = new();
    private readonly List<BuildableObject> production = new();
    private readonly List<Facility> dining = new();
    private readonly List<Facility> beds = new();
    private readonly List<Facility> toilets = new();
    private readonly List<Facility> washstands = new();
    private readonly List<Facility> entertainmentProviders = new();
    private readonly List<BuildableObject> warehouses = new();
    private readonly List<BuildableObject> waterSources = new();
    private readonly List<BuildableObject> lights = new();
    private readonly List<Vector2Int> initialWaterPositions = new();
    private readonly bool naturalNeedInputs = Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_OPERATIONAL_NATURAL_NEEDS") == "1";
    private readonly bool staggerInitialNeeds = Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_OPERATIONAL_STAGGER_INITIAL_NEEDS") == "1";
    private readonly bool shuffleInitialNeedAssignments = Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_OPERATIONAL_SHUFFLE_NEED_ASSIGNMENTS") == "1";
    private readonly bool singlePointWater = Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_OPERATIONAL_SINGLE_WATER_POINT") == "1";
    private readonly bool commissionWetServices = Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_OPERATIONAL_COMMISSION_WET_SERVICES") == "1";
    private readonly bool oneXAgeReference = Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_OPERATIONAL_ONE_X_AGE_REFERENCE") == "1";
    private readonly bool serviceTrace = Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_OPERATIONAL_SERVICE_TRACE") == "1";
    private readonly HashSet<string> physicalWaterSourcesObserved = new(StringComparer.Ordinal);
    private readonly HashSet<string> refueledFacilities = new(StringComparer.Ordinal);
    private readonly HashSet<string> refueledHeaters = new(StringComparer.Ordinal);
    private readonly List<object> deaths = new();
    private readonly bool captureVitals = Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_OPERATIONAL_VITAL_TRACE") == "1";
    private readonly Dictionary<string, Queue<object>> recentVitals = new(StringComparer.Ordinal);
    private int observedVitalEvents;
    private readonly Dictionary<string, Queue<object>> recentCareEvents = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Queue<object>> recentLowHygieneStates = new(StringComparer.Ordinal);
    private readonly HashSet<string> firstBreakdownIds = new(StringComparer.Ordinal);
    private readonly List<object> firstBreakdowns = new();
    private readonly List<(CharacterLog Log, Action<CharacterLogEntry> Handler)> careLogSubscriptions = new();
    private IGameClock deprivationTraceClock;
    private float nextLowHygieneSample;
    private readonly bool captureWaterWorkers = Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_OPERATIONAL_WATER_WORKER_TRACE") == "1";
    private readonly HashSet<string> waterWorkerIds = new(StringComparer.Ordinal);
    private readonly List<object> waterWorkerEvents = new();
    private readonly List<(CharacterLog Log, Action<CharacterLogEntry> Handler)> waterWorkerLogSubscriptions = new();
    private IGameClock waterWorkerClock;
#if UNITY_EDITOR
    private Action<CharacterActor, BuildableObject, MealConsumptionResult> previousWaterWorkerMealAttempt;
    private bool waterWorkerMealAttemptHooked;
#endif
    private int observedFieldMealCompletions;
    private int waterDrawingCycles;
    private int waterProduced;
    private int refuelOperations;
    private readonly HashSet<string> moved = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> actions = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Vector2Int> lastPositions = new(StringComparer.Ordinal);
    private CharacterActor[] actors;
    private Grid grid;
    private int samples;
    private int productionWorkerSamples;
    private float nextSample;

    private OperationalPopulationPerformanceScenario(IObjectResolver services, string output, Action<Grid, CharacterActor[]> verifySetup)
    { this.services = services; this.output = output; this.verifySetup = verifySetup; }

    internal static IEnumerator Run(IObjectResolver services, string output,
        Func<string, double, IEnumerator> capture, Func<string, IEnumerator> captureRaw,
        Action<Grid, CharacterActor[]> verifySetup = null)
    {
        Require((Application.isBatchMode || !Application.isEditor) && DungeonPersistencePaths.IsIsolatedVerification,
            "Operational population setup requires isolated batch persistence.");
        var scenario = new OperationalPopulationPerformanceScenario(services, output, verifySetup);
        yield return scenario.Run(capture, captureRaw);
    }

    private IEnumerator Run(Func<string, double, IEnumerator> capture, Func<string, IEnumerator> captureRaw)
    {

        yield return null;
        var speed = services.Resolve<IGameSpeedController>();
        ICharacterAiPerformanceCaptureScope playerProfileScope = null;
        ICharacterAiPerformanceRecorder playerProfile = null;
        try
        {
        var options = GameplayPerformanceOptions.CreateOperational(output, canonicalCity, ConfiguredResidentCount);
        var worldReport = new GameplayPerformanceReport();
        GameplayPerformanceReportEvaluator.Initialize(worldReport, options);
        using var population = new GameplayPerformanceWorldConfigurator(options, worldReport);
        speed.SetPaused(true);
        yield return population.ConfigureMeasuredWorld();
        Require(services.Resolve<IGridSystemProvider>().TryGetGrid(out grid), "Operational grid missing.");
        if (canonicalCity)
        {
            var city = new CanonicalOperationalCityLayout(services);
            yield return city.Prepare();
            grid = city.Grid;
            foreach (BuildableObject building in city.Facilities) RegisterFacility(building);
            Write("canonical-city-layout.json", city.Describe());
        }
        else MeasureSetup("buildings", PrepareBuildings);
        using var workObservation = services.Resolve<IGameEventBus>()
            .Subscribe<SurvivalFacilityWorkResultEvent>(ObserveSurvivalWork);
        MeasureSetup("production-and-supplies", PrepareProductionAndSupplies);
        MeasureSetup("people", PreparePeople);
        if (captureWaterWorkers)
        {
            waterWorkerClock = services.Resolve<IGameClock>();
            foreach (CharacterActor actor in actors.Where(a => a.GetComponent<AbilityWork>()
                         ?.WorkPriorities.IsEnabled(BuiltInWorkTypeIds.DrawWater) == true))
            {
                waterWorkerIds.Add(actor.Identity.PersistentId);
                var log = actor.GetComponent<CharacterLog>();
                Require(log != null, "Water worker service trace requires the actual character log.");
                Action<CharacterLogEntry> handler = entry => {
                    var activity = entry.Activity;
                    if (activity?.KindId != CharacterActivityKinds.FacilityUse) return;
                    waterWorkerEvents.Add(new { eventType = "ServiceActivity", actor = actor.Identity.PersistentId,
                        gameTime = waterWorkerClock.Time, realTime = Time.realtimeSinceStartupAsDouble, scale = Time.timeScale,
                        entry.EntryId, entry.Count, activity.OutcomeId, activity.ReasonCode,
                        activity.TargetId, activity.FacilityId, activity.FactText,
                        hunger = actor.stats[CharacterCondition.HUNGER], hygiene = actor.stats[CharacterCondition.HYGIENE],
                        action = actor.Brain?.bestAction?.actionset?.GetType().Name,
                        destination = actor.Brain?.bestAction?.destination?.PersistentInstanceId.Value,
                        phase = actor.Brain?.CurrentRuntimePhase.ToString() });
                };
                log.OnLogAdded += handler;
                waterWorkerLogSubscriptions.Add((log, handler));
            }
        }
#if UNITY_EDITOR
        if (captureWaterWorkers)
        {
            previousWaterWorkerMealAttempt = CharacterConsumablesCompatibilityAdapter.MealAttemptObservedForDiagnostics;
            CharacterConsumablesCompatibilityAdapter.MealAttemptObservedForDiagnostics = (actor, facility, result) => {
                previousWaterWorkerMealAttempt?.Invoke(actor, facility, result);
                if (actor == null || !waterWorkerIds.Contains(actor.Identity.PersistentId)) return;
                waterWorkerEvents.Add(new { eventType = "MealAttempt", actor = actor.Identity.PersistentId,
                    gameTime = waterWorkerClock.Time, realTime = Time.realtimeSinceStartupAsDouble, scale = Time.timeScale,
                    facility = facility?.PersistentInstanceId.Value, result.Success, result.IsAcceptedPending,
                    failure = result.FailureCode.ToString(), parameters = result.Parameters.ToArray(),
                    operation = result.OperationId.Value, position = actor.GetNowXY(),
                    phase = actor.Brain?.CurrentRuntimePhase.ToString() });
            };
            waterWorkerMealAttemptHooked = true;
        }
#endif
        if (captureVitals)
        {
            deprivationTraceClock = services.Resolve<IGameClock>();
            foreach (CharacterActor actor in actors)
            {
                var log = actor.GetComponent<CharacterLog>();
                Require(log != null, "First breakdown trace requires the actual character log.");
                Action<CharacterLogEntry> handler = entry => {
                    var activity = entry.Activity;
                    if (activity?.KindId != CharacterActivityKinds.FacilityUse) return;
                    string id = actor.Identity.PersistentId;
                    if (!recentCareEvents.TryGetValue(id, out var recent))
                        recentCareEvents.Add(id, recent = new Queue<object>(12));
                    if (recent.Count == 12) recent.Dequeue();
                    recent.Enqueue(new { gameTime = deprivationTraceClock.Time,
                        entry.EntryId, entry.Count, activity.OutcomeId, activity.ReasonCode,
                        activity.TargetId, activity.FacilityId, activity.FactText,
                        state = CaptureNeedTraceState(actor) });
                };
                log.OnLogAdded += handler;
                careLogSubscriptions.Add((log, handler));
            }
        }
        if (commissionWetServices) MeasureSetup("wet-commissioning", RequestOpeningWetSupply);
        MeasureSetup("opening-payroll", PrepareOperatingCapital);
        var cohort = actors.ToDictionary(actor => actor.Identity.PersistentId, StringComparer.Ordinal);
        using var primitiveObservation = services.Resolve<IGameEventBus>()
            .Subscribe<PrimitiveSurvivalChangedEvent>(observed => {
                if (observed.Transition == PrimitiveSurvivalTransition.FieldMealCompleted
                    && cohort.ContainsKey(observed.Actor.Identity.PersistentId))
                    observedFieldMealCompletions++;
                if (captureWaterWorkers && waterWorkerIds.Contains(observed.Actor.Identity.PersistentId))
                {
                    CharacterActor actor = observed.Actor;
                    AIBrain brain = actor.Brain;
                    Vector2Int position = actor.GetNowXY();
                    waterWorkerEvents.Add(new {
                        eventType = "Primitive", actor = actor.Identity.PersistentId,
                        transition = observed.Transition.ToString(), observed.Kind, observed.Phase,
                        observed.ReasonCode, observed.Detail, observed.Epoch, observed.SourceStackId,
                        actionId = observed.Transition == PrimitiveSurvivalTransition.Completed ? observed.Pending?.actionId : null,
                        gameTime = waterWorkerClock.Time, realTime = Time.realtimeSinceStartupAsDouble,
                        scale = Time.timeScale, position = new { position.x, position.y },
                        hunger = actor.stats[CharacterCondition.HUNGER], thirst = actor.stats[CharacterCondition.THIRST],
                        hygiene = actor.stats[CharacterCondition.HYGIENE], sleep = actor.stats[CharacterCondition.SLEEP],
                        externalIntent = brain?.IsExternallyDrivenActionActive,
                        externalOwner = brain?.ExternalIntentOwnerId, externalKind = brain?.ExternalIntentKind.ToString(),
                        phase = brain?.CurrentRuntimePhase.ToString(),
                        waterAtFailure = observed.Transition == PrimitiveSurvivalTransition.Failed && observed.Kind == "BucketWash"
                            ? services.Resolve<IWorldItemStackRuntime>().GetAllStacks()
                                .Where(s => s.ItemId == "resource:clean-water")
                                .Select(s => new { s.StackId, state = s.State.ToString(), s.Quantity,
                                    s.AvailableQuantity, s.ReservedQuantity, s.Forbidden,
                                    s.DestinationId, position = new { s.Position.x, s.Position.y } }).ToArray()
                            : null });
                }
            });
        using var waterWorkerDecisions = captureWaterWorkers
            ? services.Resolve<IGameEventBus>().Subscribe<CharacterAiDiagnosticEvent>(observed => {
                CharacterActor actor = observed.Actor;
                if (!waterWorkerIds.Contains(actor.Identity.PersistentId)) return;
                waterWorkerEvents.Add(new { eventType = "AiDiagnostic", actor = actor.Identity.PersistentId,
                    transition = observed.Transition.ToString(), observed.ReasonCode, observed.Detail,
                    gameTime = waterWorkerClock.Time, realTime = Time.realtimeSinceStartupAsDouble, scale = Time.timeScale,
                    hunger = actor.stats[CharacterCondition.HUNGER], hygiene = actor.stats[CharacterCondition.HYGIENE],
                    action = actor.Brain?.bestAction?.actionset?.GetType().Name,
                    destination = actor.Brain?.bestAction?.destination?.PersistentInstanceId.Value,
                    phase = actor.Brain?.CurrentRuntimePhase.ToString() });
            }) : null;
        using var waterWorkerVisits = captureWaterWorkers
            ? services.Resolve<IGameEventBus>().Subscribe<FacilityVisitEvent>(observed => {
                CharacterActor actor = observed.visitorActor;
                if (actor == null || !waterWorkerIds.Contains(actor.Identity.PersistentId)) return;
                waterWorkerEvents.Add(new { eventType = "VisitCommitted", actor = actor.Identity.PersistentId,
                    gameTime = waterWorkerClock.Time, realTime = Time.realtimeSinceStartupAsDouble, scale = Time.timeScale,
                    facility = observed.facility?.PersistentInstanceId.Value, observed.operationId });
            }) : null;
        using var waterWorkerBreakdowns = captureWaterWorkers
            ? services.Resolve<IGameEventBus>().Subscribe<DeprivationBreakdownStartedEvent>(observed => {
                if (!waterWorkerIds.Contains(observed.Actor.Identity.PersistentId)) return;
                waterWorkerEvents.Add(new { eventType = "BreakdownStarted", actor = observed.Actor.Identity.PersistentId,
                    kind = observed.Kind.ToString(), cause = observed.Cause.ToString(),
                    gameTime = waterWorkerClock.Time, realTime = Time.realtimeSinceStartupAsDouble, scale = Time.timeScale });
            }) : null;
        using var firstBreakdownObservation = captureVitals
            ? services.Resolve<IGameEventBus>().Subscribe<DeprivationBreakdownStartedEvent>(observed => {
                string id = observed.Actor.Identity.PersistentId;
                if (!cohort.ContainsKey(id) || firstBreakdowns.Count == 32 || !firstBreakdownIds.Add(id)) return;
                recentCareEvents.TryGetValue(id, out var care);
                recentLowHygieneStates.TryGetValue(id, out var states);
                firstBreakdowns.Add(new { actor = id, kind = observed.Kind.ToString(),
                    cause = observed.Cause.ToString(), gameTime = deprivationTraceClock.Time,
                    state = CaptureNeedTraceState(observed.Actor),
                    recentCare = care?.ToArray(), recentLowHygiene = states?.ToArray() });
            }) : null;
        using var vitalObservation = captureVitals
            ? services.Resolve<IGameEventBus>().Subscribe<CharacterVitalsChangedEvent>(observed => {
                string id = observed.Character.Value;
                if (!cohort.ContainsKey(id)) return;
                if (!recentVitals.TryGetValue(id, out var queue))
                {
                    queue = new Queue<object>(4);
                    recentVitals.Add(id, queue);
                }
                if (queue.Count == 4) queue.Dequeue();
                queue.Enqueue(new { transition = observed.Transition.ToString(), observed.Amount,
                    observed.Reason, observed.WasFatal, cause = observed.DeathCause.ToString(),
                    gameTime = Time.timeAsDouble, realTime = Time.realtimeSinceStartupAsDouble,
                    scale = Time.timeScale });
                observedVitalEvents++;
            }) : null;
        using var deathObservation = services.Resolve<IGameEventBus>().Subscribe<CharacterDeathEvent>(observed => {
            if (!cohort.TryGetValue(observed.CharacterId.Value, out var actor)) return;
            var needs = actor != null ? actor.stats : null;
            float? ReadNeed(CharacterCondition condition) =>
                needs != null && needs.TryGetValue(condition, out float value) ? value : null;
            deaths.Add(new { characterId = observed.CharacterId.Value, cause = observed.Cause.ToString(),
                observed.AbsoluteDay, observed.Location, gameTime = Time.timeAsDouble,
                realTime = Time.realtimeSinceStartupAsDouble, scale = Time.timeScale,
                hunger = ReadNeed(CharacterCondition.HUNGER), thirst = ReadNeed(CharacterCondition.THIRST),
                sleep = ReadNeed(CharacterCondition.SLEEP) });
        });
        verifySetup?.Invoke(grid, actors);
        CaptureCohortState("initial", cohort);
        MeasureSetup("calendar-start", services.Resolve<IGameCalendar>().Start);
        if (canonicalCity)
        {
            double saveStarted = Time.realtimeSinceStartupAsDouble;
            var slots = services.Resolve<IDungeonGameSaveSlotService>();
            string saved = slots.Save("canonical-operational-start");
            Require(slots.HasSave("canonical-operational-start"), "Canonical operational initial save was not durable.");
            Write("canonical-" + actors.Length + "-start-save.json", new { passed = true, population = actors.Length,
                file = Path.GetFileName(saved), seconds = Time.realtimeSinceStartupAsDouble - saveStarted,
                scope = "Actual initial resident cohort slot write/all aggregate preflight outside timed capture; active operating restore and rendered FPS separate." });
        }
#if UNITY_EDITOR
        using var fuelTrace = Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_OPERATIONAL_FUEL_TRACE") == "1"
            ? new FuelTrace(services, lights, actors.Take(26)) : null;
        using var productionFlow = Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_OPERATIONAL_PRODUCTION_TRACE") == "1"
            ? new OperationalProductionFlowTrace(services, production, actors) : null;
#endif

        bool dayTransitionTrace = Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_DAY_TRANSITION_TRACE") == "1";
        bool captureTransitionWarmup = dayTransitionTrace
            && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_OPERATIONAL_CAPTURE_TRANSITION_WARMUP") == "1";
        Write("operational-setup.json", new {
            layoutProfile = canonicalCity ? "canonical87x3/bunk52/sofa12/rest128/cooking-hearth12/hearth18/4stairs" : "legacy oversized240x3/R01-128/12stairs",
            authoredDefinitionsUnmodified = true,
            accessPlacement = canonicalCity ? "authored doors and4 two-floor stairs on the existing 3-floor grid"
                : "authored doors and12 two-floor stairs on the existing measured 3-floor grid",
            placement = "normal initial-world placement command; controlled starting town",
            population = actors.Length, nativeInferenceDeferred = Application.isEditor, rendering = !Application.isEditor,
            timeScaleScope = dayTransitionTrace ? "date-transition diagnostic:1x,3x;4x not included" : "normal operational phases",
            staffing = $"12 Craft,2 DrawWater,8 Refuel,38 general/haul,{actors.Length - 60} off duty consumers; public priorities only; no action/target/completion injection",
            infrastructure = $"{lights.Count} authored fuel lights (canonical city includes heat/light hearths),4 water-producing barrels,8 shelves; AI owns fuel delivery/refill and water production; initial logs800 split between shelf locations",
            sanitation = "16 authored toilets and16 manual-water washstands, distributed across real rooms; normal admission, water/waste and service payments",
            housing = new { beds = beds.Count, slots = beds.Sum(value => value.EffectiveCapacity),
                simultaneousSleepWave = naturalNeedInputs ? (int?)null : (actors.Length - 60 + 1) / 2,
                authoredUseSeconds = beds[0].Facility.useDuration,
                idealLastCompletionSeconds = Mathf.Ceil(120f / beds.Sum(value => value.EffectiveCapacity))
                    * beds[0].Facility.useDuration,
                scope = "Authored capacity and duration; ignores travel, other residents and existing reservations." },
            startingFoodAdded = 900, startingWaterAdded = 900, singlePointWater, commissionWetServices,
            naturalNeedInputs, staggerInitialNeeds, shuffleInitialNeedAssignments,
            initialNeedAssignmentSeed = shuffleInitialNeedAssignments ? (int?)InitialNeedAssignmentSeed : null,
            initialNeeds = !staggerInitialNeeds ? "Same hunger80/sleep85; other authored initial needs unchanged"
                : shuffleInitialNeedAssignments ? "Same stratified routineStart..100 values with seeded per-need Fisher-Yates assignment across roles; no mood override"
                : "Stratified routineStart..100 by population rank, offset independently for six needs; normal owner delta commands, no mood override",
            waterLayout = singlePointWater ? "single runtime dropoff congestion stress" : "100 loose water at entry and each of8 shelves;9 real stock locations",
            initialWaterPositions,
            buildings = facilities.GroupBy(value => value.BuildingData.id).Select(group => new {
                definitionId = group.Key, name = group.First().BuildingData.objectName,
                count = group.Count(), positions = group.Select(value => value.centerPos).ToArray()
            }).ToArray(),
            starts = actors.Select(actor => new { id = actor.Identity.PersistentId,
                position = actor.GetNowXY(), duty = actor.GetComponent<AbilityWork>()?.CurrentDutyState.ToString() }).ToArray()
        });
        var wholeRunActivityBefore = ReadActivity();
        if (!Application.isEditor
            && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_OPERATIONAL_AI_PROFILE") == "1")
        {
            playerProfile = services.Resolve<ICharacterAiPerformanceRecorder>();
            var profileScope = services.Resolve<ICharacterAiPerformanceCaptureScope>();
            profileScope.BeginDetailedCapture();
            playerProfileScope = profileScope;
        }
        speed.SetPaused(false);
        var activityFailures = new List<string>();
        var wholeRunMoved = new HashSet<string>(StringComparer.Ordinal);
        int totalMeasuredMeals = 0, totalMeasuredRests = 0;
        bool drinkFocused = Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_OPERATIONAL_DRINK_FOCUSED") == "1";
#if UNITY_EDITOR
        bool traceWork = Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_OPERATIONAL_WORK_TRACE") == "1";
        var workContexts = traceWork
            ? (CharacterEnvironmentUnityAdapter)services.Resolve<ICharacterEnvironmentWorkContext>() : null;
#endif
        if (oneXAgeReference)
            Require(naturalNeedInputs && !dayTransitionTrace && !drinkFocused
                && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_OPERATIONAL_FUNCTION_ONLY") == "1",
                "The 1x age reference requires natural needs/function-only and no other speed selector.");
        int[] speeds = oneXAgeReference ? new[] { 1, 1, 1 }
            : dayTransitionTrace ? new[] { 1, 3 } : drinkFocused ? new[] { 4 } : new[] { 1, 3, 4 };
        bool firstPhaseOnly = Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_OPERATIONAL_FIRST_PHASE_ONLY") == "1";
        int demandWave = 0;
        var simulationClock = services.Resolve<IGameClock>();
        foreach (int scale in speeds)
        {
            speed.SetSpeed(scale);
            // Equal simulated age keeps the prepared workload independent of FPS.
            // Startup activity remains visible outside the steady measurement.
            double requestedWarmupGameSeconds = captureTransitionWarmup && scale == 3 ? 0d : 60d;
            double warmupStartedGame = simulationClock.Time;
            double warmupStartedReal = Time.realtimeSinceStartupAsDouble;
            var warmupActivityBefore = ReadActivity();
            int warmupFrames = 0;
            while (simulationClock.Time - warmupStartedGame < requestedWarmupGameSeconds)
            {
#if UNITY_EDITOR
                if (warmupFrames % 12 == 0)
                {
                    fuelTrace?.Sample(scale);
                    productionFlow?.Sample(scale);
                }
#endif
                CaptureLowHygieneStates();
                warmupFrames++;
                yield return null;
            }
            double warmupGameSeconds = simulationClock.Time - warmupStartedGame;
            double warmupRealSeconds = Time.realtimeSinceStartupAsDouble - warmupStartedReal;
            var warmupActivityAfter = ReadActivity();
            string id = "operational-" + actors.Length + "-" + scale + "x"
                + (oneXAgeReference ? "-age-" + (demandWave + 1) : string.Empty);
            PrepareDemandWave(demandWave++, scale, id);
            if (drinkFocused)
            {
                float routineThirst = services.Resolve<ICharacterNeedBalanceRuntime>()
                    .GetResponse(CharacterCondition.THIRST).routineStart;
                foreach (var actor in actors.Take(60))
                {
                    actor.ChangesStat(CharacterCondition.THIRST, routineThirst - actor.stats[CharacterCondition.THIRST]);
                    actor.Brain?.RequestImmediateReplan(clearFailures: true);
                }
            }
            int drinksBefore = services.Resolve<ICharacterDeprivationQuery>().GetDiagnostics().SafeReliefSuccesses;
            int fieldMealsBefore = observedFieldMealCompletions;
            var before = ReadActivity();
            moved.Clear(); actions.Clear(); lastPositions.Clear(); samples = 0; productionWorkerSamples = 0;
            foreach (var actor in actors) lastPositions[actor.Identity.PersistentId] = actor.GetNowXY();
            nextSample = 0f;
            double captureDurationSeconds = oneXAgeReference ? 180d : 60d;
            Write(id + "-phase-settings.json", new { scale, warmupFrames, captureTransitionWarmup,
                warmupPolicy = "fixed-game-seconds", requestedWarmupGameSeconds,
                warmupGameSeconds, warmupRealSeconds, warmupActivityBefore, warmupActivityAfter,
                oneXAgeReference, durationSeconds = captureDurationSeconds,
                durationClock = oneXAgeReference ? "game" : "real" });
#if UNITY_EDITOR
            fuelTrace?.BeginMeasuredPhase();
#endif
            playerProfile?.Reset();
            IEnumerator frames = capture(id, captureDurationSeconds);
#if UNITY_EDITOR
            List<object> workScanTrace = scale >= 3 && traceWork
                ? new List<object>() : null;
            var previousScanObserver = WorkTargetSelector.ScanObservedForDiagnostics;
            if (workScanTrace != null)
                WorkTargetSelector.ScanObservedForDiagnostics = (actor, requested, scan, restart) =>
                {
                    if (actor != actors[0] && actor != actors[3] && actor != actors[14]) return;
                    var work = actor.GetComponent<AbilityWork>();
                    workScanTrace.Add(new {
                        actor = actor.Identity.PersistentId, frame = Time.frameCount,
                        requested, scan.SourceWorkType, restart, scan.StartOffset,
                        scan.EvaluatedCount, sourceCount = scan.Source.Count, scan.Complete,
                        scan.LastAdvancedFrame, scan.CandidateIndexVersion, scan.DynamicStateVersion,
                        scan.GridVersion, scan.BuildingVersion, scan.WorkOrderVersion,
                        found = scan.Best.IsValid, bestWork = scan.Best.WorkTypeId.Value,
                        bestDefinition = WorkTargetCandidateRuntimeAdapter.ResolveBuilding(scan.Best)?.BuildingData?.id,
                        rejected = scan.Rejected.FailureKind, rejectReason = scan.Rejected.FailureReason,
                        phase = actor.Brain?.CurrentRuntimePhase, action = actor.Brain?.bestAction?.actionset?.GetType().Name,
                        working = work?.isWorking, assignedWork = work?.AssignedWorkTypeId.Value,
                        preWorkExit = work?.LastPreWuExitKindForDiagnostics
                    });
                };
#endif
            try
            {
                while (frames.MoveNext())
                {
                    if (Time.realtimeSinceStartup >= nextSample)
                    {
                        Sample();
#if UNITY_EDITOR
                        fuelTrace?.Sample(scale);
                        productionFlow?.Sample(scale);
#endif
                        nextSample = Time.realtimeSinceStartup + 0.5f;
                    }
                    yield return frames.Current;
                }
            }
            finally
            {
#if UNITY_EDITOR
                WorkTargetSelector.ScanObservedForDiagnostics = previousScanObserver;
#endif
                (frames as IDisposable)?.Dispose();
#if UNITY_EDITOR
                var detailedProfile = fuelTrace?.CaptureDetailedProfile();
                if (detailedProfile != null) Write(id + "-ai-profile.json", detailedProfile);
#endif
                if (playerProfile != null)
                    Write(id + "-ai-profile.json", playerProfile.CaptureReport(
                        services.Resolve<ICharacterAiWorldRegistry>().Characters.Count));
            }
#if UNITY_EDITOR
            fuelTrace?.Sample(scale);
            if (fuelTrace != null) Write(id + "-fuel-trace.json", fuelTrace.Drain());
            if (productionFlow != null) Write(id + "-production-flow.json", productionFlow.Drain());
            if (workScanTrace != null) Write(id + "-work-scan-trace.json", workScanTrace);
            if (workContexts != null)
                Write(id + "-work-contexts.json", actors.Take(60).Select(actor => {
                    var work = actor.GetComponent<AbilityWork>();
                    bool ownsContext = workContexts.TryGetWorkContextForDiagnostics(
                        new CharacterId(actor.Identity.PersistentId), out var kind);
                    return new { actor = actor.Identity.PersistentId, ownsContext, kind,
                        activeWorkRoutine = work.HasActiveWorkRoutineForDiagnostics,
                        working = work.isWorking, assigned = work.assignedShop != null,
                        action = actor.Brain?.bestAction?.actionset?.GetType().Name };
                }).ToArray());
#endif
            var after = ReadActivity();
            int fieldMealsAfter = observedFieldMealCompletions;
            CaptureCohortState(id, cohort);
#if UNITY_EDITOR
            if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_INITIAL_CULTURE_SCALAR_CHECK") == "1")
                VerifyInitialCultureScalar(id);
            if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_PHYSICS_CALLBACK_POLICY_CHECK") == "1")
                VerifyPhysicsCallbackPolicy(id);
#endif
            int meals = after.Meals - before.Meals;
            int rests = after.Rests - before.Rests;
            wholeRunMoved.UnionWith(moved);
            totalMeasuredMeals += meals;
            totalMeasuredRests += rests;
            int cycles = after.RemainingCycles >= 0 && before.RemainingCycles >= 0
                ? before.RemainingCycles - after.RemainingCycles : 0;
            var physicalItems = services.Resolve<IWorldItemStackRuntime>();
            var phaseStacks = physicalItems.GetAllStacks();
            var fuelPlans = services.Resolve<ISurvivalRefuelSupplyQuery>();
            Write(id + "-activity.json", new {
                scale, demandWave, drinkFocused, population = actors.Length, movedActors = moved.Count, samples,
                demand = naturalNeedInputs ? "Natural need decay; same town, duty commands and phase replans; no added hunger/sleep/hygiene/excretion wave; comparison only"
                    : $"{actors.Length - 60} off-duty consumers alternate hunger/sleep; hygiene and excretion demands rotate per phase via public stats/duty commands; no forced destination or completion",
                productionWorkerSamples, completedDiningUses = meals, completedRestUses = rests,
                observedFieldMealCompletions = fieldMealsAfter - fieldMealsBefore,
                restServiceCumulativeByFloor = beds.GroupBy(value => value.centerPos.y).Select(group => new {
                    floor = group.Key, beds = group.Count(),
                    completedUses = group.Sum(value => value.FacilityState.completedUses),
                    activeUses = group.Sum(value => value.FacilityState.activeUses.Count)
                }).ToArray(),
                completedProductionCycles = cycles,
                completedToiletUses = after.ToiletUses - before.ToiletUses,
                completedHygieneUses = after.HygieneUses - before.HygieneUses,
                completedEntertainmentProviderUses = after.EntertainmentProviderUses - before.EntertainmentProviderUses,
                productionWorkDelta = after.ProductionWork - before.ProductionWork,
                waterDrawingCycles = after.WaterDrawingCycles - before.WaterDrawingCycles,
                waterProduced = after.WaterProduced - before.WaterProduced,
                refuelOperations = after.RefuelOperations - before.RefuelOperations,
                physicalWaterSourceCount = physicalWaterSourcesObserved.Count,
                cohortAlive = actors.Count(actor => actor != null && !actor.IsDead),
                livePopulation = services.Resolve<ICharacterAiWorldRegistry>().Characters.Count(actor => actor != null && !actor.IsDead),
                haulWake = (services.Resolve<IWorkforceReplanService>() as DungeonWorkforceReplanService)?.LastHaulReplanDetail,
                deprivation = services.Resolve<ICharacterDeprivationQuery>().GetDiagnostics(),
                completedDrinks = services.Resolve<ICharacterDeprivationQuery>().GetDiagnostics().SafeReliefSuccesses - drinksBefore,
                actions = actions.OrderByDescending(pair => pair.Value).ToArray(),
                before, after,
                productionTargets = production.Select(value => new {
                    definition = value.BuildingData.id, value.centerPos,
                    registered = actors[0].WorldRegistry.Buildings.Contains(value),
                    craftStatus = value.GetWorkAssignmentStatus(BuiltInWorkTypeIds.Craft),
                    light = services.Resolve<IEnvironmentalFieldQuery>().TryGetCell(value.centerPos, out var targetCell)
                        ? targetCell.LightLevel : -1f,
                    supported = value.BuildingData.GetAbility<BuildingFacilityAbility>()?.settings.supportedWorkTypes.ToString()
                }).ToArray(),
                lighting = lights.Select(value => {
                    bool hasPlan = fuelPlans.TryGetRefuelSupplyPlan(value, out var plan);
                    return new { value.centerPos, fueled = value.HasFacilityFuelSupply,
                        remainingSeconds = value.FacilityState.remainingFuelGameSeconds,
                        refuelSequence = value.FacilityState.nextFuelOperationSequence,
                        hasPlan, plan.DestinationId, plan.ItemId, plan.RequiredQuantity,
                        committedQuantity = hasPlan ? physicalItems.GetCommittedHaulDeliveryQuantity(
                            plan.DestinationId, plan.ItemId) : 0,
                        localFuel = phaseStacks.Where(stack => hasPlan && stack.ItemId == plan.ItemId
                            && stack.DestinationId == plan.DestinationId).Select(stack => new {
                                state = stack.State.ToString(), stack.Quantity, stack.AvailableQuantity,
                                stack.ReservedQuantity, stack.ReservedByPersistentId, stack.Position }).ToArray()
                    };
                }).ToArray(),
                thermalEnvironment = CaptureThermalEnvironment(),
                waterFacilities = facilities.Where(value => value.BuildingData.GetAbility<BuildingWaterSourceAbility>() != null)
                    .Select(value => new { definition = value.BuildingData.id, value.centerPos,
                    cycles = value.FacilityState.completedWorkCycles,
                    physicalWaterObserved = physicalWaterSourcesObserved.Contains(value.RequirePersistentInstanceId().Value) }).ToArray(),
                bills = production.SelectMany(value => services.Resolve<IProductionBillQuery>().GetBills(value))
                    .Select(value => new { value.RecipeId, value.RemainingCycles, value.CompletedWork,
                        status = value.Status.ToString(), blockedCode = value.BlockedFailure.Code.ToString(),
                        blockedParameters = value.BlockedFailure.Parameters.ToArray(), value.ReservedWorkerId,
                        logistics = value.Logistics.ToString() }).ToArray(),
                people = actors.Take(60).Select(actor => {
                    var work = actor.GetComponent<AbilityWork>();
                    var haul = actor.GetComponent<AbilityHaul>();
                    var observed = actor.Brain?.CaptureRecentOperationFailure() ?? default;
                    CharacterCondition? admissionNeed = work != null
                        && work.TryGetRoutineNeedForAdmission(out CharacterCondition blockedNeed)
                            ? blockedNeed : null;
                    return new { actor.Identity.PersistentId,
                    routineAdmissionNeed = admissionNeed?.ToString(),
                    routineAdmissionValue = admissionNeed.HasValue ? (float?)actor.stats[admissionNeed.Value] : null,
                    routineRecoveryTarget = admissionNeed.HasValue ? (float?)actor.Stats.GetNeedResponse(admissionNeed.Value).resumeTarget : null,
                    brainExecuted = actor.Brain?.isExecuted,
                    scoringPending = actor.Brain?.IsActionScoringPending,
                    pathDeferred = actor.Brain?.IsPathSearchDeferred,
                    jobGiverRejected = actor.Brain?.CurrentJobGiverEvaluationRejectionSummary,
                    haul = haul == null ? null : new { haul.IsHauling, haul.HasBoundDeliveryIntent,
                        haul.LastFailureReason, haul.LastTerminalDiagnostics, haul.CurrentExecutionStage },
                    actionType = actor.Brain?.bestAction?.actionset?.GetType().Name,
                    resumeDefinition = work?.RoutineNeedResumeTarget?.BuildingData?.id,
                    resumeWorkType = work?.RoutineNeedResumeWorkTypeId.Value,
                    resumeGenericProgress = work?.HasPendingResumedGenericProgressForDiagnostics,
                    operationFailure = new { observed.ActionStableId, observed.TargetStableId,
                        code = observed.DomainFailure.Code.ToString(),
                        parameters = observed.DomainFailure.Parameters.ToArray(),
                        axis = observed.Axis.ToString(), retry = observed.RetryKind.ToString(),
                        observed.ObservedAt, observed.ExpiresAt, observed.IsCurrent },
                    position = actor.GetNowXY(), action = actor.Brain?.CurrentActionDebugLabel,
                    actionRunning = actor.Brain?.HasRunningAction,
                    actionStarted = actor.Brain?.bestAction?.HasStarted,
                    actionSeconds = actor.Brain?.bestAction?.RunningSeconds,
                    actionPhase = actor.Brain?.CurrentRuntimePhase.ToString(),
                    failure = actor.Brain?.LastActionFailure.ToString(),
                    duty = actor.GetComponent<AbilityWork>()?.CurrentDutyState.ToString(),
                    working = actor.GetComponent<AbilityWork>()?.isWorking,
                    workType = actor.GetComponent<AbilityWork>()?.AssignedWorkTypeId.Value,
                    assignedDefinition = actor.GetComponent<AbilityWork>()?.assignedShop?.BuildingData?.id,
                    needs = new { hunger = actor.stats[CharacterCondition.HUNGER],
                        thirst = actor.stats[CharacterCondition.THIRST], sleep = actor.stats[CharacterCondition.SLEEP],
                        hygiene = actor.stats[CharacterCondition.HYGIENE], excretion = actor.stats[CharacterCondition.EXCRETION],
                        fun = actor.stats[CharacterCondition.FUN], mood = actor.stats[CharacterCondition.MOOD] },
                    exposure = services.Resolve<ICharacterEnvironmentStatusQuery>()
                        .GetExposure(new CharacterId(actor.Identity.PersistentId)),
                    environment = services.Resolve<IEnvironmentalFieldQuery>().TryGetCell(actor.GetNowXY(), out var cell)
                        ? (object)cell : null,
                    routineDrinkActive = actor.DeprivationQuery.IsRoutineDrinkActionActive(actor),
                    workStart = actor.GetComponent<AbilityWork>()?.CaptureWorkStartDiagnostics(),
                    rejected = actor.GetComponent<AbilityWork>()?.LastRejectedWorkCandidate.FailureReason,
                    preWorkExit = actor.GetComponent<AbilityWork>()?.LastPreWuExitKindForDiagnostics.ToString(),
                    preWorkExitDetail = actor.GetComponent<AbilityWork>()?.LastPreWuExitDetailForDiagnostics,
                    brain = actor.Brain?.GetDebugSummary(6),
                    pending = actor.Brain?.CandidatePendingDetailForDiagnostics,
                    scores = actor.Brain?.LastCandidateScores.Select(value => new {
                        value.ActionLabel, value.Score, failure = value.Failure.ToString(),
                        definition = value.Destination?.BuildingData?.id }).ToArray() }; }).ToArray(),
                stock = phaseStacks.GroupBy(stack => new { stack.ItemId, stack.State })
                    .Select(group => new { group.Key.ItemId, state = group.Key.State.ToString(),
                        stacks = group.Count(), quantity = group.Sum(stack => stack.Quantity) }).ToArray(),
                scope = "Controlled starting town and alternating need waves; live AI planning, movement, admission, consumption and work. No manual completion."
            });
            CaptureSanitationState(id, phaseStacks);
            Debug.Log($"OPERATIONAL_POPULATION scale={scale}; moved={moved.Count}; dining={meals}; rest={rests}; production={cycles}; workerSamples={productionWorkerSamples}");
            yield return captureRaw(id);
            if (cycles == 0)
            {
                var execution = services.Resolve<IProductionBillWorkExecution>();
                var cache = services.Resolve<IFacilityCandidateCache>();
                var craftTargets = cache.GetWorkCandidates(grid, FacilityWorkType.Craft);
                var availability = production.Select(value => {
                    var check = execution.CheckWorkAvailability(value, BuiltInWorkTypeIds.Craft);
                    return new { definition = value.BuildingData.id, check.Available,
                        code = check.Failure.Code.ToString(), parameters = check.Failure.Parameters.ToArray(),
                        indexed = craftTargets.Contains(value) };
                }).ToArray();
                var candidates = actors.Take(12).Select(actor => {
                    var work = actor.GetComponent<AbilityWork>();
                    bool anyFound = work.TryGetBestAnyWorkCandidate(null, out var anyCandidate);
                    bool found = work.TryGetBestWorkCandidate(BuiltInWorkTypeIds.Craft, null, out var candidate);
                    return new { actor.Identity.PersistentId, anyFound,
                        anyKind = anyCandidate.FailureKind.ToString(), anyReason = anyCandidate.FailureReason,
                        anyDefinition = WorkTargetCandidateRuntimeAdapter.ResolveBuilding(anyCandidate)?.BuildingData.id,
                        anyWorkType = anyCandidate.WorkTypeId.Value,
                        found, candidate.Score,
                        candidate.FailureReason, kind = candidate.FailureKind.ToString(),
                        definition = WorkTargetCandidateRuntimeAdapter.ResolveBuilding(candidate)?.BuildingData.id,
                        priority = work.WorkPriorities.GetPriority(BuiltInWorkTypeIds.Craft).ToString() };
                }).ToArray();
                Write(id + "-production-diagnostic.json", new {
                    scope = "After measured activity and native capture; public availability query can request inputs; candidate probe may clear failed assignment. Not part of a passing activity result.",
                    availability, candidates, cache.HasPendingIndexBuild, craftCandidateCount = craftTargets.Count });
            }
            bool productionAdvanced = cycles > 0 || after.ProductionWork > before.ProductionWork + 0.001f;
            int survivors = actors.Count(actor => actor != null && !actor.IsDead);
            if (survivors != actors.Length)
                activityFailures.Add(id + $": controlled baseline cohort survival={survivors}/{actors.Length}.");
            if (after.ActiveFuelLights == 0)
                activityFailures.Add(id + ": all authored fuel lights are unpowered.");
            if (drinkFocused && services.Resolve<ICharacterDeprivationQuery>().GetDiagnostics().SafeReliefSuccesses <= drinksBefore)
                activityFailures.Add(id + ": no physical routine/emergency drink completed in the focused interval.");
            // Natural needs may not reach a service threshold in a short phase.
            // Check that activity across measured phases; injected demand waves
            // still require the original service activity in every phase.
            bool phaseServiceActivity = naturalNeedInputs
                || moved.Count >= actors.Length / 2 && meals > 0 && (rests > 0 || after.ActiveRestUses > 0);
            if (!(phaseServiceActivity && productionAdvanced && productionWorkerSamples > 0))
                activityFailures.Add(id + $": moved={moved.Count}; meals={meals}; rests={rests}; cycles={cycles}; workDelta={after.ProductionWork - before.ProductionWork}; workerSamples={productionWorkerSamples}");
            if (firstPhaseOnly)
            {
                Write("operational-first-phase-result.json", new {
                    passed = activityFailures.Count == 0, population = actors.Length,
                    scale, failures = activityFailures, warmupGameSeconds,
                    cycles, productionWorkerSamples, survivors,
                    scope = "First measured phase after fixed-game-time preparation; remaining speeds/whole-run services/soak not validated." });
                Require(activityFailures.Count == 0, string.Join("; ", activityFailures));
                yield break;
            }
        }
        var wholeRunActivityAfter = ReadActivity();
        int wholeRunMeals = wholeRunActivityAfter.Meals - wholeRunActivityBefore.Meals;
        int wholeRunRests = wholeRunActivityAfter.Rests - wholeRunActivityBefore.Rests;
        int wholeRunEntertainment = wholeRunActivityAfter.EntertainmentProviderUses - wholeRunActivityBefore.EntertainmentProviderUses;
        if (naturalNeedInputs && canonicalCity && wholeRunEntertainment == 0)
            activityFailures.Add("Natural-needs city completed no actual authored FUN-provider use.");
        if (naturalNeedInputs && !(wholeRunMoved.Count >= actors.Length / 2
            && wholeRunMeals > 0 && wholeRunRests > 0))
            activityFailures.Add($"Natural-needs operating interval: moved={wholeRunMoved.Count}; meals={wholeRunMeals}; rests={wholeRunRests}.");
        Write("operational-final-mood.json", actors.Where(actor => actor != null)
            .OrderBy(StaffDiscontentService.GetMood).Take(20).Select(actor => new {
                characterId = actor.Identity.PersistentId, lifecycle = actor.CurrentLifecycleState.ToString(),
                mood = actor.Stats.GetMoodSnapshot(),
                scope = "Existing mood snapshot query after all measured phases; settles current mood and exposes actual contributions."
            }).ToArray());
        var productionKinds = production.GroupBy(value => value.BuildingData.id).Select(group => {
            var bills = group.SelectMany(value => services.Resolve<IProductionBillQuery>().GetBills(value)).ToArray();
            return new { definition = group.Key, facilities = group.Count(), billCount = bills.Length,
                completedCycles = group.Count() * 100 - bills.Sum(value => value.RemainingCycles) };
        }).ToArray();
        if (productionKinds.Any(kind => kind.billCount != kind.facilities || kind.completedCycles <= 0))
            activityFailures.Add("Every authored production kind must complete real cycles during the whole run.");
        if (refueledFacilities.Count == 0)
            activityFailures.Add("No authored light completed an actual refuel operation.");
        if (waterDrawingCycles == 0 || physicalWaterSourcesObserved.Count == 0)
            activityFailures.Add("No actual water production with a physical source was observed during the run.");
        if (toilets.Sum(value => value.FacilityState.completedUses) == 0
            || washstands.Sum(value => value.FacilityState.completedUses) == 0)
            activityFailures.Add("Authored toilet and hygiene services must both complete actual uses.");
        if (beds.Where(value => value.centerPos.y > 0)
            .Sum(value => value.FacilityState.completedUses) == 0)
            activityFailures.Add("Upper-floor authored beds must complete actual service through normal AI movement.");
        int unpaidWages = services.Resolve<IEmploymentContractRuntime>().WageStates
            .Where(value => cohort.ContainsKey(value.characterId)).Sum(value => value.unpaidWages);
        Write("operational-payroll-result.json", new { unpaidWages,
            closingBalance = services.Resolve<IGameMoneyAccount>().Balance });
        if (unpaidWages != 0) activityFailures.Add("Controlled operating town has unpaid cohort wages=" + unpaidWages);
        var candidateCache = services.Resolve<IFacilityCandidateCache>();
        Write("operational-candidate-pools.json", new {
            capturedAfterAllPhases = true, candidateCache.HasPendingIndexBuild,
            all = candidateCache.GetWorkCandidates(grid, FacilityWorkType.None).Count,
            craft = candidateCache.GetWorkCandidates(grid, FacilityWorkType.Craft).Count,
            refuel = candidateCache.GetWorkCandidates(grid, FacilityWorkType.Refuel).Count,
            drawWater = candidateCache.GetWorkCandidates(grid, FacilityWorkType.DrawWater).Count
        });
        Write("operational-result.json", new { passed = activityFailures.Count == 0, population = actors.Length,
            failures = activityFailures, productionKinds, waterDrawingCycles, waterProduced,
            naturalNeedInputs,
            activityExpectation = naturalNeedInputs
                ? "Movement across measured phases; meal/rest across full operating interval including warmups; production/survival/fuel each phase; original whole-run service checks retained"
                : "Original movement/meal/rest/production activity in every injected-demand phase",
            operatingServiceActivity = new { completedDiningUses = wholeRunMeals,
                completedRestUses = wholeRunRests, completedEntertainmentProviderUses = wholeRunEntertainment,
                entertainmentUseScope = "All completed uses at authored FUN-recovering providers, including their Rest role; not exclusive Entertainment action selection.",
                includesWarmups = true },
            measuredServiceActivity = new { movedActors = wholeRunMoved.Count,
                completedDiningUses = totalMeasuredMeals, completedRestUses = totalMeasuredRests },
            refuelOperations, refueledFacilityCount = refueledFacilities.Count,
            speeds, drinkFocused, singlePointWater, commissionWetServices, oneXAgeReference, realFacilityDefinitions = facilities.Select(value => value.BuildingData.id).Distinct().Count(),
            scope = Application.isEditor ? "Headless CPU/activity; rendered FPS, native inference, whole-world restore not measured."
                : "Rendered Player operational baseline; defense/incidents/soak/full restore acceptance pending." });
#if UNITY_EDITOR
        if (serviceTrace) yield return CaptureFinalWaterHaulCandidates();
#endif
        Require(activityFailures.Count == 0, string.Join("; ", activityFailures));
        }
        finally
        {
            playerProfileScope?.EndDetailedCapture();
            foreach (var subscription in careLogSubscriptions)
                if (subscription.Log != null) subscription.Log.OnLogAdded -= subscription.Handler;
            careLogSubscriptions.Clear();
            foreach (var subscription in waterWorkerLogSubscriptions)
                if (subscription.Log != null) subscription.Log.OnLogAdded -= subscription.Handler;
            waterWorkerLogSubscriptions.Clear();
#if UNITY_EDITOR
            if (waterWorkerMealAttemptHooked)
            {
                CharacterConsumablesCompatibilityAdapter.MealAttemptObservedForDiagnostics = previousWaterWorkerMealAttempt;
                waterWorkerMealAttemptHooked = false;
            }
#endif
            speed.SetPaused(true);
            // Retire scene-owned service visits while the Play clock is still
            // bound; Editor shutdown resets Time.time before some OnDisable calls.
            if (actors != null)
                foreach (CharacterActor actor in actors)
                    if (actor != null) actor.GetComponent<AbilityShopping>()?.StopShopping("operational-audit-finished");
            Write("operational-deaths.json", new { initialPopulation = actors?.Length ?? 0,
                survivors = actors?.Count(actor => actor != null && !actor.IsDead) ?? 0,
                deaths, scope = "Actual CharacterDeathEvent observations for the controlled initial cohort. No intended casualty injection; no death/need/game-rule changes." });
            if (captureWaterWorkers)
                Write("operational-water-worker-events.json", new { selectedActors = waterWorkerIds.ToArray(),
                    events = waterWorkerEvents,
                    scope = "Existing published primitive, AI diagnostic, committed visit, raw service activity, Editor-only actual meal attempt result, breakdown-start and real supply completion events for initially permitted DrawWater workers. Includes operating warmups; service log subscriptions end before audit cleanup; no extra path/supply/continuation queries or commands. Missing terminal event is not proof of an active lease; use cohort ownership fields. No FPS verdict." });
            if (captureVitals)
                Write("operational-first-breakdowns.json", new { maximumActors = 32, firstBreakdowns,
                    scope = "First published breakdown per initial cohort actor, first32 globally; last12 actual FacilityUse log events and last8 low-hygiene states at5game-second intervals including warmups. Breakdown event is after StopCurrentActionForReplan. Reads owner fields only; no path, admission, supply, mood, need or action commands. Diagnostic timing, not FPS acceptance." });
            if (captureVitals)
                Write("operational-vitals-trace.json", new { observedVitalEvents, maxPerCharacter = 4,
                    people = recentVitals.Select(pair => new { characterId = pair.Key, events = pair.Value.ToArray() }).ToArray(),
                    scope = "Actual CharacterVitalsChangedEvent payloads for initial cohort; last4per actor; no health query/command or rule change." });
        }
    }

    private void CaptureCohortState(string phase, IReadOnlyDictionary<string, CharacterActor> cohort)
    {
        // Read canonical owners after the measured interval; do not repair the cohort
        // or confuse a dissatisfaction departure with a health-related death.
        var discontent = services.Resolve<CharacterSceneRuntimeReferences>().StaffDiscontent
            .CaptureSnapshots().ToDictionary(value => value.staffId, StringComparer.Ordinal);
        var people = cohort.Select(pair => {
            var actor = pair.Value;
            var brain = actor != null ? actor.Brain : null;
            discontent.TryGetValue(pair.Key, out var snapshot);
            float? ReadNeed(CharacterCondition condition) => actor != null && actor.stats != null
                && actor.stats.TryGetValue(condition, out float value) ? value : null;
            return new {
                characterId = pair.Key, exists = actor != null,
                lifecycle = actor != null ? actor.CurrentLifecycleState.ToString() : null,
                statsDead = actor != null ? actor.Stats?.IsDead : null,
                currentMood = actor != null ? (float?)StaffDiscontentService.GetMood(actor) : null,
                action = actor != null ? actor.Brain?.bestAction?.actionset?.GetType().Name : null,
                pending = actor != null ? actor.Brain?.CandidatePendingDetailForDiagnostics : null,
                visitTarget = actor != null ? actor.GetComponent<AbilityShopping>()
                    ?.CurrentVisitTargetForDiagnostics?.RequirePersistentInstanceId().Value : null,
                visitActive = actor != null && actor.GetComponent<AbilityShopping>()?.HasActiveShoppingRoutineForDiagnostics == true,
                hunger = ReadNeed(CharacterCondition.HUNGER), thirst = ReadNeed(CharacterCondition.THIRST),
                sleep = ReadNeed(CharacterCondition.SLEEP), hygiene = ReadNeed(CharacterCondition.HYGIENE),
                excretion = ReadNeed(CharacterCondition.EXCRETION), fun = ReadNeed(CharacterCondition.FUN), discontent = snapshot,
                canRunAi = serviceTrace || captureWaterWorkers ? actor != null && actor.CanRunAi : (bool?)null,
                externalIntent = serviceTrace || captureWaterWorkers ? brain?.IsExternallyDrivenActionActive : null,
                externalOwner = serviceTrace || captureWaterWorkers ? brain?.ExternalIntentOwnerId : null,
                externalKind = serviceTrace || captureWaterWorkers ? brain?.ExternalIntentKind.ToString() : null
            };
        }).ToArray();
        var moodActors = serviceTrace ? cohort.Values.Where(actor => actor != null).ToArray() : null;
        var moodSamples = serviceTrace ? moodActors.Where(actor => !actor.IsDead)
            .OrderBy(StaffDiscontentService.GetMood).Take(8)
            .Concat(moodActors.Where(actor => actor.IsDead).OrderBy(StaffDiscontentService.GetMood).Take(8))
            .Select(actor => new { characterId = actor.Identity.PersistentId,
                lifecycle = actor.CurrentLifecycleState.ToString(), mood = actor.Stats?.GetMoodSnapshot() }).ToArray() : null;
        Write(phase + "-cohort-state.json", new { phase, gameTime = Time.timeAsDouble,
            realTime = Time.realtimeSinceStartupAsDouble, people, moodSamples,
            scope = "Lifecycle/health/discontent for the exact initial cohort outside timed capture. Optional public mood projections sample up to8active/8retired actors and can prune expired memories/update derived mood; no service/effect/delivery command." });
    }


    private static void MeasureSetup(string stage, Action action)
    {
        Debug.Log("OPERATIONAL_SETUP_BEGIN " + stage);
        double started = Time.realtimeSinceStartupAsDouble;
        action();
        Debug.Log("OPERATIONAL_SETUP_END " + stage + " seconds="
            + (Time.realtimeSinceStartupAsDouble - started).ToString("R",
                System.Globalization.CultureInfo.InvariantCulture));
    }

    private void PrepareBuildings()
    {
        var controller = services.Resolve<IDungeonGridBuildingControllerProvider>().Controller;
        BuildingSO hallway = Resources.Load<BuildingSO>("SO/Building/Hallway");
        BuildingSO door = Resources.Load<BuildingSO>("SO/Building/InteriorDoor");
        Require(hallway != null && door != null, "Authored hallway/door definitions missing.");
        var floors = new List<InitialBuildInfo>();
        for (int y = 0; y < 3; y++)
        for (int x = 1; x <= 240; x++)
        {
            var cell = grid.GetGridCell(new Vector2Int(x, y));
            cell.SetAreaType(GridCellAreaType.DungeonInterior);
            if (!cell.HasOccupantInLayer(GridLayer.Hallway))
                floors.Add(new InitialBuildInfo { Building = hallway, Position = cell.Position });
        }
        if (floors.Count > 0) Require(controller.TryPlaceInitialBuildings(floors, out string floorFailure), floorFailure);
        var doors = new List<InitialBuildInfo>();
        for (int y = 0; y < 3; y++)
        for (int x = 64; x <= 240; x += 16)
        {
            var cell = grid.GetGridCell(new Vector2Int(x, y));
            if (!cell.HasOccupantInLayer(door.Placement.Layer))
                doors.Add(new InitialBuildInfo { Building = door, Position = cell.Position });
        }
        if (doors.Count > 0) Require(controller.TryPlaceInitialBuildings(doors, out string doorFailure), doorFailure);
        BuildingSO stair = Resources.Load<BuildingSO>("SO/Building/Stair");
        Require(stair != null, "Authored stair definition missing.");
        var stairStarts = new List<Vector2Int>();
        for (int x = 72; x <= 232; x += 32)
        {
            stairStarts.Add(new Vector2Int(x, 0));
            stairStarts.Add(new Vector2Int(x + 4, 1));
        }
        Require(controller.TryPlaceInitialBuildings(stairStarts.Select(position =>
            new InitialBuildInfo { Building = stair, Position = position }).ToArray(),
            out string stairFailure), stairFailure);
        foreach (Vector2Int position in stairStarts)
            facilities.Add(services.Resolve<IBuildingWorldQuery>().Buildings.Single(value =>
                value != null && value.BuildingData == stair && value.buildPoses.Contains(position)));
        services.Resolve<IRoomLayoutCache>().Clear();
        var catalog = services.Resolve<IDataCatalog>().GetData<BuildingSO>();
        foreach (var spec in new[] { (Id: 1073, Count: 3), (Id: 1075, Count: 3),
            (Id: 1050, Count: 8), (Id: 1003, Count: 12), (Id: 1020, Count: 128),
            (Id: 1052, Count: 4), (Id: 1066, Count: 12),
            (Id: 1057, Count: 16), (Id: 1059, Count: 16) })
        {
            BuildingSO definition = catalog.Values.Single(value => value != null && value.id == spec.Id);
            for (int index = 0; index < spec.Count; index++)
            {
                var layout = services.Resolve<IRoomLayoutCache>().GetLayout(grid);
                Vector2Int? position = null;
                int? anchorX = spec.Id is 1050 or 1052 or 1057 or 1059 or 1020 ? 65 + index * 160 / (spec.Count - 1)
                    : spec.Id == 1066 ? index < production.Count ? production[index].centerPos.x
                        : 96 + (index - production.Count) * 128 / (spec.Count - production.Count - 1) : null;
                foreach (var room in layout.Rooms.Where(value => value.IsUsable && value.Cells.Any(cell => cell.x >= 65))
                    .OrderBy(value => anchorX.HasValue ? value.Cells.Min(cell => Mathf.Abs(cell.x - anchorX.Value)) : 0))
                {
                    foreach (var cell in room.Cells.OrderBy(value => anchorX.HasValue
                        ? Mathf.Abs(value.x - anchorX.Value) : value.x).ThenBy(value => value.x))
                    {
                        if (definition.GetGridPosList(cell).All(part => room.ContainsCell(part)
                            && grid.GetGridCell(part).CanBuildInArea(definition)
                            && !grid.GetGridCell(part).HasOccupantInLayer(definition.Placement.Layer)))
                        { position = cell; break; }
                    }
                    if (position.HasValue) break;
                }
                Require(position.HasValue, "No usable real room for " + definition.objectName);
                Require(controller.TryPlaceInitialBuildings(new[] {
                    new InitialBuildInfo { Building = definition, Position = position.Value }
                }, out string failure), failure);
                services.Resolve<IRoomLayoutCache>().Clear();
                BuildableObject building = services.Resolve<IBuildingWorldQuery>().Buildings.Single(value =>
                    value != null && value.BuildingData == definition && value.buildPoses.Contains(position.Value));
                RegisterFacility(building);
            }
        }
        foreach (var facility in dining)
        {
            var result = services.Resolve<IServiceSessionRuntime>().SetMode(facility, ServiceOperationMode.Direct);
            Require(result.Succeeded, result.Failure.ToString());
        }
    }

    private void RegisterFacility(BuildableObject building)
    {
        facilities.Add(building);
        int id = building.BuildingData.id;
        if (id is 1073 or 1075) production.Add(building);
        else if (building is Facility mealProvider && mealProvider.SupportsFacilityRole(FacilityRole.Meal)) dining.Add(mealProvider);
        else if (id is 1020 or 1022 or 1023) beds.Add((Facility)building);
        else if (id == 1057) toilets.Add((Facility)building);
        else if (id == 1059) washstands.Add((Facility)building);
        else if (id == 1050) warehouses.Add(building);
        else if (id == 1052) waterSources.Add(building);
        if (building.BuildingData.GetAbility<BuildingLightingAbility>() != null
            && building.BuildingData.GetAbility<BuildingFuelConsumerAbility>() != null) lights.Add(building);
        if (building is Facility provider && provider.SupportsFacilityRole(FacilityRole.Entertainment))
            entertainmentProviders.Add(provider);
    }

    private object CaptureThermalEnvironment()
    {
        var field = services.Resolve<IEnvironmentalFieldQuery>();
        var cells = new List<object>();
        float minimum = float.PositiveInfinity;
        float maximum = float.NegativeInfinity;
        int belowZero = 0;
        int belowFive = 0;
        for (int y = 0; y < grid.height; y++)
        for (int x = 0; x < grid.width; x++)
        {
            Vector2Int position = new(x, y);
            if (grid.GetGridCell(position).AreaType != GridCellAreaType.DungeonInterior) continue;
            Require(field.TryGetCell(position, out var cell), "Operational interior has no environmental field cell.");
            minimum = Mathf.Min(minimum, cell.TemperatureC);
            maximum = Mathf.Max(maximum, cell.TemperatureC);
            if (cell.TemperatureC < 0f) belowZero++;
            if (cell.TemperatureC < 5f) belowFive++;
            cells.Add(new { x, y, cell.TemperatureC });
        }
        var heaters = facilities.Where(value => value != null
            && value.BuildingData.GetAbility<BuildingThermalEmitterAbility>() != null).ToArray();
        return new {
            heaterCount = heaters.Length,
            fueledHeaters = heaters.Count(value => value.HasFacilityFuelSupply),
            refueledHeaters = refueledHeaters.Count,
            minimumTemperatureC = cells.Count > 0 ? (float?)minimum : null,
            maximumTemperatureC = cells.Count > 0 ? (float?)maximum : null,
            belowZero, belowFive, cells,
            scope = "Observed interior temperatures and actual fuel operations; no field, weather, or fuel-state override. Species safety is determined by the production exposure policy."
        };
    }

    private void PrepareProductionAndSupplies()
    {
        var research = services.Resolve<BlueprintResearchRuntime>();
        foreach (string project in new[] { "research:cuisine:milling", "research:forestry:sawmill" })
            Require(research.TryCompleteProjectImmediatelyForVerification(new ResearchProjectId(project), out var failure), failure.ToString());
        var owners = services.Resolve<ICharacterConsumablesInputOwnerRuntime>();
        Require(owners.TryReconcileLive(services.Resolve<ICharacterConsumablesInputOwnerDescriptorSource>()
            .BuildLiveInputOwnerDescriptors(), "operational-starting-town", out string ownerFailure), ownerFailure);
        var items = services.Resolve<IWorldItemStackRuntime>();
        void Spawn(string item, int quantity, Vector2Int position, WorldItemStackState state, string destination = "")
        { Require(items.SpawnItemAt(item, quantity, position, state, destination, out int admitted) && admitted == quantity,
            "Starting town item admission failed: " + item + " at " + position); }
        // Stock category includes cooking intermediates; seed the actual meal.
        Require(items.SpawnItemAtDropoff("food:preserved-ration", 900, "Operational starting food", out int food) && food == 900,
            "Starting ration admission failed.");
        if (singlePointWater)
            Require(items.SpawnStockAtDropoff(StockCategory.Water, 900, "Operational single-point water", out int water) && water == 900,
                "Starting single-point water admission failed.");
        else
        {
            initialWaterPositions.Add(new Vector2Int(16, 0));
            initialWaterPositions.AddRange(warehouses.Select(value => value.centerPos));
            foreach (var position in initialWaterPositions)
                Spawn("resource:clean-water", 100, position, WorldItemStackState.Loose);
        }
        Spawn("resource:twilight-grain", 1200, new Vector2Int(70, 0), WorldItemStackState.Loose);
        foreach (var warehouse in warehouses)
            Spawn("resource:log", 100, warehouse.centerPos, WorldItemStackState.Loose);
        var mealCapacity = services.Resolve<IFacilityBufferMassCapacityQuery>();
        long mealUnitGrams = services.Resolve<IPhysicalItemMassQuery>()
            .GetDefinitionUnitMass((ItemDefinitionId)"food:preserved-ration").Value;
        Require(mealUnitGrams > 0, "Starting meal unit mass is invalid.");
        var mealStockSetup = new List<object>();
        foreach (var facility in dining)
        {
            string destination = CharacterConsumablesRuntime.GetMealDestinationId(facility.RequirePersistentInstanceId(),
                new ConsumableItemDefinitionId("food:preserved-ration"));
            Require(mealCapacity.TryGetCapacity(destination, facility.centerPos, out var capacity)
                && capacity.Profile != null, "Starting meal input capacity is missing.");
            int buffered = (int)Math.Min(40L, capacity.Profile.MaxMassGrams / mealUnitGrams);
            Require(buffered > 0, "Starting meal input cannot admit one serving.");
            Spawn("food:preserved-ration", buffered, facility.centerPos, WorldItemStackState.FacilityBuffer, destination);
            if (buffered < 40)
                Spawn("food:preserved-ration", 40 - buffered, facility.centerPos, WorldItemStackState.Loose);
            mealStockSetup.Add(new { facility = facility.PersistentInstanceId.Value, facility.centerPos,
                startingUnits = 40, buffered, sharedLoose = 40 - buffered, mealUnitGrams, capacity.Profile.MaxMassGrams });
        }
        Write("operational-meal-stock-setup.json", new { capacityBounded = true,
            startingDropoffFoodItem = "food:preserved-ration", startingDropoffFoodQuantity = food,
            totalUnits = dining.Count * 40, facilities = mealStockSetup,
            scope = "Same authored ration quantity and starting cells. Seed only the actual input capacity; remaining food is shared physical loose stock. No over-capacity input injection, rule/capacity change, manual use or delivery completion." });
        var orders = services.Resolve<IProductionBillOrderCommand>();
        foreach (var facility in production)
        {
            string recipe = facility.BuildingData.id == 1073 ? "recipe:milling-flour" : "recipe:sawmill-lumber";
            var result = orders.AddBill(facility, recipe, ProductionOrderMode.RepeatCount, 100);
            Require(result.Succeeded, result.Failure.ToString());
        }
    }

    private void PreparePeople()
    {
        actors = services.Resolve<ICharacterAiWorldRegistry>().Characters.Where(value => value != null
            && !value.IsDead && value.TryGetAbility(out AbilityWork _)).OrderBy(value => value.Identity.PersistentId,
                StringComparer.Ordinal).ToArray();
        Require(actors.Length == ConfiguredResidentCount,
            $"Operational population differs from requested residents: {actors.Length}/{ConfiguredResidentCount}.");
        var places = (canonicalCity
            ? Enumerable.Range(0, grid.height).SelectMany(y => Enumerable.Range(0, grid.width).Select(x => new Vector2Int(x, y)))
                .Where(cell => grid.GetGridCell(cell).AreaType == GridCellAreaType.DungeonInterior)
            : Enumerable.Range(2, 235).Select(x => new Vector2Int(x, 0)))
            .Where(cell => grid.IsWalkable(cell)).ToArray();
        Require(places.Length > 100, "Operational town has too few actual walkable cells.");
        var craftStarts = canonicalCity ? production.SelectMany(building => places.OrderBy(cell =>
            Mathf.Abs(cell.x - building.centerPos.x) + Mathf.Abs(cell.y - building.centerPos.y) * 4).Take(2)).ToArray()
            : places.Where(cell => cell.x >= 64 && cell.x <= 96).ToArray();
        Require(craftStarts.Length >= 12, "Craft district has too few real starting cells.");
        Require(!shuffleInitialNeedAssignments || staggerInitialNeeds,
            "Shuffled initial need assignments require the stratified initial-needs input.");
        int[][] needAssignmentRanks = null;
        if (shuffleInitialNeedAssignments)
        {
            var assignmentRandom = new System.Random(InitialNeedAssignmentSeed);
            needAssignmentRanks = new int[InitialNeedConditions.Length][];
            for (int needIndex = 0; needIndex < needAssignmentRanks.Length; needIndex++)
            {
                int[] ranks = Enumerable.Range(0, actors.Length).ToArray();
                for (int rankIndex = ranks.Length - 1; rankIndex > 0; rankIndex--)
                {
                    int swapIndex = assignmentRandom.Next(rankIndex + 1);
                    int previousRank = ranks[rankIndex];
                    ranks[rankIndex] = ranks[swapIndex];
                    ranks[swapIndex] = previousRank;
                }
                needAssignmentRanks[needIndex] = ranks;
            }
        }
        for (int index = 0; index < actors.Length; index++)
        {
            var actor = actors[index]; actor.SetAiPaused(true);
            int startIndex = ((index % 12) * places.Length / 12 + index / 12) % places.Length;
            var start = index < 12 ? craftStarts[index * craftStarts.Length / 12]
                : index < 14 ? places.OrderBy(cell => Mathf.Abs(cell.x - waterSources[(index - 12) * (waterSources.Count - 1)].centerPos.x)).First()
                : index < 22 ? craftStarts[(index - 14) * craftStarts.Length / 8] : places[startIndex];
            actor.transform.position = grid.GetWorldPos(start);
            var work = actor.GetComponent<AbilityWork>();
            work.SetDutyState(index < 60 ? AbilityWork.DutyState.OnDuty : AbilityWork.DutyState.OffDuty);
            if (index < 22)
                foreach (var definition in WorkTypeCatalog.All)
                    work.SetWorkPriority(definition.WorkTypeId, WorkPriorityLevel.Off);
            if (index < 12 || index >= 22)
                work.SetWorkPriority(BuiltInWorkTypeIds.Craft, index < 12 ? WorkPriorityLevel.Priority1 : WorkPriorityLevel.Priority2);
            if (index is >= 12 and < 14)
                work.SetWorkPriority(BuiltInWorkTypeIds.DrawWater, WorkPriorityLevel.Priority1);
            else
                work.SetWorkPriority(BuiltInWorkTypeIds.DrawWater, WorkPriorityLevel.Off);
            if (index >= 22)
                work.SetWorkPriority(BuiltInWorkTypeIds.Haul, WorkPriorityLevel.Priority1);
            if (index is >= 14 and < 22)
                work.SetWorkPriority(BuiltInWorkTypeIds.Refuel, WorkPriorityLevel.Priority1);
            if (staggerInitialNeeds)
            {
                CharacterCondition[] conditions = InitialNeedConditions;
                var balance = services.Resolve<ICharacterNeedBalanceRuntime>();
                for (int needIndex = 0; needIndex < conditions.Length; needIndex++)
                {
                    CharacterCondition condition = conditions[needIndex];
                    int rank = needAssignmentRanks != null ? needAssignmentRanks[needIndex][index]
                        : (index + needIndex * actors.Length / conditions.Length) % actors.Length;
                    float phase = rank / (float)Math.Max(1, actors.Length - 1);
                    float initialValue = Mathf.Lerp(balance.GetResponse(condition).routineStart, 100f, phase);
                    actor.ChangesStat(condition, initialValue - actor.stats[condition]);
                }
            }
            else
            {
                actor.ChangesStat(CharacterCondition.HUNGER, 80f - actor.stats[CharacterCondition.HUNGER]);
                actor.ChangesStat(CharacterCondition.SLEEP, 85f - actor.stats[CharacterCondition.SLEEP]);
            }
            if (index < 4)
            {
                var detailed = actor.Stats.EvaluatePerformance(CharacterPerformanceFormulaIds.NegativeMoodDuration);
                var numeric = CharacterPerformanceValueQueries.Evaluate(
                    services.Resolve<ICharacterPerformanceQuery>(), actor, CharacterPerformanceFormulaIds.NegativeMoodDuration);
                Require(detailed.IsApplicable == numeric.IsApplicable
                    && (detailed.IsApplicable ? Mathf.Approximately(detailed.Value, numeric.Value)
                        : detailed.Failure?.Code == numeric.Failure?.Code),
                    "Negative mood scalar changed actual actor value/failure.");
            }
            actor.SetAiPaused(false); actor.Brain?.RequestImmediateReplan(clearFailures: true);
        }
    }

    private void RequestOpeningWetSupply()
    {
        var requests = new List<object>();
        foreach (var fixture in toilets.Concat(washstands))
        {
            bool readyBefore = fixture.CanStartWaterDependentUse(out _);
            bool accepted = fixture.TryRequestWaterDependentUseSupply(default, out DomainFailure failure);
            requests.Add(new { facility = fixture.RequirePersistentInstanceId().Value,
                definition = fixture.BuildingData.id, fixture.centerPos, readyBefore, accepted,
                failure = failure.Code.ToString() });
            Require(accepted, "Opening fixture supply failed: " + fixture.PersistentInstanceId + ": " + failure);
        }
        Write("operational-wet-commissioning.json", new { requests,
            scope = "Optional pre-opening public supply requests only. Same finite water stock; no buffer, reserve, action, movement, use or completion is injected. Actual AI transport and later operating checks remain required. Original demand-on-visit input is retained separately." });
    }

    private void PrepareOperatingCapital()
    {
        const int budgetDays = 60;
        int payrollBudget = services.Resolve<IEmploymentContractRuntime>().ForecastCost(budgetDays);
        Require(payrollBudget > 0, "Operational staff payroll forecast is missing.");
        var money = services.Resolve<IGameMoneyAccount>();
        int openingBalance = money.Balance;
        int added = Math.Max(0, payrollBudget - openingBalance);
        if (added > 0) money.Add(added, new EconomyTransactionContext(EconomyTransactionKind.DebugAdjustment,
            "qa:operational:opening-payroll", string.Empty, "Controlled starting town payroll capital"));
        Write("operational-payroll-setup.json", new { budgetDays, payrollBudget, openingBalance,
            added, fundedBalance = money.Balance,
            scope = "Finite initial capital through the money owner; normal daily wage transactions remain enabled. Self-sustaining revenue is not established by this fixture." });
    }

    private void CaptureSanitationState(string phase, IReadOnlyList<WorldItemStackSnapshot> stacks)
    {
        var roomPolicy = services.Resolve<IRoomFacilityPolicy>();
        var wetUse = services.Resolve<IWaterFixtureUseQuery>();
        var byId = serviceTrace ? actors.Where(actor => actor != null)
            .ToDictionary(actor => actor.Identity.PersistentId, StringComparer.Ordinal) : null;
        var fixtures = toilets.Concat(washstands).Select(fixture => {
            CharacterCondition condition = fixture.BuildingData.id == 1057
                ? CharacterCondition.EXCRETION : CharacterCondition.HYGIENE;
            FacilityRole role = condition == CharacterCondition.HYGIENE ? FacilityRole.Hygiene : FacilityRole.Toilet;
            CharacterActor consumer = actors.Where(actor => actor != null && !actor.IsDead)
                .OrderBy(actor => actor.stats[condition]).FirstOrDefault();
            bool roomAllowed = roomPolicy.IsFacilityRoleAvailable(fixture, role, out string roomReason);
            bool canVisit = fixture.CanVisit(consumer, out string visitReason);
            bool canQueue = fixture.CanQueueVisit(consumer, out string queueReason);
            bool wetReady = wetUse.CanBeginWetUse(fixture, out DomainFailure wetFailure);
            var waterDefinition = fixture.BuildingData.GetAbility<BuildingWaterFixtureAbility>();
            bool canStartUse = fixture.CanStartWaterDependentUse(out DomainFailure useFailure);
            List<object> reservations = null;
            string manualDestination = null;
            if (serviceTrace)
            {
                reservations = new List<object>();
                foreach (var id in fixture.CaptureVisitReservationIdsForDiagnostics())
                {
                    if (!byId.TryGetValue(id.Value, out var visitor) || visitor == null)
                    { reservations.Add(new { characterId = id.Value, exists = false }); continue; }
                    var shopping = visitor.GetComponent<AbilityShopping>();
                    var move = visitor.GetComponent<AbilityMove>();
                    var target = shopping?.CurrentVisitTargetForDiagnostics;
                    var brain = visitor.Brain;
                    reservations.Add(new { characterId = id.Value, exists = true,
                        lifecycle = visitor.CurrentLifecycleState.ToString(), position = visitor.GetNowXY(),
                        need = visitor.stats[condition], action = brain?.bestAction?.actionset?.GetType().Name,
                        runningAction = brain?.HasRunningAction, scoringPending = brain?.IsActionScoringPending,
                        pending = brain?.CandidatePendingDetailForDiagnostics,
                        externalIntent = brain?.IsExternallyDrivenActionActive,
                        externalOwner = brain?.ExternalIntentOwnerId, externalKind = brain?.ExternalIntentKind.ToString(),
                        actionEpoch = brain?.RuntimeActionEpoch,
                        visitTarget = target != null ? target.RequirePersistentInstanceId().Value : null,
                        visitMatches = target == fixture, visitActive = shopping?.HasActiveShoppingRoutineForDiagnostics,
                        movementActive = move?.HasActiveMovementRoutineForDiagnostics,
                        movementOwner = move?.ActiveMovementOperationOwnerForDiagnostics,
                        movementFailure = move?.LastGridMoveFailureReason.ToString() });
                }
                manualDestination = "plumbing:manual-water:" + IndustrialInfrastructureIdentity.GetNodeId(fixture);
            }
            return new { facilityId = fixture.RequirePersistentInstanceId().Value, definitionId = fixture.BuildingData.id,
                fixture.centerPos, role = role.ToString(), roomAllowed, roomReason,
                canVisit, visitReason, canQueue, queueReason, wetReady,
                wetFailure = wetFailure.Code.ToString(),
                hasWaterRequirement = waterDefinition != null && !waterDefinition.allowsDryFallback,
                allowsDryFallback = waterDefinition?.allowsDryFallback ?? false,
                canStartUse, useFailure = useFailure.Code.ToString(),
                consumer = consumer?.Identity.PersistentId,
                need = consumer != null ? (float?)consumer.stats[condition] : null,
                fixture.CurrentUserCount, fixture.ActiveVisitReservationCount,
                fixture.WaitingVisitReservationCount, fixture.EffectiveCapacity,
                reservations, manualDestination,
                routedWater = serviceTrace ? stacks.Where(value => value.ItemId == "resource:clean-water"
                    && value.DestinationId == manualDestination).Select(value => new { value.StackId,
                        value.DestinationId, state = value.State.ToString(), value.Quantity, value.AvailableQuantity,
                        value.ReservedQuantity, value.Position, value.ReservedByPersistentId, value.Forbidden }).ToArray() : null,
                localWater = stacks.Where(value => value.ItemId == "resource:clean-water"
                        && value.Position == fixture.centerPos).Select(value => new {
                    value.DestinationId, state = value.State.ToString(), value.Quantity,
                    value.AvailableQuantity, value.ReservedQuantity }).ToArray()
            };
        }).ToArray();
        var workers = serviceTrace ? actors.Where(actor => actor != null && !actor.IsDead)
            .Select(actor => new { actor, work = actor.GetComponent<AbilityWork>() })
            .Where(row => row.work != null).ToArray() : null;
        var workCoverage = serviceTrace ? WorkTypeCatalog.All.Select(definition => new {
            workType = definition.WorkTypeId.Value,
            onDuty = workers.Where(row => row.work.CurrentDutyState == AbilityWork.DutyState.OnDuty
                && row.work.WorkPriorities.GetPriority(definition.WorkTypeId) != WorkPriorityLevel.Off)
                .Select(row => row.actor.Identity.PersistentId).ToArray(),
            enabledOffDuty = workers.Count(row => row.work.CurrentDutyState != AbilityWork.DutyState.OnDuty
                && row.work.WorkPriorities.GetPriority(definition.WorkTypeId) != WorkPriorityLevel.Off)
        }).ToArray() : null;
        var buildings = serviceTrace ? services.Resolve<IBuildingWorldQuery>().Buildings
            .Where(building => building != null && !building.isDestroy).ToArray() : null;
        var roleCoverage = serviceTrace ? Enum.GetValues(typeof(FacilityRole)).Cast<FacilityRole>()
            .Select(role => new { role = role.ToString(), declared = buildings.Count(building => building.SupportsFacilityRole(role)) })
            .ToArray() : null;
        Write(phase + "-sanitation.json", new { fixtures, workCoverage, roleCoverage,
            scope = "Normal live availability queries outside timed frames; visit queries may retire expired reservations. No service or delivery command is issued by this diagnostic." });
        if (serviceTrace) CaptureSupplyFlowState(phase, stacks);
    }

    private void CaptureSupplyFlowState(string phase, IReadOnlyList<WorldItemStackSnapshot> stacks)
    {
        const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        var deprivation = services.Resolve<ICharacterDeprivationQuery>();
        var planner = deprivation.GetType().GetField("safeDrinkPlanner", flags).GetValue(deprivation);
        var owners = (Dictionary<Vector2Int, string>)planner.GetType().GetField("approachOwners", flags).GetValue(planner);
        var itemLeases = (Dictionary<string, WorldItemReservedStackQuantity>)planner.GetType()
            .GetField("itemReservationByActor", flags).GetValue(planner);
        var byId = actors.Where(actor => actor != null).ToDictionary(actor => actor.Identity.PersistentId, StringComparer.Ordinal);
        var approaches = owners.Select(pair => {
            byId.TryGetValue(pair.Value, out var actor);
            var brain = actor != null ? actor.Brain : null;
            bool hasItemLease = itemLeases.TryGetValue(pair.Value, out var lease);
            Vector2Int? position = actor != null ? actor.GetNowXY() : null;
            return new { actorId = pair.Value, approach = pair.Key, foundInCohort = actor != null,
                lifecycle = actor != null ? actor.CurrentLifecycleState.ToString() : null, position,
                manhattanToApproach = position.HasValue ? Mathf.Abs(position.Value.x - pair.Key.x)
                    + Mathf.Abs(position.Value.y - pair.Key.y) : (int?)null,
                safeDrinkRunnerActive = actor != null && deprivation.IsRoutineDrinkActionActive(actor),
                externalIntent = brain?.IsExternallyDrivenActionActive, externalOwner = brain?.ExternalIntentOwnerId,
                externalKind = brain?.ExternalIntentKind.ToString(), actionEpoch = brain?.RuntimeActionEpoch,
                action = brain?.bestAction?.actionset?.GetType().Name, phase = brain?.CurrentRuntimePhase.ToString(),
                hasItemLease, itemLease = hasItemLease ? (object)lease : null };
        }).ToArray();
        var consumers = new[] {
            actors.Take(60).Where(a => a != null && a.CanRunAi).OrderBy(a => a.stats[CharacterCondition.HUNGER]).FirstOrDefault(),
            actors.Skip(60).Where(a => a != null && a.CanRunAi).OrderBy(a => a.stats[CharacterCondition.HUNGER]).FirstOrDefault()
        }.Concat(actors.Skip(14).Take(8)).Concat(actors.Skip(22).Take(8))
            .Where(a => a != null && a.CanRunAi).Distinct().ToArray();
        var meals = dining.Select(facility => {
            string destination = CharacterConsumablesRuntime.GetMealDestinationId(facility.RequirePersistentInstanceId(),
                new ConsumableItemDefinitionId("food:preserved-ration"));
            var admission = consumers.Select(actor => {
                bool canQueue = facility.CanQueueVisit(actor, out string reason);
                bool arrivedMealAvailable = facility.HasMealAvailableFor(actor, out var failure, includeDeliveryPending: false);
                return new { actorId = actor.Identity.PersistentId, hunger = actor.stats[CharacterCondition.HUNGER],
                    canQueue, reason, arrivedMealAvailable, foodFailure = failure.Code.ToString(), failure.Parameters };
            }).ToArray();
            return new { facilityId = facility.PersistentInstanceId.Value, facility.centerPos, facility.IsDamaged,
                destination, facility.CurrentUserCount, facility.ActiveVisitReservationCount,
                visitReservationIds = facility.CaptureVisitReservationIdsForDiagnostics(), admission };
        }).ToArray();
        var food = stacks.Where(s => s.ItemId == "food:preserved-ration").Select(s => new {
            s.StackId, s.Quantity, s.AvailableQuantity, s.ReservedQuantity, state = s.State.ToString(),
            s.Position, s.DestinationId, s.ReservedByPersistentId, s.Forbidden, s.Contamination }).ToArray();
        Write(phase + "-supply-flow.json", new { phase, gameTime = services.Resolve<IGameClock>().Time,
            approaches, meals, food,
            scope = "Existing approach/item ownership maps and cohort at phase endpoints; Manhattan distance is not path distance or lease age. Arrived-only meal policy and visit queries outside capture; visit queries may prune expired reservations. No explicit planning, delivery, consumption or release command." });
    }

    private void PrepareDemandWave(int wave, int scale, string phaseId)
    {
        var sanitationDemands = new List<object>();
        for (int index = 60; index < actors.Length; index++)
        {
            var actor = actors[index];
            bool hungry = ((index + wave) & 1) == 0;
            actor.GetComponent<AbilityWork>().SetDutyState(AbilityWork.DutyState.OffDuty);
            if (naturalNeedInputs)
            {
                actor.Brain?.RequestImmediateReplan(clearFailures: true);
                continue;
            }
            float hunger = hungry ? 35f + index % 10 : 80f;
            float sleep = hungry ? 85f : 25f + index % 10;
            actor.ChangesStat(CharacterCondition.HUNGER, hunger - actor.stats[CharacterCondition.HUNGER]);
            actor.ChangesStat(CharacterCondition.SLEEP, sleep - actor.stats[CharacterCondition.SLEEP]);
            int care = (index + wave) % 4;
            if (care is 0 or 1)
            {
                CharacterCondition condition = care == 0
                    ? CharacterCondition.HYGIENE : CharacterCondition.EXCRETION;
                var response = actor.Stats.GetNeedResponse(condition);
                float before = actor.stats[condition];
                float target = Mathf.Max(0f, response.routineStart - 5f);
                actor.ChangesStat(condition, target - before);
                sanitationDemands.Add(new { actor.Identity.PersistentId,
                    condition = condition.ToString(), before, after = actor.stats[condition],
                    response.routineStart, response.emergencyStart });
            }
            actor.Brain?.RequestImmediateReplan(clearFailures: true);
        }
        Write(phaseId + "-demand-wave.json", new { wave, artificialNeedWave = !naturalNeedInputs, sanitationDemands,
            scope = naturalNeedInputs ? "No additional needs injected. Duty/replan commands, natural decay and all service/social rules remain active; comparison only."
                : "Controlled real need changes before timed capture. Existing hunger/sleep waves retained; normal AI chooses and executes services." });
    }

    private object CaptureNeedTraceState(CharacterActor actor)
    {
        var brain = actor.Brain;
        var visit = actor.GetComponent<AbilityShopping>();
        return new { gameTime = deprivationTraceClock.Time, scale = Time.timeScale,
            position = actor.GetNowXY(), hunger = actor.stats[CharacterCondition.HUNGER],
            thirst = actor.stats[CharacterCondition.THIRST], sleep = actor.stats[CharacterCondition.SLEEP],
            hygiene = actor.stats[CharacterCondition.HYGIENE], excretion = actor.stats[CharacterCondition.EXCRETION],
            fun = actor.stats[CharacterCondition.FUN],
            action = brain?.bestAction?.actionset?.GetType().Name,
            destination = brain?.bestAction?.destination?.PersistentInstanceId.Value,
            pending = brain?.CandidatePendingDetailForDiagnostics, phase = brain?.CurrentRuntimePhase.ToString(),
            externalOwner = brain?.ExternalIntentOwnerId, externalKind = brain?.ExternalIntentKind.ToString(),
            visitActive = visit?.HasActiveShoppingRoutineForDiagnostics,
            visitTarget = visit?.CurrentVisitTargetForDiagnostics?.PersistentInstanceId.Value };
    }

    private void CaptureLowHygieneStates()
    {
        if (!captureVitals || deprivationTraceClock.Time < nextLowHygieneSample) return;
        nextLowHygieneSample = deprivationTraceClock.Time + 5f;
        foreach (var actor in actors)
        {
            if (actor == null || actor.IsDead || actor.stats[CharacterCondition.HYGIENE] > 40f) continue;
            string id = actor.Identity.PersistentId;
            if (!recentLowHygieneStates.TryGetValue(id, out var recent))
                recentLowHygieneStates.Add(id, recent = new Queue<object>(8));
            if (recent.Count == 8) recent.Dequeue();
            recent.Enqueue(CaptureNeedTraceState(actor));
        }
    }

    private void Sample()
    {
        CaptureLowHygieneStates();
        using var observation = ObserveMarker.Auto();
        samples++;
        foreach (var actor in actors)
        {
            if (actor == null || actor.IsDead) continue;
            string id = actor.Identity.PersistentId; Vector2Int current = actor.GetNowXY();
            if (lastPositions.TryGetValue(id, out var previous) && previous != current) moved.Add(id);
            lastPositions[id] = current;
            string action = actor.Brain?.bestAction?.actionset?.GetType().Name ?? "none";
            actions[action] = actions.TryGetValue(action, out int count) ? count + 1 : 1;
        }
        productionWorkerSamples += production.OfType<Facility>().Count(facility => facility.HasAllocatedWorker);
        foreach (var source in facilities.Where(value => value.BuildingData.GetAbility<BuildingWaterSourceAbility>() != null))
            if (services.Resolve<IWorldItemStackRuntime>().GetStacksAt(source.centerPos).Any(stack =>
                stack.StockCategory == StockCategory.Water && stack.State == WorldItemStackState.Loose && stack.Quantity > 0))
                physicalWaterSourcesObserved.Add(source.RequirePersistentInstanceId().Value);
    }

    private void ObserveSurvivalWork(SurvivalFacilityWorkResultEvent observed)
    {
        if (observed.Quantity <= 0 || observed.Worker == null) return;
        if (captureWaterWorkers && waterWorkerIds.Contains(observed.Worker.BuildingCharacterId.Value))
            waterWorkerEvents.Add(new { eventType = "SupplyWorkCompleted", actor = observed.Worker.BuildingCharacterId.Value,
                kind = observed.Kind.ToString(), observed.Quantity, gameTime = waterWorkerClock.Time,
                realTime = Time.realtimeSinceStartupAsDouble, scale = Time.timeScale });
        if (observed.Kind == SurvivalFacilityWorkResultKind.WaterDrawing && facilities.Contains(observed.Facility))
        { waterDrawingCycles++; waterProduced += observed.Quantity; }
        else if (observed.Kind == SurvivalFacilityWorkResultKind.Refueling && lights.Contains(observed.Facility))
        { refuelOperations++; refueledFacilities.Add(observed.Facility.RequirePersistentInstanceId().Value); }
        if (observed.Kind == SurvivalFacilityWorkResultKind.Refueling && facilities.Contains(observed.Facility)
            && observed.Facility.BuildingData.GetAbility<BuildingThermalEmitterAbility>() != null)
            refueledHeaters.Add(observed.Facility.RequirePersistentInstanceId().Value);
    }

    private Activity ReadActivity()
    {
        var bills = production.SelectMany(value => services.Resolve<IProductionBillQuery>().GetBills(value)).ToArray();
        return new Activity {
            Meals = dining.Sum(value => value.FacilityState.completedUses),
            Rests = beds.Sum(value => value.FacilityState.completedUses),
            ActiveRestUses = beds.Sum(value => value.FacilityState.activeUses.Count),
            ToiletUses = toilets.Sum(value => value.FacilityState.completedUses),
            HygieneUses = washstands.Sum(value => value.FacilityState.completedUses),
            EntertainmentProviderUses = entertainmentProviders.Sum(value => value.FacilityState.completedUses),
            RemainingCycles = bills.Sum(value => value.RemainingCycles),
            ProductionWork = bills.Sum(value => value.CompletedWork),
            WaterDrawingCycles = waterDrawingCycles, WaterProduced = waterProduced,
            RefuelOperations = refuelOperations, ActiveFuelLights = lights.Count(value => value.HasFacilityFuelSupply)
        };
    }

    private sealed class Activity
    {
        public int Meals; public int Rests; public int ActiveRestUses; public int RemainingCycles; public float ProductionWork;
        public int ToiletUses; public int HygieneUses; public int EntertainmentProviderUses;
        public int WaterDrawingCycles; public int WaterProduced; public int RefuelOperations; public int ActiveFuelLights;
    }

#if UNITY_EDITOR
    private void VerifyInitialCultureScalar(string phase)
    {
        var query = services.Resolve<ICharacterNarrativeQuery>();
        ICharacterNarrativeQuery snapshotOnly = new SnapshotCultureQuery(query);
        var builder = services.Resolve<NarrativeRequestContextBuilder>();
        var resolveCulture = (Func<CharacterActor, string>)typeof(NarrativeRequestContextBuilder)
            .GetMethod("ResolveCultureOrSpecies", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
            .CreateDelegate(typeof(Func<CharacterActor, string>), builder);
        Require(resolveCulture(null) == string.Empty, "Null request actor culture changed.");
        int found = 0, initialized = 0;
        foreach (var actor in actors)
        {
            CharacterId id = CharacterPersistentIdentity.Require(actor);
            bool exists = query.TryGet(id, out CharacterNarrativeSnapshot snapshot);
            bool expected = exists && snapshot.BackgroundInitialized;
            bool actual = query.TryGetInitializedCultureId(id, out SpeciesCultureId culture);
            bool compatible = snapshotOnly.TryGetInitializedCultureId(id, out SpeciesCultureId legacyCulture);
            Require(actual == expected && compatible == expected
                && (!expected || culture.Equals(snapshot.CultureId) && legacyCulture.Equals(snapshot.CultureId)),
                "Initial culture scalar/legacy query changed initialized membership or culture.");
            bool cultureFound = query.TryGetCultureId(id, out SpeciesCultureId requestCulture);
            bool legacyFound = snapshotOnly.TryGetCultureId(id, out SpeciesCultureId legacyRequestCulture);
            string expectedRequestCulture = exists && snapshot.CultureId.IsValid
                ? snapshot.CultureId.Value : actor.SpeciesTag ?? string.Empty;
            Require(cultureFound == exists && legacyFound == exists
                && (!exists || requestCulture.Equals(snapshot.CultureId) && legacyRequestCulture.Equals(snapshot.CultureId))
                && resolveCulture(actor) == expectedRequestCulture,
                "Request culture scalar/builder/legacy query changed culture or species selection.");
            if (exists) found++;
            if (expected) initialized++;
        }
        CharacterId missing = new("character:qa:missing-initial-culture");
        Require(!query.TryGetInitializedCultureId(missing, out _)
            && !snapshotOnly.TryGetInitializedCultureId(missing, out _), "Missing initial culture was substituted.");
        Require(!query.TryGetCultureId(missing, out _) && !snapshotOnly.TryGetCultureId(missing, out _),
            "Missing request culture was substituted.");
        Write(phase + "-initial-culture-scalar.json", new { passed = true, population = actors.Length,
            found, initialized, snapshotOnlyCompatibility = true, missingRejected = true,
            requestBuilderCultureMatches = true, nullRequestActorMatches = true });
        Debug.Log($"INITIAL_CULTURE_SCALAR_PASS; phase={phase}; found={found}; initialized={initialized}; snapshotCompatibility=true");
        Debug.Log($"REQUEST_CULTURE_SCALAR_PASS; phase={phase}; population={actors.Length}; nullAndMissing=true; snapshotCompatibility=true");
    }

    private void VerifyPhysicsCallbackPolicy(string phase)
    {
        int suppressed = 0;
        foreach (var actor in actors)
        {
            var collider = actor.GetComponent<Collider2D>();
            Require(collider != null && collider.enabled && collider.isTrigger,
                "Actual actor root trigger was removed or disabled.");
            Require(collider.contactCaptureLayers.value == -1, "Actual actor contact capture changed.");
            if (collider.callbackLayers.value == 0) suppressed++;
        }
        Require(suppressed == actors.Length,
            "Current callback-free character graphs retained unexpected callback consumers: " + suppressed
                + "; first=" + actors.FirstOrDefault()?.BehaviorTree?.ExecutionStatus
                + "; root=" + actors.FirstOrDefault()?.BehaviorTree?.GetBehaviorSource()?.RootTask?.GetType().FullName
                + "; direct=" + actors.FirstOrDefault()?.Brain?.HasResumableDecisionPipeline);
        Write(phase + "-physics-callback-policy.json", new {
            passed = true, population = actors.Length, suppressed, contactsRetained = true });
        Debug.Log($"CHARACTER_PHYSICS_CALLBACK_ACTUAL_PASS; phase={phase}; actors={actors.Length}; suppressed={suppressed}; contactsRetained=true");
    }

    private sealed class SnapshotCultureQuery : ICharacterNarrativeQuery
    {
        private readonly ICharacterNarrativeQuery inner;
        internal SnapshotCultureQuery(ICharacterNarrativeQuery inner) => this.inner = inner;
        public int Version => inner.Version;
        public IReadOnlyCollection<CharacterNarrativeSnapshot> All => inner.All;
        public bool TryGet(CharacterId id, out CharacterNarrativeSnapshot value) => inner.TryGet(id, out value);
        public bool TryGetExpressedHeritableTraitIds(CharacterId id, out IReadOnlyList<string> values) =>
            inner.TryGetExpressedHeritableTraitIds(id, out values);
        public bool CanPerformPractice(CharacterId id, string practice, int day, out int nextDay) =>
            inner.CanPerformPractice(id, practice, day, out nextDay);
        public bool TryPreviewAmbitionProgress(CharacterId id, int amount, out AmbitionProgressPreview preview) =>
            inner.TryPreviewAmbitionProgress(id, amount, out preview);
    }

    private IEnumerator CaptureFinalWaterHaulCandidates()
    {
        var itemRuntime = services.Resolve<IWorldItemStackRuntime>();
        var planning = (WorldItemHaulPlanningService)services.Resolve<IWorldItemHaulPlanningService>();
        var water = itemRuntime.GetAllStacks().Where(s => s.ItemId == "resource:clean-water"
            && s.State == WorldItemStackState.Loose && s.AvailableQuantity > 0
            && s.DestinationId?.StartsWith("plumbing:manual-water:", StringComparison.Ordinal) == true).Take(4).ToArray();
        var candidates = actors.Where(a => a != null && a.GetComponent<AbilityHaul>() is AbilityHaul haul
                && haul.RuntimeHaulStartCount > 0 && !haul.IsHauling && !haul.HasBoundDeliveryIntent
                && !a.Brain.IsExternallyDrivenActionActive
                && a.GetComponent<AbilityWork>().WorkPriorities.GetPriority(BuiltInWorkTypeIds.Haul) != WorkPriorityLevel.Off)
            .Take(4).ToArray();
        var paused = actors.Where(a => a != null).Select(a => (Actor: a, Paused: a.IsAiPaused())).ToArray();
        services.Resolve<IGameSpeedController>().SetPaused(true);
        foreach (var entry in paused) entry.Actor.SetAiPaused(true);
        try
        {
        var broker = services.Resolve<IGridPathSearchBroker>();
        bool SearchReady(CharacterActor actor) => broker.TryGetSearch(grid, actor.GetNowXY(), out _,
            GridPathSearchPriority.Normal, GridTraversalContext.ForCharacter(CharacterPersistentIdentity.Require(actor)));
        int preparationFrames = 0;
        while (preparationFrames < 128 && candidates.Count(actor => SearchReady(actor)) != candidates.Length)
        {
            preparationFrames++;
            yield return null;
        }
        var previews = candidates.Select(actor => {
                bool hasPlan = planning.TryPreviewBestPlan(actor, out var plan, out string failure);
                return new { actor = actor.Identity.PersistentId, position = actor.GetNowXY(), searchPublished = SearchReady(actor), hasPlan, failure,
                    pickupLegs = plan?.PickupLegs.Select(leg => new { leg.Reservation.StackId, leg.Reservation.ItemId,
                        leg.Reservation.Quantity, leg.ItemPosition, leg.PickupStandPosition, leg.DeliveryPosition,
                        destinationKind = leg.DestinationKind.ToString(), leg.DestinationId }).ToArray(),
                    waterCandidates = water.Select(stack => {
                        bool eligible = planning.TryExplainCandidateForEditorTest(actor, stack.StackId, out string reason);
                        return new { stack.StackId, stack.DestinationId, stack.Position, eligible, reason };
                    }).ToArray() };
            }).ToArray();
        Write("final-water-haul-candidates.json", new { gameTime = services.Resolve<IGameClock>().Time,
            preparationFrames, previews,
            scope = "All activity/verdict records are already fixed. Simulation/actors paused while existing normal-priority broker publishes actual frozen-origin searches. Explicit planning previews create no quantity reservation or haul command; path deferral remains unknown. These are hypothetical fresh jobs, not previously selected plans." });
        }
        finally
        {
            foreach (var entry in paused) if (entry.Actor != null) entry.Actor.SetAiPaused(entry.Paused);
        }
    }

    internal static IEnumerator TraceRestoredFuelCommissioning(IObjectResolver services, string output,
        Func<string, double, IEnumerator> capture, int scale = 1, bool offscreenForVerification = false)
    {
        Require(Application.isBatchMode && DungeonPersistencePaths.IsIsolatedVerification
            && Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_OPERATIONAL_FUNCTION_ONLY") == "1",
            "Restored fuel tracing requires isolated batch and function-only capture.");
        Require(scale is 1 or 3 or 4, "Restored fuel trace speed must be 1, 3 or 4.");
        var scenario = new OperationalPopulationPerformanceScenario(services, output, null);
        scenario.actors = services.Resolve<ICharacterAiWorldRegistry>().Characters
            .Where(actor => actor != null && !actor.IsDead && actor.TryGetAbility(out AbilityWork _))
            .OrderBy(actor => actor.Identity.PersistentId, StringComparer.Ordinal).ToArray();
        foreach (var building in services.Resolve<IBuildingWorldQuery>().Buildings)
            if (building != null) scenario.RegisterFacility(building);
        Require(scenario.actors.Length == ConfiguredResidentCount && scenario.lights.Count > 0,
            "Restored fuel tracing requires the configured resident cohort and fuel consumers.");
        var speed = services.Resolve<IGameSpeedController>();
        var clock = services.Resolve<IGameClock>();
        using var workObservation = services.Resolve<IGameEventBus>()
            .Subscribe<SurvivalFacilityWorkResultEvent>(scenario.ObserveSurvivalWork);
        using var trace = new FuelTrace(services, scenario.lights, scenario.actors.Take(26));
        bool observeProduction = Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_OPERATIONAL_PRODUCTION_TRACE") == "1";
        using var productionTrace = observeProduction
            ? new OperationalProductionFlowTrace(services, scenario.production, scenario.actors) : null;
        var productionQuery = services.Resolve<IProductionBillQuery>();
        var productionBefore = scenario.production.SelectMany(f => productionQuery.GetBills(f)).ToArray();
        int initiallyPowered = scenario.lights.Count(light => light.HasFacilityFuelSupply);
        scenario.Write("restored-fuel-start.json", new {
            population = scenario.actors.Length, requestedScale = scale, initiallyPowered, gameTime = clock.Time,
            lights = scenario.lights.Select(light => new {
                id = light.RequirePersistentInstanceId().Value, light.centerPos }).ToArray(),
            scope = "Existing saved world; no population, facility, need, supply or priority preparation."
        });
        bool passed = false;
        IEnumerator frames = null;
        Camera testCamera = offscreenForVerification ? services.Resolve<IMainCameraProvider>().Camera : null;
        Vector3 cameraBefore = testCamera != null ? testCamera.transform.position : Vector3.zero;
        try
        {
            if (testCamera != null)
            {
                testCamera.transform.position += new Vector3(0f, 10000f, 0f);
                Require(scenario.actors.All(actor => {
                    Vector3 viewport = testCamera.WorldToViewportPoint(actor.transform.position);
                    return viewport.x < -0.15f || viewport.x > 1.15f || viewport.y < -0.15f || viewport.y > 1.15f;
                }), "Offscreen work verification requires all residents outside the view.");
            }
            speed.SetSpeed(scale);
            speed.SetPaused(false);
            for (int warmup = 0; warmup < 180; warmup++)
            {
                if (warmup % 12 == 0)
                {
                    trace.Sample(scale);
                    productionTrace?.Sample(scale);
                }
                yield return null;
            }
            double nextSample = 0d;
            frames = capture("restored-" + scenario.actors.Length + "-" + scale + "x", 60d);
            while (frames.MoveNext())
            {
                if (Time.realtimeSinceStartupAsDouble >= nextSample)
                {
                    trace.Sample(scale);
                    productionTrace?.Sample(scale);
                    nextSample = Time.realtimeSinceStartupAsDouble + 0.5d;
                }
                yield return frames.Current;
            }
            var productionAfter = scenario.production.SelectMany(f => productionQuery.GetBills(f)).ToArray();
            scenario.Write("restored-production-window.json", new {
                observeProduction, gameTime = clock.Time,
                source = Path.GetFileName(Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_CANONICAL_CITY_RESUME_WORLD")),
                completedCycles = productionBefore.Sum(b => b.RemainingCycles) - productionAfter.Sum(b => b.RemainingCycles),
                workBefore = productionBefore.Sum(b => b.CompletedWork), workAfter = productionAfter.Sum(b => b.CompletedWork),
                bills = productionAfter.Select(b => new { bill = b.BillId.Value, b.RecipeId, b.RemainingCycles,
                    b.CompletedWork, b.MaterialsConsumed, status = b.Status.ToString(), b.ReservedWorkerId }).ToArray(),
                scope = "Same official restored world, original 180-frame warmup/60-real-second window at requestedScale; production queries once before/after in both modes, optional existing periodic trace; no production command or new pass criterion."
            });
            int powered = scenario.lights.Count(light => light.HasFacilityFuelSupply);
            int survivors = scenario.actors.Count(actor => actor != null && !actor.IsDead);
            passed = powered > 0 && survivors == scenario.actors.Length
                && (!offscreenForVerification || scenario.refuelOperations > 0);
            scenario.Write("restored-fuel-result.json", new {
                passed, requestedScale = scale, offscreenForVerification, initiallyPowered, powered, survivors, scenario.refuelOperations,
                refueledFacilities = scenario.refueledFacilities.Count, gameTime = clock.Time,
                scope = "Original 180-frame warmup and 60-real-second light/survival diagnostic at requestedScale after official restore; no whole operating or FPS verdict."
            });
        }
        finally
        {
            speed.SetPaused(true);
            if (testCamera != null) testCamera.transform.position = cameraBefore;
            (frames as IDisposable)?.Dispose();
            trace.Sample(scale);
            var capturedTrace = trace.Drain();
            // Match normal operational cleanup before Editor shutdown resets Time.time.
            foreach (CharacterActor actor in scenario.actors)
                if (actor != null) actor.GetComponent<AbilityShopping>()?.StopShopping("restored-operational-audit-finished");
            scenario.Write("restored-" + scenario.actors.Length + "-" + scale + "x-fuel-trace.json", capturedTrace);
            if (productionTrace != null)
                scenario.Write("restored-" + scenario.actors.Length + "-" + scale + "x-production-flow.json", productionTrace.Drain());
        }
        Require(passed, "Restored " + scale + "x fuel/survival check failed; see restored-fuel-result.json.");
        Debug.Log("RESTORED_FUEL_COMMISSIONING=PASS");
    }

    private sealed class FuelTrace : IDisposable
    {
        private readonly IGameClock clock;
        private readonly IWorldItemStackRuntime items;
        private readonly ICharacterEnvironmentStatusQuery exposure;
        private readonly ICharacterAiDiagnosticsQuery decisions;
        private readonly CharacterAiScheduler scheduler;
        private readonly FacilityCandidateCacheStore facilityIndex;
        private readonly CharacterAcquiredTraitManifestationRuntime traitObservations;
        private readonly CharacterConsumablesRuntime mealDelivery;
        private readonly ICharacterAiPerformanceCaptureScope detailedScope;
        private readonly ICharacterAiPerformanceRecorder detailedRecorder;
        private readonly CharacterActor[] workers;
        private readonly Facility[] tracedServices = Array.Empty<Facility>();
        private readonly Dictionary<string, CharacterActor> traceActors = new(StringComparer.Ordinal);
        private readonly List<(CharacterLog Log, Action<CharacterLogEntry> Handler)> serviceActivitySubscriptions = new();
        private float nextServiceQueueSample;
        private readonly Dictionary<BuildableObject, SurvivalFacilityFuelSupplyPlan> plans = new();
        private readonly Dictionary<BuildableObject, (int Ready, bool Lit, int Sequence)> lastState = new();
        private readonly HashSet<string> lightIds = new(StringComparer.Ordinal);
        private readonly List<object> rows = new();
        private readonly IDisposable workEvents;
        private readonly IDisposable executionEvents;
        private readonly IDisposable survivalEvents;
        private readonly IDisposable primitiveEvents;
        private readonly IDisposable decisionEvents;
        private readonly Action<CharacterActor, BuildableObject, WorkTargetCandidate, WorkTargetCandidate> previousObserver;
        private readonly Action<WorkExecutionContext, string, DomainFailure> previousRefuelObserver;
        private readonly Action<AbilityWork> previousRoutineCompletionObserver;
        private readonly Action<CharacterActor, BuildableObject> previousFacilityCompletionObserver;
        private readonly Action<CharacterActor, BuildableObject, MealConsumptionResult> previousMealAttemptObserver;
        private readonly Action<CharacterId, string> previousSupplyWakeObserver;
        private readonly Action<BuildableObject, CharacterId, string> previousActiveUseObserver;
        private readonly Action<CharacterActor, AbilityHaul, string, HaulInterruptionDisposition, string> previousHaulStopObserver;
        private readonly Action<CharacterActor, bool, bool, bool, string> previousPrimitiveMealEligibilityObserver;
        private readonly Dictionary<string, (bool NeedsMeal, bool Allowed, bool PathPending)> lastPrimitiveMealEligibility = new(StringComparer.Ordinal);

        internal FuelTrace(IObjectResolver services, IEnumerable<BuildableObject> lights, IEnumerable<CharacterActor> workers)
        {
            clock = services.Resolve<IGameClock>();
            items = services.Resolve<IWorldItemStackRuntime>();
            exposure = services.Resolve<ICharacterEnvironmentStatusQuery>();
            decisions = services.Resolve<ICharacterAiDiagnosticsQuery>();
            var schedulers = UnityEngine.Object.FindObjectsByType<CharacterAiScheduler>(FindObjectsSortMode.None);
            Require(schedulers.Length == 1, "Fuel trace requires exactly one scene AI scheduler.");
            scheduler = schedulers[0];
            facilityIndex = (FacilityCandidateCacheStore)services.Resolve<IFacilityCandidateCache>();
            traitObservations = (CharacterAcquiredTraitManifestationRuntime)
                services.Resolve<ICharacterAcquiredTraitManifestationDiagnostics>();
            if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_OPERATIONAL_MEAL_TRACE") == "1")
                mealDelivery = services.Resolve<CharacterConsumablesRuntime>();
            this.workers = workers.ToArray();
            foreach (var actor in this.workers)
            {
                var log = actor.GetComponent<CharacterLog>();
                Require(log != null, "Service activity trace requires the actual character log.");
                Action<CharacterLogEntry> handler = entry => {
                    var activity = entry.Activity;
                    if (activity?.KindId != CharacterActivityKinds.FacilityUse
                        || activity.OutcomeId is not (CharacterActivityOutcomes.Failed
                            or CharacterActivityOutcomes.Cancelled or CharacterActivityOutcomes.Blocked
                            or CharacterActivityOutcomes.Completed)) return;
                    Add("service-activity", new { actor = actor.Identity.PersistentId,
                        entry.EntryId, entry.Count, activity.OutcomeId, activity.ReasonCode,
                        activity.TargetId, activity.FacilityId, activity.FactText,
                        hunger = actor.stats[CharacterCondition.HUNGER],
                        thirst = actor.stats[CharacterCondition.THIRST],
                        sleep = actor.stats[CharacterCondition.SLEEP],
                        hygiene = actor.stats[CharacterCondition.HYGIENE],
                        excretion = actor.stats[CharacterCondition.EXCRETION] });
                };
                log.OnLogAdded += handler;
                serviceActivitySubscriptions.Add((log, handler));
            }
            if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_OPERATIONAL_SERVICE_TRACE") == "1")
            {
                tracedServices = services.Resolve<IBuildingWorldQuery>().Buildings.OfType<Facility>()
                    .Where(f => f.SupportsFacilityRole(FacilityRole.Meal) || f.SupportsFacilityRole(FacilityRole.Rest)
                        || f.SupportsFacilityRole(FacilityRole.Hygiene) || f.SupportsFacilityRole(FacilityRole.Toilet)).ToArray();
                foreach (var actor in services.Resolve<ICharacterAiWorldRegistry>().Characters.Where(a => a != null))
                    traceActors.Add(actor.Identity.PersistentId, actor);
                var balance = services.Resolve<ICharacterNeedBalanceRuntime>();
                Add("service-capacity", new { balance.DayLengthSeconds,
                    needs = new[] { CharacterCondition.HUNGER, CharacterCondition.SLEEP, CharacterCondition.HYGIENE }
                        .Select(need => new { need = need.ToString(), dailyLoss = balance.GetDailyDepletion(need),
                            workLossPerSecond = balance.GetWorkDepletion(need), response = balance.GetResponse(need) }).ToArray(),
                    facilities = tracedServices.GroupBy(f => f.Facility.roles).Select(group => new {
                        role = group.Key.ToString(), count = group.Count(), capacity = group.Sum(f => f.EffectiveCapacity),
                        authoredUseSeconds = group.First().Facility.useDuration }).ToArray(),
                    scope = "Authored service durations exclude actor/contract multipliers, physical-meal duration, travel, supply and transitions. Optimistic capacity inputs, not measured throughput." });
            }
            var query = services.Resolve<ISurvivalRefuelSupplyQuery>();
            foreach (var light in lights)
            {
                Require(query.TryGetRefuelSupplyPlan(light, out var plan), "Fuel trace light has no supply plan.");
                plans.Add(light, plan);
                lightIds.Add(light.RequirePersistentInstanceId().Value);
            }
            var events = services.Resolve<IGameEventBus>();
            workEvents = events.Subscribe<WorkControlChangedEvent>(value => {
                if ((value.WorkTypeId == BuiltInWorkTypeIds.Refuel && lightIds.Contains(value.TargetId))
                    || (value.WorkTypeId == BuiltInWorkTypeIds.DrawWater
                        && this.workers.Any(actor => actor.BuildingCharacterId.Equals(value.Character))))
                    Add("work", new { actor = value.Character.Value, target = value.TargetId,
                        workType = value.WorkTypeId.Value,
                        transition = value.Transition.ToString(), value.Detail });
            });
            executionEvents = events.Subscribe<WorkExecutionChangedEvent>(value => {
                if ((value.WorkTypeId == BuiltInWorkTypeIds.Refuel && lightIds.Contains(value.TargetId))
                    || (value.WorkTypeId == BuiltInWorkTypeIds.DrawWater
                        && this.workers.Any(actor => actor.BuildingCharacterId.Equals(value.Character))))
                    Add("execution", new { actor = value.Character.Value, target = value.TargetId,
                        workType = value.WorkTypeId.Value,
                        transition = value.Transition.ToString(), value.Detail });
            });
            survivalEvents = events.Subscribe<SurvivalFacilityWorkResultEvent>(value => {
                if (value.Kind == SurvivalFacilityWorkResultKind.Refueling && value.Facility != null && plans.ContainsKey(value.Facility))
                    Add("refueled", new { target = value.Facility.RequirePersistentInstanceId().Value, value.Quantity });
            });
            primitiveEvents = events.Subscribe<PrimitiveSurvivalChangedEvent>(value => {
                if (this.workers.Contains(value.Actor))
                    Add("primitive-care", new { actor = value.Actor.Identity.PersistentId,
                        transition = value.Transition.ToString(), value.Kind, value.Phase, value.ReasonCode, value.Detail });
            });
            decisionEvents = events.Subscribe<CharacterAiDiagnosticEvent>(value => {
                if (value.Actor == null || !this.workers.Contains(value.Actor)
                    || value.Transition is not (CharacterAiDiagnosticTransition.Replan
                        or CharacterAiDiagnosticTransition.ActionFailed
                        or CharacterAiDiagnosticTransition.ExecutionFailed
                        or CharacterAiDiagnosticTransition.PrimitiveStaleExecutionBlocked)) return;
                var actor = value.Actor;
                Add("care-decision", new { actor = actor.Identity.PersistentId,
                    transition = value.Transition.ToString(), value.ReasonCode, value.Detail,
                    position = actor.GetNowXY(), hunger = actor.stats[CharacterCondition.HUNGER],
                    hygiene = actor.stats[CharacterCondition.HYGIENE], thirst = actor.stats[CharacterCondition.THIRST],
                    action = actor.Brain?.bestAction?.actionset?.GetType().Name,
                    phase = actor.Brain?.CurrentRuntimePhase.ToString() });
            });
            previousObserver = WorkTargetSelector.CandidateObservedForDiagnostics;
            WorkTargetSelector.CandidateObservedForDiagnostics = ObserveCandidate;
            previousRefuelObserver = SurvivalWorkExecutionHandler.RefuelObservedForDiagnostics;
            SurvivalWorkExecutionHandler.RefuelObservedForDiagnostics = ObserveRefuel;
            previousRoutineCompletionObserver = WorkDutyController.RoutineNeedCompletionObservedForDiagnostics;
            WorkDutyController.RoutineNeedCompletionObservedForDiagnostics = ObserveRoutineCompletion;
            previousFacilityCompletionObserver = CharacterBuildingVisitorAdapter.FacilityUseCompletedObservedForDiagnostics;
            CharacterBuildingVisitorAdapter.FacilityUseCompletedObservedForDiagnostics = ObserveFacilityCompletion;
            previousMealAttemptObserver = CharacterConsumablesCompatibilityAdapter.MealAttemptObservedForDiagnostics;
            CharacterConsumablesCompatibilityAdapter.MealAttemptObservedForDiagnostics = ObserveMealAttempt;
            previousSupplyWakeObserver = CharacterConsumablesApplicationPorts.SupplyWakeObservedForDiagnostics;
            CharacterConsumablesApplicationPorts.SupplyWakeObservedForDiagnostics = ObserveSupplyWake;
            previousActiveUseObserver = BuildingOccupancy.ActiveUseObservedForDiagnostics;
            BuildingOccupancy.ActiveUseObservedForDiagnostics = ObserveActiveUse;
            previousHaulStopObserver = AbilityHaul.StopRequestedForDiagnostics;
            AbilityHaul.StopRequestedForDiagnostics = ObserveHaulStop;
            if (Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_OPERATIONAL_AI_PROFILE") == "1")
            {
                detailedScope = services.Resolve<ICharacterAiPerformanceCaptureScope>();
                detailedRecorder = services.Resolve<ICharacterAiPerformanceRecorder>();
                detailedScope.BeginDetailedCapture();
                detailedScope.BeginSlowTrace();
            }
            previousPrimitiveMealEligibilityObserver = AIPrimitiveFieldMeal.EligibilityObservedForDiagnostics;
            AIPrimitiveFieldMeal.EligibilityObservedForDiagnostics = ObservePrimitiveMealEligibility;
        }

        internal void BeginMeasuredPhase()
        {
            lastPrimitiveMealEligibility.Clear();
            detailedRecorder?.Reset();
            detailedScope?.ResetSlowTrace();
        }

        internal CharacterAiPerformanceReport CaptureDetailedProfile() =>
            detailedRecorder?.CaptureReport(scheduler.RegisteredCharacterCount);

        private void ObservePrimitiveMealEligibility(CharacterActor actor, bool needsMeal,
            bool allowed, bool pathPending, string reason)
        {
            previousPrimitiveMealEligibilityObserver?.Invoke(actor, needsMeal, allowed, pathPending, reason);
            if (actor == null || !workers.Contains(actor)) return;
            string id = actor.Identity.PersistentId;
            var state = (needsMeal, allowed, pathPending);
            if (lastPrimitiveMealEligibility.TryGetValue(id, out var previous) && previous.Equals(state)) return;
            lastPrimitiveMealEligibility[id] = state;
            Add("primitive-meal-eligibility", new { actor = id, needsMeal, allowed, pathPending, reason,
                hunger = actor.stats[CharacterCondition.HUNGER], position = actor.GetNowXY(),
                action = actor.Brain?.bestAction?.actionset?.GetType().Name,
                phase = actor.Brain?.CurrentRuntimePhase.ToString(),
                scope = "Observed actual CanStart predicate result; no extra eligibility, path, supply or consumption query." });
        }

        private void ObserveRefuel(WorkExecutionContext context, string stage, DomainFailure failure)
        {
            previousRefuelObserver?.Invoke(context, stage, failure);
            if (context.Target == null || !plans.ContainsKey(context.Target)) return;
            Add("refuel-stage", new { actor = context.Actor?.Identity?.PersistentId,
                target = context.Target.RequirePersistentInstanceId().Value, context.RunId,
                stage, failure = failure.Code.ToString(), parameters = failure.Parameters.ToArray() });
        }

        private void ObserveHaulStop(CharacterActor actor, AbilityHaul haul, string reason,
            HaulInterruptionDisposition disposition, string physicalInterruption)
        {
            previousHaulStopObserver?.Invoke(actor, haul, reason, disposition, physicalInterruption);
            if (actor == null || !traceActors.ContainsKey(actor.Identity.PersistentId)) return;
            var work = actor.GetComponent<AbilityWork>();
            var reservations = haul.ActiveReservationsForDiagnostics.ToArray();
            Add("haul-stop-request", new { actor = actor.Identity.PersistentId, reason,
                disposition = disposition.ToString(), physicalInterruption, position = actor.GetNowXY(),
                lifecycle = actor.CurrentLifecycleState.ToString(), actor.CanRunAi, actor.IsDead,
                haul.IsHauling, haul.HasBoundDeliveryIntent, haul.CurrentExecutionStage,
                haul.RuntimeHaulStartCount, haul.RuntimeHaulTerminalCount, haul.LastTerminalDiagnostics,
                gate = work?.CaptureWorkStartDiagnostics(),
                action = actor.Brain?.bestAction?.actionset?.GetType().Name,
                phase = actor.Brain?.CurrentRuntimePhase.ToString(),
                externalKind = actor.Brain?.ExternalIntentKind.ToString(),
                hunger = actor.stats[CharacterCondition.HUNGER], thirst = actor.stats[CharacterCondition.THIRST],
                sleep = actor.stats[CharacterCondition.SLEEP], hygiene = actor.stats[CharacterCondition.HYGIENE],
                excretion = actor.stats[CharacterCondition.EXCRETION], mood = StaffDiscontentService.GetMood(actor),
                reservations = reservations.Select(r => new { r.StackId, r.DestinationId, r.OwnerOperationId,
                    r.LeaseId, r.Quantity }).ToArray(),
                stacks = items.GetAllStacks().Where(stack => stack != null
                    && reservations.Any(r => r.StackId == stack.StackId)).Select(stack => new {
                        stack.StackId, stack.Quantity, stack.AvailableQuantity, stack.ReservedQuantity,
                        state = stack.State.ToString(), stack.Position, stack.DestinationId }).ToArray(),
                scope = "Original stop command before mutation, with a read-only gate snapshot. This event is a request, not a successful-stop/completion assertion; no dispatch, movement or recovery command is issued." });
        }

        private void ObserveActiveUse(BuildableObject building, CharacterId actorId, string transition)
        {
            previousActiveUseObserver?.Invoke(building, actorId, transition);
            if (mealDelivery == null || building == null || !building.SupportsFacilityRole(FacilityRole.Meal)) return;
            Add("meal-slot", new { facility = building.RequirePersistentInstanceId().Value,
                actor = actorId.Value, transition, users = building.CurrentUserCount,
                capacity = building.EffectiveCapacity,
                scope = "Exact actual occupancy mutation; release-complete frees the slot before the separate use-result publication. No command or availability query is issued." });
        }

        private void ObserveSupplyWake(CharacterId requestingActor, string detail)
        {
            previousSupplyWakeObserver?.Invoke(requestingActor, detail);
            if (mealDelivery == null) return;
            Add("consumables-supply-wake", new { requester = requestingActor.Value, detail,
                scope = "Observed synchronously after the actual consumables workforce request. No additional dispatch, plan preview or command is issued." });
        }

        private void ObserveMealAttempt(CharacterActor actor, BuildableObject facility, MealConsumptionResult result)
        {
            previousMealAttemptObserver?.Invoke(actor, facility, result);
            if (actor == null || facility == null || !workers.Contains(actor)
                || result.Success || result.IsAcceptedPending) return;
            bool? rankedBufferAfterFailure = mealDelivery?.HasRankedMealBufferForDiagnostics(
                CharacterPersistentIdentity.Require(actor), facility.RequirePersistentInstanceId());
            Add("meal-attempt-failed", new { actor = actor.Identity.PersistentId,
                facility = facility.RequirePersistentInstanceId().Value, definition = facility.BuildingData?.id,
                position = actor.GetNowXY(), facility.centerPos,
                insideFacility = facility.ContainsGridPosition(actor.GetNowXY()),
                activeUser = facility is Facility active && active.IsActiveUser(actor.BuildingCharacterId),
                phase = actor.Brain?.CurrentRuntimePhase.ToString(),
                result.Success, result.IsAcceptedPending, failure = result.FailureCode.ToString(),
                parameters = result.Parameters.ToArray(), operation = result.OperationId.Value,
                rankedBufferAfterFailure,
                buffersAtCenter = items.GetAllStacks().Where(value => value.State == WorldItemStackState.FacilityBuffer
                    && value.Position == facility.centerPos).Select(value => new {
                        value.StackId, value.ItemId, value.DestinationId, value.Quantity,
                        value.AvailableQuantity, value.ReservedQuantity, value.Forbidden }).ToArray(),
                scope = "Actual failed TryConsumeMeal result. Existing ranked-buffer query and physical stock are observed immediately after failure; no extra route request, input, effect, completion or retry is injected." });
        }

        private void ObserveFacilityCompletion(CharacterActor actor, BuildableObject facility)
        {
            previousFacilityCompletionObserver?.Invoke(actor, facility);
            if (actor == null || !workers.Contains(actor)) return;
            actor.TryGetAbility(out AbilityWork registered);
            AbilityWork component = actor.GetComponent<AbilityWork>();
            Add("facility-use-completed", new { actor = actor.Identity.PersistentId,
                facility = facility.RequirePersistentInstanceId().Value, definition = facility.BuildingData?.id,
                registeredWork = registered != null, componentWork = component != null,
                registeredWorkInstance = registered != null ? registered.GetInstanceID() : 0,
                componentWorkInstance = component != null ? component.GetInstanceID() : 0,
                hygiene = actor.stats[CharacterCondition.HYGIENE], hunger = actor.stats[CharacterCondition.HUNGER],
                fun = actor.stats[CharacterCondition.FUN] });
        }

        private void ObserveRoutineCompletion(AbilityWork work)
        {
            previousRoutineCompletionObserver?.Invoke(work);
            CharacterActor actor = work.WorkerActor;
            if (actor == null || !workers.Contains(actor)) return;
            CharacterCondition? condition = work.RoutineNeedBlockingCondition;
            Add("routine-completion-attempt", new { actor = actor.Identity.PersistentId,
                workInstance = work.GetInstanceID(), condition = condition?.ToString(),
                value = condition.HasValue ? (float?)actor.stats[condition.Value] : null,
                resumeTargetValue = condition.HasValue ? (float?)actor.Stats.GetNeedResponse(condition.Value).resumeTarget : null,
                resumeTarget = work.RoutineNeedResumeTarget?.RequirePersistentInstanceId().Value,
                resumeWorkType = work.RoutineNeedResumeWorkTypeId.Value });
        }

        private void ObserveCandidate(CharacterActor actor, BuildableObject target, WorkTargetCandidate best, WorkTargetCandidate rejected)
        {
            previousObserver?.Invoke(actor, target, best, rejected);
            if (actor == null || target == null || !plans.ContainsKey(target)) return;
            Add("candidate", new { actor = actor.Identity.PersistentId, target = target.RequirePersistentInstanceId().Value,
                accepted = best.IsValid, workType = best.WorkTypeId.Value, rejection = rejected.FailureKind.ToString(), rejected.FailureReason });
        }

        internal void Sample(int scale)
        {
            if (tracedServices.Length > 0 && clock.Time >= nextServiceQueueSample)
            {
                nextServiceQueueSample = clock.Time + 5f;
                var transitStock = items.GetAllStacks();
                var waterStock = transitStock.Where(s => s.ItemId == "resource:clean-water").ToArray();
                Add("manual-water-transit", new {
                    mealSupply = transitStock.Where(s => s.DestinationId?.StartsWith(
                            "facility-input:exact:survival.character-consumables:v1:meal:", StringComparison.Ordinal) == true)
                        .Select(s => new { s.StackId, s.ItemId, s.DestinationId, s.Quantity, s.AvailableQuantity,
                            s.ReservedQuantity, s.Position, state = s.State.ToString(), s.Forbidden }).ToArray(),
                    fixtures = tracedServices.Where(f => f != null && f.BuildingData.GetAbility<BuildingWaterFixtureAbility>() != null)
                        .Select(f => {
                            string destination = "plumbing:manual-water:" + IndustrialInfrastructureIdentity.GetNodeId(f);
                            bool ready = f.CanStartWaterDependentUse(out var failure);
                            return new { facility = f.RequirePersistentInstanceId().Value, f.centerPos,
                                role = f.Facility.roles.ToString(), ready, failure = failure.Code.ToString(),
                                f.CurrentUserCount, f.FacilityState.completedUses, destination,
                                water = waterStock.Where(s => s.DestinationId == destination).Select(s => new {
                                    s.StackId, s.Quantity, s.AvailableQuantity, s.ReservedQuantity, s.Position,
                                    state = s.State.ToString(), s.ReservedByPersistentId, s.Forbidden }).ToArray() };
                        }).ToArray(),
                    carriers = traceActors.Values.Where(a => a != null && a.GetComponent<AbilityHaul>()?.IsHauling == true)
                        .Select(a => {
                            var haul = a.GetComponent<AbilityHaul>(); var move = a.GetComponent<AbilityMove>();
                            return new { actor = a.Identity.PersistentId, position = a.GetNowXY(),
                                haul.CurrentExecutionStage, haul.RuntimeHaulStartCount, haul.RuntimeHaulTerminalCount,
                                haul.RoutineHeartbeat, haul.LastFailureReason, haul.LastTerminalDiagnostics,
                                move.ActiveSystemMoveDestinationForDiagnostics, move.ActiveMovementOperationOwnerForDiagnostics,
                                cargo = haul.ActiveReservationsForDiagnostics.Select(r => new { r.StackId, r.ItemId,
                                    r.Quantity, r.Position, r.DestinationId, destinationKind = r.DestinationKind.ToString(),
                                    r.OwnerOperationId, r.LeaseId }).ToArray() };
                        }).ToArray(),
                    haulOutcomes = traceActors.Values.Where(a => a != null)
                        .Select(a => new { Actor = a, Haul = a.GetComponent<AbilityHaul>() })
                        .Where(v => v.Haul != null && v.Haul.RuntimeHaulStartCount > 0)
                        .Select(v => new { actor = v.Actor.Identity.PersistentId, position = v.Actor.GetNowXY(),
                            v.Haul.IsHauling, v.Haul.HasBoundDeliveryIntent, v.Haul.CurrentExecutionStage,
                            v.Haul.RuntimeHaulStartCount, v.Haul.RuntimeHaulTerminalCount, v.Haul.RoutineHeartbeat,
                            v.Haul.LastFailureReason, v.Haul.LastTerminalDiagnostics,
                            interruption = v.Haul.LastInterruptionDisposition.ToString(),
                            replanCaller = v.Actor.Brain?.LastImmediateReplanCallerForDiagnostics,
                            action = v.Actor.Brain?.bestAction?.actionset?.GetType().Name,
                            external = v.Actor.Brain?.ExternalIntentKind.ToString() }).ToArray(),
                    haulEnabled = traceActors.Values.Where(a => a != null && a.GetComponent<AbilityWork>() is AbilityWork work
                            && work.CurrentDutyState == AbilityWork.DutyState.OnDuty
                            && work.WorkPriorities.GetPriority(BuiltInWorkTypeIds.Haul) != WorkPriorityLevel.Off)
                        .GroupBy(a => a.Brain.IsExternallyDrivenActionActive ? "external:" + a.Brain.ExternalIntentKind
                            : a.Brain.bestAction?.actionset?.GetType().Name ?? "none")
                        .Select(g => new { state = g.Key, count = g.Count() }).ToArray()
                });
                Add("service-queues", tracedServices.Where(f => f != null && (f.SupportsFacilityRole(FacilityRole.Meal)
                    || f.CurrentUserCount > 0 || f.ActiveVisitReservationCount > 0)).Select(f => {
                    CharacterActor head = null;
                    foreach (var id in f.CaptureVisitReservationIdsForDiagnostics())
                        if (traceActors.TryGetValue(id.Value, out var candidate) && f.GetVisitQueuePosition(candidate) == 1)
                        { head = candidate; break; }
                    bool? headCanVisit = null, mealReady = null;
                    string admissionReason = null, foodFailure = null;
                    if (head != null)
                    {
                        headCanVisit = f.CanVisit(head, out admissionReason);
                        if (f.SupportsFacilityRole(FacilityRole.Meal))
                        {
                            mealReady = f.HasMealAvailableFor(head, out var failure, includeDeliveryPending: false);
                            foodFailure = failure.Code.ToString();
                        }
                    }
                    object DescribeActor(CharacterActor actor) => actor == null ? null : new {
                        actor = actor.Identity.PersistentId, position = actor.GetNowXY(), paused = actor.IsAiPaused(),
                        action = actor.Brain?.bestAction?.actionset?.GetType().Name,
                        destination = actor.Brain?.bestAction?.destination?.RequirePersistentInstanceId().Value,
                        phase = actor.Brain?.CurrentRuntimePhase.ToString(), pending = actor.Brain?.CandidatePendingDetailForDiagnostics,
                        hunger = actor.stats[CharacterCondition.HUNGER], sleep = actor.stats[CharacterCondition.SLEEP],
                        hygiene = actor.stats[CharacterCondition.HYGIENE], mood = StaffDiscontentService.GetMood(actor) };
                    return new { facility = f.RequirePersistentInstanceId().Value, f.centerPos, f.IsDamaged,
                        role = f.Facility.roles.ToString(), f.CurrentUserCount, f.ActiveVisitReservationCount,
                        capacity = f.EffectiveCapacity, head = DescribeActor(head), headCanVisit, admissionReason, mealReady, foodFailure,
                        users = f.CurrentUserCount == 0 ? Array.Empty<object>() : traceActors.Values
                            .Where(a => a != null && f.IsActiveUser(a.BuildingCharacterId)).Select(DescribeActor).ToArray() };
                }).ToArray());
            }
            Add("facility-index", new {
                facilityIndex.CandidateIndexVersion, facilityIndex.DynamicStateVersion,
                indexComplete = facilityIndex.IndexCompleteForDiagnostics,
                indexedBuildings = facilityIndex.IndexedBuildingCountForDiagnostics,
                facilityIndex.NearestScansCreated, facilityIndex.NearestCandidatesScanned,
                facilityIndex.NearestPendingCalls, facilityIndex.NearestPendingOnIndexCalls,
                facilityIndex.NearestScanMilliseconds });
            if (mealDelivery != null)
                Add("meal-delivery", new { mealDelivery.MealDeliveryProbeCount,
                    mealDelivery.LastMealDeliveryProbeDetail, mealDelivery.LastMealDeliveryRequestFailure });
            Add("scheduler", new { scheduler.LastProcessedDecisionCount, scheduler.LastBehaviorTreeTickCount,
                scheduler.LastProcessingMilliseconds, scheduler.CurrentDecisionBudget,
                scheduler.CurrentFrameBudgetMilliseconds, scheduler.EstimatedDecisionMilliseconds,
                scheduler.SmoothedFrameMilliseconds, scheduler.LastOldestDecisionDeferralSeconds,
                scheduler.LastFairnessDecisionFloor, scheduler.LastBudgetExhausted,
                scheduler.CumulativeProcessedDecisionCount, scheduler.CumulativeStarvedDecisionCount,
                scheduler.CumulativeSkippedDecisionCount });
            Add("trait-observations", new { traitObservations.ObservationCountForDiagnostics,
                traitObservations.DirtyObservationCountForDiagnostics, traitObservations.PendingRequestCount });
            foreach (var entry in plans)
            {
                var light = entry.Key;
                var plan = entry.Value;
                int ready = items.GetStacksAt(light.centerPos).Where(stack => stack.State == WorldItemStackState.FacilityBuffer
                    && !stack.Forbidden && stack.ReservedQuantity == 0 && string.IsNullOrEmpty(stack.ReservedByPersistentId)
                    && stack.DestinationId == plan.DestinationId && stack.ItemId == plan.ItemId).Sum(stack => stack.AvailableQuantity);
                var state = (Ready: ready, Lit: light.HasFacilityFuelSupply, Sequence: light.FacilityState.nextFuelOperationSequence);
                if (lastState.TryGetValue(light, out var previous) && previous == state) continue;
                lastState[light] = state;
                Add("light", new { target = light.RequirePersistentInstanceId().Value, cell = light.centerPos.x,
                    ready = state.Ready, lit = state.Lit, sequence = state.Sequence });
            }
            Add("workers", new { scale, actors = workers.Select(actor => {
                var work = actor.GetComponent<AbilityWork>();
                var gate = work.CaptureWorkStartDiagnostics();
                var haul = actor.GetComponent<AbilityHaul>();
                CharacterCondition? blockedNeed = work.RoutineNeedBlockingCondition;
                float? blockedValue = blockedNeed.HasValue ? actor.stats[blockedNeed.Value] : null;
                float? blockedResumeTarget = blockedNeed.HasValue ? actor.Stats.GetNeedResponse(blockedNeed.Value).resumeTarget : null;
                var failure = actor.Brain.CaptureRecentOperationFailure();
                var decision = decisions.CaptureDecisionSchedule(actor);
                var currentAction = actor.Brain?.bestAction;
                return new { actor = actor.Identity.PersistentId, gate.CanStartByDutyGate, gate.RoutineNeedBlocked,
                    duty = work.CurrentDutyState.ToString(), gate.DiscontentBlocked, gate.DiscontentReason,
                    gate.ConditionWouldTakeOffDuty, mood = StaffDiscontentService.GetMood(actor),
                    haulPriority = work.WorkPriorities.GetPriority(BuiltInWorkTypeIds.Haul).ToString(),
                    externalIntent = actor.Brain.IsExternallyDrivenActionActive,
                    externalKind = actor.Brain.ExternalIntentKind.ToString(),
                    hauling = haul == null ? null : new {
                        haul.IsHauling, haul.IsExecutingFacilityDelivery, haul.HasBoundDeliveryIntent, haul.CurrentExecutionStage,
                        haul.CurrentPlanSummary, haul.RuntimeHaulStartCount, haul.RuntimeHaulTerminalCount,
                        haul.LastFailureReason, haul.LastTerminalDiagnostics },
                    blockedNeed = blockedNeed?.ToString(), blockedValue, blockedResumeTarget,
                    ownedRecoveryUnfulfilled = blockedNeed.HasValue && work.RequiresRoutineNeedRecovery(blockedNeed.Value),
                    resumeTarget = work.RoutineNeedResumeTarget?.RequirePersistentInstanceId().Value,
                    resumeWorkType = work.RoutineNeedResumeWorkTypeId.Value,
                    thirst = actor.stats[CharacterCondition.THIRST], sleep = actor.stats[CharacterCondition.SLEEP],
                    hygiene = actor.stats[CharacterCondition.HYGIENE], excretion = actor.stats[CharacterCondition.EXCRETION],
                    position = actor.GetNowXY(),
                    candidateResets = actor.Brain.CandidateResetCountForDiagnostics,
                    pendingResets = actor.Brain.CandidatePendingResetCountForDiagnostics,
                    resetCaller = actor.Brain.CandidateLastResetCallerForDiagnostics,
                    replanCaller = actor.Brain.LastImmediateReplanCallerForDiagnostics,
                    lastResetPending = actor.Brain.CandidateLastPendingResetDetailForDiagnostics,
                    pending = actor.Brain.CandidatePendingDetailForDiagnostics,
                    decisionTick = actor.BehaviorTree?.DungeonStoryTickCount,
                    decisionBranch = actor.BehaviorTree?.DungeonStoryBranch,
                    decisionTask = actor.BehaviorTree?.DungeonStoryTask,
                    decisionStatus = actor.BehaviorTree?.DungeonStoryStatus,
                    hygieneRejection = actor.Brain.GetCurrentJobGiverEvaluationRejectionSummary(CharacterAiBranch.Hygiene),
                    workRejection = actor.Brain.GetCurrentJobGiverEvaluationRejectionSummary(CharacterAiBranch.Work),
                    lastBlackboardFailure = actor.Blackboard?.LastFailureReason,
                    action = currentAction?.actionset?.GetType().Name,
                    actionBranch = currentAction?.actionset?.Branch.ToString(),
                    actionTarget = currentAction?.destination?.PersistentInstanceId.Value,
                    actionTargetPosition = currentAction?.destination != null
                        ? (Vector2Int?)currentAction.destination.centerPos : null,
                    phase = actor.Brain.CurrentRuntimePhase.ToString(), target = work.assignedShop?.RequirePersistentInstanceId().Value,
                    failure = failure.IsCurrent ? failure.DomainFailure.Code.ToString() : null,
                    failureTarget = failure.IsCurrent ? failure.TargetStableId : null,
                    decision.IsScheduled, decision.DueTime, decision.ObservedAt,
                    decision.RemainingSeconds, decision.OverdueSeconds,
                    retry = decision.RetryKind.ToString(),
                    hunger = actor.stats[CharacterCondition.HUNGER],
                    visual = exposure.GetExposure(new CharacterId(actor.Identity.PersistentId))?.visualBand.ToString() };
            }).ToArray() });
        }

        private void Add(string kind, object value) => rows.Add(new { kind, frame = clock.FrameCount, gameTime = clock.Time, value });

        internal object[] Drain()
        {
            var result = rows.ToArray();
            rows.Clear();
            return result;
        }

        public void Dispose()
        {
            WorkTargetSelector.CandidateObservedForDiagnostics = previousObserver;
            SurvivalWorkExecutionHandler.RefuelObservedForDiagnostics = previousRefuelObserver;
            WorkDutyController.RoutineNeedCompletionObservedForDiagnostics = previousRoutineCompletionObserver;
            CharacterBuildingVisitorAdapter.FacilityUseCompletedObservedForDiagnostics = previousFacilityCompletionObserver;
            CharacterConsumablesCompatibilityAdapter.MealAttemptObservedForDiagnostics = previousMealAttemptObserver;
            CharacterConsumablesApplicationPorts.SupplyWakeObservedForDiagnostics = previousSupplyWakeObserver;
            BuildingOccupancy.ActiveUseObservedForDiagnostics = previousActiveUseObserver;
            AbilityHaul.StopRequestedForDiagnostics = previousHaulStopObserver;
            AIPrimitiveFieldMeal.EligibilityObservedForDiagnostics = previousPrimitiveMealEligibilityObserver;
            foreach (var subscription in serviceActivitySubscriptions)
                if (subscription.Log != null) subscription.Log.OnLogAdded -= subscription.Handler;
            survivalEvents.Dispose();
            primitiveEvents.Dispose();
            decisionEvents.Dispose();
            executionEvents.Dispose();
            workEvents.Dispose();
            detailedScope?.EndSlowTrace();
            detailedScope?.EndDetailedCapture();
        }
    }
#endif

    private void Write(string name, object value)
    {
        using var stream = new FileStream(Path.Combine(output, name), FileMode.CreateNew);
        using var writer = new StreamWriter(stream);
        writer.Write(JsonConvert.SerializeObject(value, Formatting.Indented));
    }
    private static void Require(bool condition, string failure)
    { if (!condition) throw new InvalidOperationException("Operational population: " + failure); }
}
