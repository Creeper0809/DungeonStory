using DungeonStory.World.Industry;
using UnityEngine;

namespace DungeonStory.World.Content
{
    public abstract class DefenseAreaSO : ScriptableObject
    {
        internal abstract DefenseArea Compile();
    }

    public abstract class DefenseTriggerSO : ScriptableObject
    {
        internal abstract DefenseTrigger Compile();
    }

    public abstract class DefenseTargetSO : ScriptableObject
    {
        internal abstract DefenseTarget Compile();
    }
}
