using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Facility Features/Dyeing")]
    public sealed class FacilityDyeSO : FacilityFeatureSO
    {
        internal override void Apply(FacilityFeatures features, ContentRelations relations)
        {
            features.RequireSingle(this);
            features.AllowsDyeing = true;
        }
    }
}
