using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using Newtonsoft.Json;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.Profiling;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using VContainer;
using VContainer.Unity;

internal static class OperationalPlayerPerformanceCapture
{
    private struct Sample
    {
        internal int Frame;
        internal double WallMs, DeltaMs;
        internal long GcBytes, ManagedBytes;
        internal float TimeScale;
        internal int DesiredSpeed;
        internal bool SessionPaused, SaveInProgress;
    }

    internal static IEnumerator Capture(string output, string id, double seconds,
        IGameSpeedController speed, IDungeonGameSaveSlotService saves, IObjectResolver services = null)
    {
        if (Application.isEditor || Application.isBatchMode || !DungeonPersistencePaths.IsIsolatedVerification
            || SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
            throw new InvalidOperationException("Rendered capture requires an isolated non-batch Player with graphics.");
        if (Screen.width != 2560 || Screen.height != 1440)
            throw new InvalidOperationException($"Native QHD required; actual={Screen.width}x{Screen.height}.");
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
        var desktopContext = new {
            station = WindowNative.ObjectName(WindowNative.GetProcessWindowStation()),
            desktop = WindowNative.ObjectName(WindowNative.GetThreadDesktop(WindowNative.GetCurrentThreadId()))
        };
#else
        object desktopContext = null;
#endif
        File.WriteAllText(Path.Combine(output, id + "-render-state.json"), JsonConvert.SerializeObject(new {
            scene = SceneManager.GetActiveScene().name,
            Application.isFocused, Application.runInBackground,
            renderFrameInterval = OnDemandRendering.renderFrameInterval,
            mainDisplayActive = Display.main.active,
            mainDisplayWidth = Display.main.renderingWidth, mainDisplayHeight = Display.main.renderingHeight,
            cameras = Camera.allCameras.Select(camera => new {
                camera.name, camera.enabled, camera.isActiveAndEnabled, camera.cullingMask,
                camera.pixelWidth, camera.pixelHeight, camera.targetDisplay,
                targetTexture = camera.targetTexture != null ? camera.targetTexture.name : null
            }).ToArray()
        }, Formatting.Indented));
        const int capacity = 18000;
        var samples = new Sample[capacity];
        var timings = new FrameTiming[capacity];
        var readback = new FrameTiming[1];
        int count = 0, timingCount = 0;
        using var gc = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "GC Allocated In Frame", 1);
        yield return null;
        double started = Time.realtimeSinceStartupAsDouble, previous = started;
        double gameStarted = Time.timeAsDouble;
        float requestedScale = speed.Speed;
        float initialObservedTimeScale = Time.timeScale;
        bool traceRequested = Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_NATIVE_CPU_TRACE") == "1";
        bool tickMarkersRequested = Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_NATIVE_TICK_MARKERS") == "1";
        if (tickMarkersRequested && (!traceRequested || services == null || requestedScale != 4f))
            throw new InvalidOperationException("Native service markers require the owned four-speed CPU trace and gameplay container.");
        if (traceRequested && !Debug.isDebugBuild)
            throw new InvalidOperationException("Native CPU trace requires a Development Player.");
        if (traceRequested)
        {
            Profiler.enabled = false;
            Profiler.enableBinaryLog = false;
        }
        int originalProfilerBuffer = traceRequested ? Profiler.maxUsedMemory : 0;
        bool traceStarted = false;
        NativeTickMarkers tickMarkers = null;
        double traceStart = 0d, traceStop = 0d;
        string tracePath = Path.Combine(output, id + "-cpu.raw");
        int cameraRenderCompletions = 0;
        void ObserveCameraRendering(ScriptableRenderContext context, Camera camera) => cameraRenderCompletions++;
        ulong lastTimestamp = 0;
        RenderPipelineManager.endCameraRendering += ObserveCameraRendering;
        try
        {
            while (Time.realtimeSinceStartupAsDouble - started < seconds && count < capacity)
            {
                if (traceRequested && requestedScale == 4f && !traceStarted
                    && Time.realtimeSinceStartupAsDouble - started >= Math.Max(0d, seconds - 5d))
                {
                    if (File.Exists(tracePath)) throw new IOException("Preserve existing CPU trace.");
                    if (tickMarkersRequested) tickMarkers = new NativeTickMarkers(services);
                    Profiler.maxUsedMemory = 64 * 1024 * 1024;
                    Profiler.enableAllocationCallstacks = false;
                    Profiler.logFile = tracePath;
                    Profiler.enableBinaryLog = true;
                    traceStart = Time.realtimeSinceStartupAsDouble;
                    Profiler.enabled = true;
                    traceStarted = true;
                }
                FrameTimingManager.CaptureFrameTimings();
                yield return null;
                double now = Time.realtimeSinceStartupAsDouble;
                samples[count++] = new Sample {
                    Frame = Time.frameCount, WallMs = (now - previous) * 1000,
                    DeltaMs = Time.unscaledDeltaTime * 1000,
                    GcBytes = gc.Valid ? gc.LastValue : -1,
                    ManagedBytes = UnityEngine.Profiling.Profiler.GetMonoUsedSizeLong(),
                    TimeScale = Time.timeScale, DesiredSpeed = speed.Speed,
                    SessionPaused = speed.IsPaused, SaveInProgress = saves.IsSaving
                };
                previous = now;
                if (FrameTimingManager.GetLatestTimings(1, readback) > 0
                    && readback[0].frameStartTimestamp != lastTimestamp)
                {
                    timings[timingCount++] = readback[0];
                    lastTimestamp = readback[0].frameStartTimestamp;
                }
            }
        }
        finally
        {
            RenderPipelineManager.endCameraRendering -= ObserveCameraRendering;
            if (traceStarted)
            {
                Profiler.enabled = false;
                Profiler.logFile = string.Empty;
                Profiler.enableBinaryLog = false;
                Profiler.maxUsedMemory = originalProfilerBuffer;
                traceStop = Time.realtimeSinceStartupAsDouble;
            }
            if (tickMarkers != null)
            {
                tickMarkers.Dispose();
                File.WriteAllText(Path.Combine(output, id + "-tick-producers.json"),
                    JsonConvert.SerializeObject(tickMarkers.Report(), Formatting.Indented));
            }
        }
        if (traceStarted)
        {
            if (!File.Exists(tracePath) || new FileInfo(tracePath).Length == 0L)
                throw new IOException("Native CPU trace produced no data.");
            File.WriteAllText(Path.Combine(output, id + "-cpu-trace.json"), JsonConvert.SerializeObject(new {
                path = tracePath, bytes = new FileInfo(tracePath).Length,
                realSeconds = traceStop - traceStart, bufferBytes = 64 * 1024 * 1024,
                development = Debug.isDebugBuild, allocationCallstacks = false,
                scope = "Final5real seconds of4x capture; bounded native CPU diagnostic, not final FPS acceptance."
            }, Formatting.Indented));
        }
        double elapsed = Time.realtimeSinceStartupAsDouble - started;
        double gameElapsed = Time.timeAsDouble - gameStarted;
        if (services != null)
        {
            var bubbles = services.Resolve<ICharacterLifetimeQuery>().AllCharacters
                .Where(actor => actor != null && actor.DialogueRuntime != null)
                .Select(actor => new {
                    actor = actor.name,
                    authored = actor.DialogueRuntime.AuthoredBubbleCount,
                    offscreen = actor.DialogueRuntime.SuppressedOffscreenBubbleCount,
                    unselected = actor.DialogueRuntime.UnselectedBubbleCount,
                    key = actor.DialogueRuntime.LastTemplateKey,
                    line = actor.DialogueRuntime.LastAuthoredBubbleLine,
                    visibleLine = actor.DialogueRuntime.LastBubbleLine
                }).ToArray();
            File.WriteAllText(Path.Combine(output, id + "-authored-bubbles.json"),
                JsonConvert.SerializeObject(bubbles, Formatting.Indented));
        }
        using (var writer = new StreamWriter(new FileStream(Path.Combine(output, id + "-player-frames.csv"), FileMode.CreateNew)))
        {
            writer.WriteLine("unity_frame,wall_ms,unscaled_delta_ms,gc_allocated_bytes,mono_used_bytes,observed_time_scale,desired_speed,session_paused,save_in_progress");
            for (int i = 0; i < count; i++)
            {
                Sample value = samples[i];
                writer.WriteLine(FormattableString.Invariant($"{value.Frame},{value.WallMs:R},{value.DeltaMs:R},{value.GcBytes},{value.ManagedBytes},{value.TimeScale:R},{value.DesiredSpeed},{value.SessionPaused},{value.SaveInProgress}"));
            }
        }
        // FrameTiming readbacks can lag the current Unity frame. Keep their own
        // native timestamp; never attach a previous GPU frame to current work.
        using (var writer = new StreamWriter(new FileStream(Path.Combine(output, id + "-gpu-cpu.csv"), FileMode.CreateNew)))
        {
            writer.WriteLine("native_start_timestamp,cpu_frame_ms,cpu_main_ms,cpu_present_wait_ms,cpu_render_ms,gpu_ms");
            for (int i = 0; i < timingCount; i++)
            {
                FrameTiming value = timings[i];
                writer.WriteLine(FormattableString.Invariant($"{value.frameStartTimestamp},{value.cpuFrameTime:R},{value.cpuMainThreadFrameTime:R},{value.cpuMainThreadPresentWaitTime:R},{value.cpuRenderThreadFrameTime:R},{value.gpuFrameTime:R}"));
            }
        }
        double[] ordered = samples.Take(count).Select(value => value.WallMs).OrderBy(value => value).ToArray();
        double Percentile(double percentile) => ordered.Length == 0 ? -1
            : ordered[Math.Max(0, (int)Math.Ceiling(ordered.Length * percentile) - 1)];
        var pipeline = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
        File.WriteAllText(Path.Combine(output, id + "-player-summary.json"), JsonConvert.SerializeObject(new {
            id, samples = count, seconds = elapsed, gameSeconds = gameElapsed,
            requestedScale, initialObservedTimeScale, achievedScale = gameElapsed / elapsed,
            cameraRenderCompletions,
            averageMs = count == 0 ? -1 : ordered.Average(), p99Ms = Percentile(.99), p999Ms = Percentile(.999),
            framesOver16_67Ms = ordered.Count(value => value > 16.67),
            nativeTimings = timingCount, gpuTimingsPositive = timings.Take(timingCount).Count(value => value.gpuFrameTime > 0),
            frameTimingEnabled = FrameTimingManager.IsFeatureEnabled(), gcRecorderAvailable = gc.Valid,
            development = Debug.isDebugBuild, unity = Application.unityVersion,
            cpu = SystemInfo.processorType, gpu = SystemInfo.graphicsDeviceName,
            graphicsApi = SystemInfo.graphicsDeviceType.ToString(), screenWidth = Screen.width, screenHeight = Screen.height,
            quality = QualitySettings.names[QualitySettings.GetQualityLevel()], renderPipeline = GraphicsSettings.currentRenderPipeline?.name,
            renderScale = pipeline != null ? pipeline.renderScale : 1f,
            scalableWidth = ScalableBufferManager.widthScaleFactor, scalableHeight = ScalableBufferManager.heightScaleFactor,
            vSyncCount = QualitySettings.vSyncCount, targetFrameRate = Application.targetFrameRate,
            headlessEvidence = Environment.GetEnvironmentVariable("DUNGEONSTORY_V27_HEADLESS_EVIDENCE"),
            desktopContext,
            finalPerformanceAcceptance = false, percentileMethod = "nearest-rank",
            scope = "Operational Player timing diagnostic; GPU, gameplay image and presentation evidence require separate acceptance. Native timings use independent timestamps."
        }, Formatting.Indented));
        if (count < 120) throw new InvalidOperationException("Too few Player samples; raw data preserved: " + count);
        Debug.Log("OPERATIONAL_PLAYER_CAPTURE=" + id + "; frames=" + count + "; nativeTimings=" + timingCount);
    }

    // Diagnostic-only lease over the dispatcher's existing arrays. Resolving a
    // fresh ContainerLocal list would not necessarily observe the active loop.
    private sealed class NativeTickMarkers : IDisposable
    {
        private readonly ITickable[] ticks, originalTicks;
        private readonly ILateTickable[] lateTicks, originalLateTicks;
        private readonly TickMarker[] tickMarkers;
        private readonly LateTickMarker[] lateMarkers;
        private bool restored;

        internal NativeTickMarkers(IObjectResolver services)
            : this(ReadEntries<ITickable>(services, "TickableLoopItem"),
                ReadEntries<ILateTickable>(services, "LateTickableLoopItem")) { }

        internal NativeTickMarkers(ITickable[] ticks, ILateTickable[] lateTicks)
        {
            if (ticks == null || ticks.GetType() != typeof(ITickable[]) || ticks.Length == 0
                || lateTicks == null || lateTicks.GetType() != typeof(ILateTickable[]) || lateTicks.Length == 0)
                throw new InvalidOperationException("Native attribution requires the pinned gameplay Tick/LateTick arrays.");
            this.ticks = ticks; this.lateTicks = lateTicks;
            originalTicks = (ITickable[])ticks.Clone();
            originalLateTicks = (ILateTickable[])lateTicks.Clone();
            // Create both sets before touching the dispatcher.
            tickMarkers = originalTicks.Select(target => new TickMarker(target)).ToArray();
            lateMarkers = originalLateTicks.Select(target => new LateTickMarker(target)).ToArray();
            for (int i = 0; i < ticks.Length; i++) ticks[i] = tickMarkers[i];
            for (int i = 0; i < lateTicks.Length; i++) lateTicks[i] = lateMarkers[i];
        }

        private static T[] ReadEntries<T>(IObjectResolver services, string loopName)
        {
            const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Instance
                | System.Reflection.BindingFlags.NonPublic;
            var dispatcher = services.Resolve<EntryPointDispatcher>();
            object composite = typeof(EntryPointDispatcher).GetField("disposable", flags)?.GetValue(dispatcher);
            var owned = composite?.GetType().GetField("disposables", flags)?.GetValue(composite) as IEnumerable<IDisposable>
                ?? throw new InvalidOperationException("Pinned dispatcher ownership stack changed.");
            object loop = owned.Single(value => value.GetType().FullName == "VContainer.Unity." + loopName);
            return loop.GetType().GetField("entries", flags)?.GetValue(loop) as T[]
                ?? throw new InvalidOperationException("Pinned dispatcher entries changed: " + loopName);
        }

        public void Dispose()
        {
            if (restored) return;
            bool changed = false;
            for (int i = 0; i < ticks.Length; i++)
            {
                changed |= !ReferenceEquals(ticks[i], tickMarkers[i]);
                ticks[i] = originalTicks[i];
            }
            for (int i = 0; i < lateTicks.Length; i++)
            {
                changed |= !ReferenceEquals(lateTicks[i], lateMarkers[i]);
                lateTicks[i] = originalLateTicks[i];
            }
            restored = true;
            if (changed) throw new InvalidOperationException("Native attribution dispatcher ownership changed during capture.");
        }

        internal object Report() => new {
            restored,
            ticks = originalTicks.Select((target, i) => new { type = target.GetType().FullName, calls = tickMarkers[i].Calls }),
            lateTicks = originalLateTicks.Select((target, i) => new { type = target.GetType().FullName, calls = lateMarkers[i].Calls }),
            scope = "Actual dispatcher entries wrapped only during the native raw interval; order, original calls and exceptions preserved."
        };
    }

    private sealed class TickMarker : ITickable
    {
        private readonly ITickable target;
        private readonly ProfilerMarker marker;
        internal int Calls { get; private set; }
        internal TickMarker(ITickable target)
        { this.target = target; marker = new ProfilerMarker("Audit.Tick." + target.GetType().FullName); }
        public void Tick() { using (marker.Auto()) { Calls++; target.Tick(); } }
    }

    private sealed class LateTickMarker : ILateTickable
    {
        private readonly ILateTickable target;
        private readonly ProfilerMarker marker;
        internal int Calls { get; private set; }
        internal LateTickMarker(ILateTickable target)
        { this.target = target; marker = new ProfilerMarker("Audit.LateTick." + target.GetType().FullName); }
        public void LateTick() { using (marker.Auto()) { Calls++; target.LateTick(); } }
    }

#if UNITY_EDITOR
    internal static void VerifyNativeTickMarkersForBuild()
    {
        var calls = new List<string>();
        var expected = new InvalidOperationException("owned marker exception probe");
        var first = new TickMarkerProbe("first", calls, null);
        var second = new TickMarkerProbe("second", calls, expected);
        ITickable[] ticks = { first, second };
        ILateTickable[] late = { first };
        bool observed = false;
        using (var lease = new NativeTickMarkers(ticks, late))
        {
            ticks[0].Tick();
            try { ticks[1].Tick(); } catch (InvalidOperationException error) { observed = ReferenceEquals(error, expected); }
            late[0].LateTick();
        }
        if (!observed || !calls.SequenceEqual(new[] { "first.Tick", "second.Tick", "first.LateTick" })
            || !ReferenceEquals(ticks[0], first) || !ReferenceEquals(ticks[1], second) || !ReferenceEquals(late[0], first))
            throw new InvalidOperationException("Native marker lease changed calls, exceptions or restoration.");
        Debug.Log("NATIVE_TICK_MARKER_LEASE_PASS; order/one-call/exception/restoration");
    }

    private sealed class TickMarkerProbe : ITickable, ILateTickable
    {
        private readonly string id; private readonly List<string> calls; private readonly Exception error;
        internal TickMarkerProbe(string id, List<string> calls, Exception error)
        { this.id = id; this.calls = calls; this.error = error; }
        public void Tick() { calls.Add(id + ".Tick"); if (error != null) throw error; }
        public void LateTick() => calls.Add(id + ".LateTick");
    }
#endif

    internal static IEnumerator CaptureScreenshot(string output, string id)
    {
        ScreenCapture.CaptureScreenshot(Path.Combine(output, id + "-player.png"));
        yield return new WaitForEndOfFrame();
    }

    internal static IEnumerator RenderSmoke(string output)
    {
        if (Application.isEditor || Application.isBatchMode || !DungeonPersistencePaths.IsIsolatedVerification
            || SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null || Screen.width != 2560 || Screen.height != 1440)
            throw new InvalidOperationException("Render smoke requires the isolated native QHD graphics Player.");
        yield return null;
        Camera camera = Camera.main;
        if (camera == null) throw new InvalidOperationException("Normal GameplayScene has no tagged main camera.");
        var pipeline = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
        if (pipeline == null) throw new InvalidOperationException("Render smoke requires the configured URP asset.");
        bool pipelineInitializedBefore = RenderPipelineManager.currentPipeline != null;
        File.WriteAllText(Path.Combine(output, "render-smoke-window-before.json"),
            JsonConvert.SerializeObject(CaptureNativeWindowState(), Formatting.Indented));
        var request = new RenderPipeline.StandardRequest();
        bool supported = RenderPipeline.SupportsRenderRequest(camera, request);
        Vector3 cameraPosition = camera.transform.position;
        File.WriteAllText(Path.Combine(output, "render-smoke-state.json"), JsonConvert.SerializeObject(new {
            scene = SceneManager.GetActiveScene().name, camera = camera.name,
            position = new { cameraPosition.x, cameraPosition.y, cameraPosition.z }, camera.orthographicSize,
            width = Screen.width, height = Screen.height, pipelineInitializedBefore,
            pipelineInitializedAfterSupportCheck = RenderPipelineManager.currentPipeline != null, supported,
            gpu = SystemInfo.graphicsDeviceName, api = SystemInfo.graphicsDeviceType.ToString(),
            pipeline.msaaSampleCount, Application.isFocused, Application.runInBackground,
            renderFrameInterval = OnDemandRendering.renderFrameInterval,
            mainDisplayActive = Display.main.active,
            camera.enabled, camera.isActiveAndEnabled, camera.cullingMask, camera.targetDisplay,
            postLateUpdate = CaptureRenderLoopStages(), finalPerformanceAcceptance = false
        }, Formatting.Indented));
        if (!supported) throw new InvalidOperationException("Configured pipeline does not support StandardRequest.");
        var target = new RenderTexture(2560, 1440, 24, RenderTextureFormat.ARGB32) {
            name = "OperationalRenderSmoke", antiAliasing = pipeline.msaaSampleCount
        };
        Texture2D pixels = null;
        RenderTexture previousActive = RenderTexture.active, previousTarget = camera.targetTexture;
        int completions = 0;
        int beforeRenderEvents = 0, canvasRenderEvents = 0, contextStarts = 0;
        void Observe(ScriptableRenderContext context, Camera rendered) => completions++;
        void ObserveBeforeRender() => beforeRenderEvents++;
        void ObserveCanvas() => canvasRenderEvents++;
        void ObserveContext(ScriptableRenderContext context, List<Camera> cameras) => contextStarts++;
        RenderPipelineManager.endCameraRendering += Observe;
        RenderPipelineManager.beginContextRendering += ObserveContext;
        Application.onBeforeRender += ObserveBeforeRender;
        Canvas.willRenderCanvases += ObserveCanvas;
        try
        {
            if (!target.Create()) throw new InvalidOperationException("QHD render smoke target creation failed.");
            request.destination = target;
            RenderPipeline.SubmitRenderRequest(camera, request);
            RenderTexture.active = target;
            pixels = new Texture2D(target.width, target.height, TextureFormat.RGB24, false);
            pixels.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0);
            pixels.Apply(false, false);
            File.WriteAllBytes(Path.Combine(output, "render-smoke.png"), pixels.EncodeToPNG());
            int explicitCompletions = completions;
            int explicitContextStarts = contextStarts;
            if (explicitCompletions == 0)
                throw new InvalidOperationException("Explicit render request produced no camera completion callback.");
            RenderTexture.active = previousActive;
            camera.targetTexture = target;
            int nativeTimings = 0, positiveGpuTimings = 0;
            ulong lastTimestamp = 0;
            var timing = new FrameTiming[1];
            for (int frame = 0; frame < 120; frame++)
            {
                FrameTimingManager.CaptureFrameTimings();
                yield return null;
                if (FrameTimingManager.GetLatestTimings(1, timing) > 0
                    && timing[0].frameStartTimestamp != lastTimestamp)
                {
                    lastTimestamp = timing[0].frameStartTimestamp;
                    nativeTimings++;
                    if (timing[0].gpuFrameTime > 0) positiveGpuTimings++;
                }
            }
            File.WriteAllText(Path.Combine(output, "render-smoke-window-after.json"),
                JsonConvert.SerializeObject(CaptureNativeWindowState(), Formatting.Indented));
            File.WriteAllText(Path.Combine(output, "render-smoke-result.json"), JsonConvert.SerializeObject(new {
                requestCompleted = true, explicitCameraRenderCompletions = explicitCompletions,
                automaticTargetFrames = 120, automaticCameraRenderCompletions = completions - explicitCompletions,
                nativeTimings, positiveGpuTimings,
                beforeRenderEvents, canvasRenderEvents,
                explicitContextStarts, automaticContextStarts = contextStarts - explicitContextStarts,
                width = target.width, height = target.height,
                readback = "Synchronous GPU ReadPixels; smoke only, not a frame benchmark.",
                imageAcceptancePending = true, presentationToUserDisplay = false, finalPerformanceAcceptance = false
            }, Formatting.Indented));
            if (completions == explicitCompletions)
                throw new InvalidOperationException("Automatic camera rendering did not run; see render-smoke window, loop and callback observations.");
            RenderTexture.active = target;
            pixels.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0);
            pixels.Apply(false, false);
            File.WriteAllBytes(Path.Combine(output, "render-smoke-automatic.png"), pixels.EncodeToPNG());
        }
        finally
        {
            RenderPipelineManager.endCameraRendering -= Observe;
            RenderPipelineManager.beginContextRendering -= ObserveContext;
            Application.onBeforeRender -= ObserveBeforeRender;
            Canvas.willRenderCanvases -= ObserveCanvas;
            camera.targetTexture = previousTarget;
            RenderTexture.active = previousActive;
            target.Release();
            UnityEngine.Object.Destroy(target);
            if (pixels != null) UnityEngine.Object.Destroy(pixels);
        }
    }

    private static object[] CaptureRenderLoopStages()
    {
        var loop = UnityEngine.LowLevel.PlayerLoop.GetCurrentPlayerLoop();
        var post = (loop.subSystemList ?? Array.Empty<UnityEngine.LowLevel.PlayerLoopSystem>())
            .FirstOrDefault(stage => stage.type == typeof(UnityEngine.PlayerLoop.PostLateUpdate));
        return (post.subSystemList ?? Array.Empty<UnityEngine.LowLevel.PlayerLoopSystem>())
            .Select(stage => (object)new { type = stage.type?.FullName,
                nativeUpdate = stage.updateFunction != IntPtr.Zero, managedUpdate = stage.updateDelegate != null })
            .ToArray();
    }

    private static object CaptureNativeWindowState()
    {
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
        using var process = System.Diagnostics.Process.GetCurrentProcess();
        WindowNative.RequirePrivateDesktop(out string station, out string desktop);
        if (!WindowNative.ProcessIdToSessionId((uint)process.Id, out uint session))
            throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error(), "Read Player session");
        var windows = new List<object>();
        WindowNative.EnumWindow callback = (window, _) => {
            uint thread = WindowNative.GetWindowThreadProcessId(window, out uint owner);
            if (owner != (uint)process.Id) return true;
            var name = new StringBuilder(256);
            bool named = WindowNative.GetClassNameW(window, name, name.Capacity) > 0;
            bool rectRead = WindowNative.GetWindowRect(window, out var rect);
            int rectError = rectRead ? 0 : Marshal.GetLastWin32Error();
            bool clientRead = WindowNative.GetClientRect(window, out var client);
            int clientError = clientRead ? 0 : Marshal.GetLastWin32Error();
            var placement = new WindowNative.Placement { Length = Marshal.SizeOf<WindowNative.Placement>() };
            bool placementRead = WindowNative.GetWindowPlacement(window, ref placement);
            int placementError = placementRead ? 0 : Marshal.GetLastWin32Error();
            uint style = unchecked((uint)WindowNative.GetWindowLongPtrW(window, -16).ToInt64());
            windows.Add(new { handle = window.ToInt64().ToString("X", CultureInfo.InvariantCulture), thread,
                className = named ? name.ToString() : null,
                style = style.ToString("X8", CultureInfo.InvariantCulture), visibleStyle = (style & 0x10000000u) != 0,
                visible = WindowNative.IsWindowVisible(window), minimized = WindowNative.IsIconic(window),
                rectRead, rectError, windowRect = rectRead ? (object)rect : null,
                clientRead, clientError, clientRect = clientRead ? (object)client : null,
                placementRead, placementError, placement = placementRead ? (object)placement : null });
            return true;
        };
        if (!WindowNative.EnumWindows(callback, IntPtr.Zero))
            throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error(), "Enumerate own Player windows");
        return new { processId = process.Id, sessionId = session, station, desktop, windows,
            scope = "Read-only native windows owned by this isolated Player; no focus, input, visibility or desktop mutation." };
#else
        throw new PlatformNotSupportedException("Native window observations require the Windows Player.");
#endif
    }

#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
    private static class WindowNative
    {
        [StructLayout(LayoutKind.Sequential)] internal struct Rect { public int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential)] internal struct Point { public int X, Y; }
        [StructLayout(LayoutKind.Sequential)] internal struct Placement
        {
            public int Length, Flags, ShowCommand;
            public Point MinPosition, MaxPosition;
            public Rect NormalPosition;
        }
        internal delegate bool EnumWindow(IntPtr window, IntPtr parameter);
        [DllImport("user32.dll", SetLastError = true)] internal static extern bool EnumWindows(EnumWindow callback, IntPtr parameter);
        [DllImport("user32.dll")] internal static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] internal static extern int GetClassNameW(IntPtr window, StringBuilder name, int maximum);
        [DllImport("user32.dll", SetLastError = true)] internal static extern bool GetWindowRect(IntPtr window, out Rect rect);
        [DllImport("user32.dll", SetLastError = true)] internal static extern bool GetClientRect(IntPtr window, out Rect rect);
        [DllImport("user32.dll", SetLastError = true)] internal static extern bool GetWindowPlacement(IntPtr window, ref Placement placement);
        [DllImport("user32.dll")] internal static extern bool IsWindowVisible(IntPtr window);
        [DllImport("user32.dll")] internal static extern bool IsIconic(IntPtr window);
        [DllImport("user32.dll")] internal static extern IntPtr GetWindowLongPtrW(IntPtr window, int index);
        [DllImport("user32.dll")] internal static extern IntPtr GetProcessWindowStation();
        [DllImport("user32.dll")] internal static extern IntPtr GetThreadDesktop(uint thread);
        [DllImport("kernel32.dll")] internal static extern uint GetCurrentThreadId();
        [DllImport("kernel32.dll", SetLastError = true)] internal static extern bool ProcessIdToSessionId(uint process, out uint session);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool GetUserObjectInformationW(IntPtr handle, int index, StringBuilder name, uint length, out uint needed);
        internal static string ObjectName(IntPtr handle)
        {
            var name = new StringBuilder(512);
            if (!GetUserObjectInformationW(handle, 2, name, (uint)(name.Capacity * 2), out _))
                throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error(), "Read Player station/desktop");
            return name.ToString();
        }
        internal static void RequirePrivateDesktop(out string station, out string desktop)
        {
            station = ObjectName(GetProcessWindowStation());
            desktop = ObjectName(GetThreadDesktop(GetCurrentThreadId()));
            if (station.Equals("WinSta0", StringComparison.OrdinalIgnoreCase)
                || !desktop.StartsWith("DungeonStoryQA_", StringComparison.Ordinal))
                throw new InvalidOperationException("Window diagnostics require the launcher's isolated station/desktop.");
        }
    }
#endif
}
