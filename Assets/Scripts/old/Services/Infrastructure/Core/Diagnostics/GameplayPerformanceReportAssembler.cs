using System;
using UnityEngine;
using static GameplayPerformanceReportEvaluator;

internal sealed class GameplayPerformanceReportAssembler
{
    private const float MixedPopulationSchedulerP95TargetMilliseconds = 4f;

    internal void Apply(
        GameplayPerformanceReport report,
        GameplayPerformanceOptions options,
        GameplayPerformanceSampleSnapshot samples,
        SlowFrameProfile[] slowFrameProfiles)
    {
        if (report == null) throw new ArgumentNullException(nameof(report));
        if (options == null) throw new ArgumentNullException(nameof(options));
        if (samples == null) throw new ArgumentNullException(nameof(samples));

        int sampleCount = samples.Count;
        report.frame = FrameMetric.From(samples.Frame, sampleCount);
        report.mainThread = FrameMetric.FromPositive(samples.MainThread, sampleCount);
        report.renderThread = FrameMetric.FromPositive(samples.RenderThread, sampleCount);
        report.gcCollect = FrameMetric.FromPositive(samples.GcCollect, sampleCount);
        report.aiBudget = FrameMetric.FromPositive(samples.AiBudget, sampleCount);
        report.characterStats = FrameMetric.FromPositive(samples.CharacterStats, sampleCount);
        report.aiDirector = FrameMetric.FromPositive(samples.AiDirector, sampleCount);
        report.abilityMove = FrameMetric.FromPositive(samples.AbilityMove, sampleCount);
        report.abilityWork = FrameMetric.FromPositive(samples.AbilityWork, sampleCount);
        report.runtimeTicks = new NamedFrameMetric[samples.RuntimeTickNames.Length];
        for (int markerIndex = 0;
            markerIndex < report.runtimeTicks.Length;
            markerIndex++)
        {
            report.runtimeTicks[markerIndex] = new NamedFrameMetric
            {
                name = samples.RuntimeTickNames[markerIndex],
                metric = FrameMetric.FromPositive(
                    samples.RuntimeTicks[markerIndex],
                    sampleCount)
            };
        }

        report.gc = AllocationMetric.From(samples.Gc, sampleCount);
        bool gcAvailable = sampleCount > 0
            && report.gc.availableSampleCount == sampleCount
            && report.gc.unavailableSampleCount == 0;
        int quarterLength = Mathf.Max(1, sampleCount / 4);
        report.monoUsedFirstQuarterAverageBytes = AverageWindow(
            samples.MonoUsed,
            sampleCount,
            0,
            quarterLength);
        report.monoUsedLastQuarterAverageBytes = AverageWindow(
            samples.MonoUsed,
            sampleCount,
            Mathf.Max(0, sampleCount - quarterLength),
            quarterLength);
        report.sustainedMonoGrowthBytes =
            report.monoUsedLastQuarterAverageBytes
            - report.monoUsedFirstQuarterAverageBytes;
        report.retainedMonoGrowthBytes = Math.Max(
            0L,
            report.monoUsedBytesAfterEndCollection
                - report.monoUsedBytesAfterStartCollection);
        report.meetsSchedulerP95Target =
            sampleCount > 0
            && report.aiBudget.availableSampleCount == sampleCount
            && report.aiBudget.unavailableSampleCount == 0
            && report.aiBudget.p95 >= 0f
            && report.aiBudget.p95
                <= MixedPopulationSchedulerP95TargetMilliseconds;
        report.gameplayIncrementalGcAverageBytes = gcAvailable ? Math.Max(
            0d,
            report.gc.averageBytes - report.editorBaselineGcAverageBytes) : -1d;
        report.gameplayIncrementalGcP95Bytes = gcAvailable ? Math.Max(
            0d,
            report.gc.p95Bytes - report.editorBaselineGcP95Bytes) : -1d;
        bool isEditorMeasurement = Application.isEditor;
        report.usesEditorBaselineAdjustedGcTarget =
            isEditorMeasurement && options.IsEditorProfile;
        report.isFinalGcAuthority = !isEditorMeasurement && gcAvailable;
        report.gcAcceptanceAuthority = !gcAvailable ? "Unavailable" : isEditorMeasurement
            ? report.usesEditorBaselineAdjustedGcTarget
                ? "EditorBaselineRegression"
                : "EditorUnqualified"
            : "PlayerSteadyState";
        report.meetsGcDistributionTarget =
            gcAvailable && (isEditorMeasurement
                ? report.usesEditorBaselineAdjustedGcTarget
                    && report.editorBaselineGcSampleCount
                    == GameplayGcAcceptancePolicy.EditorBaselineSampleFrames
                    && GameplayGcAcceptancePolicy.PassesEditorIncremental(
                        report.gameplayIncrementalGcAverageBytes,
                        report.gameplayIncrementalGcP95Bytes)
                    && GameplayGcAcceptancePolicy.PassesEditorRunawayGuard(
                        report.gc.averageBytes,
                        report.gc.maximumBytes)
                : GameplayGcAcceptancePolicy.PassesPlayerSteadyState(
                    report.gc.averageBytes,
                    report.gc.p95Bytes,
                    report.gc.maximumBytes));
        report.meetsAverageGcTarget = report.meetsGcDistributionTarget;
        report.meetsMemoryGrowthTarget =
            report.retainedMonoGrowthBytes
                <= GameplayGcAcceptancePolicy.RetainedMonoGrowthBytes;
#if UNITY_EDITOR
        report.slowFrames = slowFrameProfiles ?? Array.Empty<SlowFrameProfile>();
#endif
        report.averageFps = report.frame.average > 0f
            ? 1000f / report.frame.average
            : 0f;
        report.onePercentLowFps = report.frame.p99 > 0f
            ? 1000f / report.frame.p99
            : 0f;
        report.framesOver16_67Ms = CountOver(
            samples.Frame,
            sampleCount,
            16.6667f);
        report.framesOver33_33Ms = CountOver(
            samples.Frame,
            sampleCount,
            33.3333f);
        report.meets60FpsP95 = report.frame.p95 <= 16.6667f;
        report.meets60FpsP99 = report.frame.p99 <= 16.6667f;
        report.meets60FpsEverySample = report.frame.maximum <= 16.6667f;
        report.meetsMixedPopulationTarget =
            report.meets60FpsP95
            && report.meetsSchedulerP95Target
            && report.meetsGcDistributionTarget
            && report.meetsMemoryGrowthTarget;
    }
}
