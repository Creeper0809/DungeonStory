using DungeonStory.World.Construction;
using DungeonStory.World.Industry;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Construction/Required Connection")]
    public sealed class ConnectedBuildConditionSO : BuildConditionSO
    {
        [SerializeField] private PortMedium medium;
        public override IBuildCondition CreateCondition() => new ConnectedBuildCondition(medium);
    }
}
