using DungeonStory.World.Industry;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Defense/Targets/Frontmost")]
    public sealed class DefenseFrontmostTargetSO : DefenseTargetSO
    {
        internal override DefenseTarget Compile() => DefenseTarget.Frontmost;
    }
}
