using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Facility Features/Dining")]
    public sealed class FacilityDiningSO : FacilityFeatureSO
    {
        internal override void Apply(FacilityFeatures features, ContentRelations relations)
        {
            features.RequireSingle(this);
            features.DiningService = true;
        }
    }
}
