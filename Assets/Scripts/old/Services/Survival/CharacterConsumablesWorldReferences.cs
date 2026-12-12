using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.Foundation;

internal sealed class CharacterConsumablesWorldReferences
{
    private readonly ICharacterAiWorldRegistry world;
    private readonly IRestoreWorldCandidateQuery restoreWorldCandidates;

    internal CharacterConsumablesWorldReferences(ICharacterAiWorldRegistry world,
        IRestoreWorldCandidateQuery restoreWorldCandidates)
    {
        this.world = world ?? throw new ArgumentNullException(nameof(world));
        this.restoreWorldCandidates = restoreWorldCandidates;
    }

    internal IReadOnlyList<CharacterActor> GetCharacters()
    {
        if (restoreWorldCandidates != null
            && restoreWorldCandidates.TryGetCharacters(
                out IReadOnlyList<CharacterActor> candidates))
        {
            return candidates;
        }

        // Consumable execution is an active-world concern. Include the active
        // registry as the primary authority while retaining lifetime entries
        // for suspended/restorable actors. This also makes owner replacement
        // atomic from the consumer's perspective when the old owner is
        // destroyed at end-of-frame.
        return CharacterActorCollection.DistinctByGameObject(
            world.Characters.Concat(world.AllCharacters));
    }

    internal IReadOnlyList<BuildableObject> GetBuildings() =>
        restoreWorldCandidates != null
        && restoreWorldCandidates.TryGetBuildings(
            out IReadOnlyList<BuildableObject> candidates)
            ? candidates
            : world.Buildings;

    internal CharacterActor FindActor(CharacterId id)
    {
        if (!id.IsValid) return null;
        if (restoreWorldCandidates != null
            && restoreWorldCandidates.TryGetCharacters(out IReadOnlyList<CharacterActor> candidates))
            return FindActorIn(candidates, id);

        // Registries already store canonical actors. A single lookup needs no
        // combined/deduplicated array; active entries still take precedence.
        return FindActorIn(world.Characters, id) ?? FindActorIn(world.AllCharacters, id);
    }

    internal IEnumerable<(CharacterId Id, CharacterActor Actor)> GetActorsById() => OrderActorsById(GetCharacters());

    internal static IEnumerable<(CharacterId Id, CharacterActor Actor)> OrderActorsById(IReadOnlyList<CharacterActor> actors)
    {
        var seen = new HashSet<CharacterId>();
        foreach (var entry in actors.Where(actor => actor != null)
                     .Select(actor => (Id: CharacterPersistentIdentity.Require(actor), Actor: actor))
                     .OrderBy(entry => entry.Id.Value, StringComparer.Ordinal))
            if (seen.Add(entry.Id)) yield return entry;
    }

    private static CharacterActor FindActorIn(IReadOnlyList<CharacterActor> actors, CharacterId id)
    {
        for (int i = 0; i < actors.Count; i++)
        {
            CharacterActor actor = actors[i];
            if (actor != null && CharacterPersistentIdentity.Require(actor).Equals(id))
                return actor;
        }
        return null;
    }

    internal CharacterActor RequireActor(CharacterId id) =>
        FindActor(id) ?? throw new InvalidOperationException(
            $"Consumables actor '{id.Value}' is unavailable.");

    internal BuildableObject FindFacility(BuildingInstanceId id) =>
        id.IsValid
            ? GetBuildings().FirstOrDefault(building => building != null
                && building.RequirePersistentInstanceId().Equals(id))
            : null;

}
