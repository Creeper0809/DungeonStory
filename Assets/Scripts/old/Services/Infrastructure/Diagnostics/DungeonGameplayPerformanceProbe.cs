using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using DungeonStory.Foundation;
using UnityEngine;
using UnityEngine.SceneManagement;
using static GameplayPerformanceSceneQuery;
using static GameplayPerformanceReportEvaluator;
using VContainer;
public sealed class DungeonGameplayPerformanceProbe : MonoBehaviour
{
    private const string EnableArgument = "-gameplay-performance-profile";
    private const string GameplaySceneName = "GameplayScene";
    private readonly List<string> capturedMessages = new List<string>();
    private readonly GameplayPerformanceReport report = new GameplayPerformanceReport();

    private GameplayPerformanceOptions options;
    private int warningCount;
    private int errorCount;
    private int originalVSyncCount;
    private int originalTargetFrameRate;
    private float originalTimeScale;
    private float originalFixedDeltaTime;
    private bool finished;
    private bool editorSlowTraceEnabled;
    private bool aiCaptureActive;
    private bool playableRunSetupAttempted;
    private string profileException;
    private ICharacterAiPerformanceCaptureScope aiCaptureScope;
    private GameplayPerformanceWorldConfigurator worldConfigurator;
    private GameplayPerformanceWorldSummaryCollector worldSummaryCollector;
    private GameplayRawProfilerSnapshotCollector rawProfilerCollector;
    private GameplayPerformanceMeasurementSession measurementSession;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Bootstrap()
    {
        if (!HasCommandLineArgument(EnableArgument)
            || FindAnyObjectByType<DungeonGameplayPerformanceProbe>() != null)
        {
            return;
        }

        CreateProbe(
            GameplayPerformanceOptions.Parse(Environment.GetCommandLineArgs()),
            enableSlowTrace: false);
    }

#if UNITY_EDITOR
    public static string GetEditorReadinessDiagnostics()
    {
        Scene scene = SceneManager.GetActiveScene();
        DungeonRuntimeLifetimeScope scope =
            FindSceneComponent<DungeonRuntimeLifetimeScope>(scene);
        GridSystemManager gridSystem =
            FindSceneComponent<GridSystemManager>(scene);
        CharacterSpawner spawner =
            FindSceneComponent<CharacterSpawner>(scene);
        CharacterActor[] actors =
            FindSceneComponents<CharacterActor>(scene);
        int activeActors = actors.Count(actor =>
            actor != null
            && actor.CurrentLifecycleState == CharacterLifecycleState.Active);
        return $"scene={scene.name}; "
            + $"scope={scope != null}; "
            + $"container={scope?.Container != null}; "
            + $"gridSystem={gridSystem != null}; "
            + $"grid={gridSystem?.grid != null}; "
            + $"spawner={spawner != null}; "
            + $"pool={spawner?.characterPool != null}; "
            + $"actors={actors.Length}; "
            + $"activeActors={activeActors}";
    }

    public static void StartEditorProfile(
        string profileId,
        int actorCount,
        int facilityCount,
        int gridWidth,
        int gridHeight,
        int activeFloors,
        int warmupFrames,
        float sampleSeconds,
        string reportPath,
        string screenshotPath,
        float simulationSpeed = 1f,
        bool disableAiScheduler = false,
        bool disableCharacterPresentation = false,
        bool disableCharacterStatsUpdates = false,
        bool captureRawProfiler = false,
        int livestockCount = 0,
        int normalOperationSupplyDays = 0)
    {
        if (!Application.isPlaying)
        {
            throw new InvalidOperationException(
                "The gameplay performance profile requires PlayMode.");
        }

        if (FindAnyObjectByType<DungeonGameplayPerformanceProbe>() != null)
        {
            throw new InvalidOperationException(
                "A gameplay performance profile is already running.");
        }

        GameplayPerformanceOptions editorOptions = GameplayPerformanceOptions.CreateEditor(
            profileId,
            actorCount,
            facilityCount,
            gridWidth,
            gridHeight,
            activeFloors,
            warmupFrames,
            sampleSeconds,
            reportPath,
            screenshotPath,
            simulationSpeed,
            disableAiScheduler,
            disableCharacterPresentation,
            disableCharacterStatsUpdates,
            captureRawProfiler,
            livestockCount,
            normalOperationSupplyDays);
        bool enableSlowTrace = profileId?.IndexOf(
                "trace",
                StringComparison.OrdinalIgnoreCase) >= 0;
        CreateProbe(editorOptions, enableSlowTrace);
    }

    public static void StartEditorEconomyMixedPopulationProfile()
    {
        StartEditorProfile(
            profileId: "economy-100-staff-100-livestock-x5",
            actorCount: 100,
            facilityCount: 128,
            gridWidth: 256,
            gridHeight: 8,
            activeFloors: 4,
            warmupFrames: 900,
            sampleSeconds: 20f,
            reportPath:
                "docs/implementation-reports/economy-100-staff-100-livestock-x5-latest.json",
            screenshotPath:
                "docs/implementation-reports/economy-100-staff-100-livestock-x5-latest.png",
            simulationSpeed: 5f,
            livestockCount: 100,
            normalOperationSupplyDays: 5);
    }
#endif

    private void Awake()
    {
        rawProfilerCollector = new GameplayRawProfilerSnapshotCollector();
        measurementSession = new GameplayPerformanceMeasurementSession(
            rawProfilerCollector);
    }

    private IEnumerator Start()
    {
        options ??= GameplayPerformanceOptions.Parse(Environment.GetCommandLineArgs());
        GameplayPerformanceReportEvaluator.Initialize(report, options);
        worldConfigurator = new GameplayPerformanceWorldConfigurator(
            options,
            report);
        worldSummaryCollector = new GameplayPerformanceWorldSummaryCollector(
            options,
            report);
        Application.logMessageReceived += CaptureLog;
        originalVSyncCount = QualitySettings.vSyncCount;
        originalTargetFrameRate = Application.targetFrameRate;
        originalTimeScale = Time.timeScale;
        originalFixedDeltaTime = Time.fixedDeltaTime;
        QualitySettings.vSyncCount = 0;
        Application.targetFrameRate = -1;
        Application.runInBackground = true;

        Stopwatch totalStopwatch = Stopwatch.StartNew();
        yield return RunSafely(RunProfile());
        report.totalProfileMilliseconds = totalStopwatch.Elapsed.TotalMilliseconds;
        if (HasCommandLineArgument("-performance-operational-world"))
        {
            string output = Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_REMEDIATION_OUTPUT");
            File.WriteAllText(Path.Combine(output, "operational-player-completion.json"),
                Newtonsoft.Json.JsonConvert.SerializeObject(new {
                    activityPassed = profileException == null && errorCount == 0,
                    errorCount, warningCount, profileException,
                    seconds = totalStopwatch.Elapsed.TotalSeconds,
                    finalPerformanceAcceptance = false,
                    scope = !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_NATIVE_PROFILE_RESTORE_SLOT"))
                        ? "Official saved-world performance diagnostic; normal preparation and whole operation acceptance remain separate."
                        : HasCommandLineArgument("-performance-render-smoke")
                        ? "Explicit render-request smoke on normal GameplayScene; population, speed and FPS validation are separate."
                        : $"{OperationalPopulationPerformanceScenario.ConfiguredResidentCount} residents and authored operating buildings; full defense/incidents/soak acceptance pending."
                }, Newtonsoft.Json.Formatting.Indented));
            ScreenCapture.CaptureScreenshot(Path.Combine(output, "operational-player.png"));
            yield return new WaitForSecondsRealtime(2f);
            RestoreFrameSettings();
            Application.Quit(profileException == null && errorCount == 0 ? 0 : 2);
            yield break;
        }
        report.valid = string.IsNullOrWhiteSpace(profileException)
            && GameplayPerformanceReportEvaluator.Validate(
                report,
                options,
                measurementSession.SampleCount);
        report.failureReason = report.valid
            ? string.Empty
            : !string.IsNullOrWhiteSpace(profileException)
                ? profileException
                : GameplayPerformanceReportEvaluator.BuildFailureReason(
                    report,
                    options,
                    measurementSession.SampleCount);

        yield return FinishProfile();
    }

    private IEnumerator RunSafely(IEnumerator root)
    {
        Stack<IEnumerator> stack = new Stack<IEnumerator>();
        stack.Push(root);
        try
        {
        while (stack.Count > 0)
        {
            IEnumerator currentEnumerator = stack.Peek();
            bool movedNext = false;
            object current = null;
            Exception failure = null;
            try
            {
                movedNext = currentEnumerator.MoveNext();
                if (movedNext)
                {
                    current = currentEnumerator.Current;
                }
            }
            catch (Exception exception)
            {
                failure = exception;
            }

            if (failure != null)
            {
                profileException = failure.ToString();
                errorCount++;
                UnityEngine.Debug.LogException(failure, this);
                yield break;
            }

            if (!movedNext)
            {
                stack.Pop();
                (currentEnumerator as IDisposable)?.Dispose();
                continue;
            }

            if (current is IEnumerator nested)
            {
                stack.Push(nested);
                continue;
            }

            yield return current;
        }
        }
        finally
        {
            while (stack.Count > 0)
            {
                try { (stack.Pop() as IDisposable)?.Dispose(); }
                catch (Exception exception)
                {
                    profileException ??= exception.ToString();
                    errorCount++;
                    UnityEngine.Debug.LogException(exception, this);
                }
            }
        }
    }

    private IEnumerator RunProfile()
    {
        LogProfileStage("ensure-gameplay-run");
        bool operationalPlayer = HasCommandLineArgument("-performance-operational-world");
        if (operationalPlayer)
        {
            // Preparation is outside capture; leave CPU time for normal model startup/generation.
            int captureFrameRate = Application.targetFrameRate;
            Application.targetFrameRate = 60;
            string restoreSlot = Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_NATIVE_PROFILE_RESTORE_SLOT");
            try
            {
                if (string.IsNullOrWhiteSpace(restoreSlot)) yield return EnsurePreparedOperationalRun();
                else yield return EnsureRestoredOperationalRun(restoreSlot);
            }
            finally { Application.targetFrameRate = captureFrameRate; }
        }
        else yield return EnsureGameplayRun();
        LogProfileStage("wait-gameplay-ready");
        yield return WaitForGameplayReady();
        if (operationalPlayer)
        {
            string output = Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_REMEDIATION_OUTPUT");
            if (HasCommandLineArgument("-performance-render-smoke"))
            {
                Application.targetFrameRate = 60;
                yield return OperationalPlayerPerformanceCapture.RenderSmoke(output);
                yield break;
            }
            var scope = FindSceneComponent<DungeonRuntimeLifetimeScope>(SceneManager.GetActiveScene());
            if (!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_NATIVE_PROFILE_RESTORE_SLOT")))
            {
                yield return CaptureRestoredNativeCpu(scope.Container, output);
                yield break;
            }
            yield return OperationalPopulationPerformanceScenario.Run(scope.Container, output,
                (id, seconds) => OperationalPlayerPerformanceCapture.Capture(output, id, seconds,
                    scope.Container.Resolve<IGameSpeedController>(), scope.Container.Resolve<IDungeonGameSaveSlotService>()),
                id => OperationalPlayerPerformanceCapture.CaptureScreenshot(output, id));
            yield break;
        }
        BeginAiPerformanceCapture();
#if UNITY_EDITOR
        if (options.IsEditorProfile)
        {
            SetGameplayPaused(true);
            LogProfileStage("editor-gc-baseline");
            yield return measurementSession.CaptureEditorGcBaseline(report);
            UnpauseGameplay();
        }
#endif

        Stopwatch setupStopwatch = Stopwatch.StartNew();
        LogProfileStage("configure-world");
        yield return worldConfigurator.ConfigureMeasuredWorld();
        worldConfigurator.ApplyDiagnosticIsolation();
        setupStopwatch.Stop();
        report.setupMilliseconds = setupStopwatch.Elapsed.TotalMilliseconds;

        ResetAiPerformanceRecorder();
        UnpauseGameplay();
#if UNITY_EDITOR
        rawProfilerCollector.Begin(options);
#endif
        LogProfileStage("warmup");
        yield return WarmUp();
        LogProfileStage("capture");
        yield return measurementSession.Capture(options, report);
#if UNITY_EDITOR
        rawProfilerCollector.End();
#endif
        worldSummaryCollector.Capture(warningCount, errorCount, capturedMessages);
        LogProfileStage("capture-complete");
    }

    private void OnDestroy()
    {
        Application.logMessageReceived -= CaptureLog;
        worldConfigurator?.Dispose();
        worldConfigurator = null;
        measurementSession?.Dispose();
        rawProfilerCollector?.Dispose();
        RestoreFrameSettings();
        if (aiCaptureActive && aiCaptureScope != null)
        {
            aiCaptureScope.EndDetailedCapture();
            if (editorSlowTraceEnabled)
            {
                aiCaptureScope.EndSlowTrace();
            }

            aiCaptureActive = false;
            aiCaptureScope = null;
            editorSlowTraceEnabled = false;
        }
    }

    private static DungeonGameplayPerformanceProbe CreateProbe(
        GameplayPerformanceOptions requestedOptions,
        bool enableSlowTrace)
    {
        GameObject host = new GameObject(nameof(DungeonGameplayPerformanceProbe));
        DontDestroyOnLoad(host);
        DungeonGameplayPerformanceProbe probe =
            host.AddComponent<DungeonGameplayPerformanceProbe>();
        probe.options = requestedOptions
            ?? throw new ArgumentNullException(nameof(requestedOptions));
        probe.editorSlowTraceEnabled = enableSlowTrace;
        return probe;
    }

    private void BeginAiPerformanceCapture()
    {
        if (aiCaptureActive || options?.IsEditorProfile != true)
        {
            return;
        }

        Scene scene = SceneManager.GetActiveScene();
        DungeonRuntimeLifetimeScope scope =
            FindSceneComponent<DungeonRuntimeLifetimeScope>(scene);
        aiCaptureScope = scope?.Container
            ?.Resolve<ICharacterAiPerformanceCaptureScope>()
            ?? throw new InvalidOperationException(
                "The gameplay performance profile could not resolve its AI capture scope.");
        aiCaptureScope.BeginDetailedCapture();
        if (editorSlowTraceEnabled)
        {
            aiCaptureScope.BeginSlowTrace();
        }

        aiCaptureActive = true;
    }

    private IEnumerator EnsureGameplayRun()
    {
        if (SceneManager.GetActiveScene().name == GameplaySceneName)
        {
            yield break;
        }

        DungeonSceneNavigator navigator = ResolveSceneNavigator();
        if (!navigator.StartNewGameDirectForDebug(DungeonDifficulty.Normal))
        {
            throw new InvalidOperationException(
                "The normal new-run transition could not be started.");
        }

        float deadline = Time.realtimeSinceStartup + 90f;
        while (SceneManager.GetActiveScene().name != GameplaySceneName)
        {
            if (Time.realtimeSinceStartup >= deadline)
            {
                throw new TimeoutException("GameplayScene did not load within 90 seconds.");
            }

            yield return null;
        }
    }

    private IEnumerator EnsureRestoredOperationalRun(string slot)
    {
        if (Application.isEditor || !DungeonPersistencePaths.IsIsolatedVerification)
            throw new InvalidOperationException("Saved-world performance diagnosis requires an isolated Player.");
        if (!ResolveSceneNavigator().LoadGame(slot))
            throw new InvalidOperationException("Saved-world CPU diagnosis could not request the normal slot load.");
        double deadline = Time.realtimeSinceStartupAsDouble + 90d;
        while (SceneManager.GetActiveScene().name != GameplaySceneName)
        {
            if (Time.realtimeSinceStartupAsDouble >= deadline)
                throw new TimeoutException("Saved-world CPU diagnosis did not reach GameplayScene within90 seconds.");
            yield return null;
        }
    }

    private static IEnumerator CaptureRestoredNativeCpu(IObjectResolver services, string output)
    {
        var speed = services.Resolve<IGameSpeedController>();
        speed.SetPaused(true);
        var actors = services.Resolve<ICharacterAiWorldRegistry>().Characters
            .Where(actor => actor != null && !actor.IsDead && actor.TryGetAbility(out AbilityWork _))
            .ToArray();
        if (actors.Length != OperationalPopulationPerformanceScenario.ConfiguredResidentCount
            || actors.Select(actor => actor.Identity.PersistentId).Distinct(StringComparer.Ordinal).Count() != actors.Length)
            throw new InvalidOperationException("Saved-world CPU diagnosis restored an unexpected resident cohort.");
        var beforePositions = actors.ToDictionary(actor => actor.Identity.PersistentId, actor => actor.GetNowXY(), StringComparer.Ordinal);
        var clock = services.Resolve<IGameClock>();
        var recorder = services.Resolve<ICharacterAiPerformanceRecorder>();
        var captureScope = services.Resolve<ICharacterAiPerformanceCaptureScope>();
        string id = "restored-" + actors.Length + "-4x";
        var outcomeDiagnostics = services.Resolve<IGameplayOutcomeDiagnosticsQuery>();
        var initialOutcomes = outcomeDiagnostics.GetDiagnostics();
        double warmupStarted = clock.Time;
        double warmupRealStarted = Time.realtimeSinceStartupAsDouble;
        try
        {
            speed.SetSpeed(4);
            speed.SetPaused(false);
            while (clock.Time - warmupStarted < 60d) yield return null;
            double warmupGameSeconds = clock.Time - warmupStarted;
            double warmupRealSeconds = Time.realtimeSinceStartupAsDouble - warmupRealStarted;
            bool captureAi = Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_OPERATIONAL_AI_PROFILE") == "1";
            if (captureAi) captureScope.BeginDetailedCapture();
            try
            {
                if (captureAi) recorder.Reset();
                yield return OperationalPlayerPerformanceCapture.Capture(output, id, 60d, speed,
                    services.Resolve<IDungeonGameSaveSlotService>(), services);
                if (captureAi) File.WriteAllText(Path.Combine(output, id + "-ai-profile.json"),
                    Newtonsoft.Json.JsonConvert.SerializeObject(
                        recorder.CaptureReport(services.Resolve<ICharacterAiWorldRegistry>().Characters.Count),
                        Newtonsoft.Json.Formatting.Indented));
            }
            finally { if (captureAi) captureScope.EndDetailedCapture(); }
            int survivors = actors.Count(actor => actor != null && !actor.IsDead);
            var personaQueue = (LocalLlmRequestQueue)services.Resolve<ILocalLlmRuntimeProvider>().GetRequiredRuntime();
            File.WriteAllText(Path.Combine(output, "native-restored-cpu-result.json"),
                Newtonsoft.Json.JsonConvert.SerializeObject(new {
                    diagnosticCompleted = true, sourceSlot = Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_NATIVE_PROFILE_RESTORE_SLOT"),
                    residents = actors.Length, survivors, warmupGameSeconds, warmupRealSeconds,
                    movedResidents = actors.Count(actor => actor != null && beforePositions[actor.Identity.PersistentId] != actor.GetNowXY()),
                    gameTime = clock.Time, buildings = services.Resolve<IBuildingWorldQuery>().Buildings.Count(),
                    initialOutcomes,
                    finalOutcomes = outcomeDiagnostics.GetDiagnostics(),
                    outcomeConsolidation = services.Resolve<IGameplayOutcomeConsolidationPumpDiagnostics>().GetConsolidationPumpDiagnostics(),
                    personaQueueReadiness = personaQueue.CaptureReadiness(),
                    personaCanAdmit = personaQueue.CanAdmitTransient(LocalLlmRequestProfiles.Persona.Id),
                    queueDiagnostics = personaQueue.GetRequestDiagnosticsForDebug(),
                    personas = services.Resolve<ICharacterLifetimeQuery>().AllCharacters
                        .Where(actor => actor != null && actor.characterType == CharacterType.Customer)
                        .Select(actor => new {
                            id = actor.Identity.PersistentId, name = actor.Identity.DisplayName,
                            active = actor.PersonaRuntime.isActiveAndEnabled,
                            generated = actor.PersonaRuntime.HasGeneratedPersona,
                            pending = actor.PersonaRuntime.PersonaRequestInProgress,
                            admissionWait = actor.PersonaRuntime.IsWaitingForAdmission,
                            promptLength = actor.PersonaRuntime.LastPrompt?.Length ?? 0,
                            error = actor.PersonaRuntime.LastError,
                            narrative = actor.PersonaRuntime.CaptureGeneratedNarrative()
                        }).ToArray(),
                    scope = "Official existing saved world, fixed60game-second warmup and60real-second4x CPU capture; no population/need/supply/priority setup. Normal model startup and whole operation acceptance are separate."
                }, Newtonsoft.Json.Formatting.Indented));
            if (survivors != actors.Length)
                throw new InvalidOperationException("Saved-world CPU diagnosis lost a resident; evidence preserved.");
            yield return OperationalPlayerPerformanceCapture.CaptureScreenshot(output, id);
        }
        finally { speed.SetPaused(true); }
    }

    private IEnumerator EnsurePreparedOperationalRun()
    {
        if (Application.isEditor || !DungeonPersistencePaths.IsIsolatedVerification)
            throw new InvalidOperationException("Operational Player requires isolated persistence and a Player build.");
        if (!ResolveSceneNavigator().StartNewPreparation(DungeonDifficulty.Normal))
            throw new InvalidOperationException("Normal preparation transition was rejected.");
        double deadline = Time.realtimeSinceStartupAsDouble + 90;
        DungeonPreparationLifetimeScope preparationScope;
        while ((preparationScope = FindAnyObjectByType<DungeonPreparationLifetimeScope>())?.Container == null)
        {
            if (Time.realtimeSinceStartupAsDouble >= deadline)
                throw new TimeoutException("Operational Player preparation scene was not ready within90 seconds.");
            yield return null;
        }
        var services = preparationScope.Container;
        var preparation = services.Resolve<IStartPartyPreparationService>();
        CharacterSO owner = services.Resolve<IOwnerCandidateCatalog>().OwnerCandidates
            .Where(value => value != null).OrderBy(value => value.id).FirstOrDefault();
        if (owner == null || !preparation.Begin(owner, out string beginMessage))
            throw new InvalidOperationException("Operational Player could not begin the normal party preparation.");
        LogProfileStage("await-normal-party-generation");
        bool partialPreparationObserved = false;
        while (preparation.Members.Count != 3 || !preparation.Members.All(value => value.IsReadyToStart))
        {
            var selected = preparation.Members.Where(value => !value.IsOwner).ToArray();
            int readyStaff = selected.Count(value => value.IsReadyToStart);
            if (!partialPreparationObserved && readyStaff > 0 && readyStaff < selected.Length)
            {
                int prefetchCount = selected.Count(value => value.prefetchedSkillProgression != null);
                string output = Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_REMEDIATION_OUTPUT");
                File.WriteAllText(Path.Combine(output, "preparation-partial-ready.json"),
                    Newtonsoft.Json.JsonConvert.SerializeObject(new {
                        readyStaff, selectedStaff = selected.Length, prefetchCount,
                        seconds = Time.realtimeSinceStartupAsDouble,
                        scope = "Actual preparation state; no injected completion."
                    }, Newtonsoft.Json.Formatting.Indented));
                partialPreparationObserved = true;
                if (prefetchCount != 0)
                    throw new InvalidOperationException("Reroll prefetch started before the selected staff were prepared.");
            }
            if (Time.realtimeSinceStartupAsDouble >= deadline)
            {
                WriteOperationalPreparationTimeout(services, preparation);
                throw new TimeoutException("Normal asynchronous party generation was not ready within90 seconds.");
            }
            yield return null;
        }
        File.WriteAllText(Path.Combine(Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_REMEDIATION_OUTPUT"),
                "preparation-all-ready.json"), Newtonsoft.Json.JsonConvert.SerializeObject(new {
                    selectedStaff = preparation.Members.Count(value => !value.IsOwner),
                    readyStaff = preparation.Members.Count(value => !value.IsOwner && value.IsReadyToStart),
                    queueDiagnostics = services.Resolve<LocalLlmRequestQueue>().GetRequestDiagnosticsForDebug(),
                    prefetchCount = preparation.Members.Count(value => !value.IsOwner && value.prefetchedSkillProgression != null),
                    partialPreparationObserved, seconds = Time.realtimeSinceStartupAsDouble
                }, Newtonsoft.Json.Formatting.Indented));
        if (!preparation.TryCreatePreparedSnapshot(DungeonDifficulty.Normal, 17012026,
                out PreparedStartPartySnapshot snapshot, out string message))
            throw new InvalidOperationException("Normal party snapshot rejected: " + message);
        if (!services.Resolve<DungeonSceneNavigator>().StartPreparedNewGame(snapshot))
            throw new InvalidOperationException("Normal prepared party launch was rejected.");
        while (SceneManager.GetActiveScene().name != GameplaySceneName)
        {
            if (Time.realtimeSinceStartupAsDouble >= deadline)
                throw new TimeoutException("Prepared operational GameplayScene did not load within90 seconds.");
            yield return null;
        }
    }

    private static void WriteOperationalPreparationTimeout(
        IObjectResolver services, IStartPartyPreparationService preparation)
    {
        var generator = services.Resolve<ICharacterSkillGenerationService>() as ICharacterSkillGenerationDiagnostics;
        var queue = services.Resolve<LocalLlmRequestQueue>();
        string output = Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_REMEDIATION_OUTPUT");
        File.WriteAllText(Path.Combine(output, "operational-preparation-timeout.json"),
            Newtonsoft.Json.JsonConvert.SerializeObject(new {
                scene = SceneManager.GetActiveScene().name,
                splashFinished = UnityEngine.Rendering.SplashScreen.isFinished,
                width = Screen.width, height = Screen.height,
                phase = preparation.Phase.ToString(),
                pendingRequestCount = generator?.PendingRequestCount,
                generationDiagnostic = generator?.LastDiagnostic,
                providerCircuitOpen = generator?.IsProviderCircuitOpen,
                providerCircuitTrips = generator?.ProviderCircuitTripCount,
                queue.QueuedCount, queue.RunningCount, queue.TimeoutCount,
                queue.LastError, queue.LastCompletionDiagnostic,
                queueDiagnostics = queue.GetRequestDiagnosticsForDebug(),
                queueEnabled = queue.enabled, queueObjectActive = queue.gameObject.activeInHierarchy,
                queue.HasConfiguredEndpoint, queue.IsBundledModelStarting, queue.IsBundledModelRunning,
                members = preparation.Members.Select(member => new {
                    member.Index, member.IsOwner, member.IsReadyToStart,
                    member.HasReadyFirstActive, member.HasFirstPassive, member.HasSelectedFirstActive,
                    drafts = member.Progression?.Drafts.Where(draft => draft != null).Select(draft => new {
                        kind = draft.kind.ToString(), draft.unlockLevel, draft.requestSubmitted,
                        draft.isReady, draft.permanentlyChosen,
                        presentationState = draft.presentationState.ToString(),
                        draft.presentationFailureCount, draft.presentationCorrection
                    }).ToArray()
                }).ToArray()
            }, Newtonsoft.Json.Formatting.Indented));
    }

    private static DungeonSceneNavigator ResolveSceneNavigator()
    {
        DungeonTitleLifetimeScope title =
            FindAnyObjectByType<DungeonTitleLifetimeScope>();
        if (title?.Container != null)
        {
            return title.Container.Resolve<DungeonSceneNavigator>();
        }

        DungeonPreparationLifetimeScope preparation =
            FindAnyObjectByType<DungeonPreparationLifetimeScope>();
        if (preparation?.Container != null)
        {
            return preparation.Container.Resolve<DungeonSceneNavigator>();
        }

        DungeonRuntimeLifetimeScope gameplay =
            FindAnyObjectByType<DungeonRuntimeLifetimeScope>();
        if (gameplay?.Container != null)
        {
            return gameplay.Container.Resolve<DungeonSceneNavigator>();
        }

        throw new InvalidOperationException(
            "The performance probe could not resolve a scene-scoped navigator.");
    }

    private IEnumerator WaitForGameplayReady()
    {
        float deadline = Time.realtimeSinceStartup + 90f;
        while (Time.realtimeSinceStartup < deadline)
        {
            Scene scene = SceneManager.GetActiveScene();
            DungeonRuntimeLifetimeScope scope = FindSceneComponent<DungeonRuntimeLifetimeScope>(scene);
            GridSystemManager gridSystem = FindSceneComponent<GridSystemManager>(scene);
            CharacterSpawner spawner = FindSceneComponent<CharacterSpawner>(scene);
            CharacterActor[] actors = FindSceneComponents<CharacterActor>(scene);
            bool infrastructureReady = scope != null
                && scope.Container != null
                && gridSystem != null
                && gridSystem.grid != null
                && spawner != null
                && spawner.characterPool != null;
            if (infrastructureReady && !playableRunSetupAttempted)
            {
                playableRunSetupAttempted = true;
                EnsurePlayableRun(scope);
                yield return null;
                actors = FindSceneComponents<CharacterActor>(scene);
            }

            bool hasReadyActor = options.IsEditorProfile
                ? actors.Any(actor =>
                    actor != null
                    && actor.gameObject.activeInHierarchy)
                : actors.Any(actor =>
                    actor != null
                    && actor.CurrentLifecycleState
                        == CharacterLifecycleState.Active);
            if (infrastructureReady && hasReadyActor)
            {
                yield return new WaitForSecondsRealtime(2f);
                yield break;
            }

            yield return null;
        }

        throw new TimeoutException(
            "The normal gameplay run did not finish initializing within 90 seconds.");
    }

    private void EnsurePlayableRun(DungeonRuntimeLifetimeScope scope)
    {
        IStartPartyPreparationService preparation =
            scope.Container.Resolve<IStartPartyPreparationService>();
        IOwnerRunManagerProvider ownerProvider =
            scope.Container.Resolve<IOwnerRunManagerProvider>();
        IPreparedStartPartyGameplayApplier applier =
            scope.Container.Resolve<IPreparedStartPartyGameplayApplier>();
        if (!ownerProvider.TryGetManager(out OwnerRunManager manager)
            || manager == null)
        {
            throw new InvalidOperationException(
                "The gameplay profile could not resolve the owner run manager.");
        }

        if (manager.CurrentOwnerActor != null)
        {
            return;
        }

        List<string> failures = new List<string>();
        int runSeed = 17012026;
        foreach (CharacterSO owner in manager.OwnerCandidates.Where(candidate => candidate != null))
        {
            if (!preparation.Begin(owner, out string beginMessage))
            {
                failures.Add($"{owner.characterName}: begin={beginMessage}");
                continue;
            }

            try
            {
                if (!preparation.TryCreatePreparedSnapshot(
                        DungeonDifficulty.Normal,
                        runSeed,
                        out PreparedStartPartySnapshot snapshot,
                        out string snapshotMessage))
                {
                    failures.Add($"{owner.characterName}: snapshot={snapshotMessage}");
                    continue;
                }

                if (applier.TryApply(snapshot, out string applyMessage))
                {
                    LogProfileStage(
                        $"prepared-run-applied:{owner.characterName}:{applyMessage}");
                    return;
                }

                failures.Add($"{owner.characterName}: apply={applyMessage}");
            }
            finally
            {
                preparation.Cancel();
            }
        }

        throw new InvalidOperationException(
            "The gameplay profile could not create a playable start party. "
            + string.Join(" | ", failures));
    }

    private void LogProfileStage(string stage)
    {
        UnityEngine.Debug.Log(
            $"GAMEPLAY_PERFORMANCE_PROFILE_STAGE {options?.ProfileId ?? "unconfigured"} "
            + $"{stage}",
            this);
    }

    private IEnumerator WarmUp()
    {
        int frames = Mathf.Max(1, options.WarmupFrames);
        for (int i = 0; i < frames; i++)
        {
            yield return null;
        }
    }

    private void ResetAiPerformanceRecorder()
    {
        Scene scene = SceneManager.GetActiveScene();
        DungeonRuntimeLifetimeScope scope =
            FindSceneComponent<DungeonRuntimeLifetimeScope>(scene);
        if (scope != null && scope.Container != null)
        {
            scope.Container.Resolve<ICharacterAiPerformanceRecorder>().Reset();
            scope.Container.Resolve<ICharacterDeprivationCommand>()
                .ResetDiagnostics();
        }
    }

    private IEnumerator FinishProfile()
    {
        if (finished)
        {
            yield break;
        }

        finished = true;
        worldSummaryCollector.Capture(warningCount, errorCount, capturedMessages);
        Directory.CreateDirectory(Path.GetDirectoryName(options.ReportPath)
            ?? DungeonPersistencePaths.Root);
        Directory.CreateDirectory(Path.GetDirectoryName(options.ScreenshotPath)
            ?? DungeonPersistencePaths.Root);
        File.WriteAllText(options.ReportPath, JsonUtility.ToJson(report, true));
        ScreenCapture.CaptureScreenshot(options.ScreenshotPath);
        UnityEngine.Debug.Log(
            $"GAMEPLAY_PERFORMANCE_PROFILE_COMPLETE {options.ProfileId} "
            + $"valid={report.valid} p95={report.frame.p95:F3}ms "
            + $"p99={report.frame.p99:F3}ms actors={report.actualActorCount} "
            + $"livestock={report.actualLivestockCount} "
            + $"buildings={report.actualBuildingCount} report={options.ReportPath}");

        yield return new WaitForSecondsRealtime(Mathf.Max(2f, options.HoldSeconds));
        RestoreFrameSettings();
#if UNITY_EDITOR
        if (options.IsEditorProfile)
        {
            UnityEditor.EditorApplication.isPlaying = false;
            yield break;
        }
#endif
        Application.Quit(report.valid ? 0 : 2);
    }

    private void UnpauseGameplay()
    {
        SetGameplayPaused(false);
    }

    private void SetGameplayPaused(bool paused)
    {
        Scene scene = SceneManager.GetActiveScene();
        DungeonRuntimeLifetimeScope scope = FindSceneComponent<DungeonRuntimeLifetimeScope>(scene);
        if (scope?.Container != null)
        {
            IGameSpeedController speedController =
                scope.Container.Resolve<IGameSpeedController>();
            speedController.SetSpeed(Mathf.Clamp(
                Mathf.RoundToInt(options.SimulationSpeed),
                1,
                5));
            speedController.SetPaused(paused);
        }

    }

    private static bool HasCommandLineArgument(string argument)
    {
        return Environment.GetCommandLineArgs().Any(value =>
            string.Equals(value, argument, StringComparison.OrdinalIgnoreCase));
    }

    private void CaptureLog(string condition, string stackTrace, LogType type)
    {
        if (type == LogType.Error
            || type == LogType.Assert
            || type == LogType.Exception)
        {
            errorCount++;
        }
        else if (type == LogType.Warning)
        {
            warningCount++;
        }

        if ((type == LogType.Warning
                || type == LogType.Error
                || type == LogType.Assert
                || type == LogType.Exception)
            && capturedMessages.Count < 20)
        {
            capturedMessages.Add($"{type}: {condition}");
        }
    }

    private void RestoreFrameSettings()
    {
        QualitySettings.vSyncCount = originalVSyncCount;
        Application.targetFrameRate = originalTargetFrameRate;
        Time.timeScale = originalTimeScale;
        Time.fixedDeltaTime = originalFixedDeltaTime;
    }


}
