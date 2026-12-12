using DungeonStory.World.Industry;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Facility Features/Sprinkler")]
    public sealed class FacilitySprinklerSO : FacilityFeatureSO
    {
        [SerializeField] private WorldItemSO fluid;
        [SerializeField, Min(1)] private int width = 5, height = 3, units = 1;
        [SerializeField, Min(.1f)] private double period = .5;

        internal override void Apply(FacilityFeatures features, ContentRelations relations)
        {
            features.RequireSingle(this);
            features.Sprinkler = new FacilitySprinklerDefinition(relations.Item(fluid), width, height, units, period);
        }
    }
}
