using System;
using DungeonStory.World.Industry;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Facility Features/Stock Export Trigger")]
    public sealed class FacilityStockExportSO : FacilityFeatureSO
    {
        [SerializeField] private WorldItemSO item;
        [SerializeField, Range(.01f, 1)] private double startFillFraction = .8;
        internal override void Apply(FacilityFeatures features, ContentRelations relations)
        {
            features.RequireSingle(this);
            if (!double.IsFinite(startFillFraction) || startFillFraction <= 0 || startFillFraction > 1)
                throw new ArgumentException("Invalid stock export fill threshold.");
            features.StockExport = new FacilityStockExport(relations.Item(item), startFillFraction);
        }
    }
}
