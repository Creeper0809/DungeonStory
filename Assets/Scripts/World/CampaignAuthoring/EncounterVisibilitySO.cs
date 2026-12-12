using DungeonStory.World.Encounters;
using UnityEngine;

namespace DungeonStory.World.Content
{
    public abstract class EncounterVisibilitySO : ScriptableObject
    {
        internal abstract EncounterVisibility Compile();
    }
}
