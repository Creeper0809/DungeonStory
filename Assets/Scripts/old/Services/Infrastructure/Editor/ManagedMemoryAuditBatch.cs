#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using Newtonsoft.Json.Linq;
using Unity.Profiling.Memory;
using UnityEditor;
using UnityEditorInternal;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Profiling;
using UnityEngine.SceneManagement;
using VContainer;
using SnapshotProfiler = Unity.Profiling.Memory.MemoryProfiler;

// Opt-in isolated evidence entry. No large regression fixture or profiler raw
// history is loaded. Capturing a snapshot is not an ordinary frame-time sample.
[InitializeOnLoad]
public static class ManagedMemoryAuditBatch
{
    private const string Key = "DungeonStory.ManagedMemoryAudit.";
    private const CaptureFlags Flags = CaptureFlags.ManagedObjects | CaptureFlags.NativeObjects;
    private static readonly Stack<IEnumerator> Work = new();
    private static GameplayPerformanceWorldConfigurator configuration;
    private static IObjectResolver gameplay;
    private static ManagedMemoryAuditCanary retainedCanary;
    private static int lastFrame = -1;
    private static bool finishing;
    private static string Output => Path.GetDirectoryName(DungeonPersistencePaths.Root);

    [Serializable]
    private sealed class ManagedMemoryAuditCanary
    {
        public string Tag;
        public byte[] Payload = new byte[65536];
        public CharacterSkillCapabilityFormulaDefinition[] ValidationDefinitions;
    }

    static ManagedMemoryAuditBatch()
    {
        EditorApplication.update += Pump;
        Application.logMessageReceived += Observe;
    }

    public static void RequestForBatch() => Request(false);
    public static void RequestDefinitionValidationForBatch() => Request(true);

    private static void Request(bool definitionRetention)
    {
        Require(Application.isBatchMode && DungeonPersistencePaths.IsIsolatedVerification,
            "Managed memory audit requires isolated batch persistence.");
        Require(!EditorApplication.isPlayingOrWillChangePlaymode && !SceneManager.GetActiveScene().isDirty,
            "Preserve any running or unsaved Editor state.");
        Require(!SessionState.GetBool(Key + "pending", false), "Another memory audit is pending.");
        Require(!File.Exists(Path.Combine(Output, "memory-audit-result.json")), "Memory audit output is create-only.");
        SessionState.SetString(Key + "source", V27CurrentSourceEvidenceDigest.ComputeAllScriptsDigest());
        SessionState.SetString(Key + "started", Now.ToString("R", CultureInfo.InvariantCulture));
        SessionState.SetString(Key + "phase", definitionRetention ? "definition-retention" : "editor-before-play");
        SessionState.SetBool(Key + "definitionRetention", definitionRetention);
        SessionState.SetString(Key + "errors", "");
        SessionState.SetBool(Key + "failed", false);
        SessionState.SetBool(Key + "pending", true);
        SessionState.SetBool(Key + "profilerEnabled", ProfilerDriver.enabled);
        ProfilerDriver.enabled = false;
        ProfilerDriver.ClearAllFrames();
        Environment.SetEnvironmentVariable("DUNGEONSTORY_LIVE_NARRATIVE_CAPTURE", "1");
        Write("memory-audit-policy.json", new JObject {
            ["source"] = SessionState.GetString(Key + "source", ""), ["flags"] = Flags.ToString(),
            ["headless"] = true, ["screenshotRequested"] = false, ["modelDeferred"] = true,
            ["largeRegressionFixturesLoaded"] = false, ["rawProfilerHistoryEnabled"] = false,
            ["explicitGcCollectCalled"] = false, ["heapBytesReadByMetadataProbe"] = false,
            ["definitionValidationCanary"] = definitionRetention,
            ["scope"] = definitionRetention ? "One fresh owned isolated Editor and64prepared definition validation cache roots; one snapshot, no world writes. Not frame-time/OS RAM/dominator evidence."
                : "One owned Editor: before Play/current loaded scene, controlled game baseline, controlled100, after Play. Snapshot may stop/collect; not frame-time or leak proof."
        }.ToString());
    }

    private static double Now => EditorApplication.timeSinceStartup;
    private static void Pump()
    {
        if (!SessionState.GetBool(Key + "pending", false) || finishing) return;
        try
        {
            Require(Now - double.Parse(SessionState.GetString(Key + "started", "0"), CultureInfo.InvariantCulture) < 480,
                "Managed memory audit exceeded its480-second owned window.");
            Require(!SessionState.GetBool(Key + "failed", false), "A console error occurred during memory audit.");
            if (EditorApplication.isCompiling || EditorApplication.isUpdating) return;
            if (EditorApplication.isPlaying)
            {
                if (lastFrame == Time.frameCount) return;
                lastFrame = Time.frameCount;
            }
            if (Work.Count == 0) Work.Push(RunPhase());
            while (Work.Count != 0)
            {
                IEnumerator current = Work.Peek();
                if (current.MoveNext())
                {
                    if (current.Current is IEnumerator nested) { Work.Push(nested); continue; }
                    Require(current.Current == null, "Unsupported memory audit yield.");
                    return;
                }
                (Work.Pop() as IDisposable)?.Dispose();
            }
        }
        catch (Exception error)
        {
            AddError(error.ToString());
            Debug.LogException(error);
            Complete(false);
        }
    }

    private static IEnumerator RunPhase()
    {
        string phase = SessionState.GetString(Key + "phase", "");
        if (phase == "definition-retention")
        {
            yield return Capture(phase);
            Complete(true);
            yield break;
        }
        if (phase == "editor-before-play")
        {
            yield return Capture(phase);
            SessionState.SetString(Key + "phase", "gameplay");
            EditorSceneManager.OpenScene("Assets/Scenes/GameplayScene.unity", OpenSceneMode.Single);
            EditorApplication.EnterPlaymode();
            yield break;
        }
        if (phase == "gameplay")
        {
            double deadline = Now + 45;
            DungeonRuntimeLifetimeScope scope = null;
            while (!EditorApplication.isPlaying
                || (scope = UnityEngine.Object.FindFirstObjectByType<DungeonRuntimeLifetimeScope>())?.Container == null)
            {
                Require(Now < deadline, "Memory audit gameplay container did not become ready.");
                yield return null;
            }
            gameplay = scope.Container;
            var queue = gameplay.Resolve<ILocalLlmRuntimeProvider>().GetRequiredRuntime() as LocalLlmRequestQueue;
            Require(queue != null && queue.RunningCount == 0 && !queue.IsBundledModelStarting
                && !queue.IsBundledModelRunning && !queue.HasConfiguredEndpoint, "Model isolation was not honored.");
            queue.ConfigureIsolatedRequestCapture(_ => throw new InvalidOperationException("No model dispatch in memory audit."));
            queue.ConfigureIsolatedAutomaticDispatch(false);
            Write("memory-model-isolation.txt", "nativeInference=false\nqueuedRequestsRetained=true\nresponsesInjected=false\n");
            string party = StartPartyPreparationPlayModeVerifier.RunFastCommitForDebug();
            Write("memory-party-bootstrap.txt", party);
            Require(party.StartsWith("committed=True;", StringComparison.Ordinal), "Memory audit party preparation failed: " + party);
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1;
            gameplay.Resolve<IGameSpeedController>().SetSpeed(1);
            gameplay.Resolve<IGameSpeedController>().SetPaused(false);
            for (int i = 0; i < 180; i++) yield return null;
            gameplay.Resolve<IGameSpeedController>().SetPaused(true);
            yield return Capture("game-baseline");
            gameplay.Resolve<IGameSpeedController>().SetPaused(false);

            var options = GameplayPerformanceOptions.CreateEditor("managed-population-100", 100, 0, 256, 32, 4,
                180, 25, Path.Combine(Output, "managed-population-100-world.json"), Path.Combine(Output, "unused.png"),
                1, false, false, false, false, 0, 3);
            var report = new GameplayPerformanceReport();
            GameplayPerformanceReportEvaluator.Initialize(report, options);
            report.measurementIncludesRendering = false;
            report.measurementUsesNormalNewRun = false;
            configuration = new GameplayPerformanceWorldConfigurator(options, report);
            yield return configuration.ConfigureMeasuredWorld();
            for (int i = 0; i < 180; i++) yield return null;
            gameplay.Resolve<IGameSpeedController>().SetPaused(true);
            yield return Capture("population-100");
            configuration.Dispose(); configuration = null; gameplay = null;
            SessionState.SetString(Key + "phase", "editor-after-play");
            EditorApplication.ExitPlaymode();
            yield break;
        }
        if (phase == "editor-after-play")
        {
            while (EditorApplication.isPlayingOrWillChangePlaymode) yield return null;
            // Allow pending domain/scene destruction callbacks to settle; no explicit GC.
            for (int i = 0; i < 10; i++) yield return null;
            yield return Capture(phase);
            Complete(true);
            yield break;
        }
        throw new InvalidOperationException("Unknown managed memory audit phase: " + phase);
    }

    private static IEnumerator Capture(string id)
    {
        Require(!EditorApplication.isCompiling && !EditorApplication.isUpdating, "Capture cannot overlap compilation/import.");
        Require(!ProfilerDriver.enabled, "Raw profiler history must stay disabled during memory capture.");
        string path = Path.Combine(Output, id + ".snap");
        Require(!File.Exists(path), "Snapshot output is create-only: " + path);
        retainedCanary = new ManagedMemoryAuditCanary { Tag = id + ":" + Guid.NewGuid().ToString("N") };
        int definitionCount = 0;
        if (SessionState.GetBool(Key + "definitionRetention", false))
        {
            retainedCanary.ValidationDefinitions = DefinitionValidationReuseVerifier.CreateRetentionCanary();
            definitionCount = retainedCanary.ValidationDefinitions.Length;
            Require(definitionCount == 64, "Definition retention capture requires64roots.");
        }
        retainedCanary.Payload[0] = 17; retainedCanary.Payload[65535] = 233;
        string tag = retainedCanary.Tag;
        JObject before = Counters();
        if (id == "population-100") Require((int)before["actualActorsWithProfile"] == 100,
            "Memory audit did not reach exactly100actual actors.");
        double started = Now;
        bool done = false, succeeded = false;
        string completedPath = null;
        SnapshotProfiler.TakeSnapshot(path, (savedPath, success) => {
            completedPath = savedPath; succeeded = success; done = true;
        }, Flags);
        while (!done)
        {
            Require(Now - started < 90, "Snapshot callback did not complete: " + id);
            yield return null;
        }
        double captureSeconds = Now - started;
        Require(succeeded && string.Equals(Path.GetFullPath(completedPath), Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase),
            "Snapshot callback failed or returned a different path: " + id);
        Require(File.Exists(path) && new FileInfo(path).Length > 0, "Snapshot file is missing or empty: " + id);
        string sha;
        using (var stream = File.OpenRead(path))
        using (var hash = SHA256.Create()) sha = BitConverter.ToString(hash.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
        // Capture completion remains reviewable even if a later reader fails.
        Write(id + "-capture.json", new JObject {
            ["id"] = id, ["source"] = SessionState.GetString(Key + "source", ""),
            ["path"] = path, ["bytes"] = new FileInfo(path).Length, ["sha256"] = sha,
            ["callbackSucceeded"] = succeeded, ["captureSeconds"] = captureSeconds,
            ["before"] = before, ["afterCaptureBeforeMetadata"] = Counters(),
            ["canaryStaticRoot"] = "ManagedMemoryAuditBatch.retainedCanary", ["canaryTag"] = tag,
            ["canaryPayloadLength"] = 65536, ["metadataReadComplete"] = false,
            ["definitionValidationCanaryCount"] = definitionCount,
            ["heapObjectAndRootAnalysisComplete"] = false
        }.ToString());
        JObject metadata = ReadMetadata(path, id);
        Write(id + "-snapshot.json", new JObject {
            ["id"] = id, ["source"] = SessionState.GetString(Key + "source", ""),
            ["path"] = path, ["bytes"] = new FileInfo(path).Length, ["sha256"] = sha,
            ["callbackSucceeded"] = succeeded, ["captureSeconds"] = captureSeconds,
            ["before"] = before, ["afterCaptureAndMetadata"] = Counters(), ["metadata"] = metadata,
            ["canaryStaticRoot"] = "ManagedMemoryAuditBatch.retainedCanary", ["canaryTag"] = tag,
            ["canaryPayloadLength"] = 65536, ["canaryPayloadBoundaryBytes"] = new JArray(17, 233),
            ["definitionValidationCanaryCount"] = definitionCount,
            ["canaryReachableObjectsNotYetCrawled"] = true, ["explicitGcCollectCalled"] = false,
            ["gameClockPausedForCapture"] = EditorApplication.isPlaying
        }.ToString());
        retainedCanary = null;
    }

    private static JObject Counters() => new() {
        ["playing"] = EditorApplication.isPlaying, ["scene"] = SceneManager.GetActiveScene().path,
        ["frame"] = Time.frameCount, ["monoUsed"] = Profiler.GetMonoUsedSizeLong(),
        ["monoReserved"] = Profiler.GetMonoHeapSizeLong(), ["unityAllocated"] = Profiler.GetTotalAllocatedMemoryLong(),
        ["unityReserved"] = Profiler.GetTotalReservedMemoryLong(),
        ["actualActorsWithProfile"] = UnityEngine.Object.FindObjectsByType<CharacterActor>(
            FindObjectsInactive.Exclude, FindObjectsSortMode.None).Count(actor => actor.profile != null),
        ["editorGameQaMixed"] = true, ["processMemoryAuthority"] = "external Windows owned-job monitor"
    };

    // The installed legacy reader is used only for bounded metadata. Never ask it
    // for managedHeapSections.bytes; it does not supply a crawled object graph.
#pragma warning disable 0618
    private static JObject ReadMetadata(string path, string id)
    {
        using var snapshot = UnityEditor.Profiling.Memory.Experimental.PackedMemorySnapshot.Load(path);
        Require(snapshot.version >= 8 && snapshot.captureFlags == Flags, "Unexpected snapshot version/flags.");
        var vm = snapshot.virtualMachineInformation;
        Require(vm.pointerSize == IntPtr.Size && vm.objectHeaderSize > 0 && vm.arrayHeaderSize >= vm.objectHeaderSize,
            "Snapshot VM header metadata is invalid.");
        uint count = snapshot.typeDescriptions.GetNumEntries();
        Require(count > 0 && snapshot.managedHeapSections.GetNumEntries() > 0 && snapshot.gcHandles.GetNumEntries() > 0,
            "Managed snapshot metadata is incomplete.");
        bool canaryFound = false, stringFound = false;
        using (var writer = NewWriter(id + "-type-descriptions.tsv"))
        {
            writer.WriteLine("entry_index\ttype_index\tname\tassembly\tflags\tdeclared_size_not_instance_total");
            for (uint start = 0; start < count; start += 256)
            {
                uint length = Math.Min(256u, count - start);
                string[] names = new string[length], assemblies = new string[length];
                int[] indices = new int[length], sizes = new int[length];
                var flags = new UnityEditor.Profiling.Memory.Experimental.TypeFlags[length];
                snapshot.typeDescriptions.typeDescriptionName.GetEntries(start, length, ref names);
                snapshot.typeDescriptions.assembly.GetEntries(start, length, ref assemblies);
                snapshot.typeDescriptions.typeIndex.GetEntries(start, length, ref indices);
                snapshot.typeDescriptions.size.GetEntries(start, length, ref sizes);
                snapshot.typeDescriptions.flags.GetEntries(start, length, ref flags);
                for (int i = 0; i < length; i++)
                {
                    canaryFound |= names[i].Contains(nameof(ManagedMemoryAuditCanary));
                    stringFound |= names[i] == "System.String";
                    writer.WriteLine(string.Join("\t", start + i, indices[i], Cell(names[i]), Cell(assemblies[i]), flags[i], sizes[i]));
                }
            }
        }
        Require(canaryFound && stringFound, "Known managed type metadata was not found.");
        return new JObject {
            ["version"] = snapshot.version, ["flags"] = snapshot.captureFlags.ToString(),
            ["typeDescriptions"] = count, ["fieldDescriptions"] = snapshot.fieldDescriptions.GetNumEntries(),
            ["managedHeapSections"] = snapshot.managedHeapSections.GetNumEntries(),
            ["managedStacks"] = snapshot.managedStacks.GetNumEntries(), ["gcHandles"] = snapshot.gcHandles.GetNumEntries(),
            ["nativeObjects"] = snapshot.nativeObjects.GetNumEntries(), ["pointerSize"] = vm.pointerSize,
            ["objectHeaderSize"] = vm.objectHeaderSize, ["arrayHeaderSize"] = vm.arrayHeaderSize,
            ["canaryTypePresent"] = canaryFound, ["systemStringTypePresent"] = stringFound,
            ["heapBytesRead"] = false, ["objectCountsOrRootGraphCalculated"] = false,
            ["fullFormatCompatibilityProven"] = false
        };
    }
#pragma warning restore 0618

    private static string Cell(string value) => (value ?? "").Replace("\t", " ").Replace("\r", " ").Replace("\n", " ");
    private static void Observe(string text, string stack, LogType type)
    {
        if (SessionState.GetBool(Key + "pending", false)
            && (type == LogType.Error || type == LogType.Exception || type == LogType.Assert)) AddError(text + "\n" + stack);
    }
    private static void AddError(string error)
    {
        SessionState.SetBool(Key + "failed", true);
        string old = SessionState.GetString(Key + "errors", "");
        if (old.Length < 65536) SessionState.SetString(Key + "errors", old + "\n" + error);
    }
    private static void Complete(bool succeeded)
    {
        if (finishing) return;
        finishing = true;
        configuration?.Dispose(); configuration = null; gameplay = null; retainedCanary = null;
        bool passed = succeeded && !SessionState.GetBool(Key + "failed", false)
            && V27CurrentSourceEvidenceDigest.ComputeAllScriptsDigest() == SessionState.GetString(Key + "source", "");
        Write("memory-audit-errors.txt", SessionState.GetString(Key + "errors", ""));
        Write("memory-audit-result.json", new JObject { ["completed"] = passed,
            ["source"] = SessionState.GetString(Key + "source", ""), ["headless"] = true,
            ["modelDeferred"] = true, ["snapshotsExpected"] = SessionState.GetBool(Key + "definitionRetention", false)
                ? new JArray("definition-retention") : new JArray("editor-before-play", "game-baseline", "population-100", "editor-after-play"),
            ["heapObjectAndRootAnalysisComplete"] = false }.ToString());
        SessionState.SetBool(Key + "pending", false);
        ProfilerDriver.enabled = SessionState.GetBool(Key + "profilerEnabled", false);
        EditorApplication.Exit(passed ? 0 : 1);
    }
    private static StreamWriter NewWriter(string name)
    {
        Directory.CreateDirectory(Output);
        return new StreamWriter(new FileStream(Path.Combine(Output, name), FileMode.CreateNew));
    }
    private static void Write(string name, string text) { using var writer = NewWriter(name); writer.Write(text); }
    private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
}
#endif
