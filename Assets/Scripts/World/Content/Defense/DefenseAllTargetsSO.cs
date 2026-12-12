using DungeonStory.World.Industry;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Defense/Targets/All in Area")]
    public sealed class DefenseAllTargetsSO : DefenseTargetSO
    {
        internal override DefenseTarget Compile() => DefenseTarget.All;
    }
}
