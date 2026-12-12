using DungeonStory.World.Residents;
using UnityEngine;

namespace DungeonStory.World.Content
{
    public abstract class ResidentPlayRulesSO : ScriptableObject
    {
        internal abstract CreateResidentPlayRound Factory { get; }
    }
}
