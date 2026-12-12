using DungeonStory.World.Industry;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Defense/Targets/Nearest")]
    public sealed class DefenseNearestTargetSO : DefenseTargetSO
    {
        internal override DefenseTarget Compile() => DefenseTarget.Nearest;
    }
}
