using DungeonStory.World.Industry;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Facility Features/Belt Sorting")]
    public sealed class FacilityBeltSortingSO : FacilityFeatureSO
    {
        private enum Side { Forward, Left, Rear, Right }

        [SerializeField] private WorldItemSO initialItem;
        [SerializeField] private Side matchingOutput = Side.Left;
        [SerializeField] private Side otherOutput = Side.Forward;

        internal override void Apply(FacilityFeatures features, ContentRelations relations)
        {
            var strategy = FacilityTransportStrategy.SortBelt(relations.Item(initialItem), (int)otherOutput, (int)matchingOutput);
            features.SetTransport(strategy, TransportRole.BeltSorter);
        }
    }
}
