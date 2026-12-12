#if DUNGEONSTORY_GRID_RENDERED_QA
using System;
using System.Diagnostics;
using System.IO;
using UnityEngine;
using UnityEngine.Profiling;

namespace DungeonStory.World.Presentation
{
    // Bounded CPU timeline diagnostic. Never enabled in a normal Player or performance acceptance run.
    internal sealed class GridNativeThreadCapture : IDisposable
    {
        private readonly bool[] areas = new bool[Enum.GetValues(typeof(ProfilerArea)).Length];
        private bool recording, completed;
        private long began;
        private int startFrame;
        private string path;
        private readonly double afterGameSeconds = -1;

        internal GridNativeThreadCapture()
        {
            string input = System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_NATIVE_CAPTURE_GAME_SECONDS");
            if (string.IsNullOrEmpty(input)) return;
            if (!double.TryParse(input, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture,
                out afterGameSeconds) || !double.IsFinite(afterGameSeconds) || afterGameSeconds < 0)
                throw new ArgumentException("Invalid native capture game-second offset: " + input);
        }

        internal void BeginRun() { Dispose(); completed = false; }

        internal void Tick(int speed, long measurementStart, long now, double gameSeconds)
        {
            if (completed || measurementStart == 0) return;
            if (!recording)
            {
                // Begin before the first arrivals; their initial presentation is part of the spike.
                if (afterGameSeconds >= 0 ? gameSeconds < afterGameSeconds :
                    (now - measurementStart) / (double)Stopwatch.Frequency < 18) return;
                if (!UnityEngine.Debug.isDebugBuild || Profiler.enabled)
                    throw new InvalidOperationException("Native CPU capture requires a Development Player with other profiling disabled.");
                for (int i = 0; i < areas.Length; i++)
                {
                    areas[i] = Profiler.GetAreaEnabled((ProfilerArea)i);
                    Profiler.SetAreaEnabled((ProfilerArea)i, (ProfilerArea)i == ProfilerArea.CPU);
                }
                Profiler.SetScreenshotCaptureFrameInterval(0);
                Profiler.enableAllocationCallstacks = false;
                Profiler.maxUsedMemory = 64 * 1024 * 1024;
                path = Path.Combine(Path.GetDirectoryName(Application.consoleLogPath), $"threads-{speed}x.raw");
                if (File.Exists(path)) throw new IOException("Preserve existing native trace: " + path);
                Profiler.logFile = path;
                Profiler.enableBinaryLog = true;
                Profiler.enabled = true;
                GridFrameTelemetry.SetNativeProfiling(true);
                began = now; startFrame = Time.frameCount; recording = true;
            }
            else if (Time.frameCount - startFrame >= 2400 || (now - began) / (double)Stopwatch.Frequency >= 8)
            {
                Dispose(); completed = true;
                File.WriteAllText(path + ".capture.txt", $"frames={Time.frameCount - startFrame}\nseconds={(now - began) / (double)Stopwatch.Frequency:R}\nscreenshots=false\nallocationCallstacks=false\ngpuProfiler=false\nacceptanceTiming=false\n");
            }
        }

        public void Dispose()
        {
            if (!recording) return;
            GridFrameTelemetry.SetNativeProfiling(false);
            Profiler.enabled = false;
            Profiler.enableBinaryLog = false;
            Profiler.logFile = string.Empty;
            for (int i = 0; i < areas.Length; i++) Profiler.SetAreaEnabled((ProfilerArea)i, areas[i]);
            recording = false;
        }
    }
}
#endif
