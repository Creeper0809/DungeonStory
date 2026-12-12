using System;
using DungeonStory.World.Encounters;
using UnityEngine;

namespace DungeonStory.World.Content
{
    public abstract class EncounterActionSO : ScriptableObject
    {
        [SerializeField, WorldContentIdentity] private string id;
        internal string Id => WorldContentKey.Require(id, name);
        internal abstract IEncounterAction Compile(Func<string, IEncounterAction> resolver);
    }
}
