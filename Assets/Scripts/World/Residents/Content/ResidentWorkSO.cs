using DungeonStory.World.Residents;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Residents/Actions/Construction Work")]
    public sealed class ResidentWorkSO : ResidentExecutorSO
    {
        internal override ResidentExecutor Compile(ResidentActionContent content) => ResidentWorkExecutor.Instance;
    }
}
