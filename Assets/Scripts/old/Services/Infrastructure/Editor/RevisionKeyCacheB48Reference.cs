#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.Foundation;
using Unity.Profiling;

internal sealed class RevisionKeyCacheB48Reference
{
    private const int MaximumCachedSnapshots=512,MaximumRetainedKeyCapacity=8192;
    private System.Text.StringBuilder revisionKeyBuffer;
    private readonly ExtremeTraitRuntime extremeTraits;
    private readonly IGameClock gameClock;
    private readonly Dictionary<string,CharacterDerivedStatsSnapshot> cache=new(StringComparer.Ordinal);
    internal RevisionKeyCacheB48Reference(ExtremeTraitRuntime extreme,IGameClock clock){extremeTraits=extreme;gameClock=clock;}
    private static readonly ProfilerMarker RevisionKeyMarker = new(ProfilerCategory.Scripts, "CharacterEffects.BuildRevisionKey");
    private static readonly ProfilerMarker KeyIdentityMarker = new("CharacterEffects.RevisionKey.Identity");
    private static readonly ProfilerMarker KeySourceHeaderMarker = new("CharacterEffects.RevisionKey.SourceHeader");
    private static readonly ProfilerMarker KeyBindingSegmentMarker = new("CharacterEffects.RevisionKey.BindingSegment");
    private static readonly ProfilerMarker KeyContextSegmentMarker = new("CharacterEffects.RevisionKey.ContextSegment");
    private static readonly ProfilerMarker KeyBaseValuesSegmentMarker = new("CharacterEffects.RevisionKey.BaseValuesSegment");
    private static readonly ProfilerMarker KeyFinalTextMarker = new("CharacterEffects.RevisionKey.FinalText");
    private static readonly ProfilerMarker CacheProjectMarker = new("CharacterEffects.Cache.ProjectCaptured");
    private static readonly ProfilerMarker CacheLookupMarker = new("CharacterEffects.Cache.Lookup");
    private static readonly ProfilerMarker CacheHitMarker = new("CharacterEffects.Cache.Hit");
    private static readonly ProfilerMarker CacheMissMarker = new("CharacterEffects.Cache.Miss");
    private static readonly ProfilerMarker CacheClearMarker = new("CharacterEffects.Cache.Clear");
    internal CharacterDerivedStatsSnapshot ProjectCaptured(
        CharacterActor actor,
        IReadOnlyDictionary<string, float> baseValues,
        GameplayEffectContext context,
        IGameplayEffectSource[] sources)
    {
        using var projectObservation = CacheProjectMarker.Auto();
        GameplayEffectContext effectiveContext = (context ?? new GameplayEffectContext())
            .WithConditions(extremeTraits.GetActiveConditionIds(actor, gameClock.Time));
        string revision = BuildRevisionKey(
            actor,
            sources,
            baseValues,
            effectiveContext);
        using (CacheLookupMarker.Auto())
        {
            if (cache.TryGetValue(revision, out CharacterDerivedStatsSnapshot cached))
                using (CacheHitMarker.Auto())
                    return cached;
        }

        using var missObservation = CacheMissMarker.Auto();
        Dictionary<string, float> values = new(StringComparer.Ordinal);
        List<GameplayEffectContribution> trace = new();
        foreach (KeyValuePair<string, float> target in baseValues
                     .OrderBy(value => value.Key, StringComparer.Ordinal))
        {
            GameplayEffectProjectionResult projection =
                CharacterGameplayEffectProjector.Resolve(
                    target.Key,
                    target.Value,
                    sources,
                    effectiveContext);
            values.Add(target.Key, projection.Value);
            trace.AddRange(projection.Contributions);
        }
        CharacterDerivedStatsSnapshot snapshot = new(revision, values, trace);
        if (cache.Count >= MaximumCachedSnapshots)
            using (CacheClearMarker.Auto())
                cache.Clear();
        cache.Add(revision, snapshot);
        return snapshot;
    }

    private string BuildRevisionKey(
        CharacterActor actor,
        IReadOnlyList<IGameplayEffectSource> sources,
        IReadOnlyDictionary<string, float> baseValues,
        GameplayEffectContext context)
    {
        using var keyObservation = RevisionKeyMarker.Auto();
        System.Text.StringBuilder value = System.Threading.Interlocked.Exchange(ref revisionKeyBuffer, null)
            ?? new System.Text.StringBuilder(1024);
        try
        {
            using (KeyIdentityMarker.Auto())
                Append(value, actor.Identity?.PersistentId);
            foreach (IGameplayEffectSource source in sources)
            {
                using (KeySourceHeaderMarker.Auto())
                {
                    Append(value, ((int)source.SourceRef.Kind).ToString());
                    Append(value, source.SourceRef.SourceId);
                }
                using (KeyBindingSegmentMarker.Auto())
                    foreach (GameplayEffectBinding binding in (source.Effects
                                 ?? Array.Empty<GameplayEffectBinding>())
                             .Where(item => item != null)
                             .OrderBy(item => item.bindingId, StringComparer.Ordinal))
                    {
                        Append(value, binding.bindingId);
                        Append(value, binding.definition?.EffectId);
                        Append(value, binding.definition?.TargetId);
                        AppendRoundTrip(value, binding.value);
                        Append(value, binding.condition?.ConditionId);
                    }
            }
            using (KeyContextSegmentMarker.Auto())
                foreach (string condition in context.ActiveConditionIds
                             .OrderBy(item => item, StringComparer.Ordinal))
                    Append(value, condition);
            using (KeyBaseValuesSegmentMarker.Auto())
                foreach (KeyValuePair<string, float> item in baseValues
                             .OrderBy(item => item.Key, StringComparer.Ordinal))
                {
                    Append(value, item.Key);
                    AppendRoundTrip(value, item.Value);
                }
            using (KeyFinalTextMarker.Auto())
                return value.ToString();
        }
        finally
        {
            // One owner-local scratch buffer; nested calls lease a different instance.
            // Large keys remain valid but must not enlarge the retained scratch budget.
            if (value.Capacity <= MaximumRetainedKeyCapacity)
            {
                value.Clear();
                System.Threading.Interlocked.CompareExchange(ref revisionKeyBuffer, value, null);
            }
        }
    }

    private static void AppendRoundTrip(System.Text.StringBuilder target, float value)
    {
        // Invariant Single R has at most nine significant digits plus sign,
        // decimal point and exponent; 32 also covers NaN and infinities.
        Span<char> formatted = stackalloc char[32];
        if (!value.TryFormat(formatted, out int written, "R",
                System.Globalization.CultureInfo.InvariantCulture))
            throw new InvalidOperationException("Invariant Single R exceeded the revision-key format bound.");
        AppendLength(target, written);
        target.Append(':')
            .Append(formatted.Slice(0, written))
            .Append('|');
    }

    private static void Append(System.Text.StringBuilder target, string value)
    {
        string normalized = value ?? string.Empty;
        AppendLength(target, normalized.Length);
        target.Append(':')
            .Append(normalized)
            .Append('|');
    }

    private static void AppendLength(System.Text.StringBuilder target, int length)
    {
        // String/span lengths are nonnegative Int32 values: at most ten decimal digits.
        // Default formatting keeps the existing Append(Int32) culture semantics.
        Span<char> formatted = stackalloc char[10];
        if (!length.TryFormat(formatted, out int written))
            throw new InvalidOperationException("Nonnegative Int32 length exceeded the revision-key format bound.");
        target.Append(formatted.Slice(0, written));
    }

}
#endif
