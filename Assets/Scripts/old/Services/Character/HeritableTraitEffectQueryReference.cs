#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.Foundation;
using UnityEngine;
using VContainer.Unity;

public sealed class HeritableTraitEffectQueryReference : IHeritableTraitEffectQuery
{
    private readonly ICharacterNarrativeQuery narratives;
    private readonly IReadOnlyDictionary<string, HeritableTraitDefinitionSO> definitions;

    public HeritableTraitEffectQueryReference(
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
        if (!HeritableTraitConsequence.TargetsFor(kind).Contains(targetId, StringComparer.Ordinal))
            throw new ArgumentException($"Unknown hereditary consumer '{kind}:{targetId}'.", nameof(targetId));
        if (!characterId.IsValid
            || !narratives.TryGet(characterId, out CharacterNarrativeSnapshot narrative))
            return 1f;
        HeritableTraitDefinitionSO[] expressed = narrative.ExpressedHeritableTraitIds
            .Where(definitions.ContainsKey)
            .Select(value => definitions[value])
            .ToArray();
        return 1f + HeritableTraitModifierResolver.ResolveCappedDelta(
            expressed,
            kind,
            targetId);
    }
}
#endif
