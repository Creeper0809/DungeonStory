using System;
using System.Collections.Generic;
using System.Linq;
using Unity.Profiling;
using UnityEngine;

public static class CharacterGameplayEffectProjector
{
    private static readonly ProfilerMarker ResolveMarker = new("CharacterEffects.Resolve");
    private static readonly ProfilerMarker ResolveBatchMarker = new("CharacterEffects.ResolveBatch");
    private static readonly ProfilerMarker EmptyMarker = new("CharacterEffects.Resolve.Empty");
    private static readonly ProfilerMarker SingleMarker = new("CharacterEffects.Resolve.Single");
    private static readonly ProfilerMarker SuppressedOnlyMarker = new("CharacterEffects.Resolve.SuppressedOnly");
    public static GameplayEffectProjectionResult Resolve(
        string targetId,
        float baseValue,
        IEnumerable<IGameplayEffectSource> sources,
        GameplayEffectContext context = null)
    {
        float value = ResolveCore(targetId, baseValue, sources, context, true, out var contributions);
        return new GameplayEffectProjectionResult(value, contributions);
    }

    internal static float ResolveValue(string targetId, float baseValue,
        IEnumerable<IGameplayEffectSource> sources, GameplayEffectContext context = null) =>
        ResolveCore(targetId, baseValue, sources, context, false, out _);

    internal static float ResolveValueWithContextFactory(string targetId, float baseValue,
        IEnumerable<IGameplayEffectSource> sources, Func<GameplayEffectContext> contextFactory)
    {
        if (contextFactory == null) throw new ArgumentNullException(nameof(contextFactory));
        return ResolveCore(targetId, baseValue, sources, null, false, out _, contextFactory);
    }

    // One synchronous batch; scan source bindings once. Each target retains
    // the scalar resolver's duplicate identity and contribution order.
    internal static Dictionary<string, float> ResolveValues(
        IReadOnlyDictionary<string, float> baseValues,
        IReadOnlyList<IGameplayEffectSource> sources, GameplayEffectContext context = null)
    {
        using var sample = ResolveBatchMarker.Auto();
        if (baseValues == null) throw new ArgumentNullException(nameof(baseValues));
        // Owned numeric callers already use normalized ordinal keys. Reuse that
        // membership lookup; other dictionaries retain normalized ordinal matching.
        bool directTargets = baseValues is Dictionary<string, float> dictionary
            && (ReferenceEquals(dictionary.Comparer, StringComparer.Ordinal)
                || ReferenceEquals(dictionary.Comparer, EqualityComparer<string>.Default));
        foreach (var pair in baseValues)
        {
            if (string.IsNullOrWhiteSpace(pair.Key))
                throw new ArgumentException("Gameplay effect target id is required.", nameof(baseValues));
            if (float.IsNaN(pair.Value) || float.IsInfinity(pair.Value))
                throw new ArgumentOutOfRangeException(nameof(baseValues));
            if (!string.Equals(pair.Key, pair.Key.Trim(), StringComparison.Ordinal)) directTargets = false;
        }
        HashSet<string> normalizedTargets = directTargets ? null
            : new HashSet<string>(baseValues.Keys.Select(key => key.Trim()), StringComparer.Ordinal);
        Dictionary<string, NumericTargetProjection> targets = null;
        GameplayEffectContext requiredContext = context;
        foreach (var source in sources ?? Array.Empty<IGameplayEffectSource>())
        {
            if (source == null) continue;
            GameplayEffectSourceRef sourceRef = source.SourceRef;
            foreach (var binding in source.Effects ?? Array.Empty<GameplayEffectBinding>())
            {
                string target = binding?.definition?.TargetId;
                if (target == null || !(directTargets ? baseValues.ContainsKey(target) : normalizedTargets.Contains(target))
                    || !binding.IsValidFor(sourceRef, out _)
                    || binding.condition != null && !(requiredContext ??= new GameplayEffectContext()).IsActive(binding.condition)) continue;
                targets ??= new Dictionary<string, NumericTargetProjection>(StringComparer.Ordinal);
                if (!targets.TryGetValue(target, out var projection)) targets.Add(target, projection = new());
                string bindingId = binding.bindingId?.Trim() ?? string.Empty;
                if (!projection.TryAddIdentity($"{sourceRef.Kind}:{sourceRef.SourceId}:{bindingId}")) continue;
                var contribution = new GameplayEffectContribution
                {
                    EffectId = binding.definition.EffectId, Source = sourceRef, BindingId = bindingId,
                    AuthoredValue = binding.value, Definition = binding.definition,
                    Suppressed = false, SuppressionReason = string.Empty
                };
                if (projection.ActiveCount == 0) projection.Single = contribution;
                else (projection.Contributions ??= new() { projection.Single }).Add(contribution);
                projection.ActiveCount = Math.Min(2, projection.ActiveCount + 1);
            }
        }
        var values = new Dictionary<string, float>(baseValues.Count, StringComparer.Ordinal);
        foreach (var pair in baseValues)
        {
            string target = pair.Key.Trim();
            NumericTargetProjection projection = null;
            targets?.TryGetValue(target, out projection);
            values.Add(pair.Key, CompleteProjection(pair.Value, projection?.ActiveCount ?? 0,
                projection?.Single, projection?.Contributions));
        }
        return values;
    }

    private sealed class NumericTargetProjection
    {
        private string firstIdentity;
        private HashSet<string> seenBindings;
        internal bool TryAddIdentity(string identity)
        {
            if (firstIdentity == null) { firstIdentity = identity; return true; }
            if (seenBindings == null)
            {
                if (string.Equals(firstIdentity, identity, StringComparison.Ordinal)) return false;
                seenBindings = new HashSet<string>(StringComparer.Ordinal) { firstIdentity };
            }
            return seenBindings.Add(identity);
        }
        internal GameplayEffectContribution Single;
        internal List<GameplayEffectContribution> Contributions;
        internal int ActiveCount;
    }

    private static float ResolveCore(string targetId, float baseValue,
        IEnumerable<IGameplayEffectSource> sources, GameplayEffectContext context,
        bool includeTrace, out IReadOnlyList<GameplayEffectContribution> trace,
        Func<GameplayEffectContext> contextFactory = null)
    {
        using var sample = ResolveMarker.Auto();
        if (string.IsNullOrWhiteSpace(targetId))
            throw new ArgumentException("Gameplay effect target id is required.", nameof(targetId));
        if (float.IsNaN(baseValue) || float.IsInfinity(baseValue))
            throw new ArgumentOutOfRangeException(nameof(baseValue));

        GameplayEffectContext requiredContext = context
            ?? (contextFactory == null ? new GameplayEffectContext() : null);
        List<GameplayEffectContribution> contributions = includeTrace ? new() : null;
        trace = contributions ?? (IReadOnlyList<GameplayEffectContribution>)Array.Empty<GameplayEffectContribution>();
        HashSet<string> seenBindings = null;
        GameplayEffectContribution single = null;
        int activeCount = 0;
        foreach (IGameplayEffectSource source in sources ?? Array.Empty<IGameplayEffectSource>())
        {
            if (source == null) continue;
            GameplayEffectSourceRef sourceRef = source.SourceRef;
            foreach (GameplayEffectBinding binding in source.Effects
                         ?? Array.Empty<GameplayEffectBinding>())
            {
                if (binding?.definition == null
                    || !string.Equals(
                        binding.definition.TargetId,
                        targetId.Trim(),
                        StringComparison.Ordinal))
                    continue;

                string bindingId = binding.bindingId?.Trim() ?? string.Empty;
                bool suppressed = false;
                string suppressionReason = string.Empty;
                if (!binding.IsValidFor(sourceRef, out string reason))
                {
                    suppressed = true;
                    suppressionReason = reason;
                }
                else if (binding.condition != null && !(requiredContext ??= contextFactory()
                             ?? throw new InvalidOperationException("Gameplay effect context factory returned no context."))
                         .IsActive(binding.condition))
                {
                    suppressed = true;
                    suppressionReason = "condition is inactive";
                }
                else if (!(seenBindings ??= new(StringComparer.Ordinal)).Add(
                             $"{sourceRef.Kind}:{sourceRef.SourceId}:{bindingId}"))
                {
                    suppressed = true;
                    suppressionReason = "duplicate source binding";
                }
                if (!includeTrace && suppressed) continue;
                GameplayEffectContribution contribution = new()
                {
                    EffectId = binding.definition.EffectId,
                    Source = sourceRef,
                    BindingId = bindingId,
                    AuthoredValue = binding.value,
                    Definition = binding.definition,
                    Suppressed = suppressed,
                    SuppressionReason = suppressionReason
                };
                if (includeTrace) contributions.Add(contribution);
                else if (activeCount > 0)
                {
                    contributions ??= new() { single };
                    contributions.Add(contribution);
                }
                if (!suppressed && activeCount < 2)
                {
                    single = contribution;
                    activeCount++;
                }
            }
        }

        return CompleteProjection(baseValue, activeCount, single, contributions);
    }

    private static float CompleteProjection(float baseValue, int activeCount,
        GameplayEffectContribution single, List<GameplayEffectContribution> contributions)
    {
        // Enumeration and binding validation above remain observable even when
        // nothing matches. Only the empty post-collection calculation is shorter.
        if (activeCount == 0 && (contributions == null || contributions.Count == 0))
        {
            using var emptySample = EmptyMarker.Auto();
            float unchanged = baseValue;
            float additivePercent = 0f;
            unchanged *= 1f + additivePercent;
            return Mathf.Clamp(unchanged, float.MinValue, float.MaxValue);
        }

        if (activeCount == 0)
        {
            using var suppressedSample = SuppressedOnlyMarker.Auto();
            float unchanged = baseValue;
            float additivePercent = 0f;
            unchanged *= 1f + additivePercent;
            return Mathf.Clamp(unchanged, float.MinValue, float.MaxValue);
        }
        if (activeCount == 1)
        {
            using var singleSample = SingleMarker.Auto();
            // Every stacking policy retains the sole active member. Keep the
            // original operation passes and float accumulation order below.
            return ApplySingle(baseValue, single);
        }

        ApplyStackingPolicies(contributions);
        float value = ApplyOrdered(baseValue, contributions);
        return value;
    }

    public static int ResolveStartingProficiencyDelta(
        string proficiencyId,
        IEnumerable<CharacterTraitSO> traits)
    {
        float value = Resolve(
            GameplayEffectTargetIds.StartingProficiencyExperience(proficiencyId),
            0f,
            (traits ?? Array.Empty<CharacterTraitSO>()).Cast<IGameplayEffectSource>()).Value;
        return Mathf.RoundToInt(value);
    }

    private static float ApplySingle(float baseValue, GameplayEffectContribution contribution)
    {
        float value = baseValue;
        if (contribution.Definition.Operation == GameplayEffectOperation.AddFlat)
        {
            value += contribution.AuthoredValue;
            contribution.AppliedValue = contribution.AuthoredValue;
        }
        float additivePercent = 0f;
        if (contribution.Definition.Operation == GameplayEffectOperation.AddPercent)
        {
            additivePercent += contribution.AuthoredValue;
            contribution.AppliedValue = contribution.AuthoredValue;
        }
        value *= 1f + additivePercent;
        if (contribution.Definition.Operation == GameplayEffectOperation.Multiply)
        {
            value *= contribution.AuthoredValue;
            contribution.AppliedValue = contribution.AuthoredValue;
        }
        if (contribution.Definition.Operation == GameplayEffectOperation.Override)
        {
            value = contribution.AuthoredValue;
            contribution.AppliedValue = contribution.AuthoredValue;
        }
        if (contribution.Definition.Operation == GameplayEffectOperation.ClampMinimum)
        {
            value = Mathf.Max(value, contribution.AuthoredValue);
            contribution.AppliedValue = contribution.AuthoredValue;
        }
        if (contribution.Definition.Operation == GameplayEffectOperation.ClampMaximum)
        {
            value = Mathf.Min(value, contribution.AuthoredValue);
            contribution.AppliedValue = contribution.AuthoredValue;
        }
        return Mathf.Clamp(value, contribution.Definition.MinimumResult, contribution.Definition.MaximumResult);
    }

    private static void ApplyStackingPolicies(
        List<GameplayEffectContribution> contributions)
    {
        bool requiresSelection = false;
        foreach (GameplayEffectContribution contribution in contributions)
        {
            if (!contribution.Suppressed
                && contribution.Definition.StackingPolicy != GameplayEffectStackingPolicy.StackAll)
            {
                requiresSelection = true;
                break;
            }
        }
        if (!requiresSelection) return;

        foreach (IGrouping<string, GameplayEffectContribution> group in contributions
                     .Where(value => !value.Suppressed)
                     .GroupBy(value => value.EffectId, StringComparer.Ordinal))
        {
            GameplayEffectContribution[] values = group
                .OrderBy(value => value.Source.Kind)
                .ThenBy(value => value.Source.SourceId, StringComparer.Ordinal)
                .ThenBy(value => value.BindingId, StringComparer.Ordinal)
                .ToArray();
            GameplayEffectStackingPolicy policy = values[0].Definition.StackingPolicy;
            if (policy == GameplayEffectStackingPolicy.StackAll) continue;

            HashSet<GameplayEffectContribution> retained = policy switch
            {
                GameplayEffectStackingPolicy.HighestMagnitude =>
                    new HashSet<GameplayEffectContribution>
                    {
                        values.OrderByDescending(ResolveMagnitude)
                            .ThenBy(value => value.Source.SourceId, StringComparer.Ordinal)
                            .First()
                    },
                GameplayEffectStackingPolicy.LowestMagnitude =>
                    new HashSet<GameplayEffectContribution>
                    {
                        values.OrderBy(ResolveMagnitude)
                            .ThenBy(value => value.Source.SourceId, StringComparer.Ordinal)
                            .First()
                    },
                GameplayEffectStackingPolicy.UniquePerSource =>
                    values.GroupBy(value => value.Source)
                        .Select(value => value.First())
                        .ToHashSet(),
                _ => new HashSet<GameplayEffectContribution> { values[0] }
            };
            foreach (GameplayEffectContribution value in values.Where(value => !retained.Contains(value)))
            {
                value.Suppressed = true;
                value.SuppressionReason = $"suppressed by {policy}";
            }
        }
    }

    private static float ResolveMagnitude(GameplayEffectContribution value) =>
        value.Definition.Operation == GameplayEffectOperation.Multiply
            ? Math.Abs(value.AuthoredValue - 1f)
            : Math.Abs(value.AuthoredValue);

    private static float ApplyOrdered(
        float baseValue,
        List<GameplayEffectContribution> contributions)
    {
        GameplayEffectContribution[] active = contributions
            .Where(value => !value.Suppressed)
            .OrderBy(value => value.Definition.ProjectionPhase)
            .ThenBy(value => value.EffectId, StringComparer.Ordinal)
            .ThenBy(value => value.Source.Kind)
            .ThenBy(value => value.Source.SourceId, StringComparer.Ordinal)
            .ThenBy(value => value.BindingId, StringComparer.Ordinal)
            .ToArray();

        float value = baseValue;
        foreach (GameplayEffectContribution contribution in active
                     .Where(item => item.Definition.Operation == GameplayEffectOperation.AddFlat))
        {
            value += contribution.AuthoredValue;
            contribution.AppliedValue = contribution.AuthoredValue;
        }

        float additivePercent = 0f;
        foreach (GameplayEffectContribution contribution in active
                     .Where(item => item.Definition.Operation == GameplayEffectOperation.AddPercent))
        {
            additivePercent += contribution.AuthoredValue;
            contribution.AppliedValue = contribution.AuthoredValue;
        }
        value *= 1f + additivePercent;

        foreach (GameplayEffectContribution contribution in active
                     .Where(item => item.Definition.Operation == GameplayEffectOperation.Multiply))
        {
            value *= contribution.AuthoredValue;
            contribution.AppliedValue = contribution.AuthoredValue;
        }

        foreach (GameplayEffectContribution contribution in active
                     .Where(item => item.Definition.Operation == GameplayEffectOperation.Override))
        {
            value = contribution.AuthoredValue;
            contribution.AppliedValue = contribution.AuthoredValue;
        }

        foreach (GameplayEffectContribution contribution in active
                     .Where(item => item.Definition.Operation == GameplayEffectOperation.ClampMinimum))
        {
            value = Mathf.Max(value, contribution.AuthoredValue);
            contribution.AppliedValue = contribution.AuthoredValue;
        }
        foreach (GameplayEffectContribution contribution in active
                     .Where(item => item.Definition.Operation == GameplayEffectOperation.ClampMaximum))
        {
            value = Mathf.Min(value, contribution.AuthoredValue);
            contribution.AppliedValue = contribution.AuthoredValue;
        }

        float authoredMinimum = active.Length == 0
            ? float.MinValue
            : active.Max(item => item.Definition.MinimumResult);
        float authoredMaximum = active.Length == 0
            ? float.MaxValue
            : active.Min(item => item.Definition.MaximumResult);
        return Mathf.Clamp(value, authoredMinimum, authoredMaximum);
    }
}

public static class CharacterTraitStartingProficiencyRules
{
    public static void Apply(
        IList<CharacterStartingProficiencyExperience> proficiencies,
        IEnumerable<CharacterTraitSO> selectedTraits,
        int ageCap)
    {
        if (proficiencies == null)
            throw new ArgumentNullException(nameof(proficiencies));
        if (ageCap < 0)
            throw new ArgumentOutOfRangeException(nameof(ageCap));

        CharacterTraitSO[] traits = (selectedTraits ?? Array.Empty<CharacterTraitSO>())
            .Where(value => value != null)
            .OrderBy(value => value.id)
            .ToArray();
        foreach (CharacterStartingProficiencyExperience proficiency in proficiencies)
        {
            if (proficiency == null || string.IsNullOrWhiteSpace(proficiency.proficiencyId))
                throw new InvalidOperationException("Starting proficiency entry is invalid.");
            int delta = CharacterGameplayEffectProjector.ResolveStartingProficiencyDelta(
                proficiency.proficiencyId,
                traits);
            proficiency.experience = Math.Clamp(
                proficiency.experience + delta,
                0,
                ageCap);
        }
        CharacterStartingProficiencyRules.Validate(proficiencies.ToArray());
    }
}
