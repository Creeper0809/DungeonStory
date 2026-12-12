using System;
using DungeonStory.World.Encounters;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Encounters/External Action")]
    public sealed class ExternalEncounterActionSO : EncounterActionSO
    {
        internal override IEncounterAction Compile(Func<string, IEncounterAction> resolver)
        {
            string key = Id;
            var action = resolver?.Invoke(key);
            if (action == null) throw new ArgumentException($"Unresolved encounter action {key} on {name}.");
            if (action.Id != key) throw new ArgumentException($"Encounter action resolver returned {action.Id} for {key} on {name}.");
            return action;
        }
    }
}
