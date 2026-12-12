#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using Unity.Profiling;
using UnityEditor;
using UnityEditor.Profiling;
using UnityEditorInternal;
using UnityEngine;
using UnityEngine.Profiling;
using UnityEngine.SceneManagement;
using Debug = UnityEngine.Debug;

internal static class OutcomePagePayloadRawMeasurement
{
    private sealed class Trial
    {
        internal string Phase, Name;
        internal int Pair;
        internal bool After;
    }
    private static readonly ProfilerMarker Calibration = new(ProfilerCategory.Scripts, GameplayQueryCostCollector.CalibrationName);
    private static readonly string[] Phases = { "default-pool-constructor", "cold-first-rent", "warmed-rent-return", "prepared-promotion",
        "cold-first-large-rent", "warmed-large-rent-return", "prepared-large-promotion", "full-default-pool-lifetime" };
    private static readonly List<Trial> Trials = new();
    private static readonly JArray Rows = new();
    private static Action operation;
    private static ProfilerMarker marker;
    private static ProfilerRecorder allocationEnabler;
    private static string source;
    private static int trialIndex, stage, updates;
    private static double started, emittedAt;
    private static bool oldEnabled, oldEditor, oldCallstacks, running;
    private static int oldBuffer;
    private static string Output => Path.GetDirectoryName(DungeonPersistencePaths.Root);

    internal static void Start()
    {
        Require(Application.isBatchMode && DungeonPersistencePaths.IsIsolatedVerification && !running
            && !EditorApplication.isPlayingOrWillChangePlaymode && !SceneManager.GetActiveScene().isDirty,
            "Raw payload measurement requires a fresh owned isolated Editor.");
        Require(!ProfilerDriver.deepProfiling, "Deep profiling must be disabled for raw allocation attribution.");
        Directory.CreateDirectory(Output);
        source = V27CurrentSourceEvidenceDigest.ComputeAllScriptsDigest(); started = EditorApplication.timeSinceStartup;
        oldEnabled = ProfilerDriver.enabled; oldEditor = ProfilerDriver.profileEditor;
        oldCallstacks = Profiler.enableAllocationCallstacks; oldBuffer = Profiler.maxUsedMemory;
        ProfilerDriver.enabled = false; ProfilerDriver.ClearAllFrames();
        ProfilerDriver.profileEditor = true; Profiler.enableAllocationCallstacks = false;
        Profiler.maxUsedMemory = 256 * 1024 * 1024;
        Trials.Clear(); Rows.Clear(); trialIndex = 0; stage = 0;
        string[] phases = Environment.GetEnvironmentVariable("DUNGEONSTORY_OUTCOME_PAGE_BUDGET_COMPARISON") == "1"
            ? new[] { "resized-default-budget-lifetime" } : Phases;
        for (int pair = 0; pair < 6; pair++) foreach (string phase in phases) for (int turn = 0; turn < 2; turn++)
        {
            bool after = (turn == 0) == ((pair & 1) == 0);
            Trials.Add(new Trial { Phase = phase, Pair = pair, After = after,
                Name = "Audit.OutcomePayload." + phase + "." + (after ? "Deferred" : "Eager") });
        }
        // Warm the operation code paths before recording. Pool setup stays out
        // of the timed/allocated marker for cold rent and prepared operations.
        foreach (bool after in new[] { false, true }) foreach (string phase in phases)
            OutcomePagePayloadVerificationBatch.CreateRawOperation(phase, after)();
        Write("outcome-page-raw-policy.json", new JObject { ["source"] = source, ["profileEditor"] = true,
            ["deepProfiling"] = false, ["allocationCallstacks"] = false, ["pairsPerPhase"] = 6, ["phaseCount"] = phases.Length,
            ["budgetComparison"] = phases[0] == "resized-default-budget-lifetime"
                ? $"Former frozen full-shape small retained4096 vs current tight small retained{GameplayOutcomeBufferLimits.Default.RetainedSmallPageCount}; deliberately different record counts to compare storage budgets."
                : "Same configured record counts in both variants.",
            ["positiveControlCallsPerFrame"] = 5, ["positiveControlArrayPayloadBytes"] = 4096,
            ["allocationSource"] = "GC.Alloc raw sample metadata only; recorder values are never bytes",
            ["scope"] = "Owned headless Editor frames. Constructor and full-default-lifetime include pool creation; full lifecycle also includes one equal adapter and fills bounded retained storage with synthetic zero-row promotions. Scratch/requests outside. Cold/warm/promotion setup outside marker; small requests1, default-large requests33. No runtime FPS/whole-process RAM claim." }.ToString());
        running = true; Application.logMessageReceived += Observe; EditorApplication.update += Tick;
    }

    private static void Tick()
    {
        try
        {
            Require(EditorApplication.timeSinceStartup - started < 600, "Raw payload measurement exceeded its bounded window.");
            if (EditorApplication.isCompiling || EditorApplication.isUpdating) return;
            if (trialIndex == Trials.Count) { Finish(null); return; }
            Trial trial = Trials[trialIndex];
            if (stage == 0)
            {
                ProfilerDriver.enabled = false; ProfilerDriver.ClearAllFrames();
                operation = OutcomePagePayloadVerificationBatch.CreateRawOperation(trial.Phase, trial.After);
                marker = new ProfilerMarker(ProfilerCategory.Scripts, trial.Name);
                allocationEnabler = ProfilerRecorder.StartNew(ProfilerCategory.Internal, "GC.Alloc", 262144,
                    ProfilerRecorderOptions.CollectOnlyOnCurrentThread | ProfilerRecorderOptions.StartImmediately);
                Require(allocationEnabler.Valid, "GC allocation marker could not be enabled.");
                ProfilerDriver.enabled = true; updates = 0; stage = 1; return;
            }
            if (stage == 1)
            {
                if (++updates < 2) return;
                for (int call = 0; call < 5; call++)
                {
                    using var scope = Calibration.Auto(); if (call != 0) continue;
                    var bytes = new byte[4096]; bytes[0] = 17; GC.KeepAlive(bytes);
                }
                using (marker.Auto()) operation();
                emittedAt = EditorApplication.timeSinceStartup; updates = 0; stage = 2; return;
            }
            if (++updates < 2) return;
            Require(EditorApplication.timeSinceStartup - emittedAt < 10, "Completed raw frame containing the trial marker was unavailable.");
            int found = FindFrame(trial.Name); if (found < 0) return;
            ProfilerDriver.enabled = false; allocationEnabler.Stop();
            Require(allocationEnabler.Count < allocationEnabler.Capacity, "Allocation marker recorder saturated.");
            allocationEnabler.Dispose();
            using (RawFrameDataView view = ProfilerDriver.GetRawFrameDataView(found, 0))
            {
                Require(view.valid, "Selected raw frame expired before extraction.");
                var tracked = new HashSet<string>(StringComparer.Ordinal) { trial.Name, GameplayQueryCostCollector.CalibrationName };
                var collected = GameplayQueryCostCollector.Collect(new GameplayQueryCostCollector.RawReader(view), tracked);
                var observations = collected.Ordered();
                var positive = observations.Where(x => x.name == GameplayQueryCostCollector.CalibrationName).ToArray();
                var measured = observations.Where(x => x.name == trial.Name).ToArray();
                Require(positive.Sum(x => x.calls) == 5 && positive.Sum(x => x.knownInclusiveAllocationBytes) >= 4096
                    && positive.Sum(x => x.missingAllocationMetadata) == 0, "Same-frame positive allocation calibration failed.");
                Require(measured.Sum(x => x.calls) == 1 && measured.All(x => x.allocationMeasured)
                    && measured.Sum(x => x.missingAllocationMetadata) == 0, "Operation marker or allocation metadata was unavailable.");
                long bytes = measured.Sum(x => x.inclusiveAllocationBytes);
                if (trial.Phase.StartsWith("warmed-", StringComparison.Ordinal) || trial.Phase.StartsWith("prepared-", StringComparison.Ordinal))
                    Require(bytes == 0, "Prepared/warmed operation allocated in calibrated raw metadata.");
                var row = new JObject { ["phase"] = trial.Phase, ["pair"] = trial.Pair,
                    ["variant"] = trial.After ? "deferred" : "frozen-eager", ["frame"] = found,
                    ["operations"] = trial.Phase.StartsWith("warmed-", StringComparison.Ordinal) ? 256 : 1,
                    ["markerCalls"] = 1, ["allocatedBytes"] = bytes,
                    ["positiveControlCalls"] = 5, ["positiveControlKnownBytes"] = positive.Sum(x => x.knownInclusiveAllocationBytes),
                    ["missingAllocationMetadata"] = 0, ["rawSampleCount"] = view.sampleCount };
                if (trial.Phase == "full-default-pool-lifetime")
                {
                    row["materializedLogicalPagesVerified"] = GameplayOutcomeBufferLimits.Default.TotalPageCount
                        + GameplayOutcomeBufferLimits.Default.RetainedSmallPageCount + GameplayOutcomeBufferLimits.Default.RetainedLargePageCount;
                    row["retainedZeroRowPromotions"] = GameplayOutcomeBufferLimits.Default.RetainedSmallPageCount
                        + GameplayOutcomeBufferLimits.Default.RetainedLargePageCount;
                    row["commonAdapterAllocationIncluded"] = true;
                }
                Rows.Add(row); Journal(row);
            }
            operation = null; ProfilerDriver.ClearAllFrames(); trialIndex++; stage = 0;
        }
        catch (Exception error) { Finish(error); }
    }

    private static int FindFrame(string name)
    {
        for (int index = ProfilerDriver.lastFrameIndex; index >= Math.Max(0, ProfilerDriver.firstFrameIndex); index--)
        {
            using RawFrameDataView view = ProfilerDriver.GetRawFrameDataView(index, 0); if (!view.valid) continue;
            int id = view.GetMarkerId(name); if (id == FrameDataView.invalidMarkerId) continue;
            for (int sample = 0; sample < view.sampleCount; sample++) if (view.GetSampleMarkerId(sample) == id) return index;
        }
        return -1;
    }
    private static void Observe(string text, string stack, LogType type)
    {
        if (running && (type == LogType.Error || type == LogType.Exception || type == LogType.Assert))
            Finish(new InvalidOperationException("Console error during raw payload measurement: " + text + "\n" + stack));
    }
    private static void Finish(Exception error)
    {
        if (!running) return; running = false;
        Application.logMessageReceived -= Observe; EditorApplication.update -= Tick;
        ProfilerDriver.enabled = false;
        if (allocationEnabler.Valid) allocationEnabler.Dispose();
        ProfilerDriver.ClearAllFrames(); ProfilerDriver.profileEditor = oldEditor;
        Profiler.enableAllocationCallstacks = oldCallstacks; Profiler.maxUsedMemory = oldBuffer;
        ProfilerDriver.enabled = oldEnabled; operation = null;
        if (error == null)
        {
            if (Rows.Count != Trials.Count || V27CurrentSourceEvidenceDigest.ComputeAllScriptsDigest() != source)
                error = new InvalidOperationException("Raw measurement coverage or frozen source changed.");
        }
        Write("outcome-page-raw-allocations.json", new JObject { ["status"] = error == null ? "PASS_OUTCOME_PAGE_RAW_ALLOCATION" : "FAIL_OUTCOME_PAGE_RAW_ALLOCATION",
            ["source"] = source, ["measurements"] = Rows, ["error"] = error?.ToString(),
            ["profilerStateRestored"] = true, ["ownedRawHistoryCleared"] = true,
            ["allocationValuesAreCalibratedRawMetadata"] = true }.ToString());
        if (error != null) Debug.LogException(error);
        EditorApplication.Exit(error == null ? 0 : 1);
    }
    private static void Journal(JObject row)
    { using var writer = new StreamWriter(Path.Combine(Output, "outcome-page-raw-progress.jsonl"), append: true); writer.WriteLine(row.ToString(Newtonsoft.Json.Formatting.None)); }
    private static void Write(string name, string text)
    { using var writer = new StreamWriter(new FileStream(Path.Combine(Output, name), FileMode.CreateNew)); writer.Write(text); }
    private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
}
#endif
