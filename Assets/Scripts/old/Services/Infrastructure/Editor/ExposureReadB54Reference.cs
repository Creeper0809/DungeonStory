#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEngine;
using Unity.Profiling;

/// <summary>
/// Bridges canonical character detailed stats into the environment domain's
/// thermal-protection input. This is intentionally the only environment-side
/// trait/equipment effect adapter; environment simulation never inspects traits.
/// </summary>
internal static class ExposureReadB54Reference
{
    private static readonly ProfilerMarker ComfortMarker = new("Environment.CharacterExposure.ComfortOffset");
    private static readonly ProfilerMarker SafeMarker = new("Environment.CharacterExposure.SafeOffset");
    private static readonly ProfilerMarker ExposureFormulasMarker = new("Environment.CharacterExposure.ColdHeatFormulas");
    private static readonly string[] ExposureFormulas =
        { "performance:survival:cold-exposure", "performance:survival:heat-exposure" };
    public const string ComfortMinimumOffsetTarget =
        "environment:comfort-minimum-offset";
    public const string SafeMinimumOffsetTarget =
        "environment:safe-minimum-offset";

    public static void Apply(
        CharacterActor actor,
        ThermalProtectionProfile profile,
        ICharacterPerformanceQuery performance)
    {
        if (actor == null || profile == null)
            return;
        if (performance == null)
            throw new System.ArgumentNullException(nameof(performance));

        var shared = performance as ICharacterPerformanceReadProjectionQuery;
        var read = shared?.CreateReadProjection(actor);
        if (shared != null && read == null)
            throw new System.InvalidOperationException("Thermal performance read factory returned no read.");
        // This synchronous domain query issues no owner command between its
        // projections. Contexts and keys are still evaluated at every call.
        using (ComfortMarker.Auto())
            profile.comfortMinimumOffset += (read == null
                ? actor.ProjectDetailedStat(ComfortMinimumOffsetTarget, 0f)
                : actor.ProjectDetailedStatForRead(ComfortMinimumOffsetTarget, 0f, read)).Value;
        using (SafeMarker.Auto())
            profile.safeMinimumOffset += (read == null
                ? actor.ProjectDetailedStat(SafeMinimumOffsetTarget, 0f)
                : actor.ProjectDetailedStatForRead(SafeMinimumOffsetTarget, 0f, read)).Value;
        IReadOnlyList<CharacterPerformanceSnapshot> exposure;
        using (ExposureFormulasMarker.Auto()) exposure = read == null
            ? performance.EvaluateManyValues(actor, ExposureFormulas)
            : shared.EvaluateManyValuesForRead(actor, ExposureFormulas, read);
        profile.coldExposureMultiplier *= Mathf.Max(0.05f, exposure[0].Value);
        profile.heatExposureMultiplier *= Mathf.Max(0.05f, exposure[1].Value);
    }
}

#endif
