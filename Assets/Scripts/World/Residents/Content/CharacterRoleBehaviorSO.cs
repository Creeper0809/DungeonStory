using DungeonStory.World.Residents;
using UnityEngine;

namespace DungeonStory.World.Content
{
    public abstract class CharacterRoleBehaviorSO : ScriptableObject
    {
        public abstract CharacterRoleBehavior Compile();
    }
}
