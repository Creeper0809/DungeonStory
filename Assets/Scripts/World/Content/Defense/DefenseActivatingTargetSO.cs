using DungeonStory.World.Industry;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Defense/Targets/Entering Invader")]
    public sealed class DefenseActivatingTargetSO : DefenseTargetSO
    {
        internal override DefenseTarget Compile() => DefenseTarget.Activating;
    }
}
