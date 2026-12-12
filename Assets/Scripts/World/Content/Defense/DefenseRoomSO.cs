using DungeonStory.World.Industry;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Defense/Areas/Same Indoor Room")]
    public sealed class DefenseRoomSO : DefenseAreaSO
    {
        internal override DefenseArea Compile() => DefenseArea.Room;
    }
}
