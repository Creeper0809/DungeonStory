using System;
using System.Collections.Generic;
using System.Linq;

public static class CharacterActorCollection
{
    public static IReadOnlyList<CharacterActor> DistinctByGameObject(
        IEnumerable<CharacterActor> actors)
    {
        if (actors == null) return Array.Empty<CharacterActor>();
        var indices = new Dictionary<UnityEngine.GameObject, int>();
        var selected = new List<CharacterActor>();
        foreach (CharacterActor actor in actors)
        {
            if (actor == null) continue;
            if (!indices.TryGetValue(actor.gameObject, out int index))
            {
                indices.Add(actor.gameObject, selected.Count);
                selected.Add(actor);
            }
            else if (actor.GetType() == typeof(CharacterActor)
                && selected[index].GetType() != typeof(CharacterActor))
            {
                // Prefer the first exact base component present in the input;
                // retain the order in which each GameObject first appeared.
                selected[index] = actor;
            }
        }
        return selected.ToArray();
    }

    public static CharacterActor GetCanonical(CharacterActor actor)
    {
        if (actor == null)
        {
            return null;
        }

        return actor.gameObject.GetComponents<CharacterActor>()
            .FirstOrDefault(candidate => candidate != null
                && candidate.GetType() == typeof(CharacterActor))
            ?? actor;
    }
}
