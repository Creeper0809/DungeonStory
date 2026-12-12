using DungeonStory.World.Industry;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Defense/Triggers/While Occupied")]
    public sealed class DefensePresenceSO : DefenseTriggerSO
    {
        internal override DefenseTrigger Compile() => DefenseTrigger.Presence;
    }
}
