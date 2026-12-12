using DungeonStory.World.Encounters;
using UnityEngine;

namespace DungeonStory.World.Content
{
    public abstract class EncounterConditionSO : ScriptableObject
    {
        internal abstract EncounterCondition Compile();
    }
}
