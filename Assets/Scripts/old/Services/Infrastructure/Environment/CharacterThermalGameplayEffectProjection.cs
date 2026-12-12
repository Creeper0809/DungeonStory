using System.Collections.Generic;
using UnityEngine;
using Unity.Profiling;

/// <summary>
/// Bridges canonical character detailed stats into the environment domain's
/// thermal-protection input. This is intentionally the only environment-side
/// trait/equipment effect adapter; environment simulation never inspects traits.
/// </summary>
public static class CharacterThermalGameplayEffectProjection
{
    private static readonly ProfilerMarker ComfortMarker = new("Environment.CharacterExposure.ComfortOffset");
    private static readonly ProfilerMarker SafeMarker = new("Environment.CharacterExposure.SafeOffset");
    private static readonly ProfilerMarker OffsetBatchMarker = new("Environment.CharacterExposure.OffsetsBatch");
    private static readonly ProfilerMarker ExposureFormulasMarker = new("Environment.CharacterExposure.ColdHeatFormulas");
    private static readonly string[] ExposureFormulas =
        { "performance:survival:cold-exposure", "performance:survival:heat-exposure" };
    public const string ComfortMinimumOffsetTarget =
        "environment:comfort-minimum-offset";
    public const string SafeMinimumOffsetTarget =
        "environment:safe-minimum-offset";
    private static readonly string[] OffsetTargets = { ComfortMinimumOffsetTarget, SafeMinimumOffsetTarget };

    public static void Apply(
        CharacterActor actor,
        ThermalProtectionProfile profile,
        ICharacterPerformanceQuery performance)
        => ApplyForRead(actor, profile, performance);

    internal static CharacterDerivedStatsSnapshotProjector.ReadProjection ApplyForRead(
        CharacterActor actor,
        ThermalProtectionProfile profile,
        ICharacterPerformanceQuery performance)
        => ApplyForReadCore(actor, profile, performance, false, default, 0f);

    internal static CharacterDerivedStatsSnapshotProjector.ReadProjection ApplyForRead(
        CharacterActor actor,
        ThermalProtectionProfile profile,
        ICharacterPerformanceQuery performance,
        SpeciesThermalProfile thermal,
        float temperatureC)
        => ApplyForReadCore(actor, profile, performance, true, thermal, temperatureC);

    private static CharacterDerivedStatsSnapshotProjector.ReadProjection ApplyForReadCore(
        CharacterActor actor, ThermalProtectionProfile profile, ICharacterPerformanceQuery performance,
        bool checkTemperature, SpeciesThermalProfile thermal, float temperatureC)
    {
        if (actor == null || profile == null)
            return null;
        if (performance == null)
            throw new System.ArgumentNullException(nameof(performance));

        var shared = performance as ICharacterPerformanceReadProjectionQuery;
        var read = shared?.CreateReadProjection(actor);
        if (shared != null && read == null)
            throw new System.InvalidOperationException("Thermal performance read factory returned no read.");
        // This synchronous domain query issues no owner command between its
        // projections. Contexts and keys are still evaluated at every call.
        if (checkTemperature && read != null)
        {
            using var offsetObservation = OffsetBatchMarker.Auto();
            float[] offsets = actor.Stats.ProjectDetailedStatValuesForRead(OffsetTargets, 0f, read);
            profile.comfortMinimumOffset += offsets[0];
            profile.safeMinimumOffset += offsets[1];
        }
        else
        {
            using (ComfortMarker.Auto())
                profile.comfortMinimumOffset += (read == null
                    ? actor.ProjectDetailedStat(ComfortMinimumOffsetTarget, 0f)
                    : actor.ProjectDetailedStatForRead(ComfortMinimumOffsetTarget, 0f, read, includeTrace: false)).Value;
            using (SafeMarker.Auto())
                profile.safeMinimumOffset += (read == null
                    ? actor.ProjectDetailedStat(SafeMinimumOffsetTarget, 0f)
                    : actor.ProjectDetailedStatForRead(SafeMinimumOffsetTarget, 0f, read, includeTrace: false)).Value;
        }
        if (checkTemperature)
        {
            // Rate multipliers cannot create exposure when both projected rates
            // are zero. Offsets must be applied before making that decision.
            CharacterEnvironmentUnityAdapter.CalculateTemperatureRates(temperatureC,
                thermal.Apply(profile), profile, out float coldRate, out float heatRate, out _);
            if (coldRate == 0f && heatRate == 0f) return read;
        }
        IReadOnlyList<CharacterPerformanceSnapshot> exposure;
        using (ExposureFormulasMarker.Auto()) exposure = read == null
            ? performance.EvaluateManyValues(actor, ExposureFormulas)
            : shared.EvaluateManyValuesForRead(actor, ExposureFormulas, read);
        profile.coldExposureMultiplier *= Mathf.Max(0.05f, exposure[0].Value);
        profile.heatExposureMultiplier *= Mathf.Max(0.05f, exposure[1].Value);
        return read;
    }
}
