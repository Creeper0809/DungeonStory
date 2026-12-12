using System;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Facility Features/Stock Containment")]
    public sealed class FacilityStockContainmentSO : FacilityFeatureSO
    {
        [SerializeField, Range(0, 1)] private double exposureFactor;
        internal override void Apply(FacilityFeatures features, ContentRelations relations)
        {
            features.RequireSingle(this);
            if (!double.IsFinite(exposureFactor) || exposureFactor < 0 || exposureFactor > 1) throw new ArgumentException("Invalid stock exposure factor.");
            features.StockExposureFactor = exposureFactor;
        }
    }
}
