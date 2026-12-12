using DungeonStory.World.Industry;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Facility Features/Drainage Level Control")]
    public sealed class FacilityDrainageControlSO : FacilityFeatureSO
    {
        [SerializeField, Range(0, 1)] private double startDepth = .6;
        [SerializeField, Range(0, 1)] private double stopDepth = .2;
        internal override void Apply(FacilityFeatures features, ContentRelations relations)
        {
            features.RequireSingle(this);
            features.DrainageControl = new DrainageControlDefinition(startDepth, stopDepth);
        }
    }
}
