using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.Foundation;
using Unity.Profiling;
using UnityEngine;
using VContainer.Unity;

public interface IHeritableTraitEffectQuery
{
    float GetMultiplier(
        CharacterId characterId,
        HeritableTraitConsequenceKind kind,
        string targetId);
}

public sealed class HeritableTraitEffectQuery : IHeritableTraitEffectQuery
{
    private static readonly ProfilerMarker GetMultiplierProfilerMarker =
        new ProfilerMarker(ProfilerCategory.Scripts, "CharacterHeritable.GetMultiplier");

    private readonly ICharacterNarrativeQuery narratives;
    private readonly IReadOnlyDictionary<string, HeritableTraitDefinitionSO> definitions;

    public HeritableTraitEffectQuery(
        ICharacterNarrativeQuery narratives,
        IGameContentCatalog content)
    {
        this.narratives = narratives
            ?? throw new ArgumentNullException(nameof(narratives));
        definitions = (content ?? throw new ArgumentNullException(nameof(content)))
            .GetAll<HeritableTraitDefinitionSO>()
            .Where(value => value != null)
            .ToDictionary(value => value.traitId, StringComparer.Ordinal);
    }

    public float GetMultiplier(
        CharacterId characterId,
        HeritableTraitConsequenceKind kind,
        string targetId)
    {
        using var heritableTraitMultiplierProfileScope = GetMultiplierProfilerMarker.Auto();
        if (!HeritableTraitConsequence.TargetsFor(kind).Contains(targetId, StringComparer.Ordinal))
            throw new ArgumentException($"Unknown hereditary consumer '{kind}:{targetId}'.", nameof(targetId));
        if (!characterId.IsValid
            || !narratives.TryGetExpressedHeritableTraitIds(characterId, out IReadOnlyList<string> traitIds))
            return 1f;
        if (traitIds.Count == 0) return 1f;
        return 1f + HeritableTraitModifierResolver.ResolveCappedDelta(
            traitIds,
            definitions,
            kind,
            targetId);
    }
}
