using System;
using DungeonStory.World.Production;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Facility Features/Automatic Production Plan")]
    public sealed class FacilityProductionPlanSO : FacilityFeatureSO
    {
        [SerializeField] private FacilityRecipeSO recipe;
        [SerializeField, Min(0)] private int start;
        [SerializeField, Min(1)] private int target = 1;
        [SerializeField] private ProductionStockScope scope = ProductionStockScope.Settlement;

        internal override void Apply(FacilityFeatures features, ContentRelations relations)
        {
            if (recipe == null) throw new ArgumentException("Missing automatic production recipe on " + name);
            features.ProductionPlans.Add(new ProductionRefillDefinition(recipe.OrderKey, start, target, scope));
        }
    }
}
