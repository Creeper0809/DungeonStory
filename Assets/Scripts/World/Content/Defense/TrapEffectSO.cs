using DungeonStory.World.Industry;
using UnityEngine;

namespace DungeonStory.World.Content
{
    public abstract class TrapEffectSO : ScriptableObject
    {
        public abstract TrapEffectDefinition Compile();
    }
}
