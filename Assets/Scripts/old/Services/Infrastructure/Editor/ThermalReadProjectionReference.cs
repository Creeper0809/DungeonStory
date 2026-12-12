#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEngine;
using Unity.Profiling;

/// <summary>
/// Bridges canonical character detailed stats into the environment domain's
/// thermal-protection input. This is intentionally the only environment-side
/// trait/equipment effect adapter; environment simulation never inspects traits.
/// </summary>
internal static class ThermalReadProjectionReference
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

        using (ComfortMarker.Auto())
            profile.comfortMinimumOffset += actor.ProjectDetailedStat(
                ComfortMinimumOffsetTarget,
                0f).Value;
        using (SafeMarker.Auto())
            profile.safeMinimumOffset += actor.ProjectDetailedStat(
                SafeMinimumOffsetTarget,
                0f).Value;
        IReadOnlyList<CharacterPerformanceSnapshot> exposure;
        using (ExposureFormulasMarker.Auto()) exposure = performance.EvaluateManyValues(actor, ExposureFormulas);
        profile.coldExposureMultiplier *= Mathf.Max(0.05f, exposure[0].Value);
        profile.heatExposureMultiplier *= Mathf.Max(0.05f, exposure[1].Value);
    }
}
#endif
