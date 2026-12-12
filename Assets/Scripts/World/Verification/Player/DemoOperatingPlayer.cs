#if UNITY_EDITOR || DUNGEONSTORY_GRID_RENDERED_QA
using System;
using System.Collections;
using System.IO;
using UnityEngine;

namespace DungeonStory.World.Presentation
{
    [DefaultExecutionOrder(-10000)]
    public sealed class DemoOperatingPlayer : MonoBehaviour
    {
        [SerializeField] private DemoScenarioSO scenario;
        private void Awake()
        {
            var draft = scenario.CreateDraft(61429);
            if (!draft.TryChooseSettlement(draft.Region.Home, out string failure)) throw new InvalidOperationException(failure);
            DemoLaunch.World = scenario.CreateWorld(draft, out var inputs);
            DemoLaunch.Inputs = inputs;
            DemoLaunch.Continue = false;
            DemoLaunch.SavePath = scenario.SavePath;
            Application.runInBackground = true;
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1;
        }
        private IEnumerator Start()
        {
            yield return null;
            var host = FindFirstObjectByType<GridWorldBehaviour>();
            string checkpoint = System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_DEMO_CHECKPOINT");
            string output = Path.GetDirectoryName(Application.consoleLogPath);
            bool passed = true;
            bool profileOnly = Array.IndexOf(System.Environment.GetCommandLineArgs(), "-demoCpuProfile") >= 0;
            bool compareOnly = Array.IndexOf(System.Environment.GetCommandLineArgs(), "-demoCpuCompare") >= 0;
#if DUNGEONSTORY_GRID_RENDERED_QA
            string replayRoot = System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_DEMO_REPLAY_ROOT");
            if (!string.IsNullOrWhiteSpace(replayRoot))
            {
                // The normal DemoGameEntry finishes its own one-frame Start handoff first.
                yield return null;
                bool diagnostic = System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_GC_PROFILE") == "1";
                var seed = host.World;
                foreach (int speed in new[] { 3, 4 })
                foreach (string phase in System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_PLUMBED_HYGIENE") == "1"
                    ? new[] { "mid-piped-shower" } : new[] { "mid-shower", "mid-equipment-repair", "mid-equipment-recycle" })
                {
                    if (!passed) break;
                    var replay = DemoServiceReplay.Run(host, seed, replayRoot, phase,
                        Path.Combine(output, speed + "x", phase), speed, diagnostic);
                    try
                    {
                        while (true)
                        {
                            try { if (!replay.MoveNext()) break; }
                            catch (Exception error) { UnityEngine.Debug.LogException(error); passed = false; break; }
                            yield return replay.Current;
                        }
                    }
                    finally { (replay as IDisposable)?.Dispose(); }
                }
                UnityEngine.Debug.Log("DEMO_SERVICE_REPLAY=" + (passed ? "PASS" : "FAIL"));
                Application.Quit(passed ? 0 : 1);
                yield break;
            }
#endif
            foreach (int speed in new[] { 3, 4 })
            {
                var run = profileOnly || compareOnly
                    ? ProfileOperation(host, checkpoint, Path.Combine(output, speed + "x"), speed, profileOnly)
                    : DemoOperatingVerification.Run(host, checkpoint, Path.Combine(output, speed + "x"), speed);
                while (true)
                {
                    object current;
                    try { if (!run.MoveNext()) break; current = run.Current; }
                    catch (Exception error)
                    {
                        UnityEngine.Debug.LogException(error);
                        (run as IDisposable)?.Dispose();
                        passed = false; break;
                    }
                    yield return current;
                }
                (run as IDisposable)?.Dispose();
            }
            UnityEngine.Debug.Log((profileOnly ? "DEMO_CPU_CAPTURE=" : compareOnly ? "DEMO_CPU_COMPARE=" : "DEMO_OPERATING_PLAYER=") + (passed ? "PASS" : "FAIL"));
            Application.Quit(passed ? 0 : 1);
        }

        // Bounded diagnostic reuses the normal operating scenario. Its early disposal is
        // deliberately not reported as completion of the long operating acceptance test.
        private static IEnumerator ProfileOperation(GridWorldBehaviour host, string checkpoint, string output, int speed, bool capture)
        {
            if (capture && !UnityEngine.Debug.isDebugBuild) throw new InvalidOperationException("CPU capture needs a development Player.");
            Directory.CreateDirectory(output);
            using var log = new StreamWriter(Path.Combine(output, "cpu-capture.txt")) { AutoFlush = true };
            var run = DemoOperatingVerification.Run(host, checkpoint, output, speed);
            double began = Time.realtimeSinceStartupAsDouble, recordingAt = 0;
            int phase = 0, startFrame = 0;
            string raw = null;
            bool wasEnabled = UnityEngine.Profiling.Profiler.enabled;
            log.WriteLine($"development={UnityEngine.Debug.isDebugBuild} nativeCapture={capture} profiler={wasEnabled} frameTimingStats={UnityEngine.FrameTimingManager.IsFeatureEnabled()}");
            try
            {
                while (run.MoveNext())
                {
                    yield return run.Current;
                    var world = host.World;
                    double now = Time.realtimeSinceStartupAsDouble;
                    if (now - began > 180) throw new TimeoutException("Bounded CPU capture did not reach both operating phases.");
                    if (raw == null)
                    {
                        bool ready = phase == 0
                            ? now - began >= 10
                            : world.Defense.Entered >= 200 || now - began >= 45;
                        if (!ready) continue;
                        raw = Path.Combine(output, phase == 0 ? "service.raw" : world.Defense.Entered >= 200 ? "raid.raw" : "service-pending.raw");
                        log.WriteLine($"START {phase} frame={Time.frameCount} game={world.Facilities.SimulatedSeconds:R} residents={world.Construction.Workforce.WorkerSnapshots.Count} guests={world.Shops.Customers.Count} invaders={world.Defense.ActiveCount} sales={world.Shops.CompletedSales} api={SystemInfo.graphicsDeviceType} size={Screen.width}x{Screen.height}");
                        if (capture)
                        {
                            UnityEngine.Profiling.Profiler.logFile = raw;
                            UnityEngine.Profiling.Profiler.enableBinaryLog = true;
                            UnityEngine.Profiling.Profiler.enabled = true;
                        }
                        recordingAt = now; startFrame = Time.frameCount;
                    }
                    else if (now - recordingAt >= 3 || (File.Exists(raw) && new FileInfo(raw).Length > 256L * 1024 * 1024))
                    {
                        UnityEngine.Profiling.Profiler.enabled = false;
                        UnityEngine.Profiling.Profiler.enableBinaryLog = false;
                        log.WriteLine($"STOP {phase} frames={Time.frameCount-startFrame} seconds={now-recordingAt:R} guests={world.Shops.Customers.Count} invaders={world.Defense.ActiveCount} sales={world.Shops.CompletedSales}");
                        raw = null;
                        if (++phase == 2) break;
                    }
                }
                if (phase != 2) throw new InvalidOperationException("CPU capture incomplete.");
                log.WriteLine("PASS bounded observation only; see actual guests/invaders/sales. A service-pending phase means the scenario has not reached its raid gate. Not full operating acceptance.");
            }
            finally
            {
                UnityEngine.Profiling.Profiler.enabled = false;
                UnityEngine.Profiling.Profiler.enableBinaryLog = false;
                (run as IDisposable)?.Dispose();
                UnityEngine.Profiling.Profiler.enabled = wasEnabled;
            }
        }
    }
}
#endif
