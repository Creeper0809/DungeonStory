using System;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Facility Features/Research Station")]
    public sealed class FacilityResearchStationSO : FacilityFeatureSO
    {
        [SerializeField, Min(.01f)] private double workRate = 1;
        [SerializeField] private WorldTagSO[] tags = Array.Empty<WorldTagSO>();

        internal override void Apply(FacilityFeatures features, ContentRelations relations)
        {
            if (!double.IsFinite(workRate) || workRate <= 0 || features.ResearchWorkRate != 0)
                throw new ArgumentException("Invalid or repeated research station on " + name);
            features.ResearchWorkRate = workRate;
            if (tags == null) throw new ArgumentException("Missing research station tags on " + name);
            features.ResearchTags = Array.ConvertAll(tags, relations.Tag);
        }
    }
}
