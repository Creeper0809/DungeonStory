using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using DungeonStory.World.Environment;
using DungeonStory.World.Persistence;
using DungeonStory.World.Presentation;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace DungeonStory.World.Editor
{
    // Controlled CPU comparison. No population, GPU or realtime speed acceptance claim.
    [InitializeOnLoad]
    public static class GridEnvironmentCompoundBenchmark
    {
        private const string Active = "DungeonStory.Grid.CompoundBenchmark";
        private const int Warmup = 128, Samples = 768;
        private static GridWorldBehaviour host;
        private static GridGasOverlay overlay;
        private static Action refresh;
        private static EnvironmentStepInputs inputs;
        private static BoundaryEdit[][] events;
        private static int scenario, frame, lastFrame = -1;
        private static readonly List<Row> rows = new List<Row>();
        private static readonly List<Result> results = new List<Result>();
        private static string error;
        [Serializable] public sealed class Row
        {
            public int frame, kind, edges, overlayRefreshes;
            public double boundaryMs, tickMs, overlayMs, totalMs, boundaryBytes, tickBytes, overlayBytes;
        }
        [Serializable] public sealed class Result
        {
            public int width, height, speed, sources, doorEdges, wallEdges, rooms;
            public Row[] rows;
            public float[] temperature, smoke, toxic, light;
        }
        [Serializable] private sealed class Report
        {
            public string variant, scope, unity, cpu, os;
            public int warmup, samples;
            public Result[] results;
        }
        static GridEnvironmentCompoundBenchmark()
        {
            EditorApplication.update += Update;
            Application.logMessageReceived += (message, stack, type) => {
                if (SessionState.GetBool(Active, false) && (type == LogType.Exception || type == LogType.Error || type == LogType.Assert)) error = message + "\n" + stack;
            };
        }
        public static void CalibrateAllocationCounter()
        {
            if (!Application.isBatchMode) throw new InvalidOperationException("Isolated batch required.");
            long before = GC.GetAllocatedBytesForCurrentThread();
            byte[] allocation = new byte[1024 * 1024]; allocation[allocation.Length - 1] = 123;
            long observed = GC.GetAllocatedBytesForCurrentThread() - before;
            GC.KeepAlive(allocation);
            string output = Path.GetDirectoryName(Application.consoleLogPath);
            File.WriteAllText(Path.Combine(output, "allocation-calibration.txt"),
                $"requestedBytes=1048576\nobservedBytes={observed}\nvalid={observed >= 1048576}\n");
            EditorApplication.Exit(0);
        }
        public static void RequestPlay()
        {
            if (!Application.isBatchMode) throw new InvalidOperationException("Isolated batch required.");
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
                if (EditorApplication.timeSinceStartup - SessionState.GetFloat(Active + ".start", 0) > 300) throw new TimeoutException("Compound benchmark timed out.");
                if (!EditorApplication.isPlaying || Time.frameCount == lastFrame) return;
                lastFrame = Time.frameCount;
                if (host == null)
                {
                    host = SceneManager.GetActiveScene().GetRootGameObjects().Select(g => g.GetComponent<GridWorldBehaviour>()).Single(x => x != null);
                    if (host.World == null || Time.frameCount < 4) { host = null; return; }
                    host.SetSimulationSpeed(0); host.enabled = false;
                    host.GetComponent<GridSandboxTools>().enabled = false; host.GetComponent<GridView>().enabled = false;
                    overlay = host.GetComponent<GridGasOverlay>(); overlay.enabled = false;
                    refresh = (Action)Delegate.CreateDelegate(typeof(Action), overlay, typeof(GridGasOverlay).GetMethod("LateUpdate", BindingFlags.Instance | BindingFlags.NonPublic));
                    Begin(); return;
                }
                if (frame == Samples)
                {
                    EndScenario(); scenario++;
                    if (scenario == 4) { Finish(true, "Four compound CPU workloads completed with continuous sources and ventilation."); return; }
                    Begin(); return;
                }
                int phase = (frame + Warmup) % 16;
                int kind = phase == 0 ? 1 : phase == 4 ? 2 : phase == 8 ? 3 : phase == 12 ? 4 : 0;
                int edges = kind == 0 ? 0 : events[kind - 1].Length;
                long start = Stopwatch.GetTimestamp(), bytes = GC.GetAllocatedBytesForCurrentThread();
                if (kind != 0 && !host.World.TryChangeBoundaries(events[kind - 1], out _, out var failure)) throw new InvalidOperationException("Event rejected: " + failure);
                long endBoundary = Stopwatch.GetTimestamp(), bytesBoundary = GC.GetAllocatedBytesForCurrentThread();
                host.World.Tick((scenario < 2 ? 3 : 4) / 144.0, inputs);
                long endTick = Stopwatch.GetTimestamp(), bytesTick = GC.GetAllocatedBytesForCurrentThread();
                int refreshes = overlay.RefreshCount;
                refresh();
                long endOverlay = Stopwatch.GetTimestamp(), bytesOverlay = GC.GetAllocatedBytesForCurrentThread();
                if (frame >= 0) rows.Add(new Row { frame = frame, kind = kind, edges = edges, overlayRefreshes = overlay.RefreshCount - refreshes,
                    boundaryMs = Ms(endBoundary - start), tickMs = Ms(endTick - endBoundary), overlayMs = Ms(endOverlay - endTick), totalMs = Ms(endOverlay - start),
                    boundaryBytes = bytesBoundary - bytes, tickBytes = bytesTick - bytesBoundary, overlayBytes = bytesOverlay - bytesTick });
                if (kind != 0)
                    foreach (var edit in events[kind - 1]) if (host.World.Grid.GetBoundary(edit.Edge).Kind != edit.Value.Kind) throw new InvalidOperationException("Boundary event did not apply.");
                if (host.World.Environment.IsFaulted) throw new InvalidOperationException("Environment faulted.");
                frame++;
            }
            catch (Exception ex) { Finish(false, ex.ToString()); }
        }
        private static double Ms(long ticks) => ticks * 1000.0 / Stopwatch.Frequency;
        private static void Begin()
        {
            int width = scenario == 0 ? 12 : scenario == 3 ? 192 : 96, height = scenario == 0 ? 9 : scenario == 3 ? 144 : 72;
            int stride = scenario == 0 ? 4 : scenario == 3 ? 24 : 12;
            var world = new GridWorld(width, height, new CellData(TerrainKind.Ground, CellArea.Interior));
            var layout = new List<BoundaryEdit>();
            for (int x = 0; x < width; x++)
                layout.Add(new BoundaryEdit(new BoundaryCoord(x, height, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Roof)));
            for (int y = 0; y < height; y++)
            {
                layout.Add(new BoundaryEdit(new BoundaryCoord(0, y, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.Wall)));
                layout.Add(new BoundaryEdit(new BoundaryCoord(width, y, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.Wall)));
            }
            var opening = new List<BoundaryEdit>(); var closing = new List<BoundaryEdit>(); var demolition = new List<BoundaryEdit>(); var rebuilding = new List<BoundaryEdit>();
            for (int x = stride; x < width; x += stride)
            {
                for (int y = 0; y < height; y++)
                {
                    var edge = new BoundaryCoord(x, y, BoundaryAxis.Vertical);
                    bool door = y < Math.Min(height - 1, 24) && y % 6 == 0;
                    layout.Add(new BoundaryEdit(edge, new CellBoundary(door ? BoundaryKind.ClosedDoor : BoundaryKind.Wall)));
                    if (door)
                    {
                        opening.Add(new BoundaryEdit(edge, new CellBoundary(BoundaryKind.OpenDoor)));
                        closing.Add(new BoundaryEdit(edge, new CellBoundary(BoundaryKind.ClosedDoor)));
                    }
                }
                for (int y = 2; y <= 3; y++)
                {
                    var edge = new BoundaryCoord(x, y, BoundaryAxis.Vertical);
                    demolition.Add(new BoundaryEdit(edge, new CellBoundary(BoundaryKind.Open)));
                    rebuilding.Add(new BoundaryEdit(edge, new CellBoundary(BoundaryKind.Wall)));
                }
            }
            if (!world.TryChangeBoundaries(layout, out _, out var failure)) throw new InvalidOperationException(failure.ToString());
            host.ReplaceWorld(world, new GridCoordinates(12f / width, 9f / height, host.transform.localToWorldMatrix)); host.enabled = false;
            overlay.ShowChannel(EnvironmentChannels.Smoke);
            var sources = new List<EnvironmentSource>();
            for (int x = 0; x < width; x += stride)
            {
                world.Environment.TryAddDebugValue(EnvironmentChannels.Temperature, new CellCoord(x + 1, 1), 2 * (x / stride), out _, out _);
                sources.Add(new EnvironmentSource(new CellCoord(x + 1, 1), EnvironmentChannels.Smoke, 8));
                sources.Add(new EnvironmentSource(new CellCoord(x + 1, 1), EnvironmentChannels.Ventilation, 2));
                sources.Add(new EnvironmentSource(new CellCoord(x + 2, 2), EnvironmentChannels.ToxicGas, 4));
                sources.Add(new EnvironmentSource(new CellCoord(x + 2, 2), EnvironmentChannels.Ventilation, 1));
                sources.Add(new EnvironmentSource(new CellCoord(x + 1, 1), EnvironmentChannels.Temperature, 12));
                sources.Add(new EnvironmentSource(new CellCoord(x + 1, 1), EnvironmentChannels.Light, 80, 4));
            }
            if (scenario == 3)
                for (int y = 0; y < height; y++) for (int x = 0; x < width; x++) world.Environment.TryAddDebugValue(EnvironmentChannels.Smoke, new CellCoord(x, y), 2, out _, out _);
            inputs = new EnvironmentStepInputs(20, 70, sources);
            events = new[] { opening.ToArray(), closing.ToArray(), demolition.ToArray(), rebuilding.ToArray() };
            refresh(); rows.Clear(); frame = -Warmup;
        }
        private static void EndScenario()
        {
            var world = host.World; int count = world.Grid.CellCount;
            var result = new Result { width = world.Grid.Width, height = world.Grid.Height, speed = scenario < 2 ? 3 : 4, sources = inputs.SourceCount,
                doorEdges = events[0].Length, wallEdges = events[2].Length, rooms = world.Rooms.Count, rows = rows.ToArray(),
                temperature = new float[count], smoke = new float[count], toxic = new float[count], light = new float[count] };
            for (int i = 0; i < count; i++)
            {
                var cell = new CellCoord(i % result.width, i / result.width);
                world.Environment.Query.TryGetValue(EnvironmentChannels.Temperature, cell, out result.temperature[i]);
                world.Environment.Query.TryGetValue(EnvironmentChannels.Smoke, cell, out result.smoke[i]);
                world.Environment.Query.TryGetValue(EnvironmentChannels.ToxicGas, cell, out result.toxic[i]);
                world.Environment.Query.TryGetValue(EnvironmentChannels.Light, cell, out result.light[i]);
            }
            if (!result.smoke.Any(v => v > 0) || !result.toxic.Any(v => v > 0) || !result.light.Any(v => v >= 80)) throw new InvalidOperationException("Sources did not operate.");
            results.Add(result);
        }
        private static void Finish(bool pass, string detail)
        {
            SessionState.SetBool(Active, false);
            string output = Path.GetDirectoryName(Application.consoleLogPath);
            File.WriteAllText(Path.Combine(output, "compound-profile.json"), JsonUtility.ToJson(new Report {
                variant = System.Environment.GetEnvironmentVariable("DUNGEONSTORY_GRID_COMPARISON_VARIANT"),
                scope = "Isolated Editor Play CPU; fixed delta speed/144; actual synchronous Grid+environment+Mesh update; no HUD/GridView work, GPU or Player FPS claim. Reference is reconstructed pre-expansion execution strategy, not historical binary.",
                unity = Application.unityVersion, cpu = SystemInfo.processorType, os = SystemInfo.operatingSystem, warmup = Warmup, samples = Samples, results = results.ToArray() }, true));
            File.WriteAllText(Path.Combine(output, "compound-profile-result.txt"), (pass ? "PASS\n" : "FAIL\n") + detail);
            EditorApplication.Exit(pass ? 0 : 1);
        }
    }
}
