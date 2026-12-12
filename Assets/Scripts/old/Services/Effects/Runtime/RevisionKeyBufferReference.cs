#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using Unity.Profiling;

internal static class RevisionKeyBufferReference
{
    private static readonly ProfilerMarker RevisionKeyMarker = new(ProfilerCategory.Scripts, "CharacterEffects.BuildRevisionKey");
    internal static string BuildRevisionKey(
        CharacterActor actor,
        IReadOnlyList<IGameplayEffectSource> sources,
        IReadOnlyDictionary<string, float> baseValues,
        GameplayEffectContext context)
    {
        using var keyObservation = RevisionKeyMarker.Auto();
        System.Text.StringBuilder value = new(1024);
        Append(value, actor.Identity?.PersistentId);
        foreach (IGameplayEffectSource source in sources)
        {
            Append(value, ((int)source.SourceRef.Kind).ToString());
            Append(value, source.SourceRef.SourceId);
            foreach (GameplayEffectBinding binding in (source.Effects
                         ?? Array.Empty<GameplayEffectBinding>())
                     .Where(item => item != null)
                     .OrderBy(item => item.bindingId, StringComparer.Ordinal))
            {
                Append(value, binding.bindingId);
                Append(value, binding.definition?.EffectId);
                Append(value, binding.definition?.TargetId);
                Append(value, binding.value.ToString("R", System.Globalization.CultureInfo.InvariantCulture));
                Append(value, binding.condition?.ConditionId);
            }
        }
        foreach (string condition in context.ActiveConditionIds
                     .OrderBy(item => item, StringComparer.Ordinal))
            Append(value, condition);
        foreach (KeyValuePair<string, float> item in baseValues
                     .OrderBy(item => item.Key, StringComparer.Ordinal))
        {
            Append(value, item.Key);
            Append(value, item.Value.ToString("R", System.Globalization.CultureInfo.InvariantCulture));
        }
        return value.ToString();
    }

    private static void Append(System.Text.StringBuilder target, string value)
    {
        string normalized = value ?? string.Empty;
        target.Append(normalized.Length)
            .Append(':')
            .Append(normalized)
            .Append('|');
    }
}
#endif
