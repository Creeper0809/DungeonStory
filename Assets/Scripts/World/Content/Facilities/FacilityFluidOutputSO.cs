using System;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Facility Features/Fluid Output Quality")]
    public sealed class FacilityFluidOutputSO : FacilityFeatureSO
    {
        [SerializeField, Min(0)] private double maximumPollutionConcentration;
        internal override void Apply(FacilityFeatures features, ContentRelations relations)
        {
            features.RequireSingle(this);
            if (!double.IsFinite(maximumPollutionConcentration) || maximumPollutionConcentration < 0)
                throw new ArgumentException("Invalid fluid output pollution threshold on " + name);
            features.MaximumOutputPollutionConcentration = maximumPollutionConcentration;
        }
    }
}
