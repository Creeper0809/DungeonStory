using DungeonStory.World.Construction;
using UnityEngine;

namespace DungeonStory.World.Content
{
    public abstract class BuildConditionSO : ScriptableObject
    {
        public abstract IBuildCondition CreateCondition();
    }
}
