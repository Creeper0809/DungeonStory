#if UNITY_EDITOR
using System;
using System.Collections;
using System.IO;
using System.Reflection;
using Newtonsoft.Json.Linq;
using Unity.Profiling;
using Unity.Profiling.LowLevel;
using UnityEngine;
using VContainer;

internal static class PerformanceCounterAvailabilityVerifier
{
    internal static bool IsFocused => Environment.GetEnvironmentVariable("DUNGEONSTORY_PERFORMANCE_AVAILABILITY_QA") == "1";
    private static readonly ProfilerMarker Marker = new("Audit.CounterAvailability");

    internal static JObject Controlled()
    {
        float[] input = { 0f, 2f, 4f, -1f, float.NaN, float.PositiveInfinity };
        var timing = FrameMetric.FromPositive(input, input.Length);
        Check(timing.availableSampleCount == 3 && timing.unavailableSampleCount == 3
            && timing.average == 3f && timing.p95 == 4f && input[0] == 0f && input[3] == -1f,
            "Positive timing distribution or input changed.");
        Check(FrameMetric.From(new[] { 0f, 2f }, 2).average == 1f, "Frame zeros were excluded.");
        var zeroTiming = FrameMetric.FromPositive(new[] { 0f }, 1);
        Check(zeroTiming.availableSampleCount == 1 && zeroTiming.maximum == 0f, "Measured timing zero was lost.");
        Check(FrameMetric.FromPositive(new[] { -1f }, 1).p95 == -1f
            && FrameMetric.From(null, 2).unavailableSampleCount == 2, "Missing timing became zero.");
        long[] allocations = { 0L, 8L, -1L };
        var allocation = AllocationMetric.From(allocations, allocations.Length);
        Check(allocation.availableSampleCount == 2 && allocation.unavailableSampleCount == 1
            && allocation.averageBytes == 4d && allocation.p95Bytes == 8L && allocations[2] == -1L,
            "Missing allocation was included in statistics.");
        Check(AllocationMetric.From(new[] { -1L }, 1).maximumBytes == -1L
            && AllocationMetric.From(null, 0).averageBytes == -1d, "Missing allocation became zero.");
        Check(GameplayPerformanceReportEvaluator.ReadRecorderValue(default) == -1L
            && GameplayPerformanceReportEvaluator.ReadRecorderMilliseconds(default) == -1f,
            "Invalid recorder became a measured zero.");
        Check(ThreadAllocationCounter.Delta(0, 0) == 0 && ThreadAllocationCounter.Delta(100, 150) == 50
            && ThreadAllocationCounter.Delta(-1, -1) == -1 && ThreadAllocationCounter.Delta(0, -1) == -1
            && ThreadAllocationCounter.Delta(100, 50) == -1, "Thread allocation delta availability changed.");
        Check(zeroTiming.unit == "Milliseconds" && allocation.unit == "Bytes", "Metric units missing.");

        var options = Options(0);
        var samples = Samples();
        var report = Assemble(options, samples);
        Check(GameplayPerformanceReportEvaluator.Validate(report, options, 120), "Available zero GC was rejected.");
        Check(report.renderThread.p95 == -1f && report.renderThread.unavailableSampleCount == 120,
            "Optional missing timing was hidden.");
        Check(!GameplayPerformanceReportEvaluator.Validate(report, options, 119), "Short capture was accepted.");
        samples.Gc[0] = -1L;
        report = Assemble(options, samples);
        Check(!report.meetsGcDistributionTarget && report.gcAcceptanceAuthority == "Unavailable"
            && report.gameplayIncrementalGcAverageBytes == -1d, "Incomplete GC accepted.");
        report.meetsGcDistributionTarget = true;
        Check(!GameplayPerformanceReportEvaluator.Validate(report, options, 120), "Missing GC bypassed validation.");
        Array.Fill(samples.Gc, -1L);
        Check(Assemble(options, samples).gc.averageBytes == -1d, "Unavailable capture became zero GC.");
        samples = Samples();
        report = Assemble(options, samples);
        report.editorBaselineGcSampleCount = 0;
        new GameplayPerformanceReportAssembler().Apply(report, options, samples, null);
        Check(!report.meetsGcDistributionTarget, "Missing Editor baseline was accepted.");

        options = Options(1);
        report = Assemble(options, samples);
        Check(report.meetsSchedulerP95Target && GameplayPerformanceReportEvaluator.Validate(report, options, 120),
            "Available idle scheduler was rejected.");
        samples.AiBudget[0] = -1f;
        report = Assemble(options, samples);
        Check(!report.meetsSchedulerP95Target && !GameplayPerformanceReportEvaluator.Validate(report, options, 120),
            "Mixed population accepted a missing scheduler sample.");
        return new JObject { ["status"] = "PASS_COUNTER_AVAILABILITY_CONTROLLED",
            ["required_gc_complete"] = true, ["measured_zero_accepted"] = true,
            ["optional_missing_allowed"] = true, ["mixed_scheduler_required"] = true };
    }

    internal static IEnumerator CapturePlay(IObjectResolver container, Action<JObject> completed)
    {
        var controlled = Controlled();
        var aiChecks = VerifyAiRecorder(container);
        var scope = container.Resolve<ICharacterAiPerformanceCaptureScope>();
        scope.BeginDetailedCapture();
        try
        {
        using var gc = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "GC Allocated In Frame", 1);
        using var timing = ProfilerRecorder.StartNew(ProfilerCategory.Scripts, "Audit.CounterAvailability", 1);
        for (int warmup = 0; warmup < 3; warmup++)
        {
            using (Marker.Auto()) { }
            yield return null;
        }
        long[] bytes = new long[8];
        float[] milliseconds = new float[8];
        for (int index = 0; index < bytes.Length; index++)
        {
            using (Marker.Auto()) { }
            yield return null;
            bytes[index] = GameplayPerformanceReportEvaluator.ReadRecorderValue(gc);
            milliseconds[index] = GameplayPerformanceReportEvaluator.ReadRecorderMilliseconds(timing);
        }
        var allocations = AllocationMetric.From(bytes, bytes.Length);
        var times = FrameMetric.FromPositive(milliseconds, milliseconds.Length);
        Check(allocations.availableSampleCount == bytes.Length && times.availableSampleCount == milliseconds.Length,
            "Real Play counters did not produce complete samples.");
        Check(gc.UnitType == ProfilerMarkerDataUnit.Bytes && timing.UnitType == ProfilerMarkerDataUnit.TimeNanoseconds,
            "Native counter units differ from the expected units.");
        Check(GameplayPerformanceReportEvaluator.ReadRecorderMilliseconds(gc) == -1f
            && GameplayPerformanceReportEvaluator.ReadRecorderValue(timing) == -1L,
            "A mismatched native unit was accepted.");
        var actual = container.Resolve<ICharacterAiPerformanceRecorder>().CaptureReport(
            container.Resolve<ICharacterWorldQuery>().Characters.Count);
        Check(actual.scheduler.sampleCount > 0, "Actual scheduler samples missing.");
        Check(ThreadAllocationCounter.IsSupported
            ? actual.scheduler.gcUnavailableSampleCount == 0 && actual.scheduler.gcSampleCount == actual.scheduler.sampleCount
            : actual.scheduler.gcBytes == -1 && actual.scheduler.gcUnavailableSampleCount == actual.scheduler.sampleCount,
            "Actual scheduler GC availability was lost.");
        completed(new JObject { ["status"] = "PASS_COUNTER_AVAILABILITY_PLAY",
            ["gc_bytes"] = JArray.FromObject(bytes), ["marker_ms"] = JArray.FromObject(milliseconds),
            ["gc_metric"] = JObject.FromObject(allocations), ["timing_metric"] = JObject.FromObject(times),
            ["gc_native_unit"] = GameplayPerformanceReportEvaluator.GetRecorderUnit(gc),
            ["timing_native_unit"] = GameplayPerformanceReportEvaluator.GetRecorderUnit(timing),
            ["mismatched_units_rejected"] = true, ["controlled"] = controlled, ["ai_recorder_checks"] = aiChecks,
            ["actual_scheduler"] = JObject.FromObject(actual.scheduler),
            ["thread_counter_supported"] = ThreadAllocationCounter.IsSupported,
            ["thread_counter_calibration_delta"] = ThreadAllocationCounter.CalibrationDelta,
            ["scope"] = "real Play recorder reads and live scheduler; isolated AI ring/UI instrumentation checks. No rendered UI, FPS or save/restore claim." });
        }
        finally { scope.EndDetailedCapture(); }
    }

    private static JObject VerifyAiRecorder(IObjectResolver container)
    {
        var settings = ScriptableObject.CreateInstance<CharacterAiPerfSettingsSO>();
        var scope = new CharacterAiPerformanceCaptureScope(); scope.BeginDetailedCapture();
        try
        {
            var recorder = new CharacterAiPerformanceRecorder(container.Resolve<IDungeonUserSettingsService>(), new SettingsProvider(settings), scope);
            Check(recorder.CaptureReport(0).garbageCollection.gcBytes == -1, "No samples became zero GC.");
            recorder.Record(AiPerformanceCategory.Scheduler, 1d, 0L);
            var zero = recorder.CaptureReport(1);
            Check(zero.valid && zero.scheduler.gcBytes == 0L && zero.scheduler.gcSampleCount == 1
                && zero.garbageCollection.gcBytes == 0L, "Measured zero GC was rejected.");
            recorder.Record(AiPerformanceCategory.Scheduler, 1d, -1L);
            var mixed = recorder.CaptureReport(1);
            Check(mixed.valid && mixed.scheduler.gcBytes == -1L && mixed.scheduler.gcSampleCount == 1
                && mixed.scheduler.gcUnavailableSampleCount == 1 && mixed.garbageCollection.gcBytes == -1L,
                "Mixed availability became zero or changed timing validity.");
            recorder.Reset(); recorder.RecordGridPathSearch(0.2d);
            var omitted = recorder.CaptureReport(0);
            Check(!omitted.valid && omitted.pathBroker.gcBytes == -1L && omitted.pathBroker.gcUnavailableSampleCount == 1,
                "Timing-only samples were treated as measured GC or a scheduler run.");
            recorder.Reset(); recorder.Record(AiPerformanceCategory.Scheduler, 1d, -1L);
            for (int index = 0; index < settings.SampleCapacity; index++) recorder.Record(AiPerformanceCategory.Scheduler, 1d, 0L);
            var wrapped = recorder.CaptureReport(1);
            Check(wrapped.scheduler.gcUnavailableSampleCount == 0 && wrapped.scheduler.gcSampleCount == settings.SampleCapacity
                && wrapped.scheduler.gcBytes == 0L, "Ring replacement retained stale missing-sample state.");
            recorder.Reset();
            var presenter = new CharacterSummaryAiPresenter(container.Resolve<IDefenseEngagementRuntime>(),
                container.Resolve<ICharacterAiDiagnosticsQuery>(), recorder);
            presenter.Refresh(null);
            var ui = recorder.CaptureReport(0).metrics[(int)AiPerformanceCategory.UiFeedback];
            Check(ui.sampleCount == 1 && (ThreadAllocationCounter.IsSupported ? ui.gcSampleCount == 1
                : ui.gcBytes == -1L && ui.gcUnavailableSampleCount == 1), "UI instrumentation lost counter availability.");
            var format = typeof(DungeonDebugPerformanceCommandProvider).GetMethod("FormatSummary", BindingFlags.Static | BindingFlags.NonPublic);
            Check(((string)format.Invoke(null, new object[] { mixed })).Contains("GC 미측정"), "Debug summary printed unavailable GC as a number.");
            var report = new JObject { ["measured_zero"] = true, ["missing_and_mixed"] = true,
                ["default_unmeasured"] = true, ["ring_replacement"] = true,
                ["timing_requires_scheduler"] = true, ["ui_instrumentation"] = JObject.FromObject(ui),
                ["debug_unknown_text"] = true };
            return report;
        }
        finally { scope.EndDetailedCapture(); UnityEngine.Object.DestroyImmediate(settings); }
    }

    private sealed class SettingsProvider : ICharacterAiPerfSettingsProvider
    { internal SettingsProvider(CharacterAiPerfSettingsSO value) { Settings = value; } public CharacterAiPerfSettingsSO Settings { get; } }

    private static GameplayPerformanceOptions Options(int livestock) => GameplayPerformanceOptions.CreateEditor(
        "counter-availability", 0, 0, 60, 3, 3, 1, 2f,
        Path.Combine(Path.GetTempPath(), "counter-availability.json"),
        Path.Combine(Path.GetTempPath(), "counter-availability.png"),
        1f, false, false, false, false, livestock, 0);

    private static GameplayPerformanceSampleSnapshot Samples()
    {
        var samples = new GameplayPerformanceSampleSnapshot(120, Array.Empty<string>()) { Count = 120 };
        Array.Fill(samples.Frame, 10f);
        Array.Fill(samples.RenderThread, -1f);
        return samples;
    }

    private static GameplayPerformanceReport Assemble(GameplayPerformanceOptions options, GameplayPerformanceSampleSnapshot samples)
    {
        var report = new GameplayPerformanceReport { sampleCount = samples.Count, gridWidth = 60, gridHeight = 3,
            actualLivestockCount = options.LivestockCount, actualStressLivestockCount = options.LivestockCount,
            editorBaselineGcSampleCount = GameplayGcAcceptancePolicy.EditorBaselineSampleFrames };
        new GameplayPerformanceReportAssembler().Apply(report, options, samples, null);
        return report;
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
#endif
