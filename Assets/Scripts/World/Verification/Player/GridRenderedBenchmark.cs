#if DUNGEONSTORY_GRID_RENDERED_QA
using System;
using static DungeonStory.World.Presentation.GridFrameTelemetry;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using DungeonStory.World.Environment;
using DungeonStory.World.Industry;
using DungeonStory.World.Persistence;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using UnityEngine;
using UnityEngine.LowLevel;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;

namespace DungeonStory.World.Presentation
{
    [DefaultExecutionOrder(-1000)]
    public sealed partial class GridRenderedBenchmark : MonoBehaviour
    {
        private const int Width = 192, Height = 144, MinimumFrames = 1152;
        private const int ProductionLines = 8, NodesPerLine = 8;
        private const int ConstructionOrders = 18, InitialWood = 96;
        private const double WarmupSeconds = 5, MeasureSeconds = 12, BudgetMs = 1000.0 / 144;
        private const double CrowdGameLimit = 600, CrowdWallLimit = 300, CrowdSampleSeconds = 5;
        private const double WeatherMeasureSeconds = 180;
        private static readonly CellCoord Vented = new CellCoord(4, 0), Control = new CellCoord(6, 0);
        private static readonly Footprint Building = new Footprint(new[] { new CellCoord(0, 0), new CellCoord(1, 0) },
            OccupancyLayer.Structure, providesSupport: true, blocksMovement: true);
        private static Func<long> readAllocationBytes;
        [Serializable] private sealed class Run
        {
            public string renderTrial;
            public bool suppressWorldDraws, uiPanelAttached, playHudVisible, hudTabChecksPassed, scriptedGasIncidentEnabled;
            public bool developmentBuild, frameTimingStatsEnabled;
            public bool weatherStorm, profilerEnabledAtStart, profilerEnabledAtEnd;
            public bool naturalWater;
            public bool naturalPrecipitation;
            public bool drainage;
            public long drainageOutletUnits;
            public double precipitationRetainedRainAtStart, precipitationRetainedRainAtEnd;
            public long precipitationRoofObservedUnits;
            public double precipitationRoofObservedGameSeconds;
            internal long precipitationObservedRevision = -1;
            public long naturalWaterUnitsAtStart, naturalWaterUnitsAtEnd;
            public int gc0AtStart, gc1AtStart, gc2AtStart, gc0Collections, gc1Collections, gc2Collections;
            public long managedHeapBytesAtStart, managedHeapBytesAtEnd;
            public string weatherKindAtStart, weatherKindAtEnd;
            public string behaviorWorkload;
            public float weatherIntensityAtStart, weatherIntensityAtEnd;
            public float cameraCenterCellX, cameraCenterCellY, cameraOrthographicSize, cameraViewWidthCells;
            public int cameraDriftFrames;
            public double requestedMeasureSeconds, weatherOutdoorTemperature;
            public int hudResidentCards;
            public double hudCpuMeanMs, hudCpuP99Ms, colonyHudCpuMeanMs, colonyHudCpuP99Ms;
            public bool worldMapVisible;
            public int worldMapUiFrames;
            public int cameraMask, eligibleWorldRenderers;
            public int speed, frames, cameraFrames, overlayRefreshes, overlayCells, placements, sources, overBudgetFrames;
            public int framesOver1Ms, framesOver1_5Ms, framesOver2Ms;
            public int offscreenSampleFrame, offscreenTargetWidth, offscreenTargetHeight, offscreenViewportWidth, offscreenViewportHeight;
            public int measuredTargetCameraPasses, measuredOtherCameraPasses;
            public int[] changedEdges = new int[4];
            public int automaticProductionPlans;
            public int activeQuestsAtStart, activeQuestsAtEnd;
            public int industrialNodes, poweredProcessors, deliveredMealsStart, deliveredMealsMid, deliveredMealsEnd, sourceWaterStart, sourceWaterEnd;
            public int equippedResidents, equippedItems, automaticEquipmentPolicies;
            public ConstructionSample constructionStart, constructionMid, constructionEnd;
            public GridCrowdConstructionTrial.Snapshot crowdStart, crowdEnd;
            public GridCommissionedLines.Report commissionedLines;
            public GridSortingTrial.Report sortingPlant;
            public GridResidentRoutineTrial.Report residentRoutines;
            public GridDefenseTrial.Report defense;
            public GridCultivationLoad.Report preservation;
            public GridFireLoad.Report fire;
            public GridCustomerTrial.Report customers;
            public GridDiningTrial.Report dining;
            public long witnessCandidates, completedConversations, rumorTransfers, rumorDuplicateSkips, plunderWitnesses, plunderTransfers;
            public int peakVisibleConversationBubbles;
            public long haulPickupTrips;
            public int largestHaulPickup;
            public int medicalOrdersStarted, healthPatientsSymptomatic;
            public RaidRescueSample raidRescue;
            public int expectedCrowdOrders, authoredIngots, authoredSlag;
            public float authoredFumesPeak;
            public List<CrowdProgress> crowdProgress;
            public int[] industrialMealsGainedByLine;
            public double industrialCheckWallSeconds, longestCompletionGapWallSeconds, unityUnscaledSeconds, pendingFrameSeconds;
            public bool allSitesFinished, functionalValid = true, measurementValid = true;
            public List<string> validationErrors = new List<string>();
            public double constructionCpuMaxMs, constructionWarmupMaxMs;
            public double completedSitesPerWallSecond;
            public double measuredSeconds, meanFps, meanMs, p95Ms, p99Ms, maxMs, simulatedSeconds, actualSpeed;
            public double combinedGridCpuP99Ms, combinedGridCpuMaxMs, tickMaxMs, boundaryCommandMaxMs, gridViewRebuildMaxMs, gasOverlayMaxMs;
            public double facilityViewCpuP99Ms, offscreenCameraSubmitP99Ms = -1;
            public double batchModeUpdateP99Ms = -1;
            public int batchModeUpdateSampledFrames, batchModeUpdateFramesOver1Ms;
            public int deferredCrewDraws = -1, crewDrawsAfterDeferral = -1, lateCrewDraws = -1;
            public int deferredDefenseDraws = -1, defenseDrawsAfterDeferral = -1, lateDefenseDraws = -1;
            public int deferredFacilitySymbols, lateFacilitySymbols;
            public int workStepFrames, noWorkStepFrames;
            public double workStepFrameP99Ms, noWorkStepFrameP99Ms, workStepGridCpuP99Ms, noWorkStepGridCpuP99Ms;
            public ResidentWorkWindow residentWorkReference;
            public int combinedGridCpuOver1msFrames;
            public int workFramesOver1Ms;
            public double workFramesOver1MsTotalTickMs, workFramesOver1MsTotalFacilityViewMs;
            public int framesOver16_67ms;
            public double p999Ms;
            public int editedFrames;
            public double editedFrameGridCpuP99Ms;
            public long smokeTicks;
            public double qpcStartSeconds, qpcEndSeconds;
            public long stopwatchFrequency = Stopwatch.Frequency;
            public bool mainThreadJitAvailableAtStart;
            public List<FrameCapture> frameCaptures;
            public float smokeControl, smokeVented, toxic, light, temperature;
            public bool meets144MeanAndP99;
            public GridGcTelemetry.Summary gc;
        }
        [Serializable] private sealed class ResidentWorkWindow
        {
            public long routeSearches, completedWorkSteps;
            public int singleStepFrames, multipleStepFrames;
            public double singleStepWorldTickP99Ms, workFrameWorldTickP99Ms, workFrameGridCpuP99Ms;
        }
        [Serializable] private struct FrameCapture
        {
            public int unityFrame, measuredFrame, gc0Collections;
            public long intervalStartTicks, intervalEndTicks, completedWorkSteps, workStepDelta;
            public bool firstWorkStep, overBudget;
            public bool mainThreadJitAvailable;
            public int jitCompletedMethods, jitEndMethodCount, qaUpdateJitCompletedMethods;
            public double jitMs, qaUpdateJitMs, cameraSubmitMs;
            public double batchModeUpdateMs;
            public double frameMs, worldTickMs, constructionMs, residentScoreMs, residentStartInclusiveMs, residentExecutionMs;
            public double jobSelectionInclusiveMs, routeSearchInsideJobSelectionMs;
            // Route searches can occur inside a start, construction or another caller.
            // gridLateUpdateMs includes gridViewMs, explorationViewMs and sceneryMs. Camera lighting runs separately.
            public double gridLateUpdateMs, explorationViewMs, sceneryMs, cameraLightingMs;
            public double routeSearchMs, slowestStartMs, qaUpdateIncludingBoundaryMs, boundaryMs, gridViewMs, gasOverlayMs, facilityViewMs;
            public double crewDrawingMs, defenseDrawingMs, groundDrawingMs, symbolUploadMs, characterUploadMs, characterAnimationMs, shotEffectsMs, hudMs, colonyHudMs;
            public double facilityLayoutMs, facilityInventoryMs, facilityContentsMs, cropDrawingMs, fireDrawingMs;
            public long routeSearches, expandedNodes, startCalls, bedsideIntakeSearches;
            public string slowestStartActivity;
            public GridWorld.FrameWorkTimesForQa workPhases;
            public EnvironmentSimulation.ModuleTimeForQa[] environmentModules;
        }
        private static class MonoJitProbe
        {
            private static bool enabled;
            internal static long QpcFrequency { get; private set; }
            internal struct Sample
            {
                internal bool available;
                internal long ticks;
                internal int methods;
            }
#if UNITY_STANDALONE_WIN && ENABLE_MONO && !UNITY_EDITOR
            private static bool active;
            [DllImport("kernel32.dll")]
            private static extern bool QueryPerformanceFrequency(out long frequency);
            [DllImport("WorldFrameJitProbe", CallingConvention = CallingConvention.Cdecl)]
            private static extern int WorldFrameJitStart();
            [DllImport("WorldFrameJitProbe", CallingConvention = CallingConvention.Cdecl)]
            private static extern int WorldFrameJitRead(out long ticks, out int methods);
            [DllImport("WorldFrameJitProbe", CallingConvention = CallingConvention.Cdecl)]
            private static extern int WorldFrameJitDump([MarshalAs(UnmanagedType.LPWStr)] string path);
#endif
            internal static void Start(bool enable = true)
            {
                enabled = enable;
                if (!enabled) return;
#if UNITY_STANDALONE_WIN && ENABLE_MONO && !UNITY_EDITOR
                if (!File.Exists(Path.Combine(Application.dataPath, "Plugins/x86_64/WorldFrameJitProbe.dll"))) return;
                try
                {
                    if (!QueryPerformanceFrequency(out long frequency) || frequency <= 0) return;
                    QpcFrequency = frequency;
                    active = WorldFrameJitStart() == 1 && WorldFrameJitRead(out _, out _) == 1;
                }
                catch (Exception ex) when (ex is DllNotFoundException || ex is EntryPointNotFoundException || ex is BadImageFormatException)
                {
                    UnityEngine.Debug.LogWarning("Main-thread JIT telemetry unavailable: " + ex.Message);
                }
#endif
            }
            internal static Sample Read()
            {
                if (!enabled) return default;
                var sample = new Sample();
#if UNITY_STANDALONE_WIN && ENABLE_MONO && !UNITY_EDITOR
                if (active) sample.available = WorldFrameJitRead(out sample.ticks, out sample.methods) == 1;
#endif
                return sample;
            }
            internal static bool Dump(string path)
            {
                if (!enabled) return false;
#if UNITY_STANDALONE_WIN && ENABLE_MONO && !UNITY_EDITOR
                if (active)
                {
                    try { return WorldFrameJitDump(path) == 1; }
                    catch (EntryPointNotFoundException ex) { UnityEngine.Debug.LogWarning("JIT method list unavailable: " + ex.Message); }
                }
#endif
                return false;
            }
        }
        private struct FrameCounters
        {
            internal long score, start, execution, startCalls, routeTicks, searches, expandedNodes, jobSelection, jobSelectionRoute;
            internal int gc0;
            internal static FrameCounters Read(GridWorld world, bool sampleCollections)
            {
                var resident = world.Residents.Metrics;
                var route = world.Navigation.RouteCpu;
                var jobs = world.Construction.JobSelectionCpu;
                return new FrameCounters
                {
                    score = resident.ScoreTicks, start = resident.TargetPathTicks, execution = resident.ExecutionTicks,
                    startCalls = world.Residents.StartCalls, routeTicks = route.Ticks, searches = route.Searches,
                    expandedNodes = world.Navigation.ExpandedNodes, gc0 = sampleCollections ? GC.CollectionCount(0) : -1,
                    jobSelection = jobs.Ticks, jobSelectionRoute = jobs.RouteTicks
                };
            }
        }
        [Serializable] private sealed class ConstructionSample
        {
            public int workers, pendingSites, completedSites, storedWood, carriedWood, deliveredWood, consumedAtOpenSites;
        }
        [Serializable] private sealed class CrowdProgress
        {
            public double wallSeconds, gameSeconds, labourSeconds;
            public long deliveredUnits;
            public int completedSites, assignedSites, staffedBuildSites;
        }
        [Serializable] private sealed class Report
        {
            public bool completed;
            public bool terrainCostProbeOnly;
            public bool offscreenWorldCamera;
            public bool mainThreadJitMethodListWritten;
            public long jitQpcFrequency;
            public string error, unity, cpu, gpu, api, quality, os;
            public float renderScale;
            public int screenWidth, screenHeight, gridWidth = Width, gridHeight = Height;
            public int targetFrameRate, vSyncCount;
            public string displayMode;
            public double displayHz;
            public int isolatedCursorErrors, lastSpeed, lastPlayerFrame, lastCameraFrame, cameraFramesObserved, cameraPixelWidth, cameraPixelHeight;
            public double secondsSinceWarmupStart;
            public double budgetMs = BudgetMs, warmupMinimumSeconds = WarmupSeconds;
            public List<Run> runs = new List<Run>();
        }
        private readonly Report report = new Report();
        private readonly List<double> intervals = new List<double>(32768);
        private readonly List<double> combinedCpu = new List<double>(32768);
        private readonly List<long> facilityViewFrameTicks = new();
        private readonly List<long> offscreenSubmitFrameTicks = new();
        private readonly List<long> batchModeFrameTicks = new();
        private long lastBatchModeTicks = -1;
        private BatchModeTiming batchModeTiming;

        // Only add two markers to the current loop. Keep other systems' callbacks in place during installation and teardown.
        private sealed class BatchModeTiming
        {
            private long start, elapsed = -1;
            private void Begin() => start = Stopwatch.GetTimestamp();
            private void End() => elapsed = Stopwatch.GetTimestamp() - start;
            internal long Take() { long sample = elapsed; elapsed = -1; return sample; }

            internal bool ChangeMarkers(bool install)
            {
                var loop = PlayerLoop.GetCurrentPlayerLoop();
                var groups = loop.subSystemList;
                if (groups == null) return false;
                int index = Array.FindIndex(groups, group => group.type == typeof(UnityEngine.PlayerLoop.PostLateUpdate));
                if (index < 0 || groups[index].subSystemList == null) return false;
                var children = new List<PlayerLoopSystem>(groups[index].subSystemList);
                if (install)
                {
                    int phase = children.FindIndex(child => child.type == typeof(UnityEngine.PlayerLoop.PostLateUpdate.BatchModeUpdate));
                    if (phase < 0) return false;
                    children.Insert(phase, new PlayerLoopSystem { type = typeof(BatchModeTiming), updateDelegate = Begin });
                    children.Insert(phase + 2, new PlayerLoopSystem { type = typeof(BatchModeTiming), updateDelegate = End });
                }
                else if (children.RemoveAll(child => child.type == typeof(BatchModeTiming) &&
                    (child.updateDelegate == Begin || child.updateDelegate == End)) == 0) return false;
                loop.subSystemList = (PlayerLoopSystem[])groups.Clone();
                loop.subSystemList[index].subSystemList = children.ToArray();
                PlayerLoop.SetPlayerLoop(loop);
                return true;
            }
        }

        private void InstallBatchModeTiming()
        {
            var probe = new BatchModeTiming();
            if (probe.ChangeMarkers(true)) batchModeTiming = probe;
        }
        private readonly List<double> editedFrameCpu = new List<double>();
        private readonly List<int> workStepFrameIndices = new List<int>(8192);
        private GridWorldBehaviour host;
        private GridView view;
        private GridGasOverlay overlay;
        private readonly string[] processorIds = new string[ProductionLines], storeIds = new string[ProductionLines],
            reservoirIds = new string[ProductionLines], lampIds = new string[ProductionLines];
        private readonly int[] startMeals = new int[ProductionLines], midMeals = new int[ProductionLines];
        private BoundaryEdit[][] events;
        private Run run;
        private long warmupStart, measurementStart, lastFrame, initialSmokeRevision;
        private long previousWorkSteps;
        private readonly List<double> referenceSingleStepCpu = new(2048);
        private readonly List<double> referenceWorkFrameCpu = new(2048);
        private readonly List<double> referenceWorkFrameGridCpu = new(2048);
        private FrameCounters previousCounters;
        private int previousUnityFrame;
        private long previousQaUpdateTicks;
        private MonoJitProbe.Sample previousJit, previousQaEndJit;
        private double initialGasPending, initialWorkSeconds, initialFramePending;
        private int lastCameraFrame = -1, cameraFrames, initialRenders, initialRefreshes, eventIndex;
        private (int deferred, int afterDeferral, int late) crewDrawsAtStart;
        private (int deferred, int afterDeferral, int late) defenseDrawsAtStart;
        private double nextEdit;
        private string playerError;
        private bool done, crowd, extendedConstruction, industrialConstruction;
        private GridCommissionedLines commissioned;
        private GridSortingTrial sorting;
        private bool sortingConstruction, residentRoutines, foodShortage, bodyTrial, bodyInjury;
        private GridResidentRoutineTrial residents;
        private bool defenseTrial, residentDefenseBaseline;
        private GridDefenseTrial defense;
        private GridCultivationLoad preservationLoad;
        private GridFireLoad fireLoad;
        private bool customerTrial, pacedArrivals, restockTrial, escortTrial, healthTrial, raidRescueTrial;
        private GridCustomerTrial customers;
        private GridDiningTrial dining;
        private bool diningProfile;
        private double lastWorldTickMs;
        private GridFacilityView facilityView;
        private GridSandboxTools sandboxTools;
        private bool IncludeAuthoredLine => crowd && !extendedConstruction && !industrialConstruction && !sortingConstruction && !residentRoutines;
        private int PrebuiltLineCount => industrialConstruction || sortingConstruction ? 0 : ProductionLines;
        private double priorFrameUnscaledSeconds, nextCrowdSample, lastCompletionSeconds;
        private int lastPendingSites;
        private bool capturedProductionMidpoint;
        private bool isolatedPlayer;
        // Optional D3D11 diagnostic. The same Unity frame ID follows the camera onto the render thread.
        [DllImport("WorldRenderProbe", CallingConvention = CallingConvention.Cdecl)]
        private static extern IntPtr GetWorldRenderEvent();
        [DllImport("WorldRenderProbe", CallingConvention = CallingConvention.Cdecl)]
        private static extern int WorldMarkCamera(int frame);
        [DllImport("WorldRenderProbe", CallingConvention = CallingConvention.Cdecl)]
        private static extern int WorldDumpRender([MarshalAs(UnmanagedType.LPWStr)] string path);
        private IntPtr cameraEvent;
        private long cameraSubmitTicks;
        private RenderTexture cameraTarget;
        private RenderPipeline.StandardRequest cameraRequest;
        private GridFrameSpikeTrace spikeTrace;
        private bool compareWorldDraws, startWithoutDraws;
        private bool terrainAb;
        private bool mapLoad;
        private bool playHud, awaitingHudCapture, hudSelected, weatherStorm;
        private readonly List<InputDevice> suspendedBenchmarkDevices = new(2);
        private Vector3 benchmarkCameraPosition;
        private readonly List<double> hudTimes = new(), colonyHudTimes = new();
        private UIDocument mapDocument;
        private RenderTexture originalMapTarget;
        private Action<bool> repaintMap;
        private Action renderMap;
        private Action<Action<bool>, Action> setMapCallbacks;
        private int mapFrames, initialMapFrames, lastMapFrame = -1;
        private TerrainCostProbe terrainProbe;
        private int trialIndex, originalMask;
        private GridGcTelemetry gcTelemetry;
        private GridNativeThreadCapture nativeThreadCapture;
        private long updateStartBytes;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (Array.IndexOf(System.Environment.GetCommandLineArgs(), "-gridRenderedBenchmark") >= 0)
                new GameObject("Grid rendered benchmark").AddComponent<GridRenderedBenchmark>();
        }
        private void Awake()
        {
            isolatedPlayer = !string.IsNullOrWhiteSpace(System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_PROJECT_ROOT"));
            Application.logMessageReceived += OnLog;
            Camera.onPostRender += OnCamera;
            RenderPipelineManager.endCameraRendering += OnPipelineCamera;
        }
        private void OnDestroy()
        {
            nativeThreadCapture?.Dispose();
            gcTelemetry?.Dispose();
            setMapCallbacks?.Invoke(repaintMap, renderMap);
            if (mapDocument != null) mapDocument.panelSettings.targetTexture = originalMapTarget;
            terrainProbe?.Restore();
            spikeTrace?.RestoreLoop();
            batchModeTiming?.ChangeMarkers(false);
            if (cameraTarget != null) { cameraTarget.Release(); Destroy(cameraTarget); }
            Application.logMessageReceived -= OnLog;
            Camera.onPostRender -= OnCamera;
            RenderPipelineManager.endCameraRendering -= OnPipelineCamera;
            foreach (var device in suspendedBenchmarkDevices)
                if (device.added) InputSystem.EnableDevice(device);
            suspendedBenchmarkDevices.Clear();
        }
        private void OnLog(string message, string trace, LogType kind)
        {
            if (isolatedPlayer && kind == LogType.Error && message.StartsWith("<I> Failed to get cursor position:", StringComparison.Ordinal))
            {
                string native = message.TrimEnd('\r', '\n');
                if (native == "<I> Failed to get cursor position:\r\n이 작업에는 대화식 윈도우스테이션이 필요합니다."
                    || native == "<I> Failed to get cursor position:\r\nThis operation requires an interactive window station.")
                { report.isolatedCursorErrors++; return; }
            }
            if (kind == LogType.Exception || kind == LogType.Error || kind == LogType.Assert)
                playerError ??= message + "\n" + trace;
        }
        private void OnPipelineCamera(ScriptableRenderContext context, Camera camera)
        {
            OnCamera(camera);
            if (GridFrameTelemetry.Enabled && playHud && residentRoutines && !mapLoad && run != null && camera == host.WorldCamera &&
                (Mathf.Abs(camera.orthographicSize - run.cameraOrthographicSize) > .001f ||
                 (camera.transform.position - benchmarkCameraPosition).sqrMagnitude > .000001f)) run.cameraDriftFrames++;
            if (GridFrameTelemetry.Enabled && run != null && host != null && camera == host.WorldCamera && cameraTarget != null)
            {
                if (camera.targetTexture == cameraTarget) run.measuredTargetCameraPasses++;
                else run.measuredOtherCameraPasses++;
            }
            if ((!customerTrial && !diningProfile) || run == null || camera != host.WorldCamera || camera.targetTexture != cameraTarget) return;
            if (run.offscreenSampleFrame == 0)
            {
                run.offscreenSampleFrame = Time.frameCount;
                run.offscreenTargetWidth = camera.targetTexture.width;
                run.offscreenTargetHeight = camera.targetTexture.height;
                run.offscreenViewportWidth = camera.pixelWidth;
                run.offscreenViewportHeight = camera.pixelHeight;
            }
            customers?.ObserveCamera(host, facilityView);
            dining?.ObserveCamera(host, facilityView);
        }
        private void OnCamera(Camera camera)
        {
            if (host != null && camera == host.WorldCamera && lastCameraFrame != Time.frameCount)
            { cameraFrames++; lastCameraFrame = Time.frameCount; }
        }
        private void Start()
        {
            try
            {
                Require(SceneManager.GetActiveScene().name == "GridSandbox", "Wrong benchmark scene.");
                Require(SystemInfo.graphicsDeviceType != GraphicsDeviceType.Null, "A rendered Player is required.");
                Application.runInBackground = true;
                var args = System.Environment.GetCommandLineArgs();
                if (Array.IndexOf(args, "-gridUsePlayerDisplay") < 0)
                {
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
                    Platform.DesktopFramePacing.Suspend();
#endif
                    QualitySettings.vSyncCount = 0;
                    Application.targetFrameRate = Array.IndexOf(args, "-gridPace120") >= 0 ? 120 :
                        Array.IndexOf(args, "-gridPace144") >= 0 ? 144 : -1;
                }
                report.targetFrameRate = Application.targetFrameRate;
                host = FindFirstObjectByType<GridWorldBehaviour>();
                sandboxTools = host.GetComponent<GridSandboxTools>();
                view = host.GetComponent<GridView>(); overlay = host.GetComponent<GridGasOverlay>();
                report.unity = Application.unityVersion; report.os = SystemInfo.operatingSystem;
                report.cpu = SystemInfo.processorType; report.gpu = SystemInfo.graphicsDeviceName;
                report.api = SystemInfo.graphicsDeviceType.ToString();
                report.quality = QualitySettings.names[QualitySettings.GetQualityLevel()];
                var pipeline = GraphicsSettings.currentRenderPipeline;
                report.renderScale = pipeline == null ? 1 : (float)pipeline.GetType().GetProperty("renderScale").GetValue(pipeline);
                Require(Mathf.Approximately(report.renderScale, 1), "The benchmark requires 100% render scale.");
                if (Array.IndexOf(args, "-gridOffscreenCamera") >= 0)
                {
                    Require(isolatedPlayer, "Offscreen camera measurement requires the isolated Player.");
                    cameraRequest = new RenderPipeline.StandardRequest();
                    Require(RenderPipeline.SupportsRenderRequest(host.WorldCamera, cameraRequest), "The pipeline cannot render the world camera offscreen.");
                    cameraTarget = new RenderTexture(2560, 1440, 24, RenderTextureFormat.ARGB32);
                    Require(cameraTarget.Create(), "Failed to allocate the QHD camera target.");
                    cameraRequest.destination = cameraTarget;
                    report.offscreenWorldCamera = true;
                }
                playHud = Array.IndexOf(args, "-gridPlayHud") >= 0;
                if (playHud)
                {
                    Require(!Application.isBatchMode && cameraTarget == null, "Full HUD measurement requires an actual screen Player.");
                    // Keep desktop input from changing the camera or HUD during automated measurements.
                    // This affects only this QA Player's input devices; UI contract checks send UI events directly.
                    foreach (var device in new InputDevice[] { Keyboard.current, Mouse.current })
                        if (device != null && device.enabled) { suspendedBenchmarkDevices.Add(device); InputSystem.DisableDevice(device); }
                    var root = host.GetComponent<UIDocument>().rootVisualElement;
                    root.AddToClassList("play-hud");
                    root.Q("debug-tools").style.display = DisplayStyle.None;
                }
                extendedConstruction = Array.IndexOf(args, "-gridExtendedConstruction") >= 0;
                industrialConstruction = Array.IndexOf(args, "-gridIndustrialConstruction") >= 0;
                sortingConstruction = Array.IndexOf(args, "-gridSortingConstruction") >= 0;
                Require(!sortingConstruction || (!industrialConstruction && !extendedConstruction), "Choose one construction trial.");
                foodShortage = Array.IndexOf(args, "-gridFoodShortage") >= 0;
                residentRoutines = Array.IndexOf(args, "-gridResidentRoutines") >= 0;
                mapLoad = System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_WORLD_MAP_LOAD") == "1";
                report.offscreenWorldCamera = cameraTarget != null && !mapLoad;
                bodyTrial = Array.IndexOf(args, "-gridResidentBody") >= 0;
                bodyInjury = Array.IndexOf(args, "-gridBodyInjury") >= 0;
                defenseTrial = Array.IndexOf(args, "-gridDefense") >= 0;
                residentDefenseBaseline = Array.IndexOf(args, "-gridResidentDefenseBaseline") >= 0;
                Require(!CombatCompositionPerformanceInput.Requested || residentRoutines && defenseTrial && playHud && System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_NATURAL_WATER")=="1" && System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_AREA_DEFENSE")!="1" && System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_RAID_OBJECTIVES")!="1", "Demo combat composition requires resident/defense/HUD/natural-water with the ordinary defense workload.");
                Require(!residentDefenseBaseline || residentRoutines && defenseTrial, "The resident-defense baseline requires both actual workloads.");
                weatherStorm = Array.IndexOf(args, "-gridWeatherStorm") >= 0;
                Require(!weatherStorm || (playHud && residentRoutines && defenseTrial && cameraTarget == null),
                    "Weather storm measurement requires the actual resident-defense HUD screen.");
                bool fullLoopTrace = Array.IndexOf(args, "-gridSpikeTrace") >= 0 || Array.IndexOf(args, "-gridCompareWorldDraws") >= 0;
                var interactionMode = System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_FACILITY_INTERACTIONS");
                terrainAb = System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_TERRAIN_AB") == "1" ||
                    System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_TERRAIN_CHUNKS") == "1";
                report.terrainCostProbeOnly = terrainAb;
                Require(!terrainAb || (!Application.isEditor && isolatedPlayer && defenseTrial && residentRoutines &&
                    cameraTarget != null && string.IsNullOrEmpty(interactionMode)),
                    "Terrain A/B requires the normal isolated, offscreen resident-defense Player.");
                if (!string.IsNullOrEmpty(interactionMode))
                {
                    Require(isolatedPlayer && defenseTrial && cameraTarget != null,
                        "Facility interaction QA requires the isolated, offscreen resident defense Player.");
                    if (interactionMode == "fortress")
                    {
                        GridFrameTelemetry.SetCpuEnabled(true);
                        double TakeWorldMs()
                        {
                            long sample = GridFrameTelemetry.CpuTicks[(int)CpuPart.WorldTick];
                            GridFrameTelemetry.ResetCounters();
                            return sample * 1000.0 / Stopwatch.Frequency;
                        }
                        gameObject.AddComponent<GridSiegeBenchmark>().Initialize(host, cameraRequest, TakeWorldMs, () => playerError, Finish);
                        return;
                    }
                    if (interactionMode == "dining")
                    {
                        diningProfile = true;
                        if (!fullLoopTrace) InstallBatchModeTiming();
                        facilityView = host.GetComponent<GridFacilityView>();
                        Begin(3);
                        return;
                    }
                    if (interactionMode == "film-ward-care" || interactionMode == "film-ward-batch" || interactionMode == "film-ward-mixed")
                    {
                        var capture = gameObject.AddComponent<GridWardCareCapture>();
                        capture.Initialize(host, Path.GetDirectoryName(Application.consoleLogPath), () => playerError, Finish,
                            interactionMode);
                        return;
                    }
                    if (interactionMode == "film-rescue")
                    {
                        var capture = gameObject.AddComponent<GridRescueCapture>();
                        capture.Initialize(host, Path.GetDirectoryName(Application.consoleLogPath), () => playerError, Finish);
                        return;
                    }
                    if (interactionMode == "film-raid-schedule")
                    {
                        var capture = gameObject.AddComponent<GridRaidScheduleCapture>();
                        capture.Initialize(host, Path.GetDirectoryName(Application.consoleLogPath), () => playerError, Finish);
                        return;
                    }
                    if (interactionMode == "film-play-affinity")
                    {
                        var capture = gameObject.AddComponent<GridPlayAffinityCapture>();
                        capture.Initialize(host, Path.GetDirectoryName(Application.consoleLogPath), () => playerError, Finish);
                        return;
                    }
                    if (interactionMode == "film-rooms")
                    {
                        var capture = gameObject.AddComponent<GridRoomShopCapture>();
                        capture.Initialize(host, Path.GetDirectoryName(Application.consoleLogPath), () => playerError, Finish);
                        return;
                    }
                    if (interactionMode == "capture")
                    {
                        var capture = gameObject.AddComponent<GridFacilityInteractionCapture>();
                        capture.Initialize(host, Path.GetDirectoryName(Application.consoleLogPath), () => playerError, Finish);
                        return;
                    }
                    bool film = interactionMode == "film-arrivals";
                    restockTrial = interactionMode == "restock";
                    raidRescueTrial = interactionMode == "health-rescue-load";
                    healthTrial = interactionMode == "health" || raidRescueTrial;
                    escortTrial = interactionMode == "escort" || healthTrial;
                    pacedArrivals = film || interactionMode == "paced" || restockTrial || escortTrial;
                    if (film) gameObject.AddComponent<GridArrivalCapture>().Initialize(host, Finish);
                    Require(interactionMode == "load" || pacedArrivals, "Unknown facility interaction QA profile: " + interactionMode);
                    customerTrial = true;
                }
                Require(!defenseTrial || residentRoutines, "Defense requires the full resident workload.");
                Require(!residentRoutines || !extendedConstruction && !industrialConstruction && !sortingConstruction, "Choose one resident workload.");
                crowd = residentRoutines || sortingConstruction || industrialConstruction || extendedConstruction || Array.IndexOf(args, "-gridCrowdConstruction") >= 0;
                compareWorldDraws = Array.IndexOf(args, "-gridCompareWorldDraws") >= 0;
                Require(!defenseTrial || !compareWorldDraws, "Defense measurement requires the rendered world.");
                if (defenseTrial) facilityView = host.GetComponent<GridFacilityView>();
                startWithoutDraws = Array.IndexOf(args, "-gridReverseDrawOrder") >= 0;
                originalMask = host.WorldCamera.cullingMask;
                if (fullLoopTrace)
                    spikeTrace = new GridFrameSpikeTrace();
                else InstallBatchModeTiming();
                if (cameraTarget != null && spikeTrace != null &&
                    File.Exists(Path.Combine(Application.dataPath, "Plugins/x86_64/WorldRenderProbe.dll")))
                {
                    cameraEvent = GetWorldRenderEvent();
                    Require(cameraEvent != IntPtr.Zero, "Could not initialize the render-thread probe.");
                }
                MonoJitProbe.Start(System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_JIT_PROFILE") == "1" ||
                    System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_GC_PROFILE") == "1");
                report.jitQpcFrequency = MonoJitProbe.QpcFrequency;
                Begin(compareWorldDraws ? 4 : 3);
            }
            catch (Exception ex) { Finish(ex.ToString()); }
        }
        private void LateUpdate()
        {
            if (cameraTarget == null || done || run == null) return;
            if (mapLoad)
            {
                try
                {
                    // Match the actual full-screen map: the panel owns the target and the home camera is suspended.
                    Require(!host.HomePresentationVisible && !host.WorldCamera.enabled,
                        "The full-screen map must suspend the home camera.");
                    cameraSubmitTicks = 0;
                }
                catch (Exception ex) { Finish(ex.ToString()); }
                return;
            }
            var camera = host.WorldCamera;
            var screenRect = camera.rect;
            try
            {
                // The ordinary screen camera leaves room for the toolbar. Measure the entire QHD offscreen surface.
                if (customerTrial || diningProfile) camera.rect = new Rect(0, 0, 1, 1);
                int frame = Time.frameCount;
                if (cameraEvent != IntPtr.Zero)
                {
                    Require(WorldMarkCamera(frame) == 1, "Camera trace rejected the frame.");
                    GL.IssuePluginEvent(cameraEvent, frame + 1);
                }
                long start = Stopwatch.GetTimestamp();
                RenderPipeline.SubmitRenderRequest(host.WorldCamera, cameraRequest);
                cameraSubmitTicks = Stopwatch.GetTimestamp() - start;
                if (cameraEvent != IntPtr.Zero) GL.IssuePluginEvent(cameraEvent, -(frame + 1));
            }
            catch (Exception ex) { Finish(ex.ToString()); }
            finally { if (customerTrial || diningProfile) camera.rect = screenRect; }
        }
        private void VerifyOffscreenPixels()
        {
            var previous = RenderTexture.active;
            var thumbnail = RenderTexture.GetTemporary(160, 90, 0);
            var pixels = new Texture2D(160, 90, TextureFormat.RGB24, false);
            try
            {
                Graphics.Blit(cameraTarget, thumbnail);
                RenderTexture.active = thumbnail;
                pixels.ReadPixels(new Rect(0, 0, 160, 90), 0, 0);
                pixels.Apply();
                var colors = pixels.GetPixels32();
                Require(colors.Any(color => !color.Equals(colors[0])), "World camera returned a uniform image.");
                File.WriteAllBytes(Path.Combine(Path.GetDirectoryName(Application.consoleLogPath),
                    "offscreen-" + run.speed + "x.png"), pixels.EncodeToPNG());
            }
            finally
            {
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(thumbnail);
                Destroy(pixels);
            }
        }
        private void Begin(int speed)
        {
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_NATIVE_THREAD_CAPTURE") == "1")
            {
                nativeThreadCapture ??= new GridNativeThreadCapture();
                nativeThreadCapture.BeginRun();
            }
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_GC_PROFILE") == "1") gcTelemetry ??= new GridGcTelemetry();
            readAllocationBytes = gcTelemetry == null ? null : gcTelemetry.ReadAllocated;
            GridFrameTelemetry.SetAllocationReader(readAllocationBytes);
            run = new Run { speed = speed, developmentBuild = UnityEngine.Debug.isDebugBuild,
                frameTimingStatsEnabled = FrameTimingManager.IsFeatureEnabled(),
                weatherStorm = weatherStorm, requestedMeasureSeconds = weatherStorm ? WeatherMeasureSeconds : 0 };
            hudSelected = false; hudTimes.Clear(); colonyHudTimes.Clear();
            int frameCapacity = weatherStorm ? 320000 : 262144;
            hudTimes.Capacity = Math.Max(hudTimes.Capacity, frameCapacity); colonyHudTimes.Capacity = Math.Max(colonyHudTimes.Capacity, frameCapacity);
            facilityViewFrameTicks.Clear();
            offscreenSubmitFrameTicks.Clear();
            batchModeFrameTicks.Clear();
            // Reserve before warmup. Uncapped QHD crowd runs can produce over 160,000 intervals.
            int expectedFrames = weatherStorm ? frameCapacity : crowd ? 262144 : diningProfile ? 131072 : intervals.Capacity;
            if (weatherStorm)
            {
                workStepFrameIndices.Capacity = Math.Max(workStepFrameIndices.Capacity, frameCapacity);
                referenceSingleStepCpu.Capacity = Math.Max(referenceSingleStepCpu.Capacity, frameCapacity);
                referenceWorkFrameCpu.Capacity = Math.Max(referenceWorkFrameCpu.Capacity, frameCapacity);
                referenceWorkFrameGridCpu.Capacity = Math.Max(referenceWorkFrameGridCpu.Capacity, frameCapacity);
            }
            facilityViewFrameTicks.Capacity = Math.Max(facilityViewFrameTicks.Capacity, expectedFrames);
            if (cameraTarget != null) offscreenSubmitFrameTicks.Capacity = Math.Max(offscreenSubmitFrameTicks.Capacity, expectedFrames);
            if (batchModeTiming != null) batchModeFrameTicks.Capacity = Math.Max(batchModeFrameTicks.Capacity, expectedFrames);
            if (diningProfile)
            {
                dining = new GridDiningTrial();
                run.dining = dining.Results;
                dining.SetUp(host);
                report.gridWidth = host.World.Grid.Width;
                report.gridHeight = host.World.Grid.Height;
                run.placements = host.World.Grid.Placements.Count;
                measurementStart = 0;
                GridFrameTelemetry.SetCpuEnabled(false);
                warmupStart = Stopwatch.GetTimestamp();
                intervals.Clear();
                combinedCpu.Clear();
                UnityEngine.Debug.Log($"Dining benchmark warmup: {speed}x, {run.dining.residents} residents.");
                return;
            }
            // Each over-budget interval consumes at least BudgetMs of the measurement window.
            int capacity = Math.Max(MinimumFrames, (int)Math.Ceiling((crowd ? CrowdWallLimit : MeasureSeconds) * 1000 / BudgetMs));
            run.frameCaptures = new List<FrameCapture>(capacity + 2);
            commissioned = industrialConstruction ? new GridCommissionedLines() : null;
            sorting = sortingConstruction ? new GridSortingTrial() : null;
            run.behaviorWorkload = residentDefenseBaseline ? "resident-defense baseline; normal mixed duty/free-time; no scripted poison incident" : weatherStorm ? "authored midday work schedule; no leisure period" : "mixed duty/free-time cycle with scripted toxic gas";
            run.scriptedGasIncidentEnabled = residentRoutines && !residentDefenseBaseline;
            residents = residentRoutines ? new GridResidentRoutineTrial(foodShortage, bodyTrial, bodyInjury, requireLeisure: !weatherStorm, baseline: residentDefenseBaseline) : null;
            defense = defenseTrial ? new GridDefenseTrial(pacedArrivals, escortTrial, baseline: residentDefenseBaseline) : null;
            run.defense = defense?.Results;
            preservationLoad = GridCultivationLoad.Create(); run.preservation = preservationLoad?.Result;
            customers = customerTrial ? new GridCustomerTrial(pacedArrivals, restockTrial) : null;
            run.customers = customers?.Results;
            run.residentRoutines = residents?.Results;
            capturedProductionMidpoint = false;
            if (crowd)
            {
                run.expectedCrowdOrders = GridCrowdConstructionTrial.OrderCount(extendedConstruction);
                if (industrialConstruction) run.expectedCrowdOrders = GridCommissionedLines.OrderCount;
                if (sortingConstruction) run.expectedCrowdOrders = GridSortingTrial.OrderCount;
                if (defenseTrial) run.expectedCrowdOrders += defense.OrderCount;
                run.crowdProgress = new List<CrowdProgress>(64);
                intervals.Capacity = Math.Max(intervals.Capacity, weatherStorm ? frameCapacity : 131072);
                combinedCpu.Capacity = Math.Max(combinedCpu.Capacity, weatherStorm ? frameCapacity : 131072);
                editedFrameCpu.Capacity = Math.Max(editedFrameCpu.Capacity, 2048);
                nextCrowdSample = CrowdSampleSeconds;
                lastCompletionSeconds = 0;
            }
            if (compareWorldDraws)
            {
                run.suppressWorldDraws = (trialIndex == 1 || trialIndex == 2) != startWithoutDraws;
                run.renderTrial = $"trial-{trialIndex + 1}-" + (run.suppressWorldDraws ? "no-world" : "world");
                host.WorldCamera.cullingMask = run.suppressWorldDraws ? 0 : originalMask;
            }
            var terrain = new CellData(TerrainKind.Ground, CellArea.Interior);
            int actualWidth = residentRoutines ? Width + 32 : Width;
            int actualHeight = extendedConstruction ? Math.Max(Height, GridCrowdConstructionTrial.FloorAt(33) + GridCrowdConstructionTrial.FloorPitch) : Height;
            bool WorkshopBand(int y) => residentRoutines && y >= GridCrowdConstructionTrial.FirstFloor &&
                y < GridCrowdConstructionTrial.FloorAt(GridCrowdConstructionTrial.FloorCount - 1) + GridCrowdConstructionTrial.FloorPitch;
            CellCoord BackgroundCell(int x, int y) => new(WorkshopBand(y) && x < 32 ? x + Width : x, y);
            var world = CombatCompositionPerformanceInput.Requested ? CombatCompositionPerformanceInput.RequireInput().CreateWorld(actualWidth,actualHeight,terrain,speed) :
                IncludeAuthoredLine || residentRoutines ? host.Definition.CreateWorld(actualWidth, actualHeight, terrain, seed: 111) : new GridWorld(actualWidth, actualHeight, terrain);
            var layout = new List<BoundaryEdit>();
            var doors = new List<BoundaryCoord>(); var walls = new List<BoundaryCoord>();
            for (int x = 0; x < Width; x++)
            for (int y = 12; y <= actualHeight; y += 12)
            {
                var cell = BackgroundCell(x, y);
                layout.Add(Edit(cell.X, cell.Y, BoundaryAxis.Horizontal, y == actualHeight ? BoundaryKind.Roof : BoundaryKind.Floor));
            }
            for (int x = 0; x <= Width; x += 24)
            for (int y = 0; y < actualHeight; y++)
            {
                bool inner = x > 0 && x < actualWidth;
                var point = BackgroundCell(x, y);
                if (defenseTrial && defense.IsApproachLane(point.X, point.Y)) continue;
                bool door = inner && y % 24 == 0;
                var edge = Edit(point.X, point.Y, BoundaryAxis.Vertical, door ? BoundaryKind.ClosedDoor : BoundaryKind.Wall);
                layout.Add(edge);
                if (door) doors.Add(edge.Edge);
                if (inner && y % 24 == 2) walls.Add(edge.Edge);
            }
            foreach (var cell in new[] { Vented, Control })
            {
                layout.Add(Edit(cell.X, 0, BoundaryAxis.Vertical, BoundaryKind.Wall));
                layout.Add(Edit(cell.X + 1, 0, BoundaryAxis.Vertical, BoundaryKind.Wall));
                layout.Add(Edit(cell.X, 1, BoundaryAxis.Horizontal, BoundaryKind.Roof));
            }
            // These platforms leave the original floor buildings and the edited doors/walls intact.
            for (int line = 0; line < PrebuiltLineCount; line++)
            {
                int x = 8 + 24 * line;
                for (int dx = 0; dx < 5; dx++)
                    layout.Add(Edit(x + dx, 6, BoundaryAxis.Horizontal, BoundaryKind.Floor));
                for (int dx = 1; dx <= 3; dx++)
                    layout.Add(Edit(x + dx, 5, BoundaryAxis.Horizontal, BoundaryKind.Floor));
            }
            if (IncludeAuthoredLine)
                for (int x = 12; x <= 14; x++) layout.Add(Edit(x, 110, BoundaryAxis.Horizontal, BoundaryKind.Floor));
            if (crowd) GridCrowdConstructionTrial.AppendFloors(layout, extendedConstruction);
            else for (int x = 1; x <= 22; x++) layout.Add(Edit(x, 8, BoundaryAxis.Horizontal, BoundaryKind.Floor));
            if (residentRoutines) GridResidentGasIncident.AppendRefugeFloors(layout);
            if (residentRoutines)
            {
                for (int y = GridCrowdConstructionTrial.FirstFloor; y < GridCrowdConstructionTrial.FloorAt(GridCrowdConstructionTrial.FloorCount - 1) + GridCrowdConstructionTrial.FloorPitch; y++)
                    layout.Add(Edit(0, y, BoundaryAxis.Vertical, BoundaryKind.Wall));
                for (int y = 0; y < actualHeight; y++) layout.Add(Edit(actualWidth, y, BoundaryAxis.Vertical, BoundaryKind.Wall));
            }
            defense?.AppendFloors(layout, actualWidth, world);
            customers?.AppendFloors(layout);
            // Relocated background edges can meet an existing wall. Submit one deliberate value per edge.
            var uniqueLayout = new Dictionary<BoundaryCoord, CellBoundary>();
            foreach (var edit in layout) uniqueLayout[edit.Edge] = edit.Value;
            layout.Clear(); foreach (var edit in uniqueLayout) layout.Add(new BoundaryEdit(edit.Key, edit.Value));
            Require(world.TryChangeBoundaries(layout, out _, out var failure), "Layout rejected: " + failure);
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_NATURAL_WATER") == "1")
            {
                // Independent wet rooms keep the established work/defense workload intact.
                // Sources and gravity remain active while the 100 workers and 200 raiders run.
                var enclosure = new List<BoundaryEdit>();
                var points = new List<ResourceSites.ResourceSitePlacement>();
                for (int tank = 0; tank < 4; tank++)
                {
                    int x0 = 150 + tank * 9;
                    for (int x = x0; x < x0 + 7; x++)
                    {
                        enclosure.Add(Edit(x, 135, BoundaryAxis.Horizontal, BoundaryKind.Floor));
                        enclosure.Add(Edit(x, 142, BoundaryAxis.Horizontal, BoundaryKind.Roof));
                    }
                    for (int y = 135; y < 142; y++)
                    {
                        enclosure.Add(Edit(x0, y, BoundaryAxis.Vertical, BoundaryKind.Wall));
                        enclosure.Add(Edit(x0 + 7, y, BoundaryAxis.Vertical, BoundaryKind.Wall));
                    }
                    points.Add(new ResourceSites.ResourceSitePlacement("qa-water-" + tank, "qa-water-source", new CellCoord(x0 + 3, 140)));
                }
                Require(world.TryChangeBoundaries(enclosure, out _, out failure), "Liquid enclosure: " + failure);
                // The Demo combat input creates this same finite source owner with its catalog world.
                if(!CombatCompositionPerformanceInput.Requested)
                    world.InitializeNaturalEnvironment(new Liquids.LiquidDefinition("water"), null,
                        new[] { new ResourceSites.ResourceSiteDefinition("qa-water-source", "water", 50, true) }, points);
                run.naturalWater = true;
                if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_WATER_CYCLE") == "1")
                {
                    // The baseline ceiling seals the entire map. Open only the sky above the
                    // four tank roofs so physical rain reaches those existing catchment surfaces.
                    var skyOpenings = new List<BoundaryEdit>();
                    for (int tank = 0; tank < 4; tank++)
                        for (int x = 150 + tank * 9; x < 157 + tank * 9; x++)
                            skyOpenings.Add(Edit(x, Height, BoundaryAxis.Horizontal, BoundaryKind.Open));
                    Require(world.TryChangeBoundaries(skyOpenings, out _, out var skyFailure),
                        "Water cycle sky openings rejected: " + skyFailure);
                    // Configure the same source tanks through the full public save contract. This
                    // adds no second liquid owner or initial volume to the existing fixture.
                    var saved = GridWorldPersistence.CaptureForSceneReload(world);
                    Require(saved.naturalEnvironment != null, "Water cycle requires the natural water fixture.");
                    if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_MANUAL_WATER") == "1")
                        saved.naturalEnvironment.naturalDrinkingWater = "water";
                    saved.naturalEnvironment.hasPrecipitation = true;
                    saved.naturalEnvironment.rainUnitsPerSecond = .05;
                    saved.naturalEnvironment.snowUnitsPerSecond = .05;
                    saved.naturalEnvironment.meltTemperature = 0;
                    saved.naturalEnvironment.meltUnitsPerSecond = .1;
                    saved.naturalEnvironment.snowThicknessRatio = 5;
                    saved.naturalEnvironment.precipitation = "{\"version\":1,\"width\":" + Width +
                        ",\"height\":" + Height + ",\"overflow\":0,\"cells\":[]}";
                    saved.calendar = new Calendar.CalendarCheckpoint
                    {
                        enabled = true, elapsedSeconds = 90.25, secondsPerDay = 30, startHour = 0,
                        dailyTemperatureSwing = 0, nightLight = 69, dayLight = 70,
                        seasons = new[] { new Calendar.SavedCalendarSeason
                            { id = "qa-water-warm", name = "Warm water cycle", days = 30, temperature = 20, daylightHours = 12 } }
                    };
                    saved.weather = SavedWeatherProfile.Capture(new WeatherDefinition(73, 1440, 1440, 1440, 1, 1, 1, 1));
                    Require(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out var restoredWaterCycle, out var cycleFailure),
                        "Water cycle fixture restore failed: " + cycleFailure);
                    world = restoredWaterCycle;
                    Construction.WorkforceMovementSample.Track(world.Construction.Workforce);
                    Require(world.SurfacePrecipitation != null && world.Weather.Kind == WeatherKind.Rain &&
                        world.Weather.Intensity == 1 && world.Calendar.OutdoorTemperature == 20,
                        "Water cycle fixture must start with physical precipitation and full warm rain.");
                    run.naturalPrecipitation = true;
                    run.behaviorWorkload = "calendar work 17.5s / leisure 12.5s per 30s day; outdoor light 69-70, fixed temperature and physical warm rain; prior calendar-free baseline used work 18s / leisure 12s";
                    run.weatherKindAtStart = world.Weather.Kind.ToString();
                    run.weatherIntensityAtStart = world.Weather.Intensity;
                    run.weatherOutdoorTemperature = world.Calendar.OutdoorTemperature;
                }
                if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_DRAINAGE") == "1")
                {
                    // Use the same authored pump/outlet available in the construction menu.
                    // The fixture changes placement and levels through public commands only.
                    for (int tank = 0; tank < 4; tank++)
                    {
                        int x = 150 + tank * 9;
                        var drainFloor = new List<BoundaryEdit> { Edit(x - 1, 136, BoundaryAxis.Horizontal, BoundaryKind.Floor),
                            Edit(x, 136, BoundaryAxis.Horizontal, BoundaryKind.Floor),
                            Edit(x + 6, 136, BoundaryAxis.Horizontal, BoundaryKind.Floor),
                            Edit(x + 7, 135, BoundaryAxis.Horizontal, BoundaryKind.Floor) };
                        for (int y = 135; y < 142; y++) drainFloor.Add(Edit(x + 8, y, BoundaryAxis.Vertical, BoundaryKind.Wall));
                        Require(world.TryChangeBoundaries(drainFloor, out _, out failure), "Drainage catchment rejected: " + failure);
                        void Put(string id, string definition, int at) => Require(world.Facilities.TryPlaceForSetup(id, definition, new CellCoord(at, 136), 0, out var why), why);
                        Put("qa-drain-power-" + tank, "generator", x - 1);
                        Put("qa-drain-" + tank, "drainage-pump", x);
                        Require(world.Facilities.TrySetDrainageLevels("qa-drain-" + tank, .1, .02), "Drainage fixture levels rejected.");
                        for (int pipe = 1; pipe < 6; pipe++) Put("qa-drain-pipe-" + tank + "-" + pipe, "pipe", x + pipe);
                        Put("qa-drain-outlet-" + tank, "drainage-outlet", x + 6);
                    }
                    run.drainage = true;
                }
            }
            // The current sanitation service deposits real wastewater into the terrain.
            // An empty finite liquid world is required even when no natural lake fixture is selected.
            if (residentRoutines && world.Liquids == null)
                world.InitializeNaturalEnvironment(new Liquids.LiquidDefinition("water"), Array.Empty<Liquids.LiquidCellVolume>(),
                    Array.Empty<ResourceSites.ResourceSiteDefinition>(), Array.Empty<ResourceSites.ResourceSitePlacement>());
            events = new[] { Convert(doors, BoundaryKind.OpenDoor), Convert(doors, BoundaryKind.ClosedDoor),
                Convert(walls, BoundaryKind.Open), Convert(walls, BoundaryKind.Wall) };
            for (int y = 0; y < Height; y += 12)
            for (int x = 1; x < Width - 1; x += 4)
                Require(world.TryPlace(new PlacementRequest($"building-{x}-{y}", BackgroundCell(x, y), Building), out _, out failure),
                    "Building rejected: " + failure);
            // Start both speeds with the same dense smoke field using ordinary emissions outside the measured interval.
            var seed = new EnvironmentSource[Width * Height];
            for (int i = 0; i < seed.Length; i++)
                seed[i] = new EnvironmentSource(BackgroundCell(i % Width, i / Width), EnvironmentChannels.Smoke, 8);
            world.Tick(.25, new EnvironmentStepInputs(20, 70, seed));
            for (int line = 0; line < PrebuiltLineCount; line++)
            {
                int x = 8 + 24 * line;
                string Place(string definition, int dx, int y)
                {
                    string id = $"line-{line}-{definition}";
                    Require(world.Facilities.TryPlaceForSetup(id, definition, new CellCoord(x + dx, y), 0, out string error),
                        $"Industrial placement {id} failed: " + error);
                    Require(world.Facilities.TryGetSnapshot(id, out _), "Industrial placement missing: " + id);
                    return id;
                }
                reservoirIds[line] = Place("source-tank", 0, 6);
                Place("pipe", 1, 6);
                processorIds[line] = Place("processor", 2, 6);
                Place("belt", 3, 6);
                storeIds[line] = Place("warehouse", 4, 6);
                Place("generator", 1, 5);
                Place("wire", 2, 5);
                lampIds[line] = Place("lamp", 3, 5);
                Require(world.Facilities.TryFillFluid(reservoirIds[line], "water", 1024), "Could not fill " + reservoirIds[line]);
            }
            if (IncludeAuthoredLine)
            {
                Require(world.Facilities.TryPlaceForSetup("trial-generator", "wood-generator", new CellCoord(12, 110), 0, out var powerError), powerError);
                Require(world.Facilities.TryPlaceForSetup("trial-kiln", "smelting-kiln", new CellCoord(13, 110), 0, out var kilnError), kilnError);
            }
            run.industrialNodes = world.Facilities.Snapshots.Count;
            Require(run.industrialNodes == PrebuiltLineCount * NodesPerLine + (IncludeAuthoredLine ? 2 : 0) +
                (run.drainage ? 4 * 8 : 0), "Industrial layout is incomplete.");
            run.placements = world.Grid.Placements.Count;
            if (crowd) GridCrowdConstructionTrial.Setup(world, extendedConstruction, industrialConstruction, sortingConstruction, defense, healthTrial);
            else SetupSmallConstruction(world);
            residents?.SetUpResidentFacilities(world);
            if (Array.IndexOf(System.Environment.GetCommandLineArgs(), "-gridNaturalResources") >= 0)
            {
                for (int i = 0; i < 8; i++)
                    Require(world.Construction.Ground.TryAddNode(new CellCoord(36 + i * 4, 0), i % 3 == 1 ? "stone" : "wood", 12),
                        "Could not place the authored natural-resource presentation load.");
            }
            preservationLoad?.Setup(world);
            fireLoad = GridFireLoad.Create(world); run.fire = fireLoad?.Result;
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_EQUIPPED_RESIDENTS") == "1")
            {
                Require(residents != null, "Equipment load requires the normal resident routine trial.");
                // Workers already exist here; routine enrolment starts after paused warmup.
                var people = world.Construction.Workforce.WorkerSnapshots;
                Require(people.Count == GridCrowdConstructionTrial.WorkerCount, "Equipment trial requires every spawned worker.");
                for (int person = 0; person < people.Count; person++)
                {
                    Require(world.TryGrantStartingEquipmentForSetup(people[person].Id, new[] { "equipment-item:clothing:underwear", "equipment-item:clothing:shirt" }), "Cannot configure the initial resident outfit.");
                    run.equippedResidents++; run.equippedItems += world.EquipmentQuery.ReadLoadout(people[person].Id).Count;
                }
                Require(run.equippedItems == people.Count * 2, "Every resident must actually wear both trial garments.");
                if(System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_EQUIPMENT_POLICIES")=="1")
                {
                    var actors=new string[people.Count];for(int i=0;i<people.Count;i++)actors[i]=people[i].Id;
                    Require(world.Equipment.TryAssignPolicy(actors,"outfitting-policy:workwear",.5,out var policyError),policyError);
                    foreach(var actor in actors)
                    {Require(world.EquipmentQuery.ReadPolicy(actor).PolicyId=="outfitting-policy:workwear","Missing automatic equipment policy.");run.automaticEquipmentPolicies++;}
                }
            }
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_AUTOMATIC_PRODUCTION_LOAD") == "1")
            {
                // Keep the same active industrial workload. Its available storage is the refill ceiling.
                int ceiling=world.Facilities.Snapshots.Sum(node=>node.Inventory.Capacity);
                foreach(string id in processorIds)
                {
                    Require(world.Facilities.TryGetSnapshot(id,out var processor),"Missing refill processor: "+id);
                    string recipe=processor.Definition.ProductionOptions[0].Key;
                    Require(world.Facilities.TrySetProductionPlan(id,recipe,ceiling-1,ceiling),"Cannot configure automatic production: "+id);
                    Require(world.Facilities.TryReadProductionPlan(id,recipe,out var plan) && plan.Refilling,"Refill workload must be active despite initial dining stock.");
                    run.automaticProductionPlans++;
                }
            }
            customers?.SetUp(world);
            if (raidRescueTrial)
            {
                run.raidRescue = new RaidRescueSample();
                Require(world.Facilities.TryPlaceForSetup(RaidRescueSample.Bed, "medical-bed", RaidRescueSample.BedCell,
                    0, out string wardError), "Rescue ward placement failed: " + wardError);
            }
            var sources = new List<EnvironmentSource>();
            for (int y = 0; y < Height; y += 24)
            for (int x = 0; x < Width; x += 24)
            {
                var cell = BackgroundCell(x + 2, y + 2);
                if (defenseTrial && defense.IsApproachLane(cell.X, cell.Y)) cell = new CellCoord(cell.X, cell.Y + 4);
                sources.Add(new EnvironmentSource(cell, EnvironmentChannels.Smoke, 8));
                sources.Add(new EnvironmentSource(cell, EnvironmentChannels.ToxicGas, 4));
                sources.Add(new EnvironmentSource(cell, EnvironmentChannels.Ventilation, 1));
                sources.Add(new EnvironmentSource(cell, EnvironmentChannels.Temperature, 12));
                sources.Add(new EnvironmentSource(cell, EnvironmentChannels.Light, 85, 3));
            }
            preservationLoad?.AppendSources(sources);
            if (CombatCompositionPerformanceInput.Requested)
            {
                // Explicit lighting input for the controlled operating hall. Keep the
                // ordinary light propagation/occlusion and rendered darkness enabled.
                // Background test sources are outside this hall; unfinished, unpowered
                // lamp construction orders cannot illuminate the resident/raid workload.
                for (int floor = 0; floor < GridCrowdConstructionTrial.FloorCount; floor++)
                    for (int x = 6; x < Width; x += 12)
                        sources.Add(new EnvironmentSource(new CellCoord(x, GridCrowdConstructionTrial.FloorAt(floor) + 1),
                            EnvironmentChannels.Light, 85, 9));
            }
            sources.Add(new EnvironmentSource(Vented, EnvironmentChannels.Smoke, .75f));
            sources.Add(new EnvironmentSource(Control, EnvironmentChannels.Smoke, .75f));
            sources.Add(new EnvironmentSource(Vented, EnvironmentChannels.Ventilation, .4f));
            var mapping = host.Coordinates;
            if (weatherStorm)
            {
                // Apply weather through the public save/restore boundary before warmup and enrolment.
                var saved = GridWorldPersistence.CaptureForSceneReload(world);
                saved.calendar = new Calendar.CalendarCheckpoint
                {
                    enabled = true, secondsPerDay = 86400, startHour = 12,
                    dailyTemperatureSwing = 0, nightLight = 25, dayLight = 90,
                    seasons = new[] { new Calendar.SavedCalendarSeason
                        { id = "winter", name = "겨울", days = 30, temperature = -8, daylightHours = 10 } }
                };
                saved.weather = SavedWeatherProfile.Capture(new WeatherDefinition(73, 1440, 1440, 1440, 1, 1, 1, 1));
                Require(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out var restored, out var weatherFailure),
                    "Weather fixture restore failed: " + weatherFailure);
                world = restored;
                Construction.WorkforceMovementSample.Track(world.Construction.Workforce);
                Require(world.Weather.Kind == WeatherKind.Snow && world.Weather.Intensity == 1,
                    "Winter fixture must begin in full snowstorm conditions.");
                run.weatherKindAtStart = world.Weather.Kind.ToString();
                run.weatherIntensityAtStart = world.Weather.Intensity;
                run.weatherOutdoorTemperature = world.Calendar.OutdoorTemperature;
            }
            host.ReplaceWorld(world, mapping, new EnvironmentStepInputs(20, 70, sources));
            report.gridWidth = world.Grid.Width; report.gridHeight = world.Grid.Height;
            defense?.CheckApproaches(world);
            PrepareExpansionHealthLoad();
            PrepareBlackSinewLoad();
            world = host.World;
            residents?.GasIncident?.Prepare(host.EnvironmentInputs);
            if (playHud) residents?.Enroll(host.World, run.naturalPrecipitation);
            if (CombatCompositionPerformanceInput.Requested)
            {
                world = residents.PrepareBodyHygieneInput(host.World);
                host.ReplaceWorld(world, mapping, host.EnvironmentInputs);
                Construction.WorkforceMovementSample.Track(world.Construction.Workforce);
                CombatCompositionPerformanceInput.RequireInput().ObserveWorld(world);
            }
            if (weatherStorm)
                foreach (var worker in host.World.Construction.Workforce.WorkerSnapshots)
                    Require(host.World.Calendar.Hour == 12 &&
                        host.World.Residents.ScheduleAt(worker.Id, 12) == Residents.ResidentScheduleSlot.Work,
                        "The fixed midday weather workload requires the authored work schedule.");
            var cameraCenter = new CellCoord(Width / 2, weatherStorm ? 96 : Height / 2);
            host.WorldCamera.transform.position = mapping.GetCellOriginWorld(cameraCenter) - mapping.Normal * 10;
            host.WorldCamera.orthographicSize = weatherStorm ? 96 * mapping.CellHeight : Height * mapping.CellHeight * .53f;
            benchmarkCameraPosition = host.WorldCamera.transform.position;
            run.cameraCenterCellX = cameraCenter.X; run.cameraCenterCellY = cameraCenter.Y;
            run.cameraOrthographicSize = host.WorldCamera.orthographicSize;
            run.cameraViewWidthCells = 2 * host.WorldCamera.orthographicSize * host.WorldCamera.aspect / mapping.CellWidth;
            host.SetSimulationSpeed(residentRoutines ? 0 : speed);
            if (mapLoad) OpenMap();
            overlay.ShowChannel(EnvironmentChannels.Smoke);
            run.sources = sources.Count;
            measurementStart = 0; nextEdit = .20; eventIndex = 0;
            GridFrameTelemetry.ResetCounters();
            GridFrameTelemetry.SetCpuEnabled(crowd);
            world.Construction.MeasureCpuForQa(crowd);
            warmupStart = Stopwatch.GetTimestamp();
            intervals.Clear();
            combinedCpu.Clear();
            editedFrameCpu.Clear();
            workStepFrameIndices.Clear();
            UnityEngine.Debug.Log($"Grid rendered benchmark warmup: {speed}x, {Width}x{Height}, {run.placements} placements, {run.sources} sources.");
        }

        private void OpenMap()
        {
            Require(cameraTarget != null && host.World.Campaign.Region != null, "Map workload requires the QHD target and a generated map.");
            if (mapDocument == null)
            {
                mapDocument = host.GetComponent<UIDocument>();
                originalMapTarget = mapDocument.panelSettings.targetTexture;
                mapDocument.panelSettings.targetTexture = cameraTarget;
                var runtime = typeof(UIDocument).Assembly.GetType("UnityEngine.UIElements.UIElementsRuntimeUtility", true);
                repaintMap = (Action<bool>)Delegate.CreateDelegate(typeof(Action<bool>), runtime.GetMethod("RepaintPanels", new[] { typeof(bool) }));
                renderMap = (Action)Delegate.CreateDelegate(typeof(Action), runtime.GetMethod("RenderOffscreenPanels", Type.EmptyTypes));
                var native = typeof(UIDocument).Assembly.GetType("UnityEngine.UIElements.UIElementsRuntimeUtilityNative", true);
                setMapCallbacks = (Action<Action<bool>, Action>)Delegate.CreateDelegate(typeof(Action<Action<bool>, Action>),
                    native.GetMethod("SetRenderingCallbacks", new[] { typeof(Action<bool>), typeof(Action) }));
                // Observe Unity's normal offscreen render callback. Calling RenderOffscreenPanels in
                // LateUpdate as well would submit the same panel twice when the native loop renders it.
                setMapCallbacks(repaintMap, ObserveMapRender);
            }
            var button = mapDocument.rootVisualElement.Q<Button>("world-map-open");
            Require(button != null, "Map workload requires the actual map button.");
            using (var evt = NavigationSubmitEvent.GetPooled()) { evt.target = button; button.SendEvent(evt); }
            Require(!host.HomePresentationVisible, "World map did not open.");
            mapFrames = 0;
        }

        private void ObserveMapRender()
        {
            try
            {
                renderMap();
                if (!done && run != null) { mapFrames++; lastMapFrame = Time.frameCount; }
            }
            catch (Exception ex) { Finish(ex.ToString()); }
        }

        private void CaptureMap()
        {
            var previous = RenderTexture.active;
            var pixels = new Texture2D(cameraTarget.width, cameraTarget.height, TextureFormat.RGB24, false);
            try
            {
                RenderTexture.active = cameraTarget; pixels.ReadPixels(new Rect(0,0,pixels.width,pixels.height),0,0); pixels.Apply();
                File.WriteAllBytes(Path.Combine(Path.GetDirectoryName(Application.consoleLogPath), "world-map-" + run.speed + "x.png"), pixels.EncodeToPNG());
            }
            finally { RenderTexture.active = previous; Destroy(pixels); }
        }
        private static void SetupSmallConstruction(GridWorld world)
        {
            var construction = world.Construction;
            Require(construction.TryAddSupply("lumber", new CellCoord(11, 8), InitialWood, out string stockError), stockError);
            Require(construction.TryDepositSupply("lumber", "wood", InitialWood), "Construction timber did not fit.");
            Require(construction.Workforce.TryAdd("west-builder", new CellCoord(10, 8), 4)
                && construction.Workforce.TryAdd("east-builder", new CellCoord(12, 8), 4), "Construction workers could not start.");
            for (int order = 0; order < ConstructionOrders; order++)
            {
                int distance = 2 + order / 2;
                int x = 11 + (order % 2 == 0 ? -distance : distance);
                Require(construction.TryStart("build-table-" + order, "table", new CellCoord(x, 8), 0, out string siteError), siteError);
            }
        }
        private static BoundaryEdit Edit(int x, int y, BoundaryAxis axis, BoundaryKind kind)
            => new BoundaryEdit(new BoundaryCoord(x, y, axis), new CellBoundary(kind));
        private static BoundaryEdit[] Convert(List<BoundaryCoord> edges, BoundaryKind kind)
            => edges.ConvertAll(edge => new BoundaryEdit(edge, new CellBoundary(kind))).ToArray();
        private void Update()
        {
            if (!done && run != null) nativeThreadCapture?.Tick(run.speed, measurementStart, Stopwatch.GetTimestamp(),
                host.World.Facilities.SimulatedSeconds - initialWorkSeconds);
            if (gcTelemetry == null) { UpdateBenchmark(); return; }
            updateStartBytes = readAllocationBytes();
            gcTelemetry.StartUpdate(updateStartBytes);
            try { UpdateBenchmark(); }
            finally { gcTelemetry.EndUpdate(readAllocationBytes() - updateStartBytes); }
        }
        private void UpdateBenchmark()
        {
            if (done || run == null || awaitingHudCapture) return;
            try
            {
                if (playerError != null) throw new InvalidOperationException(playerError);
                if (terrainProbe != null)
                {
                    if (terrainProbe.Tick(Stopwatch.GetTimestamp(), cameraSubmitTicks, lastCameraFrame)) Finish(null);
                    return;
                }
                if (diningProfile) { MeasureDining(); return; }
                var jit = MonoJitProbe.Read();
                long now = Stopwatch.GetTimestamp();
                if (crowd && measurementStart == 0)
                {
                    run.constructionWarmupMaxMs = Math.Max(run.constructionWarmupMaxMs, host.World.Construction.TakeCpuTicksForQa() * 1000.0 / Stopwatch.Frequency);
                    GridFrameTelemetry.ResetCounters();
                }
                double elapsed = (now - warmupStart) / (double)Stopwatch.Frequency;
                if (playHud && !hudSelected && elapsed > 1)
                {
                    var root = host.GetComponent<UIDocument>().rootVisualElement;
                    var roster = root.Q("colonist-cards");
                    Require(roster.childCount == 100, "Play HUD must show all 100 residents.");
                    var button = (Button)roster[0];
                    button.Focus();
                    using (var evt = NavigationSubmitEvent.GetPooled()) { evt.target = button; button.SendEvent(evt); }
                    hudSelected = true;
                }
                if (measurementStart == 0 && elapsed >= WarmupSeconds)
                {
                    if (playHud) Require(host.GetComponent<UIDocument>().rootVisualElement.Q("toolbar").ClassListContains("character-inspection"),
                        "Resident inspector must be open before measuring the play HUD.");
                    Require(Screen.width == 2560 && Screen.height == 1440, $"QHD required; got {Screen.width}x{Screen.height}.");
                    Require(mapLoad
                        ? lastMapFrame == Time.frameCount - 1 && !host.HomePresentationVisible && !host.WorldCamera.enabled && mapFrames > 64 && overlay.VisibleCells == 0
                        : lastCameraFrame == Time.frameCount - 1 && overlay.VisibleCells > 0,
                        $"Camera/overlay warmup: callbacks {cameraFrames}, last camera frame {lastCameraFrame}, player frame {Time.frameCount}, elapsed {elapsed:F2}s, overlay cells {overlay.VisibleCells}.");
                    if (cameraTarget != null)
                    {
                        VerifyOffscreenPixels();
                        if (customerTrial)
                            Require(run.offscreenSampleFrame > 0 && run.offscreenTargetWidth == 2560 && run.offscreenTargetHeight == 1440 &&
                                run.offscreenViewportWidth == 2560 && run.offscreenViewportHeight == 1440,
                                $"Offscreen camera target {run.offscreenTargetWidth}x{run.offscreenTargetHeight}, viewport {run.offscreenViewportWidth}x{run.offscreenViewportHeight}.");
                        now = Stopwatch.GetTimestamp();
                    }
                    if (IncludeAuthoredLine)
                    {
                        var industry = host.World.Facilities;
                        Require(industry.TryDepositItem("trial-generator", "wood", 2) && industry.TryDepositItem("trial-kiln", "wood", 5)
                            && industry.TryDepositItem("trial-kiln", "ore", 10), "Could not stock the authored production line.");
                    }
                    initialRenders = cameraFrames; initialMapFrames = mapFrames; initialRefreshes = overlay.RefreshCount;
                    initialSmokeRevision = host.World.Environment.GetChannelRevision(EnvironmentChannels.Smoke);
                    initialGasPending = host.World.Environment.GetPendingSeconds("gas");
                    initialWorkSeconds = host.World.Facilities.SimulatedSeconds;
                    initialFramePending = host.World.PendingFrameSeconds;
                    run.naturalWaterUnitsAtStart = host.World.Liquids?.TotalUnits ?? 0;
                    run.precipitationRetainedRainAtStart = host.World.SurfacePrecipitation?.RetainedRainUnits ?? 0;
                    if (crowd)
                    {
                        run.crowdStart = GridCrowdConstructionTrial.Capture(host.World, run.expectedCrowdOrders, true, defense);
                        RecordProgress(0, run.crowdStart);
                        lastPendingSites = run.crowdStart.pendingSites;
                        CheckRun(run.crowdStart.pausedWorkers == GridCrowdConstructionTrial.WorkerCount &&
                            lastPendingSites == run.expectedCrowdOrders && run.crowdStart.pickedUnits == 0 &&
                            run.crowdStart.walkedSteps == 0 && run.crowdStart.deliveredUnits == 0 && run.crowdStart.labourSeconds == 0,
                            "Residents or orders changed during paused warmup.", true);
                    }
                    else run.constructionStart = ReadConstruction();
                    for (int line = 0; line < PrebuiltLineCount; line++)
                    {
                        startMeals[line] = ReadFacility(storeIds[line]).Inventory.Count("meal");
                        run.deliveredMealsStart += startMeals[line];
                        run.sourceWaterStart += ReadFacility(reservoirIds[line]).FluidUnits;
                    }
                    GridFrameTelemetry.ResetCounters();
                    GridFrameTelemetry.SetCpuEnabled(true);
                    host.World.Construction.MeasureCpuForQa(true);
                    previousWorkSteps = host.World.CompletedWorkSteps;
                    previousCounters = FrameCounters.Read(host.World, !weatherStorm || gcTelemetry != null);
                    if (residents != null)
                    {
                        run.residentWorkReference = new ResidentWorkWindow();
                        referenceSingleStepCpu.Clear();
                        referenceWorkFrameCpu.Clear();
                        referenceWorkFrameGridCpu.Clear();
                    }
                    host.World.TakeFrameWorkTimesForQa(false);
                    host.World.MeasureAllocationsForQa(readAllocationBytes);
                    host.World.Environment.TakeModuleTimesForQa(false);
                    host.World.Residents.TakeSlowestStartForQa();
                    previousJit = MonoJitProbe.Read();
                    run.mainThreadJitAvailableAtStart = previousJit.available;
                    batchModeTiming?.Take();
                    if (defenseTrial)
                    {
                        crewDrawsAtStart = (facilityView.DeferredCrewDraws, facilityView.CrewDrawsAfterDeferral, facilityView.LateCrewDraws);
                        defenseDrawsAtStart = (facilityView.DeferredDefenseDraws, facilityView.DefenseDrawsAfterDeferral, facilityView.LateDefenseDraws);
                    }
                    run.profilerEnabledAtStart = UnityEngine.Profiling.Profiler.enabled;
                    if (weatherStorm)
                    {
                        run.gc0AtStart = GC.CollectionCount(0); run.gc1AtStart = GC.CollectionCount(1); run.gc2AtStart = GC.CollectionCount(2);
                        run.managedHeapBytesAtStart = GC.GetTotalMemory(false);
                        CheckRun(gcTelemetry != null || (!run.developmentBuild && !run.frameTimingStatsEnabled && !run.profilerEnabledAtStart),
                            "Weather acceptance requires an uninstrumented Release Player.", true);
                    }
                    now = Stopwatch.GetTimestamp();
                    measurementStart = lastFrame = now;
                    gcTelemetry?.Begin(run.speed, updateStartBytes);
                    run.qpcStartSeconds = now / (double)Stopwatch.Frequency;
                    priorFrameUnscaledSeconds = Time.unscaledDeltaTime;
                    if (crowd) GridCrowdConstructionTrial.ReleaseWorkers(host.World);
                    if (residentRoutines) host.SetSimulationSpeed(run.speed);
                    if (!playHud) residents?.Enroll(host.World, run.naturalPrecipitation);
                    if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_QUEST_LOAD") == "1")
                    {
                        Require(residents != null && processorIds.Length > 0, "Quest workload requires residents and an actual facility.");
                        string issuer = host.World.Construction.Workforce.WorkerSnapshots[0].Id;
                        foreach (string definition in new[] { "quest:produce-six-vases", "quest:decorate-dining-room" })
                        {
                            Require(host.World.TryOfferQuest(definition, issuer, processorIds[0], out var questReason), questReason);
                            var offered = host.World.Quests.ReadAll().Single(value => value.DefinitionKey == definition);
                            Require(host.World.QuestCommands.TryAccept(offered.InstanceKey, out questReason), questReason);
                        }
                        run.activeQuestsAtStart = host.World.Quests.ReadAll().Count(value => value.Status == Quests.QuestStatus.Active);
                        Require(run.activeQuestsAtStart == 2, "Both accumulated and current-room objectives must be active.");
                    }
                    fireLoad?.ConfigureEnrolledWorkers(host.World);
                    if (healthTrial) StartHealthTrial(host.World);
                    spikeTrace?.Begin(now);
                }
                else if (measurementStart != 0)
                {
                    ObservePhysicalRain();
                    ObserveExpansionMedicalLoad();
                    CollectCpu(now, jit);
                    previousJit = jit;
                    lastFrame = now;
                    double measured = (now - measurementStart) / (double)Stopwatch.Frequency;
                    residents?.Observe(host, measured, host.World.Facilities.SimulatedSeconds - initialWorkSeconds,
                        intervals[intervals.Count - 1], run.expectedCrowdOrders);
                    double game = host.World.Facilities.SimulatedSeconds - initialWorkSeconds;
                    double interval = intervals[intervals.Count - 1];
                    customers?.Observe(host, facilityView, game, interval, lastWorldTickMs);
                    bool canAdmitInvaders = customers == null || customers.ReadyForRaid;
                    if (canAdmitInvaders || restockTrial)
                        defense?.Observe(host.World, facilityView, game, interval, lastWorldTickMs, host.World.Grid.Width, canAdmitInvaders);
                    preservationLoad?.Observe(host.World, game);
                    fireLoad?.Observe(host.World, game);
                    if (terrainAb && host.World.Defense.ActiveCount == 200)
                    {
                        GridFrameTelemetry.SetCpuEnabled(false);
                        terrainProbe = new TerrainCostProbe(host, facilityView, cameraTarget);
                        return;
                    }
                    run.raidRescue?.Observe(host.World, game, lastWorldTickMs);
                    if (defense?.Objectives != null)
                        run.peakVisibleConversationBubbles = Math.Max(run.peakVisibleConversationBubbles, sandboxTools.VisibleConversationBubbles);
                    // The host consumes this frame's delta after the benchmark's Update.
                    run.unityUnscaledSeconds += priorFrameUnscaledSeconds;
                    priorFrameUnscaledSeconds = Time.unscaledDeltaTime;
                    if (!capturedProductionMidpoint && measured >= MeasureSeconds / 2)
                    {
                        capturedProductionMidpoint = true;
                        if (!crowd) run.constructionMid = ReadConstruction();
                        for (int line = 0; line < PrebuiltLineCount; line++)
                        {
                            midMeals[line] = ReadFacility(storeIds[line]).Inventory.Count("meal");
                            run.deliveredMealsMid += midMeals[line];
                        }
                    }
                    if (crowd && PrebuiltLineCount > 0 && measured >= MeasureSeconds && run.industrialMealsGainedByLine == null)
                        CaptureIndustrialWindow(measured);
                    if (crowd ? CrowdWindowFinished(measured) : measured >= MeasureSeconds && intervals.Count >= MinimumFrames)
                    {
                        End(measured);
                        if (playHud) { awaitingHudCapture = true; host.SetSimulationSpeed(0); StartCoroutine(CapturePlayHud()); }
                        else NextRun();
                        return;
                    }
                }
                if (elapsed >= nextEdit)
                {
                    int kind = eventIndex++ % events.Length;
                    var edits = events[kind];
                    // Automatic door closing may already have applied the scheduled state.
                    // Keep the same number of real boundary edits using the current owner state.
                    for (int i = 0; i < edits.Length; i++)
                    {
                        var current = host.World.Grid.GetBoundary(edits[i].Edge);
                        if (!current.Equals(edits[i].Value)) continue;
                        var next = current.Kind == BoundaryKind.OpenDoor || current.Kind == BoundaryKind.ClosedDoor
                            ? current.WithDoorOpen(current.Kind == BoundaryKind.ClosedDoor)
                            : new CellBoundary(current.Kind == BoundaryKind.Open ? BoundaryKind.Wall : BoundaryKind.Open);
                        edits[i] = new BoundaryEdit(edits[i].Edge, next);
                    }
                    bool applied;
                    GridChange change;
                    GridFailure failure;
                    using (new CpuScope(CpuPart.BoundaryCommand))
                        applied = host.World.TryChangeBoundaries(edits, out change, out failure);
                    Require(applied, "Boundary command failed: " + failure);
                    Require(change.Boundaries.Count == edits.Length, "Boundary command did not change every requested edge.");
                    if (measurementStart != 0) run.changedEdges[kind] += change.Boundaries.Count;
                    nextEdit += .20;
                }
                if (measurementStart != 0)
                {
                    previousUnityFrame = Time.frameCount;
                    previousQaUpdateTicks = Stopwatch.GetTimestamp() - lastFrame;
                    previousQaEndJit = MonoJitProbe.Read();
                }
            }
            catch (Exception ex) { Finish(ex.ToString()); }
        }
        // Opt-in diagnostic only. Hidden variants never enter the normal acceptance Run list.
        private sealed class TerrainCostProbe
        {
            private readonly string[] Modes;
            private readonly int[] Sequence;
            private readonly UnityEngine.Tilemaps.TilemapRenderer[] chunkMaps;
            private readonly Vector3Int[] originalChunks;
            private readonly UnityEngine.Tilemaps.TilemapRenderer.Mode[] originalModes;
            private readonly RenderTexture target;
            private readonly GridWorldBehaviour host;
            private readonly GridFacilityView figures;
            private readonly Renderer[] terrain, backdrop, hallway;
            private readonly bool[] original;
            private readonly float speed;
            private readonly long started, workSteps;
            private readonly List<Sample> samples = new(32768);
            private long blockStarted, previous;
            private int block;
            private bool restored;
            private struct Sample
            {
                internal int frame, block, mode;
                internal double frameMs, cameraSubmitMs;
            }
            [Serializable] private sealed class Summary
            {
                public string mode;
                public int block, frames;
                public double meanFrameMs, frameP50Ms, frameP95Ms, frameP99Ms;
                public double meanCameraSubmitMs, cameraSubmitP50Ms, cameraSubmitP99Ms;
            }
            [Serializable] private sealed class Result
            {
                public bool diagnosticOnly = true, acceptanceMeasurement = false, simulationPaused = true;
                public string definition = "Update-to-Update wall interval and preceding camera submission; 13 interleaved 1s blocks, first 150ms of each excluded. Backdrop excludes Subsoil. Hidden geometry is diagnostic only.";
                public int activeInvaders = 200, screenWidth, screenHeight, cameraWidth, cameraHeight;
                public int terrainRenderers, backdropRenderers, hallwayRenderers;
                public float priorSimulationSpeed;
                public long completedWorkSteps;
                public double elapsedSeconds;
                public Summary[] blocks, modes;
            }
            internal TerrainCostProbe(GridWorldBehaviour host, GridFacilityView figures, RenderTexture target)
            {
                this.host = host; this.figures = figures;
                this.target = target;
                var root = host.transform.Find("Home Dungeon/Dungeon Terrain");
                Require(root != null && root.Find("Background") != null && root.Find("Hallway") != null,
                    "Terrain cost probe requires the ordinary home terrain.");
                terrain = root.GetComponentsInChildren<Renderer>(true);
                backdrop = root.Find("Background").GetComponentsInChildren<Renderer>(true)
                    .Where(renderer => renderer.name != "Subsoil").ToArray();
                hallway = root.Find("Hallway").GetComponents<Renderer>();
                Require(terrain.Length > 0 && backdrop.Length > 0 && hallway.Length > 0,
                    "Terrain cost probe renderer groups are empty.");
                original = terrain.Select(renderer => renderer.forceRenderingOff).ToArray();
                bool chunks = System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_TERRAIN_CHUNKS") == "1";
                Modes = chunks ? new[] { "srp-64", "chunks-32", "chunks-64" } :
                    new[] { "all-shown", "no-backdrop", "no-hallway", "no-terrain" };
                Sequence = chunks ? new[] { 0, 1, 0, 2, 0, 2, 0, 1, 0 } : new[] { 0, 1, 0, 2, 0, 3, 0, 3, 0, 2, 0, 1, 0 };
                chunkMaps = chunks ? terrain.OfType<UnityEngine.Tilemaps.TilemapRenderer>()
                    .Where(renderer => renderer.name != "Doors").ToArray() : Array.Empty<UnityEngine.Tilemaps.TilemapRenderer>();
                originalChunks = chunkMaps.Select(renderer => renderer.chunkSize).ToArray();
                originalModes = chunkMaps.Select(renderer => renderer.mode).ToArray();
                speed = host.SimulationSpeed;
                workSteps = host.World.CompletedWorkSteps;
                started = blockStarted = previous = Stopwatch.GetTimestamp();
                host.SetSimulationSpeed(0);
            }
            internal bool Tick(long now, long cameraTicks, int cameraFrame)
            {
                Require(host.SimulationSpeed == 0 && host.World.CompletedWorkSteps == workSteps &&
                    host.World.Defense.ActiveCount == 200, "Terrain cost probe simulation changed while paused.");
                double scale = 1000.0 / Stopwatch.Frequency;
                // The interval belongs to the state rendered after the preceding Update.
                if ((previous - blockStarted) * scale >= 150)
                {
                    Require(cameraFrame == Time.frameCount - 1 && cameraTicks > 0 && figures.DrawnInvaderCount == 200,
                        "Terrain cost probe requires a rendered camera frame with all 200 invaders.");
                    samples.Add(new Sample { frame = Time.frameCount - 1, block = block, mode = Sequence[block],
                        frameMs = (now - previous) * scale, cameraSubmitMs = cameraTicks * scale });
                }
                previous = now;
                if ((now - blockStarted) * scale < 1000) return false;
                if (chunkMaps.Length > 0 && block >= 1 && block <= 3) Capture(Modes[Sequence[block]]);
                if (++block == Sequence.Length)
                {
                    Restore();
                    Write(now);
                    return true;
                }
                if (chunkMaps.Length > 0)
                {
                    int cells = Sequence[block] == 1 ? 32 : 64;
                    foreach (var renderer in chunkMaps)
                    {
                        renderer.mode = Sequence[block] == 0 ? UnityEngine.Tilemaps.TilemapRenderer.Mode.SRPBatch :
                            UnityEngine.Tilemaps.TilemapRenderer.Mode.Chunk;
                        renderer.chunkSize = new Vector3Int(cells, cells * DungeonTerrainView.TilesPerFloor, renderer.chunkSize.z);
                    }
                }
                else
                {
                    for (int i = 0; i < terrain.Length; i++) terrain[i].forceRenderingOff = original[i];
                    var hidden = Sequence[block] == 1 ? backdrop : Sequence[block] == 2 ? hallway :
                        Sequence[block] == 3 ? terrain : Array.Empty<Renderer>();
                    foreach (var renderer in hidden) renderer.forceRenderingOff = true;
                }
                // PNG readback/encoding and the deliberate renderer transition are outside samples.
                blockStarted = previous = Stopwatch.GetTimestamp();
                return false;
            }
            private void Capture(string name)
            {
                Require(target != null, "Terrain comparison requires the actual camera target.");
                var previousTarget = RenderTexture.active;
                var pixels = new Texture2D(target.width, target.height, TextureFormat.RGB24, false);
                try
                {
                    RenderTexture.active = target;
                    pixels.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0);
                    pixels.Apply();
                    File.WriteAllBytes(Path.Combine(Path.GetDirectoryName(Application.consoleLogPath),
                        "terrain-" + name + ".png"), pixels.EncodeToPNG());
                }
                finally { RenderTexture.active = previousTarget; Destroy(pixels); }
            }
            internal void Restore()
            {
                if (restored) return;
                restored = true;
                for (int i = 0; i < terrain.Length; i++) if (terrain[i]) terrain[i].forceRenderingOff = original[i];
                for (int i = 0; i < chunkMaps.Length; i++) if (chunkMaps[i])
                { chunkMaps[i].chunkSize = originalChunks[i]; chunkMaps[i].mode = originalModes[i]; }
                if (host) host.SetSimulationSpeed(speed);
            }
            private static Summary Summarize(IEnumerable<Sample> source, string mode, int block)
            {
                var rows = source.ToArray();
                Require(rows.Length > 0, "Terrain cost probe block has no samples.");
                var frames = rows.Select(row => row.frameMs).OrderBy(value => value).ToArray();
                var camera = rows.Select(row => row.cameraSubmitMs).OrderBy(value => value).ToArray();
                double At(double[] values, double fraction) => values[(int)Math.Ceiling(values.Length * fraction) - 1];
                return new Summary { mode = mode, block = block, frames = rows.Length,
                    meanFrameMs = frames.Average(), frameP50Ms = At(frames, .5), frameP95Ms = At(frames, .95), frameP99Ms = At(frames, .99),
                    meanCameraSubmitMs = camera.Average(), cameraSubmitP50Ms = At(camera, .5), cameraSubmitP99Ms = At(camera, .99) };
            }
            private void Write(long now)
            {
                var camera = host.WorldCamera;
                var result = new Result { screenWidth = Screen.width, screenHeight = Screen.height,
                    cameraWidth = camera.pixelWidth, cameraHeight = camera.pixelHeight,
                    terrainRenderers = terrain.Length, backdropRenderers = backdrop.Length, hallwayRenderers = hallway.Length,
                    priorSimulationSpeed = speed, completedWorkSteps = workSteps,
                    elapsedSeconds = (now - started) / (double)Stopwatch.Frequency,
                    blocks = Enumerable.Range(0, Sequence.Length).Select(index =>
                        Summarize(samples.Where(row => row.block == index), Modes[Sequence[index]], index)).ToArray(),
                    modes = Enumerable.Range(0, Modes.Length).Select(index =>
                        Summarize(samples.Where(row => row.mode == index), Modes[index], -1)).ToArray() };
                if (chunkMaps.Length > 0)
                    result.definition = "Same visible world; nine interleaved SRP64/Chunk32/Chunk64 blocks, first 150ms excluded. PNG readback and transitions excluded. Diagnostic only; no geometry hidden. Doors unchanged.";
                string output = Path.GetDirectoryName(Application.consoleLogPath);
                File.WriteAllText(Path.Combine(output, "terrain-cost-probe.json"), JsonUtility.ToJson(result, true));
                using var csv = new StreamWriter(Path.Combine(output, "terrain-cost-probe.csv"));
                csv.WriteLine("unityFrame,block,mode,frameMs,cameraSubmitMs");
                foreach (var row in samples)
                    csv.WriteLine(FormattableString.Invariant($"{row.frame},{row.block},{Modes[row.mode]},{row.frameMs:R},{row.cameraSubmitMs:R}"));
            }
        }

        private System.Collections.IEnumerator CapturePlayHud()
        {
            yield return new WaitForEndOfFrame();
            Texture2D pixels = null;
            try
            {
                pixels = ScreenCapture.CaptureScreenshotAsTexture();
                Require(pixels != null && pixels.width == 2560 && pixels.height == 1440, "Full screen QHD capture failed.");
                File.WriteAllBytes(Path.Combine(Path.GetDirectoryName(Application.consoleLogPath), $"play-hud-{run.speed}x.png"), pixels.EncodeToPNG());
                VerifyHudTabs();
                awaitingHudCapture = false;
                NextRun();
            }
            catch (Exception ex) { Finish(ex.ToString()); }
            finally { if (pixels != null) Destroy(pixels); }
        }

        private void VerifyHudTabs()
        {
            var root = host.GetComponent<UIDocument>().rootVisualElement;
            var roster = root.Q("colonist-cards");
            Require(roster != null && roster.childCount > 1, "HUD validation requires two resident cards.");
            Submit((Button)roster[0]);
            foreach (string page in new[] { "health", "journal", "social", "needs", "equipment", "info" })
            {
                Submit(root.Q<Button>("inspect-tab-" + page));
                Require(root.Q("inspect-page-" + page).style.display.value == DisplayStyle.Flex, "HUD tab did not open: " + page);
                if (page == "health") Require(!string.IsNullOrWhiteSpace(root.Q<Label>("body-status").text), "Health tab must read the selected body immediately.");
                if (page == "needs") Require(root.Q("need-meters").childCount > 1, "Need meters must populate immediately.");
            }
            Submit((Button)roster[1]);
            Submit(root.Q<Button>("inspect-tab-health"));
            Require(!string.IsNullOrWhiteSpace(root.Q<Label>("body-status").text), "Health must refresh after selecting another resident.");
            Submit((Button)roster[0]);
            run.hudTabChecksPassed = true;

            void Submit(Button button)
            {
                Require(button != null && button.enabledInHierarchy, "HUD control is missing or disabled.");
                button.Focus();
                using var evt = NavigationSubmitEvent.GetPooled(); evt.target = button; button.SendEvent(evt);
            }
        }

        private void NextRun()
        {
            if (terrainAb) { Finish("Terrain cost probe did not reach 200 active invaders."); return; }
            if(CombatCompositionPerformanceInput.Requested)CombatCompositionPerformanceInput.RequireInput().WriteEvidence(host.World,run.speed);
            if (compareWorldDraws ? ++trialIndex < 4 : run.speed == 3) Begin(4);
            else Finish(report.runs.Any(r => !r.functionalValid || !r.measurementValid) ? "See per-run validationErrors." : null);
        }

        private void MeasureDining()
        {
            long now = Stopwatch.GetTimestamp();
            var world = host.World;
            if (measurementStart == 0)
            {
                if ((now - warmupStart) / (double)Stopwatch.Frequency < WarmupSeconds) return;
                Require(Screen.width == 2560 && Screen.height == 1440 && run.offscreenTargetWidth == 2560 &&
                    run.offscreenTargetHeight == 1440 && run.offscreenViewportWidth == 2560 && run.offscreenViewportHeight == 1440 &&
                    lastCameraFrame == Time.frameCount - 1, "A live QHD offscreen world camera is required for the dining workload.");
                VerifyOffscreenPixels();
                initialWorkSeconds = world.Facilities.SimulatedSeconds;
                initialRenders = cameraFrames;
                host.SetSimulationSpeed(run.speed);
                GridFrameTelemetry.ResetCounters();
                GridFrameTelemetry.SetCpuEnabled(true);
                batchModeTiming?.Take();
                measurementStart = lastFrame = Stopwatch.GetTimestamp();
                return;
            }

            double wall = (now - measurementStart) / (double)Stopwatch.Frequency;
            double game = world.Facilities.SimulatedSeconds - initialWorkSeconds;
            double ms = (now - lastFrame) * 1000.0 / Stopwatch.Frequency;
            lastFrame = now;
            intervals.Add(ms);
            CollectViewTimings();
            double cpu = (GridFrameTelemetry.CpuTicks[(int)CpuPart.WorldTick] + GridFrameTelemetry.CpuTicks[(int)CpuPart.BoundaryCommand] +
                GridFrameTelemetry.CpuTicks[(int)CpuPart.GridViewRebuild] + GridFrameTelemetry.CpuTicks[(int)CpuPart.GasOverlay]) * 1000.0 / Stopwatch.Frequency;
            combinedCpu.Add(cpu);
            double tickMs = GridFrameTelemetry.CpuTicks[(int)CpuPart.WorldTick] * 1000.0 / Stopwatch.Frequency;
            run.tickMaxMs = Math.Max(run.tickMaxMs, tickMs);
            GridFrameTelemetry.ResetCounters();
            if (ms > 1) run.framesOver1Ms++;
            if (ms > 1.5) run.framesOver1_5Ms++;
            if (ms > 2) run.framesOver2Ms++;
            if (ms > BudgetMs) run.overBudgetFrames++;
            if (ms > 16.67) run.framesOver16_67ms++;
            dining.Observe(world, game, ms, tickMs);
            if (world.Shops.TotalExited != GridDiningTrial.Orders && wall < 90) return;

            GridFrameTelemetry.SetCpuEnabled(false);
            run.measuredSeconds = wall;
            run.simulatedSeconds = game;
            run.actualSpeed = game / wall;
            run.frames = intervals.Count;
            SummarizeViewTimings();
            run.cameraFrames = cameraFrames - initialRenders;
            run.meanFps = run.frames / wall;
            run.meanMs = 1000 / run.meanFps;
            intervals.Sort();
            combinedCpu.Sort();
            run.p95Ms = intervals[(int)Math.Ceiling(.95 * run.frames) - 1];
            run.p99Ms = intervals[(int)Math.Ceiling(.99 * run.frames) - 1];
            run.p999Ms = intervals[(int)Math.Ceiling(.999 * run.frames) - 1];
            run.maxMs = intervals[run.frames - 1];
            run.combinedGridCpuP99Ms = combinedCpu[(int)Math.Ceiling(.99 * run.frames) - 1];
            run.combinedGridCpuMaxMs = combinedCpu[run.frames - 1];
            run.meets144MeanAndP99 = run.meanFps >= 144 && run.p99Ms <= BudgetMs;
            CheckRun(run.cameraFrames == run.frames && Math.Abs(run.actualSpeed - run.speed) < .05, "Dining camera or clock sample incomplete.", true);
            foreach (var failure in dining.Complete(world, game, wall)) CheckRun(false, failure);
            report.runs.Add(run);
            UnityEngine.Debug.Log($"Dining benchmark end: {run.speed}x, {run.dining.sales}/{GridDiningTrial.Orders} sales, {wall:F2}s, p99 {run.p99Ms:F3}ms.");
            NextRun();
        }
        private void ObservePhysicalRain()
        {
            if (!run.naturalPrecipitation || run.precipitationRoofObservedUnits > 0) return;
            var liquid = host.World.Liquids;
            if (run.precipitationObservedRevision == liquid.Revision) return;
            run.precipitationObservedRevision = liquid.Revision;
            // The roof edges are open: water can leave any one cell before the run ends.
            // Observe actual deposited water across the roofs, then stop sampling once proven.
            long units = 0;
            for (int tank = 0; tank < 4; tank++)
                for (int x = 150 + tank * 9; x < 157 + tank * 9; x++)
                    units += liquid.UnitsAt(new CellCoord(x, 142));
            run.precipitationRoofObservedUnits = units;
            if (units > 0) run.precipitationRoofObservedGameSeconds = host.World.Facilities.SimulatedSeconds - initialWorkSeconds;
        }
        private void RecordProgress(double measured, GridCrowdConstructionTrial.Snapshot snapshot)
        {
            if (IncludeAuthoredLine)
                run.authoredFumesPeak = Math.Max(run.authoredFumesPeak, Read("gas.metal-fumes", new CellCoord(13, 110)));
            run.crowdProgress.Add(new CrowdProgress { wallSeconds = measured, gameSeconds = host.World.Facilities.SimulatedSeconds - initialWorkSeconds,
                completedSites = snapshot.completedSites, deliveredUnits = snapshot.deliveredUnits, labourSeconds = snapshot.labourSeconds,
                assignedSites = snapshot.assignedSites, staffedBuildSites = snapshot.staffedBuildSites });
            CheckRun(snapshot.countsMatch && snapshot.materialsConserved, "Construction stock or site totals changed unexpectedly.");
        }
        [Serializable]
        private sealed class RaidRescueSample
        {
            internal const string Bed = "rescue-load-bed";
            // The medical bed is walkable. The middle stair connects this aisle to all ten workshop floors.
            internal static readonly CellCoord BedCell = new(12, 18);
            public string patient, carrier;
            public int startX, startY, activeAtInjury, activeAtArrival, patientArrivals, carrierHandovers, workStepFrames;
            public long deliveredBeforeInjury;
            public double injuryAt = -1, firstCarryAt = -1, arrivalAt = -1, overlapWorkStepWorldTickP99Ms;
            public bool carriedAwayFromInjury;
            private readonly List<double> workStepTicks = new(1024);
            private long lastStep;

            internal void Observe(GridWorld world, double game, double tickMs)
            {
                int active = world.Defense.ActiveCount;
                if (active == 0 || arrivalAt >= 0) return;
                if (patient == null)
                {
                    int shortest = int.MaxValue;
                    foreach (var w in world.Construction.Workforce.WorkerSnapshots)
                    {
                        if (w.DeliveredUnits <= 0 || w.Bag.CountedTotal != 0 || w.Escorting || w.Paused ||
                            !world.Residents.TryRead(w.Id, out var resident) || resident.UsingFacility || resident.Evacuating ||
                            !world.Bodies.TryReadVitals(w.Id, out var vitals) || vitals.IsDowned) continue;
                        int distance = Math.Abs(BedCell.X - w.Cell.X) + Math.Abs(BedCell.Y - w.Cell.Y);
                        if (distance < 3 || distance >= shortest) continue;
                        shortest = distance;
                        patient = w.Id;
                        startX = w.Cell.X; startY = w.Cell.Y;
                        deliveredBeforeInjury = w.DeliveredUnits;
                    }
                    Require(patient != null, "No eligible resident with prior deliveries at raid entry.");
                    Require(world.Bodies.TryReadPart(patient, "brain", out var brain) && brain.Health > 0 &&
                        world.Bodies.TryInjure(patient, brain.Id, brain.Health * .85) &&
                        world.Bodies.TryReadVitals(patient, out var injured) && injured.IsDowned,
                        "The actual injury did not incapacitate the selected worker.");
                    activeAtInjury = active;
                    injuryAt = game;
                    lastStep = world.CompletedWorkSteps;
                    return;
                }

                if (world.CompletedWorkSteps != lastStep)
                {
                    workStepTicks.Add(tickMs);
                    lastStep = world.CompletedWorkSteps;
                }
                if (!world.Medicine.TryReadRescue(patient, out var rescue)) return;
                if (rescue.Phase == RescuePhase.Carrying)
                {
                    Require(rescue.BedId == Bed && world.Construction.Workforce.TryReadWorker(patient, out var passenger) &&
                        world.Construction.Workforce.TryReadWorker(rescue.RescuerId, out var helper) && passenger.Cell == helper.Cell,
                        "Rescue carrier and patient lost their shared position or bed assignment.");
                    if (firstCarryAt < 0) firstCarryAt = game;
                    carrier = rescue.RescuerId;
                    if (world.Construction.Workforce.TryReadWorker(patient, out var location))
                        carriedAwayFromInjury |= location.Cell.X != startX || location.Cell.Y != startY;
                }
                if (rescue.Phase != RescuePhase.InBed) return;
                Require(rescue.BedId == Bed && world.Construction.Workforce.TryReadWorker(patient, out var admitted) &&
                    admitted.Cell == BedCell && carrier != null, "Admission did not follow observed transport to the bed.");
                arrivalAt = game;
                activeAtArrival = active;
                patientArrivals = CountRecord(patient, "병상 도착 · " + Bed);
                carrierHandovers = CountRecord(carrier, patient + " · 병상 인계");

                int CountRecord(string id, string text)
                {
                    int total = 0;
                    foreach (var row in world.Residents.GetRecentActivity(id))
                        if (row.Description.Contains(text)) total += row.Count;
                    return total;
                }
            }

            internal bool Completed()
            {
                workStepFrames = workStepTicks.Count;
                if (workStepFrames > 0)
                {
                    workStepTicks.Sort();
                    overlapWorkStepWorldTickP99Ms = workStepTicks[(int)Math.Ceiling(.99 * workStepFrames) - 1];
                }
                return deliveredBeforeInjury > 0 && activeAtInjury > 0 && activeAtArrival > 0 &&
                    firstCarryAt >= injuryAt && arrivalAt > firstCarryAt && carriedAwayFromInjury &&
                    patientArrivals == 1 && carrierHandovers == 1 && workStepFrames > 0;
            }
        }

        private void StartHealthTrial(GridWorld world)
        {
            var crew = world.Construction.Workforce.WorkerSnapshots;
            for (int i = 0; i < 16; i++)
            {
                if (i == 0 || i == 2) continue;
                string patient = crew[i].Id;
                Require(world.Bodies.TryReadPart(patient, "hand:left", out var hand), "Missing health trial slot.");
                Require(world.Bodies.TryInjure(patient, hand.Id, hand.MaxHealth * .55), "Failed to apply trial injury.");
                if (i != 1 && i != 3) continue;
                Require(world.Medicine.TryStart("surgery:wound-repair", crew[i-1].Id, patient, hand.Id, null, out var why), why);
                run.medicalOrdersStarted++;
            }
        }

        private bool CrowdWindowFinished(double measured)
        {
            int pending = host.World.Construction.SiteSnapshots.Count;
            if (lastPendingSites > 0)
                run.longestCompletionGapWallSeconds = Math.Max(run.longestCompletionGapWallSeconds, measured - lastCompletionSeconds);
            if (pending != lastPendingSites)
            {
                lastCompletionSeconds = measured;
                lastPendingSites = pending;
            }
            commissioned?.Observe(host.World);
            sorting?.Observe(host.World);
            bool finished = pending == 0 && (commissioned == null || commissioned.Functional) && (sorting == null || sorting.Functional);
            if (finished && residents != null) finished = residents.HasObservedAllFacilityCompletions(host.World);
            if (defense != null) finished &= defense.RaidFinished;
            // Keep the resident/defense comparison window fixed when combat happens
            // to finish early; otherwise different idle tails skew the percentiles.
            if (residents != null && defense != null &&
                host.World.Facilities.SimulatedSeconds - initialWorkSeconds < CrowdGameLimit) finished = false;
            if (fireLoad != null) finished &= fireLoad.MaintenanceReady;
            if (finished && defense?.Objectives != null) finished = host.World.Residents.JournalMetrics.PlunderTransfers > 0;
            if (preservationLoad != null)
            {
                double game = host.World.Facilities.SimulatedSeconds - initialWorkSeconds;
                if (game < 360 || !preservationLoad.Ready(host.World, game)) finished = false;
            }
            if (weatherStorm ? measured >= WeatherMeasureSeconds :
                finished || host.World.Facilities.SimulatedSeconds - initialWorkSeconds >= CrowdGameLimit || measured >= CrowdWallLimit) return true;
            if (measured >= nextCrowdSample)
            {
                if (healthTrial)
                {
                    int symptomatic = 0;
                    foreach (var worker in host.World.Construction.Workforce.WorkerSnapshots)
                    {
                        for (int i = 0; host.World.Bodies.TryReadIllness(worker.Id, i, out var condition); i++)
                            if (condition.Active) { symptomatic++; break; }
                    }
                    run.healthPatientsSymptomatic = Math.Max(run.healthPatientsSymptomatic, symptomatic);
                }
                RecordProgress(measured, GridCrowdConstructionTrial.Capture(host.World, run.expectedCrowdOrders, defense: defense));
                nextCrowdSample = (Math.Floor(measured / CrowdSampleSeconds) + 1) * CrowdSampleSeconds;
            }
            return false;
        }
        private FacilitySnapshot ReadFacility(string id)
        {
            if (host.World.Facilities.TryGetSnapshot(id, out var node)) return node;
            throw new InvalidOperationException("Missing industrial facility: " + id);
        }

        private void CaptureIndustrialWindow(double measured)
        {
            run.industrialMealsGainedByLine = new int[ProductionLines];
            run.industrialCheckWallSeconds = measured;
            for (int line = 0; line < PrebuiltLineCount; line++)
            {
                int gained = ReadFacility(storeIds[line]).Inventory.Count("meal") - startMeals[line];
                run.industrialMealsGainedByLine[line] = gained;
                CheckRun(gained > 0, $"Industrial line {line} delivered {gained} meals in the first {measured:F2}s.");
            }
        }
        private void CollectCpu(long now, MonoJitProbe.Sample jit)
        {
            const double milliseconds = 1000.0;
            double factor = milliseconds / Stopwatch.Frequency;
            var current = FrameCounters.Read(host.World, !weatherStorm || gcTelemetry != null);
            double intervalMs = (now - lastFrame) * milliseconds / Stopwatch.Frequency;
            intervals.Add(intervalMs);
            CollectViewTimings();
            double construction = host.World.Construction.TakeCpuTicksForQa() * factor;
            run.constructionCpuMaxMs = Math.Max(run.constructionCpuMaxMs, construction);
            double tick = GridFrameTelemetry.CpuTicks[(int)CpuPart.WorldTick] * factor, boundary = GridFrameTelemetry.CpuTicks[(int)CpuPart.BoundaryCommand] * factor;
            lastWorldTickMs = tick;
            double viewMs = GridFrameTelemetry.CpuTicks[(int)CpuPart.GridViewRebuild] * factor, overlayMs = GridFrameTelemetry.CpuTicks[(int)CpuPart.GasOverlay] * factor;
            run.tickMaxMs = Math.Max(run.tickMaxMs, tick); run.boundaryCommandMaxMs = Math.Max(run.boundaryCommandMaxMs, boundary);
            run.gridViewRebuildMaxMs = Math.Max(run.gridViewRebuildMaxMs, viewMs); run.gasOverlayMaxMs = Math.Max(run.gasOverlayMaxMs, overlayMs);
            double sum = tick + boundary + viewMs + overlayMs;
            // This Update precedes the host. Both the CPU timers and any completed work
            // steps since our previous Update belong to the interval ending at now.
            long completed = host.World.CompletedWorkSteps;
            long workStepDelta = completed - previousWorkSteps;
            spikeTrace?.Record(lastFrame, now, tick, boundary, viewMs, overlayMs, workStepDelta, cameraSubmitTicks);
            // Observe closes the existing resident reference window after this frame's CPU is collected.
            // Include the first work step and all route searches since the end of paused warmup.
            if (residents != null && !residents.HasReferenceWindow)
            {
                var window = run.residentWorkReference;
                window.routeSearches += current.searches - previousCounters.searches;
                window.completedWorkSteps += workStepDelta;
                if (workStepDelta > 0)
                {
                    referenceWorkFrameCpu.Add(tick);
                    referenceWorkFrameGridCpu.Add(sum);
                    if (workStepDelta == 1) referenceSingleStepCpu.Add(tick);
                    else window.multipleStepFrames++;
                }
            }
            double facilityViewMs = GridFrameTelemetry.CpuTicks[(int)CpuPart.FacilityView] * factor;
            if (intervalMs > 1 && workStepDelta > 0)
            {
                run.workFramesOver1Ms++;
                run.workFramesOver1MsTotalTickMs += tick;
                run.workFramesOver1MsTotalFacilityViewMs += facilityViewMs;
            }
            var slowest = host.World.Residents.TakeSlowestStartForQa();
            bool firstWorkStep = workStepDelta > 0 && workStepFrameIndices.Count == 0;
            bool capture = firstWorkStep || intervalMs > BudgetMs || (workStepDelta > 0 && sum > 1);
            var workPhases = host.World.TakeFrameWorkTimesForQa(capture || gcTelemetry != null);
            gcTelemetry?.RecordGame(workStepDelta, GridFrameTelemetry.AllocationBytes, workPhases);
            long intakeSearches = host.World.Medicine.TakeIntakeSearchesForQa();
            var environmentModules = host.World.Environment.TakeModuleTimesForQa(capture);
            if (capture)
            {
                bool jitAvailable = jit.available && previousJit.available && previousQaEndJit.available;
                double jitFactor = jitAvailable ? 1000.0 / MonoJitProbe.QpcFrequency : 0;
                run.frameCaptures.Add(new FrameCapture
                {
                    workPhases = workPhases, environmentModules = environmentModules, bedsideIntakeSearches = intakeSearches,
                    unityFrame = previousUnityFrame, measuredFrame = intervals.Count, firstWorkStep = firstWorkStep,
                    overBudget = intervalMs > BudgetMs, frameMs = intervalMs,
                    cameraSubmitMs = cameraSubmitTicks * factor, mainThreadJitAvailable = jitAvailable, jitEndMethodCount = jit.methods,
                    batchModeUpdateMs = lastBatchModeTicks < 0 ? -1 : lastBatchModeTicks * factor,
                    jitMs = jitAvailable ? (jit.ticks - previousJit.ticks) * jitFactor : 0,
                    jitCompletedMethods = jitAvailable ? jit.methods - previousJit.methods : 0,
                    qaUpdateJitMs = jitAvailable ? (previousQaEndJit.ticks - previousJit.ticks) * jitFactor : 0,
                    qaUpdateJitCompletedMethods = jitAvailable ? previousQaEndJit.methods - previousJit.methods : 0,
                    intervalStartTicks = lastFrame - measurementStart, intervalEndTicks = now - measurementStart,
                    completedWorkSteps = completed, workStepDelta = workStepDelta, worldTickMs = tick,
                    constructionMs = construction, residentScoreMs = (current.score - previousCounters.score) * factor,
                    residentStartInclusiveMs = (current.start - previousCounters.start) * factor,
                    residentExecutionMs = (current.execution - previousCounters.execution) * factor,
                    jobSelectionInclusiveMs = (current.jobSelection - previousCounters.jobSelection) * factor,
                    routeSearchInsideJobSelectionMs = (current.jobSelectionRoute - previousCounters.jobSelectionRoute) * factor,
                    startCalls = current.startCalls - previousCounters.startCalls,
                    slowestStartActivity = slowest.Activity, slowestStartMs = slowest.Ticks * factor,
                    routeSearchMs = (current.routeTicks - previousCounters.routeTicks) * factor,
                    routeSearches = current.searches - previousCounters.searches,
                    expandedNodes = current.expandedNodes - previousCounters.expandedNodes,
                    gc0Collections = current.gc0 < 0 ? -1 : current.gc0 - previousCounters.gc0, qaUpdateIncludingBoundaryMs = previousQaUpdateTicks * factor,
                    gridLateUpdateMs = GridFrameTelemetry.CpuTicks[(int)CpuPart.GridLateUpdate] * factor,
                    explorationViewMs = GridFrameTelemetry.CpuTicks[(int)CpuPart.ExplorationView] * factor,
                    sceneryMs = GridFrameTelemetry.CpuTicks[(int)CpuPart.Scenery] * factor,
                    cameraLightingMs = GridFrameTelemetry.CpuTicks[(int)CpuPart.CameraLighting] * factor,
                    boundaryMs = boundary, gridViewMs = viewMs, gasOverlayMs = overlayMs, facilityViewMs = facilityViewMs,
                    hudMs = GridFrameTelemetry.CpuTicks[(int)CpuPart.Hud] * factor, colonyHudMs = GridFrameTelemetry.CpuTicks[(int)CpuPart.ColonyHud] * factor,
                    crewDrawingMs = GridFrameTelemetry.CpuTicks[(int)CpuPart.CrewDrawing] * factor,
                    defenseDrawingMs = GridFrameTelemetry.CpuTicks[(int)CpuPart.DefenseDrawing] * factor,
                    groundDrawingMs = GridFrameTelemetry.CpuTicks[(int)CpuPart.GroundDrawing] * factor,
                    facilityLayoutMs = GridFrameTelemetry.CpuTicks[(int)CpuPart.FacilityLayout] * factor,
                    facilityInventoryMs = GridFrameTelemetry.CpuTicks[(int)CpuPart.FacilityInventory] * factor,
                    facilityContentsMs = GridFrameTelemetry.CpuTicks[(int)CpuPart.FacilityContents] * factor,
                    cropDrawingMs = GridFrameTelemetry.CpuTicks[(int)CpuPart.CropDrawing] * factor,
                    fireDrawingMs = GridFrameTelemetry.CpuTicks[(int)CpuPart.FireDrawing] * factor,
                    symbolUploadMs = GridFrameTelemetry.CpuTicks[(int)CpuPart.SymbolUpload] * factor,
                    characterUploadMs = GridFrameTelemetry.CpuTicks[(int)CpuPart.CharacterUpload] * factor,
                    characterAnimationMs = GridFrameTelemetry.CpuTicks[(int)CpuPart.CharacterAnimation] * factor,
                    shotEffectsMs = GridFrameTelemetry.CpuTicks[(int)CpuPart.ShotEffects] * factor
                });
            }
            previousCounters = current;
            if (completed > previousWorkSteps) workStepFrameIndices.Add(combinedCpu.Count);
            previousWorkSteps = completed;
            combinedCpu.Add(sum);
            if (GridFrameTelemetry.CpuTicks[(int)CpuPart.BoundaryCommand] > 0) editedFrameCpu.Add(sum);
            if (sum > 1) run.combinedGridCpuOver1msFrames++;
            GridFrameTelemetry.ResetCounters();
        }
        private void CollectViewTimings()
        {
            hudTimes.Add(GridFrameTelemetry.CpuTicks[(int)CpuPart.Hud] * 1000.0 / Stopwatch.Frequency);
            colonyHudTimes.Add(GridFrameTelemetry.CpuTicks[(int)CpuPart.ColonyHud] * 1000.0 / Stopwatch.Frequency);
            facilityViewFrameTicks.Add(GridFrameTelemetry.CpuTicks[(int)CpuPart.FacilityView]);
            // Elapsed time in the synchronous render request, including any waits on the main thread.
            if (cameraTarget != null) offscreenSubmitFrameTicks.Add(cameraSubmitTicks);
            lastBatchModeTicks = batchModeTiming?.Take() ?? -1;
            if (lastBatchModeTicks < 0) return;
            batchModeFrameTicks.Add(lastBatchModeTicks);
            if (lastBatchModeTicks > Stopwatch.Frequency / 1000) run.batchModeUpdateFramesOver1Ms++;
        }

        private void SummarizeViewTimings()
        {
            int p99 = (int)Math.Ceiling(.99 * run.frames) - 1;
            double milliseconds = 1000.0 / Stopwatch.Frequency;
            facilityViewFrameTicks.Sort();
            run.facilityViewCpuP99Ms = facilityViewFrameTicks[p99] * milliseconds;
            run.batchModeUpdateSampledFrames = batchModeFrameTicks.Count;
            if (run.batchModeUpdateSampledFrames == run.frames)
            {
                batchModeFrameTicks.Sort();
                run.batchModeUpdateP99Ms = batchModeFrameTicks[p99] * milliseconds;
            }
            if (offscreenSubmitFrameTicks.Count == 0) return;
            offscreenSubmitFrameTicks.Sort();
            run.offscreenCameraSubmitP99Ms = offscreenSubmitFrameTicks[p99] * milliseconds;
        }

        private void SummarizeWorkStepFrames(List<double> samples, out double withStepP99, out double withoutStepP99)
        {
            // The saved indices are in time order. Pull those samples to the front,
            // leaving later tagged indices intact. The caller subsequently sorts the full list.
            int withStep = workStepFrameIndices.Count;
            for (int i = 0; i < withStep; i++)
            {
                int from = workStepFrameIndices[i];
                double sample = samples[from];
                samples[from] = samples[i];
                samples[i] = sample;
            }
            int withoutStep = samples.Count - withStep;
            samples.Sort(0, withStep, null);
            samples.Sort(withStep, withoutStep, null);
            withStepP99 = withStep == 0 ? 0 : samples[(int)Math.Ceiling(.99 * withStep) - 1];
            withoutStepP99 = withoutStep == 0 ? 0 : samples[withStep + (int)Math.Ceiling(.99 * withoutStep) - 1];
        }
        private static double WorkP99(List<double> samples)
        {
            samples.Sort();
            return samples.Count == 0 ? 0 : samples[(int)Math.Ceiling(.99 * samples.Count) - 1];
        }

        private void End(double duration)
        {
            GridFrameTelemetry.SetCpuEnabled(false);
            run.profilerEnabledAtEnd = UnityEngine.Profiling.Profiler.enabled;
            if (weatherStorm)
            {
                run.gc0Collections = GC.CollectionCount(0) - run.gc0AtStart;
                run.gc1Collections = GC.CollectionCount(1) - run.gc1AtStart;
                run.gc2Collections = GC.CollectionCount(2) - run.gc2AtStart;
                run.managedHeapBytesAtEnd = GC.GetTotalMemory(false);
                CheckRun(gcTelemetry != null || !run.profilerEnabledAtEnd, "The Profiler was enabled during weather acceptance.", true);
                run.weatherKindAtEnd = host.World.Weather.Kind.ToString();
                run.weatherIntensityAtEnd = host.World.Weather.Intensity;
                CheckRun(duration >= WeatherMeasureSeconds && host.World.Weather.Kind == WeatherKind.Snow &&
                    host.World.Weather.Intensity == 1, "The fixed 180-second snowstorm window was not maintained.", true);
                CheckRun(host.World.Calendar.Hour == 12, "The weather work-shift window crossed into a different schedule hour.", true);
                // Export existing interval values after measurement, without another per-frame buffer or trace.
                using var frames = new StreamWriter(Path.Combine(Path.GetDirectoryName(Application.consoleLogPath),
                    $"weather-frame-intervals-{run.speed}x.csv"));
                frames.WriteLine("measuredFrame,frameMs");
                for (int i = 0; i < intervals.Count; i++)
                    frames.WriteLine(FormattableString.Invariant($"{i + 1},{intervals[i]:R}"));
            }
            fireLoad?.CaptureEnd(host.World);
            run.hudCpuMeanMs = hudTimes.Count == 0 ? 0 : hudTimes.Average(); run.hudCpuP99Ms = WorkP99(hudTimes);
            run.colonyHudCpuMeanMs = colonyHudTimes.Count == 0 ? 0 : colonyHudTimes.Average(); run.colonyHudCpuP99Ms = WorkP99(colonyHudTimes);
            if (playHud)
            {
                var root = host.GetComponent<UIDocument>().rootVisualElement;
                run.uiPanelAttached = root.panel != null;
                CheckRun(run.cameraDriftFrames == 0, "Camera view changed during automated measurement.", true);
                run.playHudVisible = root.ClassListContains("play-hud") && root.Q("colony-hud").resolvedStyle.display == DisplayStyle.Flex;
                run.hudResidentCards = root.Q("colonist-cards").childCount;
                Require(run.playHudVisible && run.uiPanelAttached && run.hudResidentCards == 100 && root.Q("resource-rows").childCount > 0,
                    "The real resident/resource HUD must remain present for the entire run.");
            }
            if (facilityView != null)
            {
                run.deferredFacilitySymbols = facilityView.DeferredSymbolDraws;
                run.lateFacilitySymbols = facilityView.LateSymbolDraws;
                CheckRun(run.lateFacilitySymbols == 0, "Facility symbols were deferred beyond one visible render frame.");
            }
            if (gcTelemetry != null) run.gc = gcTelemetry.Finish(run.speed, duration, host.World.Facilities.SimulatedSeconds - initialWorkSeconds);
            if (run.gc != null)
            {
                CheckRun(run.gc.allocatedByteCounterVerified, "GC allocation counter failed its positive control.", true);
                CheckRun(run.gc.collectionMarkers.Any(m => m.confirmedByPostRunCollection), "GC timing counter failed its post-run positive control.", true);
            }
            if (preservationLoad != null) CheckRun(preservationLoad.Finish(host.World), "Actual cultivation or food-lot workload did not operate.");
            if (fireLoad != null) CheckRun(fireLoad.Result.ignited && fireLoad.Result.extinguished, "Residents did not extinguish the actual fire workload.");
            if (fireLoad?.Result.maintenanceEnrolled == true) CheckRun(fireLoad.MaintenanceReady && fireLoad.Result.repairCompletionLogs == 2,
                "Automatic facility repairs did not preserve material accounting and complete twice.");
            if (fireLoad?.Result.sprinklerEnrolled == true) CheckRun(fireLoad.Result.sprinklerExtinguished && fireLoad.Result.sprinklerWaterRemaining == 4,
                "Powered sprinkler did not extinguish its fire with exactly four physical water units.");
            if (mapLoad)
            {
                run.worldMapVisible = !host.HomePresentationVisible;
                run.worldMapUiFrames = mapFrames - initialMapFrames;
                Require(run.worldMapVisible && mapFrames > 64, "Map UI was not rendered during the workload.");
                CaptureMap();
            }
            GridFrameTelemetry.SetCpuEnabled(false);
            if (host != null && host.World != null)
            {
                run.activeQuestsAtEnd = host.World.Quests.ReadAll().Count(value => value.Status == Quests.QuestStatus.Active);
                host.World.Construction.MeasureCpuForQa(false);
            }
            spikeTrace?.Write(run.renderTrial ?? run.speed.ToString());
            if (compareWorldDraws)
            {
                run.cameraMask = host.WorldCamera.cullingMask;
                run.uiPanelAttached = host.GetComponent<UIDocument>().rootVisualElement.panel != null;
                foreach (var renderer in host.GetComponentsInChildren<Renderer>())
                    if (renderer.enabled && (run.cameraMask & (1 << renderer.gameObject.layer)) != 0) run.eligibleWorldRenderers++;
                Require(run.uiPanelAttached && (run.suppressWorldDraws ? run.cameraMask == 0 : run.eligibleWorldRenderers > 0),
                    "Camera draw control or screen-space UI was not applied.");
            }
            run.measuredSeconds = duration; run.frames = intervals.Count; run.cameraFrames = cameraFrames - initialRenders;
            run.naturalWaterUnitsAtEnd = host.World.Liquids?.TotalUnits ?? 0;
            if (run.drainage)
            {
                for (int tank = 0; tank < 4; tank++) for (int y = 135; y < 142; y++)
                    run.drainageOutletUnits += host.World.Liquids.UnitsAt(new CellCoord(157 + tank * 9, y));
                CheckRun(run.drainageOutletUnits > 0, "Drainage must discharge actual terrain water during the workload.");
            }
            run.precipitationRetainedRainAtEnd = host.World.SurfacePrecipitation?.RetainedRainUnits ?? 0;
            if (run.naturalPrecipitation)
            {
                CheckRun(host.World.SurfacePrecipitation != null && host.World.Weather.Kind == WeatherKind.Rain,
                    "Physical warm rain stopped during the water cycle measurement.");
                ObservePhysicalRain();
                CheckRun(run.precipitationRoofObservedUnits > 0,
                    "Physical rain was never observed on the tank roofs; source water inside the tanks is separate.");
            }
            if (run.naturalWater) CheckRun(run.naturalWaterUnitsAtEnd > run.naturalWaterUnitsAtStart, "Natural sources did not keep supplying physical water.");
            if (defenseTrial)
            {
                run.deferredCrewDraws = facilityView.DeferredCrewDraws - crewDrawsAtStart.deferred;
                run.crewDrawsAfterDeferral = facilityView.CrewDrawsAfterDeferral - crewDrawsAtStart.afterDeferral;
                run.lateCrewDraws = facilityView.LateCrewDraws - crewDrawsAtStart.late;
                run.deferredDefenseDraws = facilityView.DeferredDefenseDraws - defenseDrawsAtStart.deferred;
                run.defenseDrawsAfterDeferral = facilityView.DefenseDrawsAfterDeferral - defenseDrawsAtStart.afterDeferral;
                run.lateDefenseDraws = facilityView.LateDefenseDraws - defenseDrawsAtStart.late;
                CheckRun(run.lateDefenseDraws == 0, "Defense presentation exceeded its one-frame delay.");
            }
            SummarizeViewTimings();
            run.qpcEndSeconds = run.qpcStartSeconds + duration;
            run.overlayRefreshes = overlay.RefreshCount - initialRefreshes; run.overlayCells = overlay.VisibleCells;
            run.smokeTicks = host.World.Environment.GetChannelRevision(EnvironmentChannels.Smoke) - initialSmokeRevision;
            if (IncludeAuthoredLine)
            {
                var kiln = ReadFacility("trial-kiln");
                run.authoredIngots = kiln.Inventory.Count("ingot");
                run.authoredSlag = kiln.Inventory.Count("slag");
                CheckRun(run.authoredIngots == 5 && run.authoredSlag == 5 && run.authoredFumesPeak > 0,
                    "The authored kiln did not convert its inputs and emit its registered gas while residents built.");
            }
            run.simulatedSeconds = crowd ? host.World.Facilities.SimulatedSeconds - initialWorkSeconds :
                run.smokeTicks * host.World.Environment.GetStepSeconds("gas") + host.World.Environment.GetPendingSeconds("gas") - initialGasPending;
            run.actualSpeed = run.simulatedSeconds / duration;
            run.workStepFrames = workStepFrameIndices.Count;
            run.noWorkStepFrames = run.frames - run.workStepFrames;
            if (run.residentWorkReference is ResidentWorkWindow window)
            {
                window.singleStepFrames = referenceSingleStepCpu.Count;
                window.singleStepWorldTickP99Ms = WorkP99(referenceSingleStepCpu);
                window.workFrameWorldTickP99Ms = WorkP99(referenceWorkFrameCpu);
                window.workFrameGridCpuP99Ms = WorkP99(referenceWorkFrameGridCpu);
            }
            SummarizeWorkStepFrames(intervals, out run.workStepFrameP99Ms, out run.noWorkStepFrameP99Ms);
            SummarizeWorkStepFrames(combinedCpu, out run.workStepGridCpuP99Ms, out run.noWorkStepGridCpuP99Ms);
            intervals.Sort();
            combinedCpu.Sort();
            editedFrameCpu.Sort();
            run.editedFrames = editedFrameCpu.Count;
            if (run.editedFrames > 0)
                run.editedFrameGridCpuP99Ms = editedFrameCpu[(int)Math.Ceiling(.99 * run.editedFrames) - 1];
            run.combinedGridCpuP99Ms = combinedCpu[(int)Math.Ceiling(.99 * run.frames) - 1];
            run.combinedGridCpuMaxMs = combinedCpu[run.frames - 1];
            run.meanFps = run.frames / duration; run.meanMs = 1000 / run.meanFps;
            run.p95Ms = intervals[(int)Math.Ceiling(.95 * run.frames) - 1]; run.p99Ms = intervals[(int)Math.Ceiling(.99 * run.frames) - 1];
            run.p999Ms = intervals[(int)Math.Ceiling(.999 * run.frames) - 1];
            run.maxMs = intervals[run.frames - 1];
            foreach (double interval in intervals)
            {
            {
                if (interval > 1) run.framesOver1Ms++;
                if (interval > 1.5) run.framesOver1_5Ms++;
                if (interval > 2) run.framesOver2Ms++;
                if (interval > BudgetMs) run.overBudgetFrames++;
            }
                if (interval > 16.67) run.framesOver16_67ms++;
            }
            run.meets144MeanAndP99 = !run.suppressWorldDraws && run.meanFps >= 144 && run.p99Ms <= BudgetMs;
            run.smokeVented = Read(EnvironmentChannels.Smoke, Vented); run.smokeControl = Read(EnvironmentChannels.Smoke, Control);
            var source = new CellCoord(2, 2);
            run.toxic = Read(EnvironmentChannels.ToxicGas, source); run.light = Read(EnvironmentChannels.Light, source);
            run.temperature = Read(EnvironmentChannels.Temperature, source);
            if (CombatCompositionPerformanceInput.Requested)
                for (int floor = 0; floor < GridCrowdConstructionTrial.FloorCount; floor++)
                    CheckRun(Read(EnvironmentChannels.Light, new CellCoord(6, GridCrowdConstructionTrial.FloorAt(floor) + 1)) >= 20,
                        "The controlled operating floor lost its actual illumination: " + floor, true);
            report.runs.Add(run);
            if (healthTrial)
                CheckRun(run.medicalOrdersStarted == 2 && run.healthPatientsSymptomatic >= 8,
                    $"Health trial lacks case load: operations={run.medicalOrdersStarted}, symptomatic={run.healthPatientsSymptomatic}");
            if (customers != null)
                foreach (string error in customers.Complete(host.World)) CheckRun(false, error);
            if (crowd)
            {
                run.crowdEnd = GridCrowdConstructionTrial.Capture(host.World, run.expectedCrowdOrders, true, defense);
                if (run.raidRescue != null)
                {
                    CheckRun(run.raidRescue.Completed(), "Missing rescue pickup, movement or a single live raid handover.");
                    CheckRun(run.crowdEnd.uniqueDelivered == GridCrowdConstructionTrial.WorkerCount &&
                        run.crowdEnd.completedSites == run.expectedCrowdOrders && run.defense.peakActive == 200,
                        "The rescue load must retain every delivering worker, construction order and the full wave.");
                }
                foreach (var worker in host.World.Construction.Workforce.WorkerSnapshots)
                {
                    run.haulPickupTrips += worker.PickupTrips;
                    run.largestHaulPickup = Math.Max(run.largestHaulPickup, worker.LargestPickup);
                }
                RecordProgress(duration, run.crowdEnd);
                run.allSitesFinished = run.crowdEnd.completedSites == run.expectedCrowdOrders && run.crowdEnd.pendingSites == 0;
                CheckRun(run.allSitesFinished, $"Completed {run.crowdEnd.completedSites}/{run.expectedCrowdOrders} orders in {run.simulatedSeconds:F2} game seconds and {duration:F2} wall seconds (limits {CrowdGameLimit}/{CrowdWallLimit}).");
                if (residents != null)
                {
                    var journal = host.World.Residents.JournalMetrics;
                    run.witnessCandidates = journal.WitnessCandidates;
                    run.completedConversations = journal.CompletedConversations;
                    run.rumorTransfers = journal.Transfers;
                    run.rumorDuplicateSkips = journal.DuplicateSkips;
                    run.plunderWitnesses = journal.PlunderWitnesses;
                    run.plunderTransfers = journal.PlunderTransfers;
                    if (defense?.Objectives != null)
                    {
                        CheckRun(run.witnessCandidates > 0 && run.plunderWitnesses > 0,
                            "No resident witnessed a warehouse withdrawal during the raid.");
                        CheckRun(run.completedConversations > 0 && run.plunderTransfers > 0,
                            "No completed conversation passed on a witnessed warehouse withdrawal.");
                        CheckRun(run.peakVisibleConversationBubbles > 0, "The issued conversation text never appeared above the residents.");
                    }
                    if (defense != null)
                    {
                        foreach (string error in defense.Complete(host.World, run.crowdEnd, !mapLoad)) CheckRun(false, error);
                        defense.WriteHitAudit(run.speed, Path.GetDirectoryName(Application.consoleLogPath));
                    }
                    residents.Complete(host.World, duration, run.simulatedSeconds, run.expectedCrowdOrders);
                    foreach (string error in residents.Results.errors) CheckRun(false, error);
                }
                else CheckRun(run.crowdEnd.pausedWorkers == 0, "Some residents stayed paused after release.");
                if (sortingConstruction)
                {
                    // This plant has fewer orders than residents. Verify the actual material and labour demand.
                    double requiredLabour = 0;
                    foreach (var facility in host.World.Facilities.Snapshots)
                        requiredLabour += facility.Definition.Construction.Seconds;
                    CheckRun(run.crowdEnd.uniqueMoved > 0 && run.crowdEnd.uniqueDelivered > 0 && run.crowdEnd.uniqueLabour > 0
                        && run.crowdEnd.deliveredUnits == run.crowdEnd.completedWood + run.crowdEnd.completedStone + run.crowdEnd.maintenanceConsumedWood + run.crowdEnd.maintenanceConsumedStone
                        && Math.Abs(run.crowdEnd.acceptedWorkUnits - requiredLabour - run.crowdEnd.maintenanceWorkUnits) < .001,
                        "Resident movement, deliveries or labour did not account for the commissioned plant.");
                }
                else if (residents == null) CheckRun(run.crowdEnd.uniqueMoved == GridCrowdConstructionTrial.WorkerCount,
                    $"Only {run.crowdEnd.uniqueMoved} residents moved.");
                run.pendingFrameSeconds = host.World.PendingFrameSeconds;
                CheckRun(Math.Abs(run.simulatedSeconds + run.pendingFrameSeconds - initialFramePending - run.unityUnscaledSeconds * run.speed) < .01,
                    "The world clock disagrees with the elapsed Unity frames.", true);
                if (commissioned != null)
                {
                    run.commissionedLines = commissioned.Snapshot();
                    CheckRun(commissioned.Functional, "Commissioned lines did not all transfer their own product through every conveyor into storage.");
                }
                else if (sorting != null)
                {
                    run.sortingPlant = sorting.Snapshot();
                    CheckRun(sorting.Functional, "Mixed freight sorting, fluid routing or demand replenishment did not finish.");
                }
                else if (run.industrialMealsGainedByLine == null) CaptureIndustrialWindow(duration);
                run.completedSitesPerWallSecond = (run.crowdEnd.completedSites - run.crowdStart.completedSites) / duration;
            }
            else
            {
                run.constructionEnd = ReadConstruction();
                run.completedSitesPerWallSecond = (run.constructionEnd.completedSites - run.constructionStart.completedSites) / duration;
                Require(run.constructionMid.completedSites > run.constructionStart.completedSites
                    && run.constructionEnd.completedSites > run.constructionMid.completedSites,
                    $"Construction completions at start/mid/end: {run.constructionStart.completedSites}/{run.constructionMid.completedSites}/{run.constructionEnd.completedSites}.");
            }
            for (int line = 0; line < PrebuiltLineCount; line++)
            {
                int meals = ReadFacility(storeIds[line]).Inventory.Count("meal");
                var reservoir = ReadFacility(reservoirIds[line]);
                var processor = ReadFacility(processorIds[line]);
                run.deliveredMealsEnd += meals; run.sourceWaterEnd += reservoir.FluidUnits;
                bool powered = processor.PowerFraction > 0 && ReadFacility(lampIds[line]).PowerFraction > 0;
                CheckRun(powered, $"Industrial line {line} lost electrical supply.");
                if (!crowd)
                    Require(midMeals[line] > startMeals[line] && meals > midMeals[line],
                        $"Line {line} delivered {startMeals[line]}/{midMeals[line]}/{meals} meals; source water={reservoir.FluidUnits}, processor water={processor.FluidUnits}, outbox={processor.Inventory.Total}.");
                if (powered) run.poweredProcessors++;
            }
            if (PrebuiltLineCount > 0) CheckRun(run.sourceWaterEnd < run.sourceWaterStart, "Industrial sources did not deliver water during measurement.");
            UnityEngine.Debug.Log($"Grid rendered benchmark end: {run.speed}x, {duration:F2}s, {run.frames} frame intervals, {run.cameraFrames} world camera renders, grid CPU p99 {run.combinedGridCpuP99Ms:F3}ms.");
            CheckRun(host.isActiveAndEnabled && host.SimulationSpeed == run.speed && !host.World.Environment.IsFaulted
                && view.isActiveAndEnabled && view.IsBound && overlay.isActiveAndEnabled, "GridSandbox component stopped.");
            CheckRun(mapLoad
                ? run.worldMapUiFrames == run.frames && run.cameraFrames == 0 && run.overlayRefreshes == 0 && run.overlayCells == 0
                : run.cameraFrames == run.frames && run.overlayRefreshes > 0 && run.overlayCells > 0,
                "Camera rendering or the expected home-overlay visibility was not maintained.", true);
            CheckRun(Math.Abs(run.actualSpeed - run.speed) < .05 && run.editedFrames > 0, "Simulation speed or boundary workload incomplete.", true);
            CheckRun(Array.TrueForAll(run.changedEdges, count => count > 0) && run.placements == 576 + run.industrialNodes,
                "Expected grid placements and structural edits did not execute.");
            CheckRun(run.smokeControl > run.smokeVented && run.smokeVented > 0 && run.toxic > 0 && run.light >= 80
                && run.temperature > (weatherStorm ? run.weatherOutdoorTemperature : 20), "An environment source or the ventilation comparison failed.");
            FinishExpansionHealthLoad();
            FinishBlackSinewLoad();
            File.WriteAllText(Path.Combine(Path.GetDirectoryName(Application.consoleLogPath), $"run-{run.speed}x.json"), JsonUtility.ToJson(run, true));
        }
        private void CheckRun(bool valid, string reason, bool measurement = false)
        {
            if (valid) return;
            if (!crowd) throw new InvalidOperationException(reason);
            if (measurement) run.measurementValid = false;
            else run.functionalValid = false;
            if (!run.validationErrors.Contains(reason)) run.validationErrors.Add(reason);
        }
        private float Read(string channel, CellCoord cell)
        {
            Require(host.World.Environment.Query.TryGetValue(channel, cell, out float value), "Missing field: " + channel);
            return value;
        }
        private ConstructionSample ReadConstruction()
        {
            var world = host.World;
            var construction = world.Construction;
            var sample = new ConstructionSample { workers = construction.Workforce.WorkerSnapshots.Count,
                pendingSites = construction.SiteSnapshots.Count, completedSites = world.Facilities.Snapshots.Count - run.industrialNodes };
            foreach (var stock in construction.SupplySnapshots) sample.storedWood += stock.Inventory.Count("wood");
            foreach (var worker in construction.Workforce.WorkerSnapshots) sample.carriedWood += worker.Bag.Count("wood");
            foreach (var site in construction.SiteSnapshots)
            {
                sample.deliveredWood += site.Delivered.Count("wood");
                sample.consumedAtOpenSites += site.Consumed("wood");
            }
            Require(sample.workers == 2 && sample.completedSites + sample.pendingSites == ConstructionOrders, "Construction owner counts changed.");
            Require(sample.storedWood + sample.carriedWood + sample.deliveredWood + sample.consumedAtOpenSites + 4 * sample.completedSites == InitialWood,
                "Construction stock, carried wood, site deliveries and completed tables do not balance.");
            return sample;
        }
        private static void Require(bool success, string reason)
        { if (!success) throw new InvalidOperationException(reason); }
        private void Finish(string error)
        {
            nativeThreadCapture?.Dispose();
            terrainProbe?.Restore();
            GridFrameTelemetry.SetCpuEnabled(false);
            if (host != null && host.World != null) host.World.Construction.MeasureCpuForQa(false);
            done = true; report.completed = error == null; report.error = error;
            report.targetFrameRate = Application.targetFrameRate;
            report.vSyncCount = QualitySettings.vSyncCount;
            report.displayMode = Screen.fullScreenMode.ToString();
            report.displayHz = Screen.currentResolution.refreshRateRatio.value;
            report.screenWidth = Screen.width; report.screenHeight = Screen.height;
            report.lastSpeed = run?.speed ?? 0; report.lastPlayerFrame = Time.frameCount; report.lastCameraFrame = lastCameraFrame;
            report.cameraFramesObserved = cameraFrames;
            report.secondsSinceWarmupStart = warmupStart == 0 ? 0 : (Stopwatch.GetTimestamp() - warmupStart) / (double)Stopwatch.Frequency;
            if (host != null && host.WorldCamera != null)
            { report.cameraPixelWidth = host.WorldCamera.pixelWidth; report.cameraPixelHeight = host.WorldCamera.pixelHeight; }
            try
            {
                string output = Path.GetDirectoryName(Application.consoleLogPath);
                if (cameraEvent != IntPtr.Zero)
                    Require(WorldDumpRender(Path.Combine(output, "render-frames.tsv")) == 1,
                        "Could not export render-thread timestamps.");
                report.mainThreadJitMethodListWritten = MonoJitProbe.Dump(Path.Combine(output, "world-frame-jit.tsv"));
                if(CombatCompositionPerformanceInput.Requested && host!=null && run!=null)CombatCompositionPerformanceInput.RequireInput().WriteEvidence(host.World,run.speed);
                File.WriteAllText(Path.Combine(output, "grid-rendered-profile.json"), JsonUtility.ToJson(report, true));
            }
            finally { Application.Quit(error == null ? 0 : 1); }
        }
    }
}
#endif
