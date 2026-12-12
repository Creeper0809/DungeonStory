using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using DungeonStory.World.Environment;
using DungeonStory.World.Persistence;
using DungeonStory.World.Presentation;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using Unity.Profiling;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace DungeonStory.World.Editor
{
    //////////////////////////////
    // 환경 전파 진단 영역 — Editor 전용
    //////////////////////////////
    [InitializeOnLoad]
    public static class GridEnvironmentPerformanceVerification
    {
        private const string Active = "DungeonStory.Grid.EnvironmentProfile";
        private const int Warmup = 48, Samples = 240;
        private static readonly string[] Markers = { "World.Environment.gas.Step", "World.Environment.lighting.Accumulate", "World.Environment.lighting.Step",
            "World.Environment.room-temperature.Step", "World.Environment.Overlay" };
        private static ProfilerRecorder[] recorders;
        private static GridWorldBehaviour host;
        private static int scenario, frame = -1, lastFrame = -1;
        private static long lastClock;
        private static readonly List<Row> rows = new List<Row>();
        private static readonly List<ScenarioResult> results = new List<ScenarioResult>();
        private static EnvironmentStepInputs inputs;
        private static string error;
        [Serializable] private sealed class Row { public double tickMs, allocationBytes, frameMs; public double[] markers; }
        [Serializable] private sealed class Metric { public string name; public double mean, p95, p99, max; }
        [Serializable] private sealed class ScenarioResult { public int width, height, speed; public bool dense; public int samples; public Metric[] metrics; public bool[] recorderValid; }
        [Serializable] private sealed class Report { public string scope; public ScenarioResult[] scenarios; }
        static GridEnvironmentPerformanceVerification()
        {
            EditorApplication.update += Update;
            Application.logMessageReceived += (message, stack, type) => {
                if (SessionState.GetBool(Active, false) && (type == LogType.Exception || type == LogType.Error || type == LogType.Assert)) error = message + "\n" + stack;
            };
        }
        public static void RequestPlay()
        {
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_GRID_ALLOCATION_CALIBRATION") == "1")
            { GridEnvironmentCompoundBenchmark.CalibrateAllocationCounter(); return; }
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_GRID_COMPARISON") == "1")
            { GridEnvironmentCompoundBenchmark.RequestPlay(); return; }
            if (!Application.isBatchMode) throw new InvalidOperationException("Use the isolated QA launcher.");
            EditorSceneManager.OpenScene(GridSandboxVerification.ScenePath);
            SessionState.SetBool(Active, true); SessionState.SetFloat(Active + ".start", (float)EditorApplication.timeSinceStartup);
            EditorApplication.isPlaying = true;
        }
        private static void Update()
        {
            if (!SessionState.GetBool(Active, false)) return;
            try
            {
                if (error != null) throw new InvalidOperationException(error);
                if (EditorApplication.timeSinceStartup - SessionState.GetFloat(Active + ".start", 0) > 240) throw new TimeoutException("Environment profile timed out.");
                if (!EditorApplication.isPlaying || Time.frameCount == lastFrame) return;
                lastFrame = Time.frameCount;
                if (host == null)
                {
                    host = SceneManager.GetActiveScene().GetRootGameObjects().Select(g => g.GetComponent<GridWorldBehaviour>()).Single(x => x != null);
                    if (host.World == null || Time.frameCount < 4) { host = null; return; }
                    host.SetSimulationSpeed(0); host.enabled = false; BeginScenario(); return;
                }
                if (frame == Samples)
                {
                    FinishScenario(); scenario++;
                    if (scenario == 4) { Finish(true, "Measured four fixed-delta propagation/render workloads."); return; }
                    BeginScenario(); return;
                }
                int speed = scenario == 1 ? 1 : 4;
                var grid = host.World.Grid;
                if (frame == 0 || (scenario >= 2 && frame > 0 && frame % 30 == 0))
                {
                    host.World.Environment.TryAddDebugValue(EnvironmentChannels.Smoke, new CellCoord(grid.Width / 2, grid.Height / 2), 100, out _, out _);
                    host.World.Environment.TryAddDebugValue(EnvironmentChannels.ToxicGas, new CellCoord(grid.Width / 3, grid.Height / 2), 10, out _, out _);
                    host.World.Environment.TryAddDebugValue(EnvironmentChannels.Temperature, new CellCoord(1, 1), 1, out _, out _);
                }
                long now = Stopwatch.GetTimestamp(), allocated = GC.GetAllocatedBytesForCurrentThread();
                host.World.Tick(speed / 144.0, inputs);
                long end = Stopwatch.GetTimestamp();
                if (frame >= 0)
                {
                    var row = new Row { tickMs = (end - now) * 1000.0 / Stopwatch.Frequency,
                        allocationBytes = GC.GetAllocatedBytesForCurrentThread() - allocated, frameMs = (now - lastClock) * 1000.0 / Stopwatch.Frequency,
                        markers = new double[recorders.Length] };
                    for (int i = 0; i < recorders.Length; i++) row.markers[i] = recorders[i].Valid ? recorders[i].LastValue / 1000000.0 : -1;
                    rows.Add(row);
                }
                lastClock = now; frame++;
            }
            catch (Exception ex) { Finish(false, ex.ToString()); }
        }
        private static void BeginScenario()
        {
            int width = scenario == 0 ? 12 : scenario == 3 ? 192 : 96, height = scenario == 0 ? 9 : scenario == 3 ? 144 : 72;
            var data = GridWorldPersistence.Capture(new GridWorld(width, height, new CellData(TerrainKind.Ground, CellArea.Interior)));
            for (int x = 0; x < width; x++) data.horizontal[height * width + x] = (int)BoundaryKind.Roof;
            for (int y = 0; y < height; y++) { data.vertical[y * (width + 1)] = (int)BoundaryKind.Wall; data.vertical[y * (width + 1) + width] = (int)BoundaryKind.Wall; }
            if (!GridWorldPersistence.TryCreateWorld(data, out var world, out string failure)) throw new InvalidOperationException(failure);
            host.ReplaceWorld(world, new GridCoordinates(12f / width, 9f / height, host.transform.localToWorldMatrix)); host.enabled = false;
            host.GetComponent<GridGasOverlay>().ShowChannel(EnvironmentChannels.Smoke);
            if (scenario == 3)
                for (int y = 0; y < height; y++) for (int x = 0; x < width; x++) world.Environment.TryAddDebugValue(EnvironmentChannels.Smoke, new CellCoord(x, y), 10, out _, out _);
            inputs = new EnvironmentStepInputs(20, 70, new[] { new EnvironmentSource(new CellCoord(width / 2, height / 2), EnvironmentChannels.Light, 80, 4) });
            recorders = new ProfilerRecorder[Markers.Length];
            for (int i = 0; i < Markers.Length; i++) recorders[i] = ProfilerRecorder.StartNew(ProfilerCategory.Scripts, Markers[i], 1, ProfilerRecorderOptions.Default | ProfilerRecorderOptions.SumAllSamplesInFrame);
            rows.Clear(); frame = -Warmup; lastClock = Stopwatch.GetTimestamp();
        }
        private static void FinishScenario()
        {
            var metrics = new List<Metric> { Stats("tickMs", rows.Select(r => r.tickMs)), Stats("tickAllocationBytes", rows.Select(r => r.allocationBytes)), Stats("editorFrameMs", rows.Select(r => r.frameMs)) };
            for (int i = 0; i < Markers.Length; i++) { int index = i; metrics.Add(Stats(Markers[i], rows.Select(r => r.markers[index]))); }
            var valid = recorders.Select(r => r.Valid).ToArray();
            results.Add(new ScenarioResult { width = host.World.Grid.Width, height = host.World.Grid.Height, speed = scenario == 1 ? 1 : 4,
                dense = scenario == 3, samples = rows.Count, metrics = metrics.ToArray(), recorderValid = valid });
            foreach (var recorder in recorders) recorder.Dispose(); recorders = null;
        }
        private static Metric Stats(string name, IEnumerable<double> values)
        {
            var sorted = values.OrderBy(x => x).ToArray();
            return new Metric { name = name, mean = sorted.Average(), p95 = sorted[(int)Math.Ceiling(sorted.Length * .95) - 1],
                p99 = sorted[(int)Math.Ceiling(sorted.Length * .99) - 1], max = sorted[sorted.Length - 1] };
        }
        private static void Finish(bool passed, string detail)
        {
            SessionState.SetBool(Active, false);
            if (recorders != null) foreach (var recorder in recorders) recorder.Dispose();
            string output = Path.GetDirectoryName(Application.consoleLogPath);
            File.WriteAllText(Path.Combine(output, "environment-profile.json"), JsonUtility.ToJson(new Report {
                scope = "Isolated Unity Editor; fixed game delta speed/144; 48 warmup + 240 samples; CPU tick + Unity Profiler marker timings; Editor wall frame is not Player FPS or GPU validation.", scenarios = results.ToArray() }, true));
            File.WriteAllText(Path.Combine(output, "environment-profile-result.txt"), (passed ? "PASS\n" : "FAIL\n") + detail);
            EditorApplication.Exit(passed ? 0 : 1);
        }
    }
}
