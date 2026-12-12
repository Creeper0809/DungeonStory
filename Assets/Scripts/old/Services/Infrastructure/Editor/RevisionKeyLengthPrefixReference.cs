#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using Unity.Profiling;

internal sealed class RevisionKeyLengthPrefixReference
{
    private const int MaximumRetainedKeyCapacity=8192;
    private System.Text.StringBuilder revisionKeyBuffer;
    private static readonly ProfilerMarker RevisionKeyMarker = new(ProfilerCategory.Scripts, "CharacterEffects.BuildRevisionKey");
    private static readonly ProfilerMarker KeyIdentityMarker = new("CharacterEffects.RevisionKey.Identity");
    private static readonly ProfilerMarker KeySourceHeaderMarker = new("CharacterEffects.RevisionKey.SourceHeader");
    private static readonly ProfilerMarker KeyBindingSegmentMarker = new("CharacterEffects.RevisionKey.BindingSegment");
    private static readonly ProfilerMarker KeyContextSegmentMarker = new("CharacterEffects.RevisionKey.ContextSegment");
    private static readonly ProfilerMarker KeyBaseValuesSegmentMarker = new("CharacterEffects.RevisionKey.BaseValuesSegment");
    private static readonly ProfilerMarker KeyFinalTextMarker = new("CharacterEffects.RevisionKey.FinalText");
    internal string BuildRevisionKey(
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
        target.Append(written)
            .Append(':')
            .Append(formatted.Slice(0, written))
            .Append('|');
    }

    private static void Append(System.Text.StringBuilder target, string value)
    {
        string normalized = value ?? string.Empty;
        target.Append(normalized.Length)
            .Append(':')
            .Append(normalized)
            .Append('|');
    }

    internal static void AppendLength(System.Text.StringBuilder target,int length)=>target.Append(length);
}
#endif
