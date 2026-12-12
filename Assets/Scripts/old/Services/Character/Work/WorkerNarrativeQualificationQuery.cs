using System;
using System.Collections.Generic;

/// <summary>
/// Projects the existing narrative and runtime-profile authorities into the
/// worker-policy qualification contract. Crafting systems must not create a
/// second copy of skill, career, or trait state.
/// </summary>
public sealed class WorkerNarrativeQualificationQuery :
    IWorkerNarrativeQualificationQuery
{
    private readonly ICharacterNarrativeQuery narratives;
    private readonly ICharacterWorldQuery characters;
    private readonly Dictionary<string, CharacterActor> actorsById =
        new(StringComparer.Ordinal);
    private int indexedCharacterVersion = int.MinValue;

    public WorkerNarrativeQualificationQuery(
        ICharacterNarrativeQuery narratives,
        ICharacterWorldQuery characters)
    {
        this.narratives = narratives
            ?? throw new ArgumentNullException(nameof(narratives));
        this.characters = characters
            ?? throw new ArgumentNullException(nameof(characters));
    }

    public int GetSkillExperience(string characterId, string skillId)
    {
        if (!TryGetCharacterId(characterId, out CharacterId id)
            || string.IsNullOrWhiteSpace(skillId))
            return 0;

        return Math.Max(0, narratives.GetStoredSkillExperience(id, skillId.Trim()));
    }

    public CareerRank GetCareerRank(string characterId, string skillId) =>
        CareerRules.ResolveRank(GetSkillExperience(characterId, skillId));

    public bool HasTrait(string characterId, string traitId)
    {
        if (string.IsNullOrWhiteSpace(characterId)
            || string.IsNullOrWhiteSpace(traitId))
        {
            return false;
        }

        string normalizedTraitId = traitId.Trim();
        if (TryGetCharacterId(characterId, out CharacterId id)
            && narratives.TryGetExpressedHeritableTraitIds(id, out IReadOnlyList<string> traitIds)
            && ContainsOrdinal(traitIds, normalizedTraitId))
        {
            return true;
        }

        RebuildActorIndexIfNeeded();
        return actorsById.TryGetValue(characterId.Trim(), out CharacterActor actor)
            && actor != null
            && actor.profile != null
            && actor.profile.HasTrait(normalizedTraitId);
    }

    private static bool TryGetCharacterId(string characterId, out CharacterId id)
    {
        id = default;
        if (string.IsNullOrWhiteSpace(characterId))
        {
            return false;
        }

        id = new CharacterId(characterId.Trim());
        return id.IsValid;
    }

    private void RebuildActorIndexIfNeeded()
    {
        if (indexedCharacterVersion == characters.CharacterVersion)
        {
            return;
        }

        actorsById.Clear();
        IReadOnlyList<CharacterActor> current = characters.Characters;
        for (int index = 0; index < current.Count; index++)
        {
            CharacterActor actor = current[index];
            string id = actor?.Identity?.PersistentId?.Trim() ?? string.Empty;
            if (id.Length > 0)
            {
                actorsById[id] = actor;
            }
        }
        indexedCharacterVersion = characters.CharacterVersion;
    }

    private static bool ContainsOrdinal(
        IReadOnlyList<string> values,
        string expected)
    {
        if (values == null)
        {
            return false;
        }

        for (int index = 0; index < values.Count; index++)
        {
            if (string.Equals(values[index], expected, StringComparison.Ordinal))
            {
                return true;
            }
        }
        return false;
    }
}
