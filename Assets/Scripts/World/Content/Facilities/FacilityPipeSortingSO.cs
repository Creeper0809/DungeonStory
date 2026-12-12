using DungeonStory.World.Industry;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Facility Features/Pipe Sorting")]
    public sealed class FacilityPipeSortingSO : FacilityFeatureSO
    {
        private enum Side { Forward, Left, Rear, Right }

        [SerializeField] private WorldItemSO initialFluid;
        [SerializeField] private Side matchingOutput = Side.Left;
        [SerializeField] private Side otherOutput = Side.Forward;

        internal override void Apply(FacilityFeatures features, ContentRelations relations)
        {
            var strategy = FacilityTransportStrategy.SortPipe(relations.Item(initialFluid), (int)otherOutput, (int)matchingOutput);
            features.SetTransport(strategy, TransportRole.PipeSorter);
        }
    }
}
