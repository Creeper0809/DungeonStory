using DungeonStory.World.Industry;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Defense/Triggers/On Entry")]
    public sealed class DefenseEntrySO : DefenseTriggerSO
    {
        internal override DefenseTrigger Compile() => DefenseTrigger.Entry;
    }
}
